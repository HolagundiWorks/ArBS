using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArBS.Core;

namespace ArBS;

// Dashboard, invoices, receipts and letters.
public partial class MainWindow
{
    private UIElement BillingPage() => new ListView<Invoice>(
            ["Number", "Date", "Client", "Project or source", "Type of income", "Bill type", ">Total (₹)", ">Due (₹)", "Status"],
            () => Db.Invoices.OrderByDescending(i => i.Date).ThenByDescending(i => i.Number),
            i => [i.Number, Day(i.Date), ClientName(i.ClientId), Db.Source(i.IncomeSourceId)?.Name ?? ProjectName(i.ProjectId), Income.TypeOf(Db, i), Documents.Title(i),
                Money.Format(i.Total), Money.Format(Billing.Outstanding(Db, i)),
                i.Status == InvoiceStatus.Cancelled ? "Cancelled" : Billing.Outstanding(Db, i) <= 0 ? "Paid" : "Unpaid"])
        .Button("New invoice", () => NewInvoice(null, billStage: false))
        .Button("New proforma", () => NewInvoice(null, billStage: false, proforma: true))
        .ButtonOn("View / print", ViewInvoice)
        .ButtonOn("Record payment", i => NewReceipt(i))
        .ButtonOn("Bank details on bill", ChooseBank)
        .ButtonOn("Cancel invoice", CancelInvoice)
        .ButtonOn("Credit note", CreditNote)
        .ButtonOn("Debit note", DebitNote)
        .ButtonOn("Refund", RefundBill)
        .Button("Import bills CSV", ImportBills)
        .Button("Export bills CSV", () => ExportCsv("bills", Bills.Export(Db)))
        .Button("Blank CSV to fill in", () => ExportCsv("bills-template", Bills.Template()))
        .Button("Export register", () => ExportCsv("invoices",
            new[] { new[] { "Number", "Date", "Client", "GSTIN", "Place of supply", "Type of income", "HSN/SAC", "Bill type", "Taxable", "Non taxable", "CGST", "SGST", "IGST", "Round off", "Total", "Status" } }
                .Concat(Db.Invoices.OrderBy(i => i.Date).Select(i => new[]
                {
                    i.Number, Day(i.Date), ClientName(i.ClientId), Db.Client(i.ClientId)?.Gstin ?? "", States.Name(i.PlaceOfSupply),
                    Income.TypeOf(Db, i), GstReturns.SacOf(Db, i.Sac, i.IncomeSourceId), Documents.Title(i), i.Taxable.ToString("0.00"), i.NonTaxable.ToString("0.00"), i.Cgst.ToString("0.00"),
                    i.Sgst.ToString("0.00"), i.Igst.ToString("0.00"), i.RoundOff.ToString("0.00"), i.Total.ToString("0.00"), i.Status.ToString(),
                }))))
        .OnOpen(ViewInvoice);

