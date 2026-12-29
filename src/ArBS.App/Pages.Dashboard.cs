using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ArBS.Core;

namespace ArBS;

// Dashboard, the user's reminders and reminder settings.
public partial class MainWindow
{
    private Brush Token(string key) => (Brush)FindResource(key);

    // Carbon design system colours: support tokens for states, its data palette for series.
    private static SolidColorBrush Carbon(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    private static readonly SolidColorBrush Red60 = Carbon("#DA1E28"), Orange40 = Carbon("#FF832B"), Yellow30 = Carbon("#F1C21B"),
        Green50 = Carbon("#24A148"), Blue70 = Carbon("#0043CE"), Blue60 = Carbon("#0F62FE"), Purple70 = Carbon("#6929C4"), Teal50 = Carbon("#009D9A"),
        RedTint = Carbon("#FFF1F1"), YellowTint = Carbon("#FCF4D6"), BlueTint = Carbon("#EDF5FF"), GreenTint = Carbon("#DEFBE6"), Grid10 = Carbon("#E0E0E0");

    private enum Severity { Error, Warning, Info, Success }

    // Each state has its own shape as well as its colour.
    private static (Brush Colour, Brush Tint, string Glyph) Look(Severity s) => s switch
    {
        Severity.Error => (Red60, RedTint, "\uEA39"),
        Severity.Warning => (Yellow30, YellowTint, "\uE7BA"),
        Severity.Success => (Green50, GreenTint, "\uE930"),
        _ => (Blue70, BlueTint, "\uE946"),
    };

    private static TextBlock Glyph(Severity s) => new()
    {
        Text = Look(s).Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14,
        // Yellow alone is too faint for a small symbol on white.
        Foreground = s == Severity.Warning ? Carbon("#8E6A00") : Look(s).Colour,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
    };

    private UIElement Note(Severity severity, string text)
    {
        var row = new DockPanel();
        var icon = Glyph(severity);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        return new Border { Child = row, Background = Look(severity).Tint, BorderBrush = Look(severity).Colour, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8) };
    }

    private TextBlock Muted(string text, double size = 12) => new() { Text = text, FontSize = size, Foreground = Token("TextSecondary"), TextWrapping = TextWrapping.Wrap };

