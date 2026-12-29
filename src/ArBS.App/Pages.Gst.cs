using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Files and workings for the GST portal. Nothing is sent from here: the user uploads each file.
public partial class MainWindow
{
    private UIElement GstPage()
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 620 };
        void Text(string text, double top = 0) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 8) });
        void Buttons(params (string Name, Action Action)[] list)
        {
            var row = new WrapPanel();
            foreach (var (name, action) in list)
            {
                var button = new Button { Content = name, Margin = new Thickness(0, 0, 8, 8) };
                button.Click += (_, _) => action();
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }

        var mode = Db.Practice.GstMode;
        if (mode == GstMode.Unregistered)
        {
            Text("The practice is not registered for GST, so there is nothing to file.");
            return panel;
        }
        Text("ArBS only makes the files. Upload them on the portal yourself, check what the portal shows against the Filing report, and file there.");
        if (mode == GstMode.Regular)
        {
            var today = DateTime.Today;
            var fy = Billing.FinancialYear(today);
            var periods = Enumerable.Range(1, 24).Select(n => Period.Month(today.AddMonths(-n)))
                .Concat(from year in new[] { fy, fy - 1 } from q in new[] { 4, 3, 2, 1 } select Period.Quarter(year, q))
                .Append(Period.Month(today)).Where(x => x.From <= today).ToList();
            Text("Month or quarter", 8);
            var choice = new ComboBox { ItemsSource = periods.Select(x => x.Label).ToList(), SelectedIndex = 0, Width = 320, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(choice, "Month or quarter");
            panel.Children.Add(choice);
            Period Chosen() => periods[Math.Max(0, choice.SelectedIndex)];
            Buttons(("Save GSTR-1 file", () => SavePortalFile(GstFiles.Gstr1(Db, Chosen()))),
                    ("Save GSTR-3B file", () => Gstr3BFile(Chosen())),
                    ("Match GSTR-2B", () => Match2B(Chosen())));
            if (Db.Practice.Uses.EInvoice)
            {
            Text("E-invoice", 12);
            Text($"Needed for bills to registered clients and exports once turnover passes {Money.Rs(EInvoice.Threshold)}. " +
                 $"{EInvoice.Pending(Db, Period.Year(fy)).Count} bill(s) of this year have no IRN.");
            Buttons(("Save e-invoice file", () => SavePortalFile(EInvoice.File(Db, Chosen()))),
                    ("Read IRNs from portal file", ReadIrns),
                    ("Enter an IRN", EnterIrn));
            }
            Text("Annual return", 12);
            Buttons(($"GSTR-9 working, {Billing.FyLabel(fy - 1)}", () => Printing.Preview("GSTR-9 working", Gstr9.Report(Db, fy - 1))),
                    ($"GSTR-9 working, {Billing.FyLabel(fy)}", () => Printing.Preview("GSTR-9 working", Gstr9.Report(Db, fy))));
        }
        Text("Late filing", 12);
        Buttons(("Interest and late fee", LateCharges));
        return panel;
    }

    private void SavePortalFile(PortalFile file)
    {
        if (file.Error != null) { Tell(file.Error); return; }
        if (file.Warnings.Count > 0 && !Confirm("Look at these before uploading:\n\n" + string.Join("\n", file.Warnings.Take(12)) + "\n\nSave the file anyway?")) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JSON file|*.json", FileName = file.Name };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, file.Json);
            Tell("Saved. Upload it on the portal and check the portal's figures before filing.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Tell(ex.Message); }
    }

    private void Gstr3BFile(Period period)
    {
        var f = new Form("GSTR-3B file", 500);
        f.Ok.Content = "Continue";
        f.Note("Enter interest only if the return is late; see Interest and late fee. The portal adds the late fee itself.");
        var igst = f.Number("Interest, IGST (₹)", 0);
        var cgst = f.Number("Interest, CGST (₹)", 0);
        var sgst = f.Number("Interest, SGST (₹)", 0);
        var interest = default(Gst);
        f.Apply = () =>
        {
            if (igst() is not { } i || cgst() is not { } c || sgst() is not { } s || i < 0 || c < 0 || s < 0) return "Enter amounts, or leave 0.";
            interest = new Gst(i, c, s);
            return null;
        };
        if (f.ShowDialog() == true) SavePortalFile(GstFiles.Gstr3b(Db, period, interest));
    }

    private void Match2B(Period period)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "GSTR-2B for " + period.Label, Filter = "GSTR-2B from the portal (JSON or zip), or CSV|*.json;*.zip;*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        var (error, report) = Gstr2b.MatchFile(Db, dialog.FileName, period);
        if (error != null) Tell(error);
        else if (report != null) Printing.Preview("GSTR-2B match", report);
    }

    private void ReadIrns()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "E-invoice file from the portal", Filter = "JSON file|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        string json;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 50_000_000) { Tell("The file is too large."); return; }
            json = File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Tell(ex.Message); return; }
        var (error, found) = EInvoice.Read(json);
        if (error != null) { Tell(error); return; }
        var (count, not) = EInvoice.Record(Db, found);
        if (count > 0 && !Save()) return;
        Tell($"IRN recorded on {count} bill(s)." + (not.Count > 0 ? "\n\nNot matched with a bill: " + string.Join(", ", not.Take(10)) : ""));
        ShowPage(Array.FindIndex(_pages, p => p.Name == "GST returns"));
    }

    private void EnterIrn()
    {
        var bills = Db.Invoices.Concat(Db.CreditNotes).Where(i => i.Status == InvoiceStatus.Issued && i.GstMode == GstMode.Regular)
            .OrderByDescending(i => i.Date).ToList();
        if (bills.Count == 0) { Tell("There is no tax invoice yet."); return; }
        var f = new Form("IRN of a bill", 560);
        var bill = f.Choice("Bill", bills, bills.FirstOrDefault(i => i.Irn.Length == 0) ?? bills[0], i => $"{i.Number} · {ClientName(i.ClientId)} · {Money.Rs(i.Total)}");
        var irn = f.Text("IRN (64 characters)", "");
        var ack = f.Text("Acknowledgement no.", "");
        var date = f.Date("Acknowledgement date", DateTime.Today);
        var qr = f.Text("Signed QR code text, if you have it", "", 3);
        void Show()
        {
            if (Form.Picked<Invoice>(bill) is not { } i) return;
            (irn.Text, ack.Text, date.SelectedDate, qr.Text) = (i.Irn, i.AckNo, i.AckDate ?? DateTime.Today, i.SignedQr);
        }
        bill.SelectionChanged += (_, _) => Show();
        Show();
        f.Apply = () =>
        {
            if (Form.Picked<Invoice>(bill) is not { } i) return "Choose the bill.";
            var number = irn.Text.Trim();
            if (number.Length > 0 && !EInvoice.IsIrn(number)) return "An IRN has 64 characters, 0 to 9 and a to f.";
            var code = qr.Text.Trim();
            if (code.Length > 2000 || code.Any(char.IsControl)) return "That is not the signed QR text.";
            (i.Irn, i.AckNo, i.AckDate, i.SignedQr) = number.Length == 0 ? ("", "", null, "") : (number, ack.Text.Trim(), date.SelectedDate, code);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    private void LateCharges()
    {
        var regular = Db.Practice.GstMode == GstMode.Regular;
        GstForm[] forms = regular ? [GstForm.Gstr3B, GstForm.Gstr1, GstForm.Gstr9] : [GstForm.Cmp08, GstForm.Gstr4];
        var today = DateTime.Today;
        var fy = Billing.FinancialYear(today);
        var months = Enumerable.Range(1, 24).Select(n => Period.Month(today.AddMonths(-n))).ToList();
        var quarters = (from year in new[] { fy, fy - 1 } from q in new[] { 4, 3, 2, 1 } select Period.Quarter(year, q)).Where(x => x.To < today).ToList();
        var years = new[] { Period.Year(fy - 1), Period.Year(fy - 2) };
        var f = new Form("Interest and late fee", 560);
        f.Ok.Content = "Work out";
        var form = f.Choice("Return", forms.Select(x => new Named(x)), new Named(forms[0]), x => Penalty.Name(x.Form));
        List<Period> list = [];
        var period = f.Pick("Period", [], "");
        var filed = f.Date("Date of filing", today);
        var cash = f.Number("Tax paid in cash (₹)", 0);
        var turnover = f.Text("Turnover for the late fee limit (₹)", "");
        var nil = f.Check("Nil return", false);
        void Fill()
        {
            var which = Form.Picked<Named>(form)?.Form ?? forms[0];
            list = which switch
            {
                GstForm.Gstr4 or GstForm.Gstr9 => [.. years],
                GstForm.Cmp08 => quarters,
                _ => [.. months, .. quarters],
            };
            period.ItemsSource = list.Select(x => x.Label).ToList();
            period.SelectedIndex = 0;
        }
        void Turnover()
        {
            if (period.SelectedIndex < 0 || period.SelectedIndex >= list.Count) return;
            var year = Billing.FinancialYear(list[period.SelectedIndex].From);
            // GSTR-9 goes by the year's own turnover, the others by the year before.
            turnover.Text = Reports.Turnover(Db, Form.Picked<Named>(form)?.Form == GstForm.Gstr9 ? year : year - 1).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
        form.SelectionChanged += (_, _) => { Fill(); Turnover(); };
        period.SelectionChanged += (_, _) => Turnover();
        Fill();
        Turnover();
        string? report = null;
        f.Apply = () =>
        {
            if (period.SelectedIndex < 0) return "Choose the period.";
            if (filed.SelectedDate is not { } day) return "Choose the date of filing.";
            if (cash() is not { } paid || paid < 0) return "Enter the tax paid in cash, or 0.";
            if (Form.Parse(turnover.Text) is not { } total || total < 0) return "Enter the turnover.";
            report = Penalty.Report(Db, Form.Picked<Named>(form)!.Form, list[period.SelectedIndex], day, paid, total, nil.IsChecked == true);
            return null;
        };
        if (f.ShowDialog() == true && report != null) Printing.Preview("Interest and late fee", report);
    }

    private sealed record Named(GstForm Form);
}
