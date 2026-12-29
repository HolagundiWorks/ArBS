using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Clients, projects, expenses, appointments and settings.
public partial class MainWindow
{
    private UIElement ClientsPage() => new ListView<Client>(
            ["Name", "Contact", "Phone", "Email", "State", "Type of income", "HSN/SAC", ">Outstanding (₹)"],
            () => Db.Clients.OrderBy(c => c.Name),
            c => [c.Name, c.ContactPerson, c.Phone, c.Email, States.Name(c.StateCode), Income.TypeName(c.IncomeType),
                c.Sac.Length > 0 ? c.Sac : Income.CodeFor(Db, c.IncomeType),
                Money.Format(Db.Invoices.Where(i => i.ClientId == c.Id).Sum(i => Billing.Outstanding(Db, i)))])
        .Button("New client", () => EditClient(null))
        .ButtonOn("Edit", c => EditClient(c))
        .ButtonOn("Delete", DeleteClient)
        .Button("Import from Excel or CSV", ImportClients)
        .Button("Format to fill in", () => ExportCsv("clients-format", Core.Clients.Template()))
        .OnOpen(c => EditClient(c));

    private void ImportClients()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import clients", Filter = "Excel or CSV|*.xlsx;*.xls;*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        var (rows, error) = Spreadsheet.Read(dialog.FileName);
        if (error != null) { Tell(error); return; }
        var import = Core.Clients.Read(Db, rows);
        static string Some(List<string> lines) => string.Join("\n", lines.Take(12)) + (lines.Count > 12 ? $"\n...and {lines.Count - 12} more" : "");
        if (import.Errors.Count > 0) { Tell("Nothing was imported. Correct these and import again:\n\n" + Some(import.Errors)); return; }
        var skipped = import.Skipped.Count > 0 ? $"\n\nAlready on your list, so left as they are ({import.Skipped.Count}):\n{Some(import.Skipped)}" : "";
        if (import.Clients.Count == 0) { Tell("There are no new clients in this file." + skipped); return; }
        if (!Confirm($"Add {import.Clients.Count} client(s)?{skipped}")) return;
        Core.Clients.Apply(Db, import);
        if (Save()) ShowPage(_current);
    }

    public Form ClientForm(Client? existing)
    {
        var c = existing ?? new Client { StateCode = Db.Practice.StateCode };
        var f = new Form(existing is null ? "New client" : "Edit client");
        var name = f.Text("Name", c.Name);
        var types = Income.KindNames.Prepend(Income.Professional).ToArray();
        var type = f.Pick("Type of income", types, Income.TypeName(c.IncomeType));
        IncomeKind? Kind() => Array.IndexOf(types, Form.Picked<string>(type)) is var i and > 0 ? (IncomeKind)(i - 1) : null;
        var sac = f.Text("HSN/SAC", c.Sac.Length > 0 ? c.Sac : Income.CodeFor(Db, c.IncomeType));
        type.SelectionChanged += (_, _) => sac.Text = Income.CodeFor(Db, Kind());
        var contact = f.Text("Contact person", c.ContactPerson);
        var address = f.Text("Address", c.Address, 3);
        var phone = f.Text("Phone", c.Phone);
        var email = f.Text("Email", c.Email);
        var pan = f.Text("PAN", c.Pan);
        var gstin = f.Text("GSTIN", c.Gstin);
        var tan = f.Text("TAN (deducts TDS)", c.Tan);
        var state = f.State("State", c.StateCode);
        var country = f.Text("Country, if outside India", c.Country);
        var city = f.Text("Town (for e-invoice)", c.City);
        var pin = f.Text("PIN code (for e-invoice)", c.Pin);
        f.Apply = () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter the client's name.";
            if (Compliance.CheckGstin(gstin.Text.Trim().ToUpperInvariant(), Form.Picked<string>(state) ?? c.StateCode) is { } wrong) return wrong;
            c.Name = name.Text.Trim();
            c.ContactPerson = contact.Text.Trim();
            c.Address = address.Text.Trim();
            c.Phone = phone.Text.Trim();
            c.Email = email.Text.Trim();
            c.Pan = pan.Text.Trim().ToUpperInvariant();
            c.Gstin = gstin.Text.Trim().ToUpperInvariant();
            c.Tan = tan.Text.Trim().ToUpperInvariant();
            c.StateCode = Form.Picked<string>(state) ?? c.StateCode;
            c.Country = country.Text.Trim();
            (c.City, c.Pin) = (city.Text.Trim(), pin.Text.Trim());
            c.IncomeType = Kind();
            // The usual code is not stored, so that it follows Settings.
            c.Sac = sac.Text.Trim() == Income.CodeFor(Db, c.IncomeType) ? "" : sac.Text.Trim();
            if (existing is null) Db.Clients.Add(c);
            return null;
        };
        return f;
    }

    private void EditClient(Client? c)
    {
        if (ClientForm(c).ShowDialog() == true) Save();
    }

    private void DeleteClient(Client c)
    {
        if (Db.Projects.Any(p => p.ClientId == c.Id) || Db.Invoices.Any(i => i.ClientId == c.Id)
            || Db.Letters.Any(l => l.ClientId == c.Id) || Db.Appointments.Any(a => a.ClientId == c.Id)
            || Db.Sources.Any(s => s.ClientId == c.Id))
        {
            Tell("This client has projects, invoices, letters, appointments or income sources, so it cannot be deleted.");
            return;
        }
        if (!Confirm($"Delete {c.Name}?")) return;
        Db.Clients.Remove(c);
        Save();
    }

    private UIElement ProjectsPage() => new ListView<Project>(
            ["Project", "Client", "Category", ">Cost of works (₹)", ">Fee %", ">Total fee (₹)", ">Billed (₹)", "Status"],
            () => Db.Projects.OrderByDescending(p => p.StartDate),
            p => [p.Title, ClientName(p.ClientId), p.Category, Money.Format(p.CostOfWorks),
                p.LumpSumFee > 0 ? "Lump sum" : p.FeePercent.ToString("0.##"), Money.Format(p.TotalFee),
                Money.Format(Coa.Billed(Db, p.Id, true)), p.Status])
        .Button("New project", () => EditProject(null))
        .ButtonOn("Edit", p => EditProject(p))
        .ButtonOn("Bill a stage", p => NewInvoice(p, billStage: true))
        .ButtonOn("Payment schedule", p => Printing.Preview("Schedule - " + p.Title, Documents.PaymentSchedule(Db, p)))
        .ButtonOn("COA agreement", p => Printing.Preview("Agreement - " + p.Title, Documents.Agreement(Db, p, DateTime.Today)))
        .ButtonOn("Delete", DeleteProject)
        .OnOpen(p => EditProject(p));

    public Form ProjectForm(Project? existing)
    {
        var p = existing ?? new Project { Category = Coa.Categories[0].Name, FeePercent = Coa.Categories[0].Percent, SiteStateCode = Db.Practice.StateCode };
        var f = new Form(existing is null ? "New project" : "Edit project");
        var client = f.Choice("Client", Db.Clients.OrderBy(c => c.Name), Db.Client(p.ClientId), c => c.Name);
        var title = f.Text("Project title", p.Title);
        var site = f.Text("Site address", p.SiteAddress, 2);
        var state = f.State("Site state", p.SiteStateCode);
        var category = f.Choice("COA category", Coa.Categories, Coa.Categories.FirstOrDefault(c => c.Name == p.Category), c => $"{c.Name} ({c.Percent:0.##}%)");
        var structures = new[] { "Percentage of cost of works", "Lump sum" };
        var structure = f.Pick("Fee structure", structures, structures[p.LumpSumFee > 0 ? 1 : 0]);
        var cost = f.Number("Cost of works (₹)", p.CostOfWorks);
        var percent = f.Text("Fee %", p.FeePercent.ToString("0.##"));
        var lumpBox = f.Text("Lump sum fee (₹)", p.LumpSumFee == 0 ? "" : p.LumpSumFee.ToString("0.##"));
        f.Note("The COA percentage is a minimum; works up to ₹14 lakh are negotiable. Enter 0 documentation % if a lump sum includes it.");
        var doc = f.Text("Documentation %", p.DocumentationPercent.ToString("0.##"));
        var start = f.Date("Start date", p.StartDate);
        var status = f.Pick("Status", ["Enquiry", "Active", "On hold", "Completed", "Closed"], p.Status);
        var schedules = new[] { "COA stages", "Own schedule" };
        var schedule = f.Pick("Payment schedule", schedules, schedules[p.Schedule.Count > 0 ? 1 : 0]);
        var instalments = f.Text("Instalments", Schedule.Text(p.Schedule), 6);
        f.Note("For an own schedule, one instalment on each line: Name = 25%  or, for a lump sum, Name = 50000. Together they must equal the fee.");
        void Enable()
        {
            var isLump = structure.SelectedIndex == 1;
            lumpBox.IsEnabled = isLump;
            percent.IsEnabled = !isLump;
            instalments.IsEnabled = schedule.SelectedIndex == 1;
        }
        structure.SelectionChanged += (_, _) => Enable();
        schedule.SelectionChanged += (_, _) =>
        {
            if (schedule.SelectedIndex == 1 && instalments.Text.Trim().Length == 0)
                instalments.Text = "Advance on signing = 20%\nConcept design approved = 20%\nSanction drawings = 20%\nWorking drawings = 30%\nCompletion = 10%";
            Enable();
        };
        Enable();
        category.SelectionChanged += (_, _) =>
        {
            if (Form.Picked<FeeCategory>(category) is { } k) percent.Text = k.Percent.ToString("0.##");
        };
        f.Apply = () =>
        {
            if (Form.Picked<Client>(client) is not { } who) return "Choose a client. Add one on the Clients page first.";
            if (title.Text.Trim().Length == 0) return "Enter the project title.";
            var isLump = structure.SelectedIndex == 1;
            if (cost() is not { } costValue || (isLump ? Form.Parse(lumpBox.Text) : 0) is not { } lumpValue
                || Form.Parse(percent.Text) is not { } pct || Form.Parse(doc.Text) is not { } docPct)
                return "Amounts and percentages must be numbers.";
            if (isLump && lumpValue == 0) return "Enter the lump sum fee.";
            if (!isLump && (costValue == 0 || pct == 0)) return "Enter the cost of works and fee %.";
            var fee = isLump ? lumpValue : Money.Round(costValue * pct / 100m);
            var plan = new List<Milestone>();
            if (schedule.SelectedIndex == 1)
            {
                var (list, error) = Schedule.Parse(instalments.Text, fee, isLump, p.Schedule);
                if (error != null) return error;
                plan = list;
            }
            p.Schedule = plan;
            p.ClientId = who.Id;
            p.Title = title.Text.Trim();
            p.SiteAddress = site.Text.Trim();
            p.SiteStateCode = Form.Picked<string>(state) ?? p.SiteStateCode;
            p.Category = Form.Picked<FeeCategory>(category)?.Name ?? p.Category;
            p.CostOfWorks = costValue;
            p.FeePercent = pct;
            p.LumpSumFee = lumpValue;
            p.DocumentationPercent = docPct;
            p.StartDate = start.SelectedDate ?? p.StartDate;
            p.Status = Form.Picked<string>(status) ?? p.Status;
            if (existing is null) Db.Projects.Add(p);
            return null;
        };
        return f;
    }

    private void EditProject(Project? p)
    {
        if (ProjectForm(p).ShowDialog() == true) Save();
    }

    private void DeleteProject(Project p)
    {
        if (Db.Invoices.Any(i => i.ProjectId == p.Id) || Db.Expenses.Any(e => e.ProjectId == p.Id)
            || Db.Letters.Any(l => l.ProjectId == p.Id) || Db.Appointments.Any(a => a.ProjectId == p.Id))
        {
            Tell("This project has invoices, expenses, letters or appointments, so it cannot be deleted. Mark it Closed instead.");
            return;
        }
        if (!Confirm($"Delete {p.Title}?")) return;
        Db.Projects.Remove(p);
        Save();
    }

    private static readonly string[] ExpenseCategories =
        [
        "Office rent", "Salaries and fees to assistants", "Consultant fees", "Travel and conveyance", "Printing and plotting",
         "Software and subscriptions", "Equipment", "Telephone and internet", "Electricity", "Professional fees and COA renewal", "Models and presentation", "Other", .. Books.Settlements];

    private static readonly string[] PayModes = ["UPI", "Bank transfer", "Cheque", "Cash", "Card"];

    private UIElement ExpensesPage() => new ListView<Expense>(
            ["Date", "Category", "Paid to", "Description", "Project", "Mode", ">Amount (₹)", ">GST in it (₹)", "Recover from client"],
            () => Db.Expenses.OrderByDescending(e => e.Date),
            e => [Day(e.Date), e.Category, e.Vendor, e.Description, ProjectName(e.ProjectId), e.Mode,
                Money.Format(e.Amount), Money.Format(e.GstPaid), e.Billable ? "Yes" : ""])
        .Button("New expense", () => EditExpense(null))
        .ButtonOn("Edit", e => EditExpense(e))
        .ButtonOn("Delete", e =>
        {
            if (!Confirm($"Delete the expense of {Money.Rs(e.Amount)} to {e.Vendor}?")) return;
            Db.Expenses.Remove(e);
            Save();
        })
        .ButtonOn("Attach bill", AttachBill)
        .ButtonOn("Open bill", OpenBill)
        .ButtonOn("Payment voucher", e =>
        {
            if (!e.ReverseCharge) Tell("This expense is not on reverse charge.");
            else Printing.Preview(e.Voucher, Documents.PaymentVoucher(Db, e));
        })
        .ButtonOn("Self-invoice", e =>
        {
            if (!e.ReverseCharge) Tell("This expense is not on reverse charge.");
            else Printing.Preview(e.SelfInvoice, Documents.SelfInvoice(Db, e));
        })
        .Button("Export CSV", () => ExportCsv("expenses",
            new[] { new[] { "Date", "Category", "Paid to", "Description", "Project", "Mode", "Amount", "GST" } }
                .Concat(Db.Expenses.OrderBy(e => e.Date).Select(e => new[]
                    { Day(e.Date), e.Category, e.Vendor, e.Description, ProjectName(e.ProjectId), e.Mode, e.Amount.ToString("0.00"), e.GstPaid.ToString("0.00") }))))
        .OnOpen(e => EditExpense(e));

    private static readonly string[] CreditUses = ["Taxable and exempt work", "Taxable work only", "Exempt work or rent only"];

    public Form ExpenseForm(Expense? existing)
    {
        var e = existing ?? new Expense { Category = ExpenseCategories[0] };
        var f = new Form(existing is null ? "New expense" : "Edit expense");
        var date = f.Date("Date", e.Date);
        var category = f.Pick("Category", ExpenseCategories.Where(c => c == e.Category || !Books.Settlements.Contains(c) || c == Books.Drawings).Append(Books.HouseExpenses).Distinct(), e.Category);
        var vendor = f.Text("Paid to", e.Vendor);
        var description = f.Text("Description", e.Description);
        var amount = f.Number("Amount (₹)", e.Amount);
        var gst = f.Number("GST included (₹)", e.GstPaid);
        var project = f.Choice("Project", Db.Projects.Prepend(new Project { Id = "", Title = "(office expense)" }),
            Db.Project(e.ProjectId), p => p.Title);
        var mode = f.Pick("Paid by", PayModes, e.Mode);
        var billable = f.Check("Recover from client", e.Billable);
        var regular = Db.Practice.GstMode == GstMode.Regular;
        var itc = f.Check("Claim the GST as input credit", e.Itc ?? regular);
        var supplierGstin = f.Text("Supplier GSTIN", e.SupplierGstin);
        var supplierAddress = f.Text("Supplier address (reverse charge)", e.SupplierAddress, 2);
        var supplierSac = f.Text("HSN/SAC (reverse charge)", e.Sac);
        var supplierBill = f.Text("Supplier invoice no.", e.SupplierInvoice);
        var reverse = f.Check("We pay the GST (reverse charge)", e.ReverseCharge);
        var outside = f.Check("Bought from another State or abroad (IGST)", e.InterState);
        var blocked = f.Check("GST blocked: food, motor car, personal, gifts", e.Blocked);
        var use = f.Pick("Used for", CreditUses, CreditUses[(int)e.Use]);
        var unpaid = f.Check("Not yet paid to the supplier", e.Unpaid);
        var paidOn = f.Date("Paid on, if later than the bill", e.PaidLater ?? e.Date);
        paidOn.SelectedDate = e.PaidLater;
        unpaid.Checked += (_, _) => paidOn.SelectedDate = null;
        itc.IsEnabled = regular;
        blocked.Checked += (_, _) => itc.IsChecked = false;
        reverse.IsEnabled = Db.Practice.Uses.ReverseCharge && Db.Practice.GstMode != GstMode.Unregistered || e.ReverseCharge;
        f.Apply = () =>
        {
            if (amount() is not { } a || a <= 0) return "Enter the amount.";
            if (gst() is not { } g || g > a) return "GST cannot be more than the amount.";
            var supplier = supplierGstin.Text.Trim().ToUpperInvariant();
            if (supplier.Length > 0 && !Compliance.IsGstin(supplier)) return "The supplier's GSTIN is not in the right form.";
            var rcm = reverse.IsChecked == true;
            if (rcm && g > 0) return "On reverse charge the supplier charges no GST: enter 0 as GST included.";
            if (regular && itc.IsChecked == true && g > 0 && (supplier.Length == 0 || supplierBill.Text.Trim().Length == 0))
                return "Input credit needs the supplier's GSTIN and invoice number. Enter them, or untick the claim.";
            var paidBy = Form.Picked<string>(mode);
            if (paidBy == "Cash" && a > Compliance.CashPaymentLimit
                && !Confirm($"Cash payments above {Money.Rs(Compliance.CashPaymentLimit)} to one person in a day are not allowed as an expense for income tax. Save it anyway?"))
                return "Not saved.";
            var about = $"{Form.Picked<string>(category)} {vendor.Text} {description.Text}";
            var block = blocked.IsChecked == true;
            if (regular && !block && itc.IsChecked == true && (g > 0 || rcm) && GstCredit.BlockedReason(about) is { } why
                && Confirm($"Credit on {why} is usually blocked (section 17(5)). Treat this GST as blocked?\n\nChoose No only if an exception applies to you."))
                block = true;
            var paidLater = unpaid.IsChecked == true ? null : paidOn.SelectedDate is { } on && on.Date > (date.SelectedDate ?? e.Date).Date ? on.Date : (DateTime?)null;
            if (paidOn.SelectedDate is { } early && early.Date < (date.SelectedDate ?? e.Date).Date) return "The payment date is before the bill.";
            if (paidLater > DateTime.Today) return "The payment date is in the future: tick not yet paid instead.";
            var claim = regular && itc.IsChecked == true && !block;
            // Credit for a year's bills must be taken by 30 November of the next year (section 16(4)).
            var billed = date.SelectedDate ?? e.Date;
            if (claim && existing is null && (g > 0 || rcm) && DateTime.Today > new DateTime(Billing.FinancialYear(billed) + 1, 11, 30))
                return "The time for claiming credit on a bill of that year has passed. Untick the claim.";
            e.Itc = claim;
            (e.InterState, e.Blocked) = (outside.IsChecked == true, block);
            (e.Use, e.Unpaid, e.PaidLater) = ((CreditUse)Math.Max(0, Array.IndexOf(CreditUses, Form.Picked<string>(use))), unpaid.IsChecked == true, paidLater);
            (e.SupplierGstin, e.SupplierInvoice, e.ReverseCharge) = (supplier, supplierBill.Text.Trim(), rcm);
            (e.SupplierAddress, e.Sac) = (supplierAddress.Text.Trim(), supplierSac.Text.Trim());
            e.RcmTax = rcm ? Money.Round(a * Db.Practice.GstRate / 100m) : 0;
            e.Date = date.SelectedDate ?? e.Date;
            e.Category = Form.Picked<string>(category) ?? e.Category;
            e.Vendor = vendor.Text.Trim();
            e.Description = description.Text.Trim();
            e.Amount = a;
            e.GstPaid = g;
            e.ProjectId = Form.Picked<Project>(project) is { Id.Length: > 0 } p ? p.Id : null;
            e.Mode = Form.Picked<string>(mode) ?? e.Mode;
            e.Billable = billable.IsChecked == true;
            if (existing is null) Db.Expenses.Add(e);
            return null;
        };
        return f;
    }

    private void EditExpense(Expense? e)
    {
        if (ExpenseForm(e).ShowDialog() == true) Save();
    }

    private UIElement AppointmentsPage() => new ListView<Appointment>(
            ["When", "Client", "Project", "Purpose", "Venue", "Status"],
            () => Db.Appointments.OrderByDescending(a => a.When),
            a => [a.When.ToString("dd-MM-yyyy HH:mm"), ClientName(a.ClientId), ProjectName(a.ProjectId), a.Purpose, a.Venue, a.Status])
        .Button("New appointment", () => EditAppointment(null))
        .ButtonOn("Edit", a => EditAppointment(a))
        .ButtonOn("Delete", a =>
        {
            if (!Confirm($"Delete the appointment on {a.When:dd-MM-yyyy}?")) return;
            Db.Appointments.Remove(a);
            Save();
        })
        .OnOpen(a => EditAppointment(a));

    public Form AppointmentForm(Appointment? existing)
    {
        var a = existing ?? new Appointment();
        var f = new Form(existing is null ? "New appointment" : "Edit appointment");
        var client = f.Choice("Client", Db.Clients.OrderBy(c => c.Name), Db.Client(a.ClientId), c => c.Name);
        var project = f.Choice("Project", Db.Projects.Prepend(new Project { Id = "", Title = "(none)" }), Db.Project(a.ProjectId), p => p.Title);
        var date = f.Date("Date", a.When);
        var time = f.Text("Time (24 hour)", a.When.ToString("HH:mm"));
        var purpose = f.Text("Purpose", a.Purpose);
        var venue = f.Text("Venue", a.Venue);
        var status = f.Pick("Status", ["Scheduled", "Done", "Cancelled"], a.Status);
        var notes = f.Text("Notes", a.Notes, 3);
        f.Apply = () =>
        {
            if (Form.Picked<Client>(client) is not { } who) return "Choose a client.";
            if (!TimeOnly.TryParse(time.Text.Trim(), System.Globalization.CultureInfo.InvariantCulture, out var t))
                return "Enter the time like 15:30.";
            if (date.SelectedDate is not { } day) return "Choose the date.";
            if (Form.Picked<Project>(project) is { Id.Length: > 0 } prj && prj.ClientId != who.Id)
                return "That project belongs to another client.";
            a.ClientId = who.Id;
            a.ProjectId = Form.Picked<Project>(project) is { Id.Length: > 0 } p ? p.Id : null;
            a.When = day.Date + t.ToTimeSpan();
            a.Purpose = purpose.Text.Trim();
            a.Venue = venue.Text.Trim();
            a.Status = Form.Picked<string>(status) ?? a.Status;
            a.Notes = notes.Text.Trim();
            if (existing is null) Db.Appointments.Add(a);
            return null;
        };
        return f;
    }

    private void EditAppointment(Appointment? a)
    {
        if (AppointmentForm(a).ShowDialog() == true) Save();
    }

    private UIElement SettingsPage()
    {
        var p = Db.Practice;
        var panel = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(new TextBlock
        {
            Text = p.GstMode switch
            {
                GstMode.Regular => $"GST: regular taxpayer at {p.GstRate:0.##}%. Bills are tax invoices.",
                GstMode.Composition => $"GST: composition scheme ({p.CompositionRate:0.##}% paid by you). Bills are bills of supply without tax.",
                _ => "GST: not registered. Bills carry no tax.",
            },
            Margin = new Thickness(0, 0, 0, 10),
        });
        var edit = new Button { Content = "Edit practice and GST details", HorizontalAlignment = HorizontalAlignment.Left };
        edit.Click += (_, _) =>
        {
            if (PracticeForm().ShowDialog() == true && Save()) Reload();
        };
        panel.Children.Add(edit);
        panel.Children.Add(new TextBlock
        {
            Text = $"\nYour data is stored in\n{_store.FilePath}\nA copy is kept in the backups folder each day you make a change. Copy this folder to another drive or cloud storage now and then.",
            TextWrapping = TextWrapping.Wrap,
        });
        var open = new Button { Content = "Open data folder", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        open.Click += (_, _) =>
        {
            System.IO.Directory.CreateDirectory(_store.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_store.Folder) { UseShellExecute = true });
        };
        panel.Children.Add(open);
        return panel;
    }

    public Form PracticeForm()
    {
        var p = Db.Practice;
        var f = new Form("Practice and GST details", 600);
        var name = f.Text("Practice name", p.Name);
        var architect = f.Text("Architect's name", p.Architect);
        var coa = f.Text("COA registration no.", p.CoaNumber);
        var address = f.Text("Address", p.Address, 3);
        var phone = f.Text("Phone", p.Phone);
        var email = f.Text("Email", p.Email);
        var pan = f.Text("PAN", p.Pan);
        var city = f.Text("Town (for e-invoice)", p.City);
        var pin = f.Text("PIN code (for e-invoice)", p.Pin);
        var state = f.State("State", p.StateCode);
        var modes = new[] { "Not registered under GST", "Composition scheme", "Regular GST" };
        var mode = f.Pick("GST status", modes, modes[(int)p.GstMode]);
        var gstin = f.Text("GSTIN", p.Gstin);
        var rate = f.Text("Regular GST rate %", p.GstRate.ToString("0.##"));
        var composition = f.Text("Composition rate %", p.CompositionRate.ToString("0.##"));
        var sac = f.Text("SAC code", p.Sac);
        var prefix = f.Text("Invoice prefix", p.InvoicePrefix);
        f.Apply = () =>
        {
            var chosen = (GstMode)Math.Max(0, Array.IndexOf(modes, Form.Picked<string>(mode)));
            var number = gstin.Text.Trim().ToUpperInvariant();
            var st = Form.Picked<string>(state) ?? p.StateCode;
            if (chosen != GstMode.Unregistered && number.Length != 15) return "Enter the 15-character GSTIN.";
            if (chosen != GstMode.Unregistered && !number.StartsWith(st)) return $"A GSTIN of {States.Name(st)} starts with {st}.";
            if (Form.Parse(rate.Text) is not { } r || Form.Parse(composition.Text) is not { } cr) return "Rates must be numbers.";
            var pre = prefix.Text.Trim().ToUpperInvariant();
            if (pre.Length is < 1 or > 5 || !pre.All(char.IsLetterOrDigit)) return "The invoice prefix is 1 to 5 letters or digits.";
            if (pre == "PI") return "PI is used for proforma numbers. Choose another prefix.";
            (p.Name, p.Architect, p.CoaNumber, p.Address) = (name.Text.Trim(), architect.Text.Trim(), coa.Text.Trim(), address.Text.Trim());
            (p.City, p.Pin) = (city.Text.Trim(), pin.Text.Trim());
            (p.Phone, p.Email, p.Pan, p.StateCode) = (phone.Text.Trim(), email.Text.Trim(), pan.Text.Trim().ToUpperInvariant(), st);
            (p.GstMode, p.Gstin, p.GstRate, p.CompositionRate) = (chosen, number, r, cr);
            (p.Sac, p.InvoicePrefix) = (sac.Text.Trim(), pre);
            return null;
        };
        return f;
    }

    private void ExportCsv(string name, IEnumerable<string[]> rows)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"{name}-{DateTime.Today:yyyy-MM-dd}.csv", Filter = "CSV file|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try { Store.WriteCsv(dialog.FileName, rows); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Tell(ex.Message); }
    }
}
