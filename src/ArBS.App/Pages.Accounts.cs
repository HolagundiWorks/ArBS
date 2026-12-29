using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArBS.Core;

namespace ArBS;

// The practice's bank accounts, the choice of account on a bill, and About.
public partial class MainWindow
{
    private UIElement AccountsPage() => new ListView<BankAccount>(
            ["Name", "Bank", "Account no", "IFSC", "UPI ID", "On new bills"],
            () => Db.BankAccounts,
            a => [a.Label, a.BankName, a.Number, a.Ifsc, a.UpiId, BankAccounts.Default(Db) == a ? "Default" : ""])
        .Button("New account", () => EditAccount(new BankAccount()))
        .ButtonOn("Edit", EditAccount)
        .ButtonOn("Make default", a =>
        {
            Db.Practice.DefaultBankAccountId = a.Id;
            Save();
        })
        .ButtonOn("Delete", a =>
        {
            if (!Confirm($"Delete the account \"{a.Label}\"? Bills that showed it will show the default account. Statement lines are kept.")) return;
            Db.BankAccounts.Remove(a);
            Save();
        })
        .OnOpen(EditAccount);

    private void EditAccount(BankAccount a)
    {
        if (AccountDetailsForm(a).ShowDialog() == true) Save();
    }

    public Form AccountDetailsForm(BankAccount a)
    {
        var f = new Form("Bank account", 560);
        var label = f.Text("Name in ArBS", a.Label);
        var holder = f.Text("Account holder", a.Holder);
        var bank = f.Text("Bank", a.BankName);
        var branch = f.Text("Branch", a.Branch);
        var number = f.Text("Account number", a.Number);
        var ifsc = f.Text("IFSC", a.Ifsc);
        var upi = f.Text("UPI ID", a.UpiId);
        var details = f.Text("Other lines to print", a.Details, 3);
        f.Note("A UPI ID puts a payment QR code on bills that show this account.");
        f.Apply = () =>
        {
            var name = label.Text.Trim();
            if (name.Length == 0) return "Name the account, for example the bank's name.";
            if (Db.BankAccounts.Any(x => x != a && x.Label.Equals(name, StringComparison.OrdinalIgnoreCase))) return "Another account has this name.";
            var code = ifsc.Text.Trim().ToUpperInvariant();
            if (code.Length > 0 && code.Length != 11) return "An IFSC has 11 characters.";
            var id = upi.Text.Trim();
            if (id.Length > 0 && (id.Count(c => c == '@') != 1 || id.Contains(' '))) return "A UPI ID looks like name@bank.";
            // Statement lines are filed under the account's name, so they move with it.
            if (a.Label.Length > 0)
                foreach (var line in Db.BankLines.Where(l => l.Account == a.Label)) line.Account = name;
            (a.Label, a.Holder, a.BankName, a.Branch) = (name, holder.Text.Trim(), bank.Text.Trim(), branch.Text.Trim());
            (a.Number, a.Ifsc, a.UpiId, a.Details) = (number.Text.Trim(), code, id, details.Text.Trim());
            if (!Db.BankAccounts.Contains(a)) Db.BankAccounts.Add(a);
            return null;
        };
        return f;
    }

    /// <summary>The two fields that decide what a bill says about payment.</summary>
    private Func<(string AccountId, bool QrAmount)> BankFields(Form f, Invoice inv)
    {
        var none = new BankAccount { Id = BankAccounts.None, Label = "Do not show bank details" };
        var selected = inv.BankAccountId == BankAccounts.None ? none : BankAccounts.For(Db, inv) ?? none;
        var box = f.Choice("Bank details on bill", Db.BankAccounts.Append(none), selected, a => a.Label);
        var amount = f.Check("Fill the amount into the QR", inv.QrAmount);
        amount.ToolTip = "Untick if the client will deduct TDS and pay less.";
        return () => (Form.Picked<BankAccount>(box)?.Id ?? BankAccounts.None, amount.IsChecked == true);
    }

    private void ChooseBank(Invoice inv)
    {
        var f = new Form("Bank details on " + inv.Number, 520);
        var read = BankFields(f, inv);
        f.Apply = () =>
        {
            (inv.BankAccountId, inv.QrAmount) = read();
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    private UIElement AboutPage()
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var logo = Brand.Lockup();
        panel.Children.Add(logo);
        void Line(string label, string value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = label, Width = 100, Foreground = (Brush)FindResource("TextSecondary") });
            row.Children.Add(new TextBlock { Text = value });
            panel.Children.Add(row);
        }
        Line("Version", typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "");
        Line("Developer", "Holagundi Works");
        Line("Email", "office@hcworks.in");
        Line("Made in", "Hosapete");
        // Drawn, because Windows shows the flag emoji as the letters IN.
        var made = (StackPanel)panel.Children[^1];
        var flag = IndianFlag();
        flag.Margin = new Thickness(8, 0, 0, 0);
        made.Children.Add(flag);
        return panel;
    }

    private static FrameworkElement IndianFlag()
    {
        var flag = new DrawingGroup();
        void Band(double top, Color colour) =>
            flag.Children.Add(new GeometryDrawing(new SolidColorBrush(colour), null, new RectangleGeometry(new Rect(0, top, 90, 20))));
        Band(0, Color.FromRgb(0xFF, 0x99, 0x33));
        Band(20, Colors.White);
        Band(40, Color.FromRgb(0x13, 0x88, 0x08));

        // The Ashoka Chakra: a navy wheel of 24 spokes.
        var navy = new SolidColorBrush(Color.FromRgb(0, 0, 0x80));
        var centre = new Point(45, 30);
        var spokes = new GeometryGroup();
        for (var i = 0; i < 24; i++)
        {
            var a = i * Math.PI / 12;
            spokes.Children.Add(new LineGeometry(centre, new Point(45 + 8.5 * Math.Cos(a), 30 + 8.5 * Math.Sin(a))));
        }
        flag.Children.Add(new GeometryDrawing(null, new Pen(navy, 0.6), spokes));
        flag.Children.Add(new GeometryDrawing(null, new Pen(navy, 1.6), new EllipseGeometry(centre, 8.5, 8.5)));
        flag.Children.Add(new GeometryDrawing(navy, null, new EllipseGeometry(centre, 1.8, 1.8)));

        var image = new Image { Source = new DrawingImage(flag), Width = 24, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(image, "India");
        // A hairline edge keeps the white band visible on a white page.
        return new Border { Child = image, BorderThickness = new Thickness(0.5), BorderBrush = Brushes.Silver, VerticalAlignment = VerticalAlignment.Center };
    }
}

