using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArBS.Core;

namespace ArBS;

public partial class MainWindow : Window
{
    private readonly Store _store;
    private Database Db => _store.Db;

    private record Page(string Tab, string Name, string Icon, Func<UIElement> Build);
    private readonly Page[] _pages;
    private int _current;
    private bool _moving;

    /// <summary>The folder that holds the list of companies.</summary>
    private readonly string _root;

    /// <summary>Starts ArBS afresh, to choose another company.</summary>
    public Action? Restart { get; set; }

    public MainWindow(Store store, string root)
    {
        _store = store;
        _root = root;
        Printing.ImageFolder = store.Folder;
        Theme.Apply(store.Db.Practice.Design.Accent);
        InitializeComponent();
        _pages =
        [
            new("Practice", "Dashboard", "\uE80F", DashboardPage),
            new("Practice", "Clients", "\uE716", ClientsPage),
            new("Practice", "Projects and fees", "\uE8B7", ProjectsPage),
            new("Practice", "Appointments", "\uE787", AppointmentsPage),
            new("Practice", "Letters", "\uE715", LettersPage),
            new("Practice", "Reminders", "\uEA8F", RemindersPage),
            new("Billing", "Invoices", "\uE8A5", BillingPage),
            new("Billing", "Proforma", "\uE9D5", ProformaPage),
            new("Billing", "Credit notes", "\uE8A5", CreditNotesPage),
            new("Billing", "Advances", "\uE8C7", AdvancesPage),
            new("Billing", "Receipts", "\uE8C7", ReceiptsPage),
            new("Billing", "TDS receivable", "\uE9F9", TdsPage),
            new("Accounts", "Expenses", "\uE8EF", ExpensesPage),
            new("Accounts", "Other income", "\uE719", SourcesPage),
            new("Accounts", "Income register", "\uEA37", IncomePage),
            new("Accounts", "Bank reconciliation", "\uE825", BankPage),
            new("Accounts", "Fixed assets", "\uE7F4", AssetsPage),
            new("Accounts", "Journal vouchers", "\uE70F", JournalPage),
            new("Accounts", "Tax payments and returns", "\uE9F9", ChallansPage),
            new("Accounts", "GST returns", "\uE898", GstPage),
            new("Accounts", "Reports", "\uE9D2", ReportsPage),
            new("Staff", "Employees", "\uE716", EmployeesPage),
            new("Staff", "Salaries", "\uE8C7", SalariesPage),
            new("Staff", "Consultants", "\uE902", ConsultantsPage),
            new("Staff", "Consultant fees", "\uE8A5", ConsultantFeesPage),
            new("Settings", "Practice and GST", "\uE713", SettingsPage),
            new("Settings", "Company setup", "\uE9E9", CompanySetupPage),
            new("Settings", "Branding", "\uE8A1", LetterheadPage),
            new("Settings", "Bank accounts", "\uE825", AccountsPage),
            new("Settings", "GST rules", "\uE897", GstRulesPage),
            new("Settings", "Security", "\uE72E", SecurityPage),
            new("Settings", "Backup", "\uE74E", BackupPage),
            new("Settings", "About", "\uE946", AboutPage),
        ];
        foreach (var tab in _pages.Select(p => p.Tab).Distinct())
        {
            var button = new Button { Content = tab, Tag = tab, BorderThickness = new Thickness(0, 0, 0, 2), Height = 36 };
            button.Click += (_, _) => ShowPage(Array.FindIndex(_pages, p => p.Tab == tab && Shown(p)));
            Tabs.Children.Add(button);
        }
        // The pane opens under the pointer, or when the keyboard is in it.
        Pane.MouseEnter += (_, _) => Widen();
        Pane.MouseLeave += (_, _) => Widen();
        Pane.IsKeyboardFocusWithinChanged += (_, _) => Widen();
        ShowPage(0);
        StartAutoLock();
        NameCompany();
    }

    private string CompanyName => Db.Practice.Name.Length > 0 ? Db.Practice.Name
        : Db.Practice.Architect.Length > 0 ? Db.Practice.Architect : System.IO.Path.GetFileName(_store.Folder);

