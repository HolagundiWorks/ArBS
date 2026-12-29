using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Company setup, advances, assets, journal vouchers, and tax payments and returns.
public partial class MainWindow
{
    public Form CompanySetupForm()
    {
        var p = Db.Practice;
        var u = p.Uses;
        var f = new Form("Company setup", 620);
        const string mercantile = "Mercantile (income when billed)", cash = "Cash (income when received)";
        var basis = f.Pick("Books are kept on", [mercantile, cash], p.Basis == AccountingBasis.Cash ? cash : mercantile);
        f.Note("Choose with your accountant and keep it the same from year to year. Changing it redraws the books for every year that is not locked.");
        var payroll = f.Check("Staff and salaries", u.Payroll);
        var consultants = f.Check("Third-party consultants", u.Consultants);
        var other = f.Check("Other income: rent, commission, interest", u.OtherIncome);
        var advances = f.Check("Advances from clients", u.Advances);
        var assets = f.Check("Fixed assets and depreciation", u.Assets);
        var reverse = f.Check("Purchases on reverse charge", u.ReverseCharge);
        var tds = f.Check("We deduct TDS from others", u.Tds);
        var pf = f.Check("Provident fund (PF)", u.Pf);
        var esi = f.Check("Employees' State Insurance (ESI)", u.Esi);
        var pt = f.Check("Professional tax", u.ProfessionalTax);
        f.Note("Other features. A feature switched off is only hidden; what was entered stays in the books.");
        var extra = new (string Name, bool On, Action<bool> Set)[]
        {
            ("Proforma bills", u.Proforma, v => u.Proforma = v), ("Credit and debit notes", u.CreditNotes, v => u.CreditNotes = v),
            ("Appointments", u.Appointments, v => u.Appointments = v), ("Letters and agreements", u.Letters, v => u.Letters = v),
            ("Reminders", u.Reminders, v => u.Reminders = v), ("TDS receivable", u.TdsReceivable, v => u.TdsReceivable = v),
            ("Bank reconciliation", u.BankReconciliation, v => u.BankReconciliation = v), ("Journal vouchers", u.Journal, v => u.Journal = v),
            ("Tax payments", u.TaxPayments, v => u.TaxPayments = v), ("GST return files", u.GstReturns, v => u.GstReturns = v),
            ("E-invoice", u.EInvoice, v => u.EInvoice = v),
        };
        var extraBoxes = extra.Select(x => f.Check(x.Name, x.On)).ToArray();
        f.Note("Rates and limits used in the calculations. Check them with your accountant; they change.");
        static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var values = new (string Label, decimal Value)[]
        {
            ("PF, employee %", u.PfRate), ("PF, employer %", u.EmployerPfRate), ("PF wage ceiling (₹)", u.PfCeiling),
            ("ESI, employee %", u.EsiRate), ("ESI, employer %", u.EmployerEsiRate), ("ESI up to gross of (₹)", u.EsiLimit),
            ("Professional tax a month (₹)", u.ProfessionalTaxAmount), ("Professional tax from gross of (₹)", u.ProfessionalTaxFrom),
            ("Consultant TDS %", u.ConsultantTdsRate), ("Consultant TDS above (₹ a year)", u.ConsultantTdsAbove),
        };
        var boxes = values.Select(v => f.Text(v.Label, N(v.Value))).ToArray();
        var lut = f.Text("LUT number (exports, SEZ)", p.Lut);
        var locked = f.Date("Books locked up to", Db.LockedUpTo ?? DateTime.Today);
        var isLocked = f.Check("Lock the books up to that date", Db.LockedUpTo != null);
        f.Note("Lock a period once its returns are filed: nothing dated in it can then be added, changed or deleted until you unlock.");
        f.Apply = () =>
        {
            var numbers = boxes.Select(b => Form.Parse(b.Text)).ToArray();
            if (numbers.Any(n => n is null)) return "Rates and limits must be numbers, zero or more.";
            var v = numbers.Select(n => n!.Value).ToArray();
            if (new[] { v[0], v[1], v[3], v[4], v[8] }.Any(x => x > 100)) return "A rate cannot exceed 100%.";
            if (isLocked.IsChecked == true && locked.SelectedDate is not { } day) return "Pick the lock date.";
            if (Db.LockedUpTo != null && isLocked.IsChecked != true && !Confirm("Unlock the books? Entries in filed periods can then be changed.")) return "Left locked.";
            p.Basis = Form.Picked<string>(basis) == cash ? AccountingBasis.Cash : AccountingBasis.Mercantile;
            (u.Payroll, u.Consultants, u.OtherIncome, u.Advances) = (payroll.IsChecked == true, consultants.IsChecked == true, other.IsChecked == true, advances.IsChecked == true);
            (u.Assets, u.ReverseCharge, u.Tds) = (assets.IsChecked == true, reverse.IsChecked == true, tds.IsChecked == true);
            (u.Pf, u.Esi, u.ProfessionalTax) = (pf.IsChecked == true, esi.IsChecked == true, pt.IsChecked == true);
            for (var i = 0; i < extra.Length; i++) extra[i].Set(extraBoxes[i].IsChecked == true);
            (u.PfRate, u.EmployerPfRate, u.PfCeiling, u.EsiRate, u.EmployerEsiRate) = (v[0], v[1], v[2], v[3], v[4]);
            (u.EsiLimit, u.ProfessionalTaxAmount, u.ProfessionalTaxFrom, u.ConsultantTdsRate, u.ConsultantTdsAbove) = (v[5], v[6], v[7], v[8], v[9]);
            p.Lut = lut.Text.Trim();
            Db.LockedUpTo = isLocked.IsChecked == true ? locked.SelectedDate : null;
            return null;
        };
        return f;
    }