public partial class MainWindow
{
    private UIElement ReportsPage()
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Width = 460 };
        ComboBox Box(string label)
        {
            var box = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(box);
            return box;
        }
        var today = DateTime.Today;
        var fy = Billing.FinancialYear(today);
        const string filing = "Filing report (GST, TDS)", account = "Income and expenditure account", register = "Salary register", ledger = "Ledger account";
        const string day = "Day book (journal)", cash = "Cash book", bank = "Bank book", trial = "Trial balance", log = "Edit log", sheet = "Balance sheet", brs = "Bank reconciliation statement";
        var report = Box("Report");
        report.ItemsSource = new[] { filing, account, register, ledger, day, cash, bank, trial, log, sheet, brs };
        var ledgerOf = Box("Ledger of");
        var kinds = new[] { "Client", "Consultant", "Employee", "Expense head" };
        ledgerOf.ItemsSource = kinds;
        var party = Box("Account");
        var parties = new List<(string Id, string Name)>();
        var kind = Box("Period type");
        kind.ItemsSource = new[] { "Month", "Quarter", "Financial year" };
        var choice = Box("Period");
        var periods = new List<Period>();

        void Fill()
        {
            // The latest first; the one just ended is selected, as that is what gets filed.
            periods = kind.SelectedIndex switch
            {
                0 => Enumerable.Range(0, 36).Select(n => Period.Month(today.AddMonths(-n))).ToList(),
                1 => (from year in new[] { fy, fy - 1, fy - 2 } from q in new[] { 4, 3, 2, 1 } select Period.Quarter(year, q)).Where(x => x.From <= today).ToList(),
                _ => Enumerable.Range(0, 5).Select(n => Period.Year(fy - n)).ToList(),
            };
            choice.ItemsSource = periods.Select(x => x.Label).ToList();
            choice.SelectedIndex = report.SelectedIndex == 0 && periods.Count > 1 && periods[0].To >= today ? 1 : 0;
        }
        void FillParties()
        {
            parties = Accounts.Parties(Db, (LedgerKind)Math.Max(0, ledgerOf.SelectedIndex));
            party.ItemsSource = parties.Select(p => p.Name).ToList();
            party.SelectedIndex = parties.Count > 0 ? 0 : -1;
        }
        kind.SelectionChanged += (_, _) => Fill();
        ledgerOf.SelectionChanged += (_, _) => FillParties();
        report.SelectionChanged += (_, _) =>
        {
            ledgerOf.IsEnabled = party.IsEnabled = report.SelectedIndex == 3;
            kind.SelectedIndex = report.SelectedIndex switch { 0 => Db.Practice.GstMode == GstMode.Composition || Db.Reminding.Quarterly ? 1 : 0, 2 or 4 or 5 or 6 or 8 or 10 => 0, _ => 2 };
            Fill();
        };
        ledgerOf.SelectedIndex = 0;
        report.SelectedIndex = 0;

        var show = new Button { Content = "Show report", Style = (Style)FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left };
        show.Click += (_, _) =>
        {
            if (choice.SelectedIndex < 0) return;
            var period = periods[choice.SelectedIndex];
            var of = (LedgerKind)Math.Max(0, ledgerOf.SelectedIndex);
            if (report.SelectedIndex == 3 && party.SelectedIndex < 0) { Tell("There is no account of this kind yet."); return; }
            var (title, text) = report.SelectedIndex switch
            {
                1 => ("Income and expenditure " + period.Label, Accounts.IncomeAndExpenditure(Db, period)),
                2 => ("Salary register " + period.Label, Accounts.SalaryRegister(Db, period)),
                3 => ("Ledger " + parties[party.SelectedIndex].Name + " " + period.Label, Accounts.Ledger(Db, of, parties[party.SelectedIndex].Id, period)),
                4 => ("Day book " + period.Label, Books.DayBook(Db, period)),
                5 => ("Cash book " + period.Label, Books.MoneyBook(Db, Books.Cash, period)),
                6 => ("Bank book " + period.Label, Books.MoneyBook(Db, Books.Bank, period)),
                7 => ("Trial balance " + period.Label, Books.TrialBalance(Db, period.To)),
                8 => ("Edit log " + period.Label, EditLog.Report(Db, period)),
                9 => ("Balance sheet " + period.Label, Books.BalanceSheet(Db, period.To < DateTime.Today ? period.To : DateTime.Today)),
                10 => ("Bank reconciliation " + period.Label, Books.BankReconciliation(Db, period.To < DateTime.Today ? period.To : DateTime.Today)),
                _ => ("Filing report " + period.Label, Filing.Report(Db, period)),
            };
            Printing.Preview(title, text);
        };
        panel.Children.Add(show);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