    /// <summary>Shows which company is open, and keeps the list of companies up to date.</summary>
    private void NameCompany()
    {
        CompanyLabel.Text = CompanyName;
        Title = CompanyName + " – Architect's Billing Solution";
        try { Companies.Remember(_root, _store.Folder, CompanyName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Status.Text = "The company list could not be updated."; }
    }

    private void SwitchCompany_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm($"Close {CompanyName} and open another company?")) return;
        _exiting = true;
        Restart?.Invoke();
        Close();
    }

    public int PageCount => _pages.Length;

    /// <summary>Pages of features switched off in the company setup are not listed.</summary>
    private bool Shown(Page page) => page.Name switch
    {
        "Employees" or "Salaries" => Db.Practice.Uses.Payroll,
        "Consultants" or "Consultant fees" => Db.Practice.Uses.Consultants,
        "Other income" => Db.Practice.Uses.OtherIncome,
        "Advances" => Db.Practice.Uses.Advances,
        "Fixed assets" => Db.Practice.Uses.Assets,
        "Proforma" => Db.Practice.Uses.Proforma,
        "Credit notes" => Db.Practice.Uses.CreditNotes,
        "Appointments" => Db.Practice.Uses.Appointments,
        "Letters" => Db.Practice.Uses.Letters,
        "Reminders" => Db.Practice.Uses.Reminders,
        "TDS receivable" => Db.Practice.Uses.TdsReceivable,
        "Bank reconciliation" => Db.Practice.Uses.BankReconciliation,
        "Journal vouchers" => Db.Practice.Uses.Journal,
        "Tax payments and returns" => Db.Practice.Uses.TaxPayments,
        "GST returns" => Db.Practice.Uses.GstReturns,
        _ => true,
    };

    private void Widen()
    {
        var open = Pane.IsMouseOver || Pane.IsKeyboardFocusWithin;
        Pane.Width = open ? 220 : 40;
        Status.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowPage(int index)
    {
        _current = index;
        var page = _pages[index];
        _moving = true;
        Nav.Items.Clear();
        foreach (var p in _pages.Where(p => p.Tab == page.Tab && Shown(p)))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = p.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Width = 16, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = p.Name, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var item = new ListBoxItem { Content = row, Tag = Array.IndexOf(_pages, p), ToolTip = p.Name };
            System.Windows.Automation.AutomationProperties.SetName(item, p.Name);
            Nav.Items.Add(item);
            if (p == page) Nav.SelectedItem = item;
        }
        _moving = false;
        foreach (Button b in Tabs.Children)
        {
            var on = (string)b.Tag == page.Tab;
            b.Visibility = _pages.Any(p => p.Tab == (string)b.Tag && Shown(p)) ? Visibility.Visible : Visibility.Collapsed;
            b.BorderBrush = on ? (Brush)FindResource("Action") : Brushes.Transparent;
            b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        Reload();
    }

    private void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        // The list is not rebuilt from inside its own selection change; only the page changes.
        if (_moving || (Nav.SelectedItem as ListBoxItem)?.Tag is not int index) return;
        _current = index;
        Reload();
    }

    private void Reload()
    {
        var page = _pages[_current];
        Crumb.Text = $"{page.Tab} › {page.Name}";
        Heading.Text = page.Name;
        Body.Content = page.Build();
    }

    /// <summary>Saves; on failure, says so and goes back to what is on disk.</summary>
    private bool Save()
    {
        try
        {
            _store.Save();
            if (CompanyLabel.Text != CompanyName) NameCompany();
            Status.Text = $"Saved {DateTime.Now:HH:mm}";
            AutoBackup();
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "The change could not be saved.\n\n" + ex.Message, "ArBS", MessageBoxButton.OK, MessageBoxImage.Error);
            _store.Load();
            return false;
        }
    }

    private static bool Confirm(string question) =>
        MessageBox.Show(question, "ArBS", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private static void Tell(string message) => MessageBox.Show(message, "ArBS");

    private string ClientName(string? id) => Db.Client(id)?.Name ?? "";
    private string ProjectName(string? id) => Db.Project(id)?.Title ?? "";
    private static string Day(DateTime d) => d.ToString("dd-MM-yyyy");
}