    private void ImportBills()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV file|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        BillImport import;
        try { import = Bills.Read(Db, System.IO.File.ReadAllText(dialog.FileName)); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Tell(ex.Message); return; }
        var skipped = import.Skipped.Count > 0 ? $"\n{import.Skipped.Count} already in the books, skipped." : "";
        if (import.Errors.Count > 0)
        {
            Tell("Nothing was imported. Correct these and try again:\n\n" + string.Join("\n", import.Errors.Take(12)));
            return;
        }
        if (import.Invoices.Count == 0) { Tell("No new bills in the file." + skipped); return; }
        if (!Confirm($"Import {import.Invoices.Count} bill(s) totalling {Money.Rs(import.Invoices.Sum(i => i.Total))}?\n" +
                     $"{import.NewClients.Count} new client(s), {import.Receipts.Count} payment(s).{skipped}\n\n" +
                     "Their numbers and tax are taken as written in the file.")) return;
        Bills.Apply(Db, import);
        Save();
    }

    private void ViewInvoice(Invoice i) => Printing.Preview(i.Number, Documents.Invoice(Db, i));

    private void CancelInvoice(Invoice i)
    {
        if (!Confirm($"Cancel invoice {i.Number}? Its number stays in the books and cannot be reused. If it has already been reported in GSTR-1, do not cancel it: a credit note is needed." + (i.Irn.Length > 0 ? " It has an IRN: cancel that on the e-invoice portal too, which is possible only within 24 hours." : ""))) return;
        if (Billing.Cancel(Db, i) is { } error) Tell(error);
        else Save();
    }

    private void CreditNote(Invoice bill)
    {
        var f = new Form("Credit note against " + bill.Number, 520);
        var date = f.Date("Date", DateTime.Today);
        var value = f.Text("Value to credit, before GST (₹)", "");
        var reason = f.Text("Reason", "");
        if (DateTime.Today > CreditNotes.TaxDeadline(bill))
            f.Note($"The date to adjust GST on this bill passed on {CreditNotes.TaxDeadline(bill):dd-MM-yyyy}. Ask your accountant before issuing.");
        f.Ok.Content = "Issue credit note";
        Invoice? note = null;
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } day) return "Pick the date.";
            if (Form.Parse(value.Text) is not { } amount) return "Enter the value.";
            var result = CreditNotes.Issue(Db, bill, day, amount, reason.Text);
            note = result.Note;
            return result.Error;
        };
        if (f.ShowDialog() != true || note is null) return;
        Save();
        Printing.Preview(note.Number, CreditNotes.Document(Db, note));
    }

    private void DebitNote(Invoice bill)
    {
        if (bill.Status == InvoiceStatus.Cancelled || bill.DebitFor != null) { Tell("A debit note is raised against a live invoice."); return; }
        var f = new Form("Debit note against " + bill.Number, 520);
        var date = f.Date("Date", DateTime.Today);
        var value = f.Text("Further value, before GST (₹)", "");
        var reason = f.Text("Reason", "");
        Invoice? note = null;
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } day) return "Pick the date.";
            if (Form.Parse(value.Text) is not { } amount || amount <= 0) return "Enter the value.";
            if (reason.Text.Trim().Length == 0) return "Give the reason.";
            var draft = new Invoice
            {
                Date = day, ClientId = bill.ClientId, ProjectId = bill.ProjectId, IncomeSourceId = bill.IncomeSourceId, Kind = bill.Kind, Supply = bill.Supply, Sac = bill.Sac,
                DebitFor = bill.Id, Lines = [new InvoiceLine { Description = reason.Text.Trim(), Amount = Money.Round(amount) }],
            };
            var error = Billing.Issue(Db, draft);
            if (error is null) note = draft;
            return error;
        };
        if (f.ShowDialog() != true || note is null) return;
        Save();
        ViewInvoice(note);
    }

    private void RefundBill(Invoice bill)
    {
        var owed = -Billing.Outstanding(Db, bill);
        if (owed <= 0) { Tell("Nothing is due back on this bill. A refund follows a credit note on money already received."); return; }
        var f = new Form("Refund on " + bill.Number, 460);
        var date = f.Date("Date paid", DateTime.Today);
        var amount = f.Text("Amount (₹)", Figure(owed));
        var mode = f.Pick("Paid by", PayModes, "Bank transfer");
        f.Apply = () => date.SelectedDate is not { } d || d > DateTime.Today ? "Pick the date."
            : Form.Parse(amount.Text) is not { } v ? "Enter the amount."
            : CreditNotes.Refund(Db, bill, d, v, Form.Picked<string>(mode) ?? "Bank transfer");
        if (f.ShowDialog() == true) Save();
    }

    private UIElement CreditNotesPage() => new ListView<Invoice>(
            ["Number", "Date", "Against", "Client", ">Total (₹)", "Reason", "Status"],
            () => Db.CreditNotes.OrderByDescending(n => n.Date).ThenByDescending(n => n.Number),
            n => [n.Number, Day(n.Date), Db.Invoice(n.CreditFor)?.Number ?? "", ClientName(n.ClientId), Money.Format(n.Total), n.Notes, n.Status == InvoiceStatus.Cancelled ? "Cancelled" : ""])
        .ButtonOn("Cancel note", n =>
        {
            if (!Confirm($"Cancel credit note {n.Number}? The amount becomes due again.")) return;
            if (CreditNotes.Cancel(Db, n) is { } error) Tell(error);
            else Save();
        })
        .ButtonOn("View / print", n => Printing.Preview(n.Number, CreditNotes.Document(Db, n)))
        .OnOpen(n => Printing.Preview(n.Number, CreditNotes.Document(Db, n)));

    private void NewInvoice(Project? project, bool billStage, bool proforma = false)
    {
        var (form, invoice) = InvoiceForm(project, billStage, proforma);
        if (form.ShowDialog() == true && Save())
        {
            Reload();
            if (proforma) Printing.Preview(invoice.Number, Documents.Proforma(Db, invoice));
            else ViewInvoice(invoice);
        }
    }

    public (Form, Invoice) InvoiceForm(Project? project, bool billStage, bool proforma = false)
    {
        var inv = new Invoice { ProjectId = project?.Id, ClientId = project?.ClientId ?? "" };
        var f = new Form(proforma ? "New proforma invoice" : "New invoice", 760);
        f.Ok.Content = proforma ? "Save proforma" : "Issue invoice";
        f.Ok.IsDefault = false;
        var none = new Project { Id = "", Title = "(no project)" };
        var client = f.Choice("Client", Db.Clients.OrderBy(c => c.Name), Db.Client(inv.ClientId), c => c.Name);
        var prj = f.Choice("Project", Db.Projects.Prepend(none), project ?? none, p => p.Title);
        var date = f.Date("Date", DateTime.Today);

        var stages = f.Add("Fee stage", new ComboBox());
        var addStage = f.Add("", new Button { Content = "Add stage fee", HorizontalAlignment = HorizontalAlignment.Left });
        var description = f.Text("Line description", "");
        var amount = f.Text("Amount (₹)", "");
        var pure = f.Check("Pure agent (no GST)", false);
        var addLine = f.Add("", new Button { Content = "Add line", HorizontalAlignment = HorizontalAlignment.Left });
        var lines = f.Add("Lines on invoice", new ListBox { Height = 120 });
        var remove = f.Add("", new Button { Content = "Remove selected line", HorizontalAlignment = HorizontalAlignment.Left });
        var total = f.Add("Total", new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var notes = f.Text("Notes on invoice", "", 2);
        var bankFields = BankFields(f, inv);

        Project? Chosen() => Form.Picked<Project>(prj) is { Id.Length: > 0 } p ? p : null;

        void Totals()
        {
            inv.ProjectId = Chosen()?.Id;
            inv.ClientId = Form.Picked<Client>(client)?.Id ?? "";
            var pos = Billing.PlaceOfSupply(Db, inv);
            var terms = Billing.ClientTerms(Db, inv);
            var t = Billing.Calculate(Db.Practice.GstMode, Db.Practice.GstRate, pos != Db.Practice.StateCode, inv.Lines, terms.Supply);
            var gst = t.Igst > 0 ? $"  IGST {Money.Rs(t.Igst)}" : t.Cgst > 0 ? $"  CGST {Money.Rs(t.Cgst)}  SGST {Money.Rs(t.Sgst)}" : "";
            total.Text = $"{Money.Rs(t.Total)}   (value {Money.Rs(t.Taxable + t.NonTaxable)}{gst})  {Income.TypeName(terms.Kind)}";
        }

        void Lines()
        {
            lines.ItemsSource = inv.Lines.Select(l => $"{Money.Rs(l.Amount)}  {l.Description}").ToList();
            Totals();
        }

        void Stages()
        {
            stages.Items.Clear();
            var p = Chosen();
            stages.IsEnabled = addStage.IsEnabled = p != null;
            if (p is null) return;
            foreach (var s in Coa.StagesFor(p))
            {
                var due = Coa.Due(Db, p, s);
                var billed = Coa.IsBilled(Db, p.Id, s.Key);
                stages.Items.Add(new ComboBoxItem
                {
                    Content = s.Name + (billed ? " (billed)" : due <= 0 ? " (covered)" : $"  {Money.Rs(due)}"),
                    Tag = s,
                    IsEnabled = !billed && due > 0,
                });
            }
            if (billStage)
                stages.SelectedItem = stages.Items.Cast<ComboBoxItem>().Where(i => i.IsEnabled)
                    // The retainer comes first only while nothing else has been billed.
                    .FirstOrDefault(i => Coa.Billed(Db, p.Id, true) == 0 || ((Stage)i.Tag).Key != Coa.RetainerKey);
        }

        var last = Chosen()?.Id;
        prj.SelectionChanged += (_, _) =>
        {
            var p = Chosen();
            if (p != null)
                client.SelectedItem = client.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((Client)i.Tag).Id == p.ClientId);
            // Stage lines belong to the project they were worked out for.
            if (p?.Id != last) inv.Lines.RemoveAll(l => l.StageKey != null);
            last = p?.Id;
            Stages();
            Lines();
        };
        client.SelectionChanged += (_, _) =>
        {
            if (Chosen() is { } p && p.ClientId != Form.Picked<Client>(client)?.Id) prj.SelectedIndex = 0;
            Totals();
        };

        addStage.Click += (_, _) =>
        {
            if (Chosen() is not { } p || (stages.SelectedItem as ComboBoxItem)?.Tag is not Stage s) return;
            // One stage per invoice: the next stage's amount depends on this one being on the books.
            inv.Lines.RemoveAll(l => l.StageKey != null || l.Description.StartsWith("Documentation and communication"));
            var due = Coa.Due(Db, p, s);
            inv.Lines.Insert(0, new InvoiceLine { Description = $"Professional fee, {p.Title}. {s.Name}", Amount = due, StageKey = s.Key });
            var charge = Money.Round(due * p.DocumentationPercent / 100m);
            if (charge > 0)
                inv.Lines.Insert(1, new InvoiceLine { Description = $"Documentation and communication charges @ {p.DocumentationPercent:0.##}%", Amount = charge });
            Lines();
        };
        addLine.Click += (_, _) =>
        {
            if (description.Text.Trim().Length == 0 || Form.Parse(amount.Text) is not { } a || a <= 0) return;
            inv.Lines.Add(new InvoiceLine { Description = description.Text.Trim(), Amount = Money.Round(a), PureAgent = pure.IsChecked == true });
            description.Text = amount.Text = "";
            pure.IsChecked = false;
            Lines();
        };
        remove.Click += (_, _) =>
        {
            if (lines.SelectedIndex < 0) return;
            inv.Lines.RemoveAt(lines.SelectedIndex);
            Lines();
        };

        var export = Db.Practice.GstMode == GstMode.Regular ? f.Check("Export or SEZ supply", inv.Supply == Supply.ZeroRated) : null;
        var withTax = export is null ? null : f.Check("Export or SEZ with IGST paid (no LUT)", inv.WithTax);
        Stages();
        Lines();
        f.Apply = () =>
        {
            (inv.BankAccountId, inv.QrAmount) = bankFields();
            if (date.SelectedDate is not { } d) return "Choose the date.";
            if (description.Text.Trim().Length > 0 || amount.Text.Trim().Length > 0)
                return "Press Add line for the line you typed, or clear it.";
            inv.Date = d;
            inv.ProjectId = Chosen()?.Id;
            inv.ClientId = Form.Picked<Client>(client)?.Id ?? "";
            inv.Notes = notes.Text.Trim();
            if (withTax != null) inv.WithTax = withTax.IsChecked == true;
            if (export != null) inv.Supply = export.IsChecked == true ? Supply.ZeroRated : inv.Supply == Supply.ZeroRated ? Supply.Taxable : inv.Supply;
            return proforma ? Billing.IssueProforma(Db, inv) : Billing.Issue(Db, inv);
        };
        return (f, inv);
    }

    public Form? ReceiptForm(Invoice inv)
    {
        var due = Billing.Outstanding(Db, inv);
        if (due <= 0) return null;
        var f = new Form("Payment against " + inv.Number);
        f.Note($"{ClientName(inv.ClientId)}. Amount due {Money.Rs(due)}.");
        var date = f.Date("Date received", DateTime.Today);
        var amount = f.Number("Amount received (₹)", due);
        var tds = f.Number("TDS deducted (₹)", 0);
        var gstTds = f.Number("GST TDS by a government client (₹)", 0);
        f.Note("If the client deducted TDS on professional fees, enter the amount that reached you and the TDS separately. Government bodies may also hold back 2% as GST TDS.");
        var rate = f.Pick("Work out TDS at", TdsChoices("As entered"), "As entered");
        var otherRate = f.Text("Other TDS %", "");
        otherRate.IsEnabled = false;
        var boxes = f.Boxes("Amount received (₹)", "TDS deducted (₹)");
        void Work()
        {
            otherRate.IsEnabled = Form.Picked<string>(rate) == OtherRate;
            if (TdsPercent(rate, otherRate) is not { } percent) return;
            var deducted = Math.Min(due, Tds.Remaining(Db, inv, percent));
            boxes[0].Text = (due - deducted).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            boxes[1].Text = deducted.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
        rate.SelectionChanged += (_, _) => Work();
        otherRate.TextChanged += (_, _) => Work();
        var mode = f.Pick("Received by", PayModes, "Bank transfer");
        var reference = f.Text("Reference", "");
        f.Apply = () =>
        {
            if (amount() is not { } a || tds() is not { } t || gstTds() is not { } held || a + t + held <= 0) return "Enter the amounts.";
            if (a + t + held > due) return $"Amount and TDS together exceed the {Money.Rs(due)} due.";
            var day = date.SelectedDate ?? DateTime.Today;
            if (day > DateTime.Today) return "The date cannot be in the future.";
            if (day < inv.Date.Date) return "Money received before the bill is an advance; enter it under Advances.";
            if (Form.Picked<string>(mode) == "Cash" && a >= Compliance.CashReceiptLimit) return $"{Money.Rs(Compliance.CashReceiptLimit)} or more may not be received in cash.";
            Db.Receipts.Add(new Receipt
            {
                InvoiceId = inv.Id, Date = date.SelectedDate ?? DateTime.Today, Amount = a, Tds = t, GstTds = held,
                Mode = Form.Picked<string>(mode) ?? "", Reference = reference.Text.Trim(),
            });
            return null;
        };
        return f;
    }

    private void NewReceipt(Invoice inv)
    {
        if (ReceiptForm(inv) is not { } f) { Tell("Nothing is due on this invoice."); return; }
        if (f.ShowDialog() == true) Save();
    }

    private UIElement ProformaPage() => new ListView<Invoice>(
            ["Number", "Date", "Client", "Project", ">Total (₹)", "Invoice raised"],
            () => Db.Proformas.OrderByDescending(i => i.Date).ThenByDescending(i => i.Number),
            i => [i.Number, Day(i.Date), ClientName(i.ClientId), ProjectName(i.ProjectId), Money.Format(i.Total),
                Billing.IsConverted(Db, i) ? Db.Invoice(i.ConvertedTo)!.Number : ""])
        .Button("New proforma", () => NewInvoice(null, billStage: false, proforma: true))
        .ButtonOn("View / print", i => Printing.Preview(i.Number, Documents.Proforma(Db, i)))
        .ButtonOn("Raise invoice", ConvertProforma)
        .ButtonOn("Delete", i =>
        {
            if (!Confirm($"Delete proforma {i.Number}?")) return;
            Db.Proformas.Remove(i);
            Save();
        })
        .OnOpen(i => Printing.Preview(i.Number, Documents.Proforma(Db, i)));

    private void ConvertProforma(Invoice proforma)
    {
        if (!Confirm($"Raise an invoice dated today for {proforma.Number}? It will be entered in the books.")) return;
        var (error, invoice) = Billing.Convert(Db, proforma, DateTime.Today);
        if (error != null) Tell(error);
        else if (Save()) ViewInvoice(invoice!);
    }

    private UIElement ReceiptsPage
() => new ListView<Receipt>(
            ["Date", "Invoice", "Client", ">Received (₹)", ">TDS (₹)", ">TDS %", "Mode", "Reference"],
            () => Db.Receipts.OrderByDescending(r => r.Date),
            r => [Day(r.Date), Db.Invoice(r.InvoiceId)?.Number ?? "", ClientName(Db.Invoice(r.InvoiceId)?.ClientId),
                Money.Format(r.Amount), Money.Format(r.Tds),
                Db.Invoice(r.InvoiceId) is { Taxable: > 0 } x ? Math.Round(r.Tds * 100m / x.Taxable, 1).ToString("0.#") : "", r.Mode, r.Reference])
        .ButtonOn("Delete", r =>
        {
            if (!Confirm($"Delete the receipt of {Money.Rs(r.Amount)}? The invoice will show as unpaid again.")) return;
            Db.Receipts.Remove(r);
            Save();
        });

    private UIElement LettersPage() => new ListView<Letter>(
            ["Date", "Type", "Client", "Project", "Subject"],
            () => Db.Letters.OrderByDescending(l => l.Date),
            l => [Day(l.Date), l.Kind, ClientName(l.ClientId), ProjectName(l.ProjectId), l.Subject])
        .Button("New letter", () => EditLetter(null))
        .ButtonOn("Edit", l => EditLetter(l))
        .ButtonOn("View / print", l => Printing.Preview(l.Subject, Documents.Letter(Db, l)))
        .ButtonOn("Delete", l =>
        {
            if (!Confirm($"Delete the letter \"{l.Subject}\"?")) return;
            Db.Letters.Remove(l);
            Save();
        })
        .OnOpen(l => EditLetter(l));

    public Form LetterForm(Letter? existing)
    {
        var l = existing ?? new Letter { Kind = Documents.LetterKinds[^1] };
        var f = new Form(existing is null ? "New letter" : "Edit letter", 760);
        var none = new Project { Id = "", Title = "(none)" };
        var kind = f.Pick("Type", Documents.LetterKinds, l.Kind);
        var client = f.Choice("Client", Db.Clients.OrderBy(c => c.Name), Db.Client(l.ClientId), c => c.Name);
        var project = f.Choice("Project", Db.Projects.Prepend(none), Db.Project(l.ProjectId) ?? none, p => p.Title);
        var date = f.Date("Date", l.Date);
        var fill = f.Add("", new Button { Content = "Fill from template", HorizontalAlignment = HorizontalAlignment.Left });
        var subject = f.Text("Subject", l.Subject);
        var body = f.Text("Text", l.Body, 14);
        f.Ok.IsDefault = false;

        Project? Chosen() => Form.Picked<Project>(project) is { Id.Length: > 0 } p ? p : null;
        fill.Click += (_, _) =>
        {
            if (Form.Picked<Client>(client) is not { } c) { MessageBox.Show(f, "Choose a client first.", "ArBS"); return; }
            if (body.Text.Trim().Length > 0 && MessageBox.Show(f, "Replace the text you have with the template?", "ArBS", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            (subject.Text, body.Text) = Documents.Draft(Db, Form.Picked<string>(kind)!, c, Chosen());
        };
        f.Apply = () =>
        {
            if (Form.Picked<Client>(client) is not { } c) return "Choose a client.";
            if (subject.Text.Trim().Length == 0 || body.Text.Trim().Length == 0) return "Enter the subject and text, or use Fill from template.";
            if (Chosen() is { } p && p.ClientId != c.Id) return "That project belongs to another client.";
            (l.Kind, l.ClientId, l.ProjectId) = (Form.Picked<string>(kind) ?? l.Kind, c.Id, Chosen()?.Id);
            (l.Date, l.Subject, l.Body) = (date.SelectedDate ?? l.Date, subject.Text.Trim(), body.Text.Trim());
            if (existing is null) Db.Letters.Add(l);
            return null;
        };
        return f;
    }

    private void EditLetter(Letter? l)
    {
        if (LetterForm(l).ShowDialog() == true) Save();
    }
}