    private Border Panel(string title, string? subtitle, UIElement body)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold });
        if (subtitle != null) stack.Children.Add(Muted(subtitle));
        stack.Children.Add(new Border { Child = body, Margin = new Thickness(0, 12, 0, 0) });
        return new Border { Child = stack, BorderBrush = Grid10, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(16), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.White };
    }

    private static Grid Columns(params double[] weights)
    {
        var grid = new Grid();
        foreach (var w in weights) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        return grid;
    }

    private static void At(Grid grid, UIElement child, int column, int row = 0)
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private UIElement DashboardPage()
    {
        var today = DateTime.Today;
        var fy = Billing.FinancialYear(today);
        var s = Reports.Year(Db, fy);
        var ageing = Insights.Ageing(Db, today);
        var due = Reminders.Due(Db, today);
        var panel = new StackPanel();

        // What needs attention comes first.
        if (Db.Practice.Architect.Length == 0) panel.Children.Add(Note(Severity.Info, "Start in Settings: enter your name, COA number and GST status."));
        if (Reports.TurnoverWarning(Db, fy) is { } warning) panel.Children.Add(Note(Severity.Warning, warning));
        var overdue = due.Count(i => i.Days(today) < 0);
        if (overdue > 0) panel.Children.Add(Note(Severity.Error, $"{overdue} item(s) overdue. They are listed below."));

        panel.Children.Add(Muted($"Financial year {Billing.FyLabel(fy)}"));

        var unpaid = ageing.Sum(a => a.Count);
        var old = ageing[2].Count + ageing[3].Count;
        var tiles = new UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
        void Tile(string label, decimal value, string below, Severity? state = null)
        {
            var stack = new StackPanel();
            stack.Children.Add(Muted(label));
            // Scales down rather than cutting off a very large figure.
            stack.Children.Add(new Viewbox
            {
                Child = new TextBlock { Text = Money.Rs(value), FontSize = 24, FontWeight = FontWeights.SemiBold },
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 4),
            });
            var note = new DockPanel();
            if (state is { } st) { var icon = Glyph(st); DockPanel.SetDock(icon, Dock.Left); note.Children.Add(icon); }
            note.Children.Add(Muted(below, 11));
            stack.Children.Add(note);
            tiles.Children.Add(new Border
            {
                Child = stack, BorderBrush = state is { } c ? Look(c).Colour : Grid10, BorderThickness = state is null ? new Thickness(1) : new Thickness(1, 3, 1, 1),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 12, 12), Background = Brushes.White,
            });
        }
        Tile("Billed", s.Billed, s.OtherIncome > 0 ? $"Includes other income of {Money.Rs(s.OtherIncome)}" : "Invoices raised this year");
        Tile("Received", s.Received, $"TDS deducted by clients: {Money.Rs(s.Tds)}");
        Tile("Outstanding", s.Outstanding,
            unpaid == 0 ? "Nothing is owed to you" : $"{unpaid} unpaid bill(s)" + (old > 0 ? $", {old} over 60 days" : ""),
            unpaid == 0 ? Severity.Success : ageing[3].Count > 0 ? Severity.Error : old > 0 ? Severity.Warning : Severity.Info);
        Tile("Expenses", s.Expenses, "Salaries, fees and other costs");
        panel.Children.Add(tiles);

        if (Db.Practice.GstMode != GstMode.Unregistered)
        {
            var gst = Db.Practice.GstMode == GstMode.Regular
                ? $"GST on invoices {Money.Rs(s.GstCollected)} · GST paid on expenses {Money.Rs(s.InputCredit)}. Input credit depends on eligibility; confirm before filing."
                : $"Composition tax on this year's turnover {Money.Rs(s.CompositionTax)}.";
            panel.Children.Add(new Border { Child = Muted(gst), Margin = new Thickness(0, 0, 0, 12) });
        }

        var charts = Columns(3, 2);
        At(charts, Panel("Billed and received", "Last six months", MonthChart()), 0);
        var side = new StackPanel();
        var colours = new Brush[] { Blue60, Yellow30, Orange40, Red60 };
        side.Children.Add(Panel("Owed to you, by age of bill", unpaid == 0 ? null : "All years",
            unpaid == 0 ? Muted("No bills are waiting for payment.") : Bars(ageing, (i, _) => colours[i])));
        var spending = Insights.Spending(Db, fy);
        side.Children.Add(Panel("Where the money went", "Expenses this year",
            spending.Count == 0 ? Muted("No expenses entered yet.") : Bars(spending, (_, _) => Purple70)));
        At(charts, side, 1);
        panel.Children.Add(charts);

        var list = new StackPanel();
        if (due.Count == 0) list.Children.Add(Note(Severity.Success, "Nothing due in the next 30 days."));
        foreach (var item in due) list.Children.Add(DueRow(item));
        if (due.Any(i => i.Kind is "GST" or "Income tax"))
            list.Children.Add(Muted("Statutory dates are the usual ones. The government can extend them, and weekends are not adjusted.", 11));
        panel.Children.Add(Panel("Due and coming up", "Next 30 days", list));

        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    /// <summary>One labelled horizontal bar per row, on a common scale.</summary>
    private UIElement Bars(List<Insights.Slice> rows, Func<int, Insights.Slice, Brush> colour)
    {
        var stack = new StackPanel();
        var top = Math.Max(1, rows.Max(r => r.Value));
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var head = new DockPanel();
            var value = new TextBlock { Text = Money.Rs(row.Value), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            head.Children.Add(new TextBlock { Text = row.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            var share = (double)(Math.Max(0, row.Value) / top);
            var track = Columns(share, 1 - share);
            At(track, new Border { Height = 8, Background = colour(i, row), CornerRadius = new CornerRadius(0, 4, 4, 0) }, 0);
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent, ToolTip = $"{row.Name}: {Money.Rs(row.Value)}, {row.Count} entr{(row.Count == 1 ? "y" : "ies")}" };
            item.Children.Add(head);
            item.Children.Add(new Border { Child = track, Background = Carbon("#F4F4F4"), Margin = new Thickness(0, 4, 0, 0) });
            System.Windows.Automation.AutomationProperties.SetName(item, $"{row.Name}, {Money.Rs(row.Value)}");
            stack.Children.Add(item);
        }
        return stack;
    }

    private UIElement DueRow(DueItem item)
    {
        var grid = new Grid { MinHeight = 36 };
        foreach (var width in new[] { new GridLength(70), new GridLength(150), new GridLength(100), new GridLength(1, GridUnitType.Star), new GridLength(100) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var days = item.Days(DateTime.Today);
        var severity = days < 0 ? Severity.Error : days <= 3 ? Severity.Warning : Severity.Info;
        void Cell(int column, string text, Brush? brush = null)
        {
            var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };
            if (brush != null) block.Foreground = brush;
            At(grid, block, column);
        }
        Cell(0, item.Date.ToString("dd MMM", Money.India));
        var tag = new StackPanel { Orientation = Orientation.Horizontal };
        tag.Children.Add(Glyph(severity));
        tag.Children.Add(new TextBlock { Text = item.When(DateTime.Today), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        At(grid, new Border { Child = tag, Background = Look(severity).Tint, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }, 1);
        Cell(2, item.Kind, Token("TextSecondary"));
        Cell(3, item.Title);
        if (item.Key is { } key)
        {
            var done = new Button { Content = "Mark done", Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(done, "Mark done: " + item.Title);
            done.Click += (_, _) =>
            {
                Db.DoneReminders.Add(key);
                if (Save()) Reload();
            };
            At(grid, done, 4);
        }
        return new Border { Child = grid, BorderBrush = Grid10, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private UIElement MonthChart()
    {
        const double height = 180;
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var months = Enumerable.Range(-5, 6).Select(n => first.AddMonths(n)).Select(m => (
            Month: m,
            Billed: Db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && i.Date >= m && i.Date < m.AddMonths(1)).Sum(i => i.Total)
                - CreditNotes.Live(Db).Where(n => n.Date >= m && n.Date < m.AddMonths(1)).Sum(n => n.Total),
            Received: Db.Receipts.Where(r => r.Date >= m && r.Date < m.AddMonths(1)).Sum(r => r.Amount))).ToList();
        var top = Insights.Ceiling(months.Max(m => Math.Max(m.Billed, m.Received)));
        var series = new (string Name, Brush Colour)[] { ("Billed", Purple70), ("Received", Teal50) };

        var all = new StackPanel();
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (name, colour) in series)
        {
            legend.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = colour, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(new TextBlock { Text = name, FontSize = 12, Margin = new Thickness(0, 0, 16, 0) });
        }
        all.Children.Add(legend);

        var chart = new Grid();
        chart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        chart.ColumnDefinitions.Add(new ColumnDefinition());
        var scale = new Canvas { Height = height };
        var plot = new Grid { Height = height };
        for (var step = 0; step <= 4; step++)
        {
            var y = height - height * step / 4;
            var label = Muted(Insights.Short(top * step / 4), 11);
            label.Width = 46;
            label.TextAlignment = TextAlignment.Right;
            Canvas.SetTop(label, y - 8);
            scale.Children.Add(label);
            plot.Children.Add(new Border { Height = 1, Background = step == 0 ? Token("BorderStrong") : Grid10, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Math.Min(y, height - 1), 0, 0) });
        }
        var columns = new UniformGrid { Rows = 1 };
        var names = new UniformGrid { Rows = 1 };
        foreach (var m in months)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var (value, colour) in new[] { (m.Billed, series[0].Colour), (m.Received, series[1].Colour) })
                pair.Children.Add(new Border
                {
                    Width = 18, Margin = new Thickness(1, 0, 1, 0), Background = colour, CornerRadius = new CornerRadius(4, 4, 0, 0), VerticalAlignment = VerticalAlignment.Bottom,
                    Height = value > 0 ? Math.Max(2, (double)(value / top) * height) : 0,
                });
            var summary = $"{m.Month.ToString("MMMM yyyy", Money.India)}\nBilled {Money.Rs(m.Billed)}\nReceived {Money.Rs(m.Received)}";
            // The whole month is the target for the pointer, not only the thin bars.
            var column = new Border { Child = pair, Background = Brushes.Transparent, ToolTip = summary };
            System.Windows.Automation.AutomationProperties.SetName(column, summary.Replace("\n", ", "));
            columns.Children.Add(column);
            var name = Muted(m.Month.ToString("MMM", Money.India), 11);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(name);
        }
        plot.Children.Add(columns);
        At(chart, scale, 0);
        At(chart, plot, 1);
        all.Children.Add(chart);
        all.Children.Add(new Border { Child = names, Margin = new Thickness(52, 4, 0, 0) });

        // The same figures as a table, for reading exactly or without colour.
        var table = Columns(2, 2, 2);
        for (var r = 0; r <= months.Count; r++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Cell(string text, int column, int row, bool head = false)
        {
            var block = head ? Muted(text, 11) : new TextBlock { Text = text, FontSize = 12 };
            block.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            block.Margin = new Thickness(0, 2, 0, 2);
            At(table, block, column, row);
        }
        Cell("Month", 0, 0, true);
        Cell("Billed", 1, 0, true);
        Cell("Received", 2, 0, true);
        for (var i = 0; i < months.Count; i++)
        {
            Cell(months[i].Month.ToString("MMM yyyy", Money.India), 0, i + 1);
            Cell(Money.Rs(months[i].Billed), 1, i + 1);
            Cell(Money.Rs(months[i].Received), 2, i + 1);
        }
        all.Children.Add(new Expander { Header = "Show figures", Content = table, Margin = new Thickness(0, 12, 0, 0) });
        return all;
    }

    private UIElement RemindersPage() => new ListView<Reminder>(
            ["Next or first date", "Repeats", "Reminder"],
            () => Db.Reminders.OrderBy(r => r.Date),
            r => [Day(r.Date), r.Repeat.ToString(), r.Title])
        .Button("New reminder", () => EditReminder(new Reminder()))
        .ButtonOn("Edit", EditReminder)
        .Button("Reminder settings", () => { if (ReminderSettingsForm().ShowDialog() == true) Save(); })
        .Button("Test notification", () => Notify("ArBS", "Notifications are working."))
        .ButtonOn("Delete", r =>
        {
            if (!Confirm($"Delete the reminder \"{r.Title}\"?")) return;
            Db.Reminders.Remove(r);
            Save();
        })
        .OnOpen(EditReminder);

    private void EditReminder(Reminder r)
    {
        var f = new Form("Reminder", 500);
        var title = f.Text("Reminder", r.Title);
        var date = f.Date("Date", r.Date);
        var repeat = f.Choice("Repeats", Enum.GetNames<Repeat>(), r.Repeat.ToString(), x => x);
        f.Apply = () =>
        {
            if (title.Text.Trim().Length == 0) return "Enter what to remind you of.";
            if (date.SelectedDate is not { } day) return "Pick a date.";
            r.Title = title.Text.Trim();
            r.Date = day;
            r.Repeat = Enum.Parse<Repeat>(Form.Picked<string>(repeat)!);
            if (!Db.Reminders.Contains(r)) Db.Reminders.Add(r);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    public Form ReminderSettingsForm()
    {
        var s = Db.Reminding;
        var f = new Form("Reminder settings", 620);
        var notify = f.Check("Show Windows notifications", s.Notify);
        var keep = f.Check("Keep running in the notification area when the window is closed", s.KeepRunning);
        var startup = f.Check("Start ArBS when I sign in to Windows", Startup.Enabled);
        var notice = f.Text("Notify days before", s.NoticeDays.ToString());
        var credit = f.Text("Client payment due after (days)", s.CreditDays.ToString());
        var statutory = f.Check("Remind me of GST and income tax dates", s.Statutory);
        var quarterly = f.Check("I file GST quarterly (QRMP)", s.Quarterly);
        var presumptive = f.Check("I use presumptive taxation (section 58; old 44ADA)", s.Presumptive);
        f.Note("Reminders appear only while ArBS is running. Tick the second and third boxes to get them without opening it.");
        f.Apply = () =>
        {
            if (!int.TryParse(notice.Text.Trim(), out var days) || days is < 0 or > 60) return "Notify days: enter 0 to 60.";
            if (!int.TryParse(credit.Text.Trim(), out var owed) || owed is < 0 or > 365) return "Payment days: enter 0 to 365.";
            try { Startup.Enabled = startup.IsChecked == true; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return ex.Message; }
            s.Notify = notify.IsChecked == true;
            s.KeepRunning = keep.IsChecked == true;
            s.NoticeDays = days;
            s.CreditDays = owed;
            s.Statutory = statutory.IsChecked == true;
            s.Quarterly = quarterly.IsChecked == true;
            s.Presumptive = presumptive.IsChecked == true;
            return null;
        };
        return f;
    }
}