    private UIElement CompanySetupPage()
    {
        var p = Db.Practice;
        var u = p.Uses;
        var panel = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        void Say(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        Say($"Books are kept on the {(p.Basis == AccountingBasis.Cash ? "cash" : "mercantile")} basis.");
        var on = new (bool On, string Name)[]
        {
            (u.Payroll, "Staff and salaries"), (u.Consultants, "Consultants"), (u.OtherIncome, "Other income"), (u.Advances, "Advances"),
            (u.Assets, "Fixed assets"), (u.ReverseCharge, "Reverse charge"), (u.Tds, "TDS deduction"), (u.Pf, "PF"), (u.Esi, "ESI"), (u.ProfessionalTax, "Professional tax"),
            (u.Proforma, "Proforma bills"), (u.CreditNotes, "Credit notes"), (u.Appointments, "Appointments"), (u.Letters, "Letters"), (u.Reminders, "Reminders"),
            (u.TdsReceivable, "TDS receivable"), (u.BankReconciliation, "Bank reconciliation"), (u.Journal, "Journal vouchers"), (u.TaxPayments, "Tax payments"),
            (u.GstReturns, "GST return files"), (u.EInvoice, "E-invoice"),
        };
        Say("In use: " + (on.Any(x => x.On) ? string.Join(", ", on.Where(x => x.On).Select(x => x.Name)) : "none") + ".");
        Say("Not in use: " + (on.Any(x => !x.On) ? string.Join(", ", on.Where(x => !x.On).Select(x => x.Name)) : "none") + ".");
        Say(Db.LockedUpTo is { } d ? $"Books are locked up to {Day(d)}." : "No period is locked.");
        var change = new Button { Content = "Change company setup", HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("Primary") };
        change.Click += (_, _) =>
        {
            if (CompanySetupForm().ShowDialog() == true && Save()) ShowPage(_current);
        };
        panel.Children.Add(change);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // Advances

    private UIElement AdvancesPage() => new ListView<Advance>(
            ["Number", "Date", "Client", "Mode", ">Amount (₹)", ">GST in it (₹)", ">Not yet set off (₹)", "Status"],
            () => Db.Advances.OrderByDescending(a => a.Date),
            a => [a.Number, Day(a.Date), ClientName(a.ClientId), a.Mode, Money.Format(a.Amount), Money.Format(a.Gst), Money.Format(Advances.Left(Db, a)),
                a.RefundedOn is { } r ? "Refunded " + Day(r) : Advances.Left(Db, a) == 0 ? "Set off" : "Open"])
        .Button("Receive advance", () => { if (AdvanceForm().ShowDialog() == true) Save(); })
        .ButtonOn("Receipt voucher", a => Printing.Preview(a.Number, Advances.Voucher(Db, a)))
        .ButtonOn("Refund voucher", a =>
        {
            if (a.RefundedOn is null) Tell("This advance has not been refunded.");
            else Printing.Preview(a.RefundNumber, Advances.RefundVoucher(Db, a));
        })
        .ButtonOn("Set against a bill", a =>
        {
            var bills = Db.Invoices.Where(i => i.ClientId == a.ClientId && Billing.Outstanding(Db, i) > 0).OrderBy(i => i.Date).ToList();
            if (Advances.Left(Db, a) <= 0 || bills.Count == 0) { Tell("There is no open amount, or this client has no unpaid bill."); return; }
            var f = new Form("Set " + a.Number + " against a bill", 520);
            var bill = f.Choice("Bill", bills, bills[0], i => $"{i.Number}, due {Money.Rs(Billing.Outstanding(Db, i))}");
            var date = f.Date("Date", DateTime.Today);
            var amount = f.Text("Amount (₹)", Figure(Math.Min(Advances.Left(Db, a), Billing.Outstanding(Db, bills[0]))));
            f.Apply = () => Form.Picked<Invoice>(bill) is not { } i ? "Choose the bill."
                : date.SelectedDate is not { } d ? "Pick the date."
                : Form.Parse(amount.Text) is not { } v ? "Enter the amount."
                : Advances.Adjust(Db, a, i, d, v);
            if (f.ShowDialog() == true) Save();
        })
        .ButtonOn("Refund", a =>
        {
            if (!Confirm($"Record the refund today of advance {a.Number}, {Money.Rs(a.Amount)}?")) return;
            if (Advances.Refund(Db, a, DateTime.Today) is { } error) Tell(error);
            else Save();
        })
        .ButtonOn("Delete", a =>
        {
            if (Advances.Adjusted(Db, a) != 0) { Tell("Part of it is set against a bill. Delete that receipt first."); return; }
            if (!Confirm($"Delete advance {a.Number}?")) return;
            Db.Advances.Remove(a);
            Save();
        })
        .OnOpen(a => Printing.Preview(a.Number, Advances.Voucher(Db, a)));

    public Form AdvanceForm()
    {
        var f = new Form("Advance received", 520);
        var client = f.Choice("Client", Db.Clients.OrderBy(c => c.Name), null, c => c.Name);
        var none = new Project { Id = "", Title = "(no project)" };
        var project = f.Choice("Project", Db.Projects.OrderBy(p => p.Title).Prepend(none), none, p => p.Title);
        var date = f.Date("Date received", DateTime.Today);
        var amount = f.Text("Amount received (₹)", "");
        var mode = f.Pick("Received by", PayModes, "Bank transfer");
        if (Db.Practice.GstMode == GstMode.Regular) f.Note($"GST at {Db.Practice.GstRate:0.##}% is taken as included in the amount and is payable for this month.");
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } d) return "Pick the date.";
            if (Form.Parse(amount.Text) is not { } v) return "Enter the amount.";
            var pr = Form.Picked<Project>(project) is { Id.Length: > 0 } x ? x : null;
            var who = Form.Picked<Client>(client)?.Id ?? "";
            if (pr != null && pr.ClientId != who) return "That project belongs to another client.";
            return Advances.Receive(Db, who, pr?.Id, d, v, Form.Picked<string>(mode) ?? "Bank transfer").Error;
        };
        return f;
    }

    // Fixed assets

    private UIElement AssetsPage() => new ListView<Asset>(
            ["Bought", "Asset", ">Cost (₹)", ">Rate %", ">Depreciation so far (₹)", ">Value now (₹)", "Paid by"],
            () => Db.Assets.OrderByDescending(a => a.Date),
            a =>
            {
                var past = Books.Depreciate(a, Billing.FinancialYear(DateTime.Today) - 1).ToList();
                var value = past.Count == 0 ? a.Cost : past[^1].Closing;
                return [Day(a.Date), a.Name, Money.Format(a.Cost), a.Rate.ToString("0.##"), Money.Format(a.Cost - value), Money.Format(value), a.Mode];
            })
        .Button("New asset", () => EditAsset(new Asset()))
        .ButtonOn("Edit", EditAsset)
        .ButtonOn("Delete", a =>
        {
            if (!Confirm($"Delete {a.Name} and its depreciation?")) return;
            Db.Assets.Remove(a);
            Save();
        })
        .OnOpen(EditAsset);

    private void EditAsset(Asset a)
    {
        var f = new Form("Fixed asset", 560);
        var name = f.Text("Asset", a.Name);
        var date = f.Date("Bought and put to use", a.Date);
        var cost = f.Text("Cost (₹)", Figure(a.Cost));
        var rate = f.Text("Depreciation % a year", a.Rate.ToString("0.##", CultureInfo.InvariantCulture));
        var mode = f.Pick("Paid by", PayModes, a.Mode);
        var gstPaid = f.Text("GST claimed as credit (₹)", Figure(a.Gst));
        var supplier = f.Text("Supplier GSTIN", a.SupplierGstin);
        var bill = f.Text("Supplier invoice no.", a.SupplierInvoice);
        var outside = f.Check("Bought from another State (IGST)", a.InterState);
        var use = f.Pick("Used for", CreditUses, CreditUses[(int)a.Use]);
        f.Note("Written down value at the income tax block rates, commonly 40% for computers and software, 15% for equipment and vehicles, 10% for furniture. " +
               "Half the rate if used under 180 days in the first year. Enter the cost without any GST you claim as credit.");
        f.Apply = () =>
        {
            if (name.Text.Trim().Length == 0) return "Name the asset.";
            if (date.SelectedDate is not { } d || d > DateTime.Today) return "Pick the date, not in the future.";
            if (Form.Parse(cost.Text) is not { } c || c <= 0) return "Enter the cost.";
            if (Form.Parse(rate.Text) is not { } r || r > 100) return "Enter a rate up to 100.";
            var tax = gstPaid.Text.Trim().Length == 0 ? 0 : Form.Parse(gstPaid.Text);
            if (tax is not { } g || g > c) return "Enter the GST claimed, or leave it blank.";
            var gstin = supplier.Text.Trim().ToUpperInvariant();
            if (g > 0 && (!Compliance.IsGstin(gstin) || bill.Text.Trim().Length == 0)) return "Credit needs the supplier's GSTIN and invoice number.";
            if (g > 0 && Db.Practice.GstMode != GstMode.Regular) return "Only a regular taxpayer can claim credit: include the GST in the cost.";
            (a.Gst, a.SupplierGstin, a.SupplierInvoice, a.InterState) = (Money.Round(g), gstin, bill.Text.Trim(), outside.IsChecked == true);
            a.Use = (CreditUse)Math.Max(0, Array.IndexOf(CreditUses, Form.Picked<string>(use)));
            (a.Name, a.Date, a.Cost, a.Rate, a.Mode) = (name.Text.Trim(), d, Money.Round(c), r, Form.Picked<string>(mode) ?? a.Mode);
            if (!Db.Assets.Contains(a)) Db.Assets.Add(a);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    // Journal vouchers

    private UIElement JournalPage() => new ListView<JournalEntry>(
            ["Number", "Date", "Debit", "Credit", ">Amount (₹)", "Narration"],
            () => Db.Journals.OrderByDescending(j => j.Date),
            j => [j.Number, Day(j.Date), j.Debit, j.Credit, Money.Format(j.Amount), j.Narration])
        .Button("New voucher", () => EditJournal(new JournalEntry()))
        .ButtonOn("Edit", EditJournal)
        .ButtonOn("Delete", j =>
        {
            if (!Confirm($"Delete voucher {j.Number}?")) return;
            Db.Journals.Remove(j);
            Save();
        })
        .Button("New account", NewAccount)
        .OnOpen(EditJournal);

    private void NewAccount()
    {
        var f = new Form("New account", 480);
        var name = f.Text("Account name", "");
        var groups = new (string Label, AccountGroup Group)[]
        {
            ("Asset", AccountGroup.Asset), ("Liability or loan", AccountGroup.Liability), ("Capital", AccountGroup.Capital),
            ("Expense", AccountGroup.Expense), ("Professional income", AccountGroup.ProfessionalIncome), ("Other income", AccountGroup.OtherSources),
        };
        var group = f.Pick("Kind", groups.Select(g => g.Label), "Liability or loan");
        f.Apply = () =>
        {
            var n = name.Text.Trim();
            if (n.Length == 0) return "Name the account.";
            if (Books.Chart(Db).Contains(n, StringComparer.OrdinalIgnoreCase)) return "There is already an account of that name.";
            Db.Accounts.Add(new LedgerAccount { Name = n, Group = groups.First(g => g.Label == Form.Picked<string>(group)).Group });
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    private void EditJournal(JournalEntry j)
    {
        var f = new Form("Journal voucher", 560);
        var accounts = Books.Chart(Db);
        var date = f.Date("Date", j.Date);
        var debit = f.Pick("Debit", accounts, j.Debit);
        var credit = f.Pick("Credit", accounts, j.Credit);
        var amount = f.Text("Amount (₹)", Figure(j.Amount));
        var narration = f.Text("Narration", j.Narration, 2);
        f.Note("Opening balances: debit what you own (bank, assets, debtors) and credit Capital account; for what you owe, debit Capital account and credit it.");
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } d || d > DateTime.Today) return "Pick the date, not in the future.";
            if (Form.Picked<string>(debit) is not { } dr || Form.Picked<string>(credit) is not { } cr) return "Choose both accounts.";
            if (dr == cr) return "The two accounts must differ.";
            if (Form.Parse(amount.Text) is not { } a || a <= 0) return "Enter the amount.";
            if (narration.Text.Trim().Length == 0) return "Say what the entry is for.";
            (j.Date, j.Debit, j.Credit, j.Amount, j.Narration) = (d, dr, cr, Money.Round(a), narration.Text.Trim());
            if (!Db.Journals.Contains(j)) Db.Journals.Add(j);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    // Tax payments and returns

    private UIElement ChallansPage() => new ListView<Challan>(
            ["Date", "Kind", "For", ">Amount (₹)", "Challan / ARN", "Paid by"],
            () => Db.Challans.OrderByDescending(c => c.Date),
            c => [Day(c.Date), c.Kind, c.Period, c.Amount == 0 ? "" : Money.Format(c.Amount), c.Reference, c.Amount == 0 ? "" : c.Mode])
        .Button("New payment or return", () => EditChallan(new Challan()))
        .ButtonOn("Edit", EditChallan)
        .ButtonOn("Delete", c =>
        {
            if (!Confirm($"Delete this {c.Kind} entry?")) return;
            Db.Challans.Remove(c);
            Save();
        })
        .OnOpen(EditChallan);

    private void EditChallan(Challan c)
    {
        var f = new Form("Tax payment or return", 540);
        var kind = f.Pick("Kind", Books.ChallanKinds, c.Kind.Length > 0 ? c.Kind : Books.ChallanKinds[0]);
        var period = f.Text("For (month or quarter)", c.Period);
        var date = f.Date("Date paid or filed", c.Date);
        var amount = f.Text("Amount (₹)", Figure(c.Amount));
        var reference = f.Text("Challan number or ARN", c.Reference);
        var mode = f.Pick("Paid by", PayModes, c.Mode);
        f.Note("Enter a payment here, not as an expense. For a return that was filed, leave the amount blank.");
        f.Apply = () =>
        {
            var k = Form.Picked<string>(kind) ?? "";
            if (date.SelectedDate is not { } d || d > DateTime.Today) return "Pick the date, not in the future.";
            var value = amount.Text.Trim().Length == 0 ? 0 : Form.Parse(amount.Text);
            if (value is not { } a) return "The amount is not a number.";
            if (a == 0 && k != "Return filed") return "Enter the amount.";
            (c.Kind, c.Period, c.Date, c.Amount, c.Reference, c.Mode) = (k, period.Text.Trim(), d, k == "Return filed" ? 0 : Money.Round(a), reference.Text.Trim(), Form.Picked<string>(mode) ?? c.Mode);
            if (!Db.Challans.Contains(c)) Db.Challans.Add(c);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    // Scanned bills kept with expenses

    private string AttachmentPath(Expense e) => Path.Combine(_store.Folder, "attachments", e.Attachment);

    private void AttachBill(Expense e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Bills (PDF or picture)|*.pdf;*.jpg;*.jpeg;*.png" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var name = e.Id + Path.GetExtension(dialog.FileName).ToLowerInvariant();
            Directory.CreateDirectory(Path.Combine(_store.Folder, "attachments"));
            File.Copy(dialog.FileName, Path.Combine(_store.Folder, "attachments", name), overwrite: true);
            e.Attachment = name;
            Save();
            if (_store.Locked) Tell("Attached. Note that attached files are not encrypted; only the books are.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Tell(ex.Message); }
    }

    private void OpenBill(Expense e)
    {
        // Only the names ArBS itself gives, of the kinds it accepts, are opened.
        if (e.Attachment.Length == 0 || e.Attachment != Path.GetFileName(e.Attachment) || !File.Exists(AttachmentPath(e))
            || Path.GetExtension(e.Attachment).ToLowerInvariant() is not (".pdf" or ".jpg" or ".jpeg" or ".png"))
        {
            Tell("No bill is attached to this expense.");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AttachmentPath(e)) { UseShellExecute = true });
    }
}
