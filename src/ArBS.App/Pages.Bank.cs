using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Bank statement import and reconciliation.
public partial class MainWindow
{
    private string _bankKeywords = "";
    private bool _bankOpenOnly;

    private UIElement BankPage()
    {
        var keywords = new TextBox { Text = _bankKeywords, Width = 260, Margin = new Thickness(8, 0, 16, 0), VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Words must all match; separate alternatives with commas, for example: upi ravi, rent" };
        System.Windows.Automation.AutomationProperties.SetName(keywords, "Keywords in narration");
        var openOnly = new CheckBox { Content = "Not reconciled only", IsChecked = _bankOpenOnly, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var totals = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(new TextBlock { Text = "Keywords", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(keywords);
        row.Children.Add(openOnly);
        row.Children.Add(totals);

        var view = new ListView<BankLine>(
            ["Date", "Narration", ">Money in (₹)", ">Money out (₹)", ">Balance (₹)", "Account", "Balance check", "Reconciled with"],
            () => Db.BankLines.OrderByDescending(l => l.Date),
            l => [Day(l.Date), l.Narration, l.Credit ? Money.Format(l.Amount) : "", l.Credit ? "" : Money.Format(l.Amount),
                l.Balance is { } b ? Money.Format(b) : "", l.Account, l.Checked ? "OK" : "Check in/out", MatchText(l)])
        .Button("Import statement", ImportStatement)
        .Button("Match exact entries", () =>
        {
            var n = Reconcile.AutoMatch(Db);
            if (n > 0 && !Save()) return;
            Tell(n == 0 ? "No further line has exactly one matching entry." : $"{n} line(s) matched to entries of the same amount within 7 days.");
        })
        .ButtonOn("Reconcile line", ReconcileLine)
        .ButtonOn("Undo", l =>
        {
            l.Match = BankMatch.None;
            l.MatchId = "";
            Save();
        })
        .ButtonOn("Swap in/out", l =>
        {
            if (Reconcile.IsSettled(Db, l)) { Tell("Undo the reconciliation first."); return; }
            l.Credit = !l.Credit;
            l.Checked = false;
            Save();
        })
        .ButtonOn("Delete line", l =>
        {
            if (!Confirm("Delete this statement line? Entries in the books are not affected.")) return;
            Db.BankLines.Remove(l);
            Save();
        })
        .Button("Report", () =>
        {
            if (Db.BankLines.Count == 0) { Tell("Import a statement first."); return; }
            string? account = null;
            var names = Db.BankLines.Select(l => l.Account).Distinct().Order().ToList();
            if (names.Count > 1)
            {
                const string all = "All accounts";
                var f = new Form("Reconciliation report", 460);
                var pick = f.Pick("Account", names.Prepend(all), all);
                f.Ok.Content = "Show report";
                if (f.ShowDialog() != true) return;
                if (Form.Picked<string>(pick) is { } chosen && chosen != all) account = chosen;
            }
            var lines = Db.BankLines.Where(l => account is null || l.Account == account).ToList();
            Printing.Preview("Bank reconciliation",
                Reconcile.Report(Db, lines.Min(l => l.Date), lines.Max(l => l.Date), account));
        })
        .OnOpen(ReconcileLine);

        view.Filtering(
            l => Reconcile.HasKeywords(l.Narration, _bankKeywords) && (!_bankOpenOnly || !Reconcile.IsSettled(Db, l)),
            shown => totals.Text = $"{shown.Count} line(s): in {Money.Rs(shown.Where(l => l.Credit).Sum(l => l.Amount))}, out {Money.Rs(shown.Where(l => !l.Credit).Sum(l => l.Amount))}",
            row);
        keywords.TextChanged += (_, _) => { _bankKeywords = keywords.Text; view.Refresh(); };
        openOnly.Click += (_, _) => { _bankOpenOnly = openOnly.IsChecked == true; view.Refresh(); };
        return view;
    }

    private string MatchText(BankLine l)
    {
        if (!Reconcile.IsSettled(Db, l)) return "";
        if (l.Match == BankMatch.Ignored) return "Not business (ignored)";
        if (l.Match == BankMatch.Expense) return "Expense: " + Db.Expenses.First(e => e.Id == l.MatchId).Category;
        if (l.Match == BankMatch.Income) return "Income: " + Db.Source(Db.Incomes.First(e => e.Id == l.MatchId).SourceId)?.Name;
        return "Receipt: " + Db.Invoice(Db.Receipts.First(r => r.Id == l.MatchId).InvoiceId)?.Number;
    }

    private void ImportStatement()
    {
        var open = new Microsoft.Win32.OpenFileDialog { Filter = "Bank statement (PDF or CSV)|*.pdf;*.csv" };
        if (open.ShowDialog(this) != true) return;

        List<BankLine>? lines = null;
        var password = "";
        if (Path.GetExtension(open.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            try { lines = Statement.ReadCsv(File.ReadAllText(open.FileName)); }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                Tell("This CSV could not be read.\n\n" + ex.Message);
                return;
            }
        }
        while (lines is null)
        {
            try { lines = Statement.Read(open.FileName, password); }
            catch (Statement.PasswordNeeded)
            {
                // Asked each time and never stored.
                var f = new Form(password.Length == 0 ? "Statement password" : "Wrong password, try again", 440);
                var box = f.Add("Password", new PasswordBox());
                f.Ok.Content = "Open";
                if (f.ShowDialog() != true || box.Password.Length == 0) return;
                password = box.Password;
            }
            catch (Exception ex)
            {
                Tell("This PDF could not be read.\n\n" + ex.Message);
                return;
            }
        }
        if (lines.Count == 0)
        {
            Tell("No transactions were found. A scanned (picture) statement cannot be read; download the statement from net banking.");
            return;
        }

        var account = AccountForm(Path.GetFileNameWithoutExtension(open.FileName), lines);
        if (account.Form.ShowDialog() != true) return;
        var added = Reconcile.Add(Db, lines, account.Name());
        if (added > 0 && !Save()) return;
        Tell($"{added} line(s) added, {lines.Count - added} already imported.");
    }

    private (Form Form, Func<string> Name) AccountForm(string fileName, List<BankLine> lines)
    {
        var f = new Form("Check what was read", 640);
        var unchecked_ = lines.Count(l => !l.Checked);
        f.Note($"{lines.Count} transactions, {lines.Min(l => l.Date):dd-MM-yyyy} to {lines.Max(l => l.Date):dd-MM-yyyy}.\n" +
               $"Money in {Money.Rs(lines.Where(l => l.Credit).Sum(l => l.Amount))}, money out {Money.Rs(lines.Where(l => !l.Credit).Sum(l => l.Amount))}.\n" +
               (unchecked_ == 0 ? "Every line agrees with the running balance."
                   : $"{unchecked_} line(s) could not be proved against the running balance. Compare them with the statement.") +
               "\nCompare the totals with your statement before adding.");
        const string other = "Another account (name it below)";
        var names = Db.BankAccounts.Select(a => a.Label).Concat(Db.BankLines.Select(l => l.Account)).Distinct().ToList();
        var last = Db.BankLines.LastOrDefault()?.Account ?? names.FirstOrDefault() ?? other;
        var pick = f.Pick("Statement of", names.Append(other), last);
        var typed = f.Text("Account name", names.Count == 0 ? fileName : "");
        typed.IsEnabled = last == other;
        pick.SelectionChanged += (_, _) => typed.IsEnabled = Form.Picked<string>(pick) == other;
        string Name() => Form.Picked<string>(pick) is { } chosen && chosen != other ? chosen : typed.Text.Trim();
        f.Ok.Content = "Add lines";
        f.Apply = () => Name().Length == 0 ? "Name the account, for example the bank's name." : null;
        return (f, Name);
    }

    private void ReconcileLine(BankLine line)
    {
        if (Reconcile.IsSettled(Db, line)) { Tell("Already reconciled. Use Undo to change it."); return; }
        var (form, run) = ReconcileForm(line);
        if (form.ShowDialog() == true) run();
    }

    private (Form, Action) ReconcileForm(BankLine line)
    {
        var f = new Form("Reconcile", 720);
        f.Ok.Content = "Continue";
        f.Note($"{line.Date:dd-MM-yyyy}  {Money.Rs(line.Amount)} {(line.Credit ? "received" : "paid")}\n{line.Narration}");

        ComboBox? rate = null;
        TextBox? otherRate = null;
        if (line.Credit)
        {
            rate = f.Pick("TDS deducted?", TdsChoices("Work it out"), "Work it out");
            otherRate = f.Text("Other TDS %", "");
            otherRate.IsEnabled = false;
        }
        var list = f.Add("What is this?", new ListBox { MaxHeight = 260 });
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        var options = new List<(string Label, Action Run)>();
        void Link(BankMatch kind, string id)
        {
            line.Match = kind;
            line.MatchId = id;
            Save();
        }
        void Receive(Invoice inv, decimal tds)
        {
            var r = new Receipt { InvoiceId = inv.Id, Date = line.Date, Amount = line.Amount, Tds = Math.Max(0, tds), Reference = line.Narration };
            // A rupee of rounding can leave the receipt above the amount due.
            r.Amount = Math.Min(r.Amount, Billing.Outstanding(Db, inv) - r.Tds);
            Db.Receipts.Add(r);
            Link(BankMatch.Receipt, r.Id);
        }
        void Fill()
        {
            options.Clear();
            foreach (var c in Reconcile.Candidates(Db, line))
                options.Add(("Match: " + c.Label, () => Link(c.Kind, c.Id)));
            if (line.Credit)
            {
                var percent = TdsPercent(rate!, otherRate!);
                foreach (var (inv, tds) in Reconcile.InvoiceSuggestions(Db, line, percent))
                    options.Add(($"Full payment of {inv.Number}, {ClientName(inv.ClientId)}, TDS {(tds > 0 ? Money.Rs(tds) : "nil")}", () => Receive(inv, tds)));
                if (percent is { } chosen)
                    foreach (var (inv, tds) in Reconcile.PartPayments(Db, line, chosen))
                        options.Add(($"Part payment of {inv.Number}, {ClientName(inv.ClientId)}, TDS {Money.Rs(tds)}", () => Receive(inv, tds)));
                foreach (var source in Db.Sources.OrderBy(s => s.Name))
                {
                    // Taxable income needs an invoice first; raise it, then match the receipt to it.
                    if (Income.NeedsBill(Db, source)) continue;
                    var (value, tds) = Tds.FromNet(line.Amount, percent ?? source.TdsPercent);
                    options.Add(($"Income without a bill: {source.Name} ({Income.Name(source.Kind)}), value {Money.Rs(value)}, TDS {Money.Rs(tds)}", () =>
                        Link(BankMatch.Income, Income.Record(Db, source, line.Date, value, tds, "Bank transfer", line.Narration).Id)));
                }
            }
            else
            {
                options.Add(("Add as a new expense", () =>
                {
                    var expense = new Expense { Date = line.Date, Amount = line.Amount, Description = line.Narration, Category = ExpenseCategories[^1], Mode = "Bank transfer" };
                    Db.Expenses.Add(expense);
                    if (ExpenseForm(expense).ShowDialog() == true) Link(BankMatch.Expense, expense.Id);
                    else Db.Expenses.Remove(expense);
                }));
            }
            options.Add(("Nothing to enter (own transfer, drawings, or a PF or tax deposit already counted): ignore", () => Link(BankMatch.Ignored, "")));
            list.Items.Clear();
            foreach (var o in options) list.Items.Add(o.Label);
        }
        if (rate != null)
        {
            rate.SelectionChanged += (_, _) => { otherRate!.IsEnabled = Form.Picked<string>(rate) == OtherRate; Fill(); };
            otherRate!.TextChanged += (_, _) => Fill();
            f.Note("If a bill has been raised, record it against the bill. TDS is worked on the value before GST.");
        }
        Fill();
        f.Apply = () => list.SelectedIndex < 0 ? "Choose one." : null;
        return (f, () => options[list.SelectedIndex].Run());
    }
}
