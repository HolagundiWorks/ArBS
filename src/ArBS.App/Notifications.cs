using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using ArBS.Core;
using Forms = System.Windows.Forms;

namespace ArBS;

/// <summary>The per-user "run at sign-in" entry, which only the user's own tick box changes.</summary>
public static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get
        {
            using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key);
            return run?.GetValue("ArBS") is string;
        }
        set
        {
            using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
            if (value) run.SetValue("ArBS", $"\"{Environment.ProcessPath}\" --tray");
            else run.DeleteValue("ArBS", throwOnMissingValue: false);
        }
    }
}

// The notification area icon and the reminders shown from it.
public partial class MainWindow
{
    private Forms.NotifyIcon? _tray;
    private bool _exiting;
    private bool _needsUnlock;
    private DateTime _summaryShown;
    private readonly HashSet<string> _appointmentsShown = [];

    public void StartNotifications()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/ArBS;component/Brand/arbs.ico")).Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Architect's Billing Solution",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Items.Add("Open ArBS", null, (_, _) => Open());
        _tray.ContextMenuStrip.Items.Add("Exit", null, (_, _) => { _exiting = true; Close(); });
        _tray.DoubleClick += (_, _) => Open();
        _tray.BalloonTipClicked += (_, _) => Open();
        Application.Current.SessionEnding += (_, _) => _exiting = true;
        Application.Current.Exit += (_, _) => _tray.Dispose();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => CheckReminders();
        timer.Start();
        // A short wait, so that the icon is in place before the first message.
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        first.Tick += (_, _) => { first.Stop(); CheckReminders(); };
        first.Start();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exiting || _tray is null || !Db.Reminding.KeepRunning) return;
        e.Cancel = true;
        // Whoever opens it again must give the password.
        _needsUnlock = _store.Locked;
        Hide();
    }

    /// <summary>Brings the window back, asking for the password if the file was locked meanwhile.</summary>
    public void Open()
    {
        if (_locked) return;
        if (_needsUnlock)
        {
            _needsUnlock = false;
            LockNow(show: true);
            return;
        }
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void Notify(string title, string text) => _tray?.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.Info);

    private void CheckReminders()
    {
        if (!Db.Reminding.Notify || _locked) return;
        var now = DateTime.Now;
        // Names and amounts stay private while the file is locked.
        var hidden = _needsUnlock;

        foreach (var a in Db.Appointments.Where(a => a.Status == "Scheduled" && a.When > now && a.When <= now.AddHours(1)))
            if (_appointmentsShown.Add(a.Id + a.When.Ticks))
                Notify($"Appointment at {a.When:HH:mm}", hidden ? "Open ArBS for details." : $"{ClientName(a.ClientId)}: {a.Purpose}");

        // Once a day is enough for the list; before 9 the day has hardly started.
        if (_summaryShown == now.Date || now.Hour < 9) return;
        var items = Reminders.ToNotify(Db, now);
        if (items.Count == 0) return;
        _summaryShown = now.Date;
        var text = hidden ? "Open ArBS to see them."
            : string.Join("\n", items.Take(3).Select(i => $"{i.When(now)}: {i.Title}")) + (items.Count > 3 ? $"\nand {items.Count - 3} more" : "");
        Notify(items.Count == 1 ? "1 item due" : $"{items.Count} items due", text);
    }
}
