using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ArBS.Core;

namespace ArBS;

// Password lock and two-step verification.
public partial class MainWindow
{
    private DateTime _active = DateTime.UtcNow;
    private bool _locked;

    private void StartAutoLock()
    {
        InputManager.Current.PreProcessInput += (_, e) =>
        {
            if (e.StagingItem.Input is KeyEventArgs or MouseButtonEventArgs or MouseWheelEventArgs) _active = DateTime.UtcNow;
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        timer.Tick += (_, _) =>
        {
            var minutes = Db.Security.LockMinutes;
            if (_store.Locked && minutes > 0 && DateTime.UtcNow - _active > TimeSpan.FromMinutes(minutes))
            {
                // Hidden in the notification area: ask only when it is opened again.
                if (IsVisible) LockNow();
                else _needsUnlock = true;
            }
        };
        timer.Start();
    }

    private void LockNow(bool show = false)
    {
        if (_locked || !_store.Locked) return;
        _locked = true;
        // Bill previews and forms show the company's data too.
        foreach (var window in Application.Current.Windows.Cast<Window>().Where(w => w != this).ToList()) window.Close();
        Hide();
        var open = Lock.PasswordForm(_store.CheckPassword).ShowDialog() == true
                   && (!Db.Security.TwoStep || Lock.CodeForm(_store).ShowDialog() == true);
        if (!open)
        {
            // Given up: leave it closed, in the notification area if it lives there.
            _locked = false;
            if (_tray != null && Db.Reminding.KeepRunning) _needsUnlock = true;
            else Application.Current.Shutdown();
            return;
        }
        _active = DateTime.UtcNow;
        _locked = false;
        _needsUnlock = false;
        Show();
        if (show) Activate();
        Reload();
    }

    private UIElement SecurityPage()
    {
        var panel = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        void Say(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        void Do(string text, Action action, bool main = false)
        {
            var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            if (main) button.Style = (Style)FindResource("Primary");
            button.Click += (_, _) => { action(); Reload(); };
            panel.Children.Add(button);
        }

        if (!_store.Locked)
        {
            Say("The company file is not locked. Anyone who can open your computer or a copy of the file can read it.");
            Do("Set a password", () => ShowForm(PasswordChangeForm()), main: true);
            Say("Two-step verification with an authenticator app can be turned on after a password is set.");
            return panel;
        }

        Say($"The company file and its backups are encrypted. ArBS asks for the password when it opens" +
            (Db.Security.LockMinutes > 0 ? $" and after {Db.Security.LockMinutes} minutes without use." : "."));
        Do("Lock now", () => LockNow(), main: true);
        Do("Change password", () => ShowForm(PasswordChangeForm()));
        Do("Remove password", () => ShowForm(PasswordRemoveForm()));
        Do("Change auto-lock time", () => ShowForm(LockTimeForm()));
        Say(Db.Security.TwoStep
            ? $"Two-step verification is on. {Db.Security.Recovery.Count} recovery code(s) left."
            : "Two-step verification is off.");
        if (Db.Security.TwoStep) Do("Turn off two-step verification", () => ShowForm(TwoStepOffForm()));
        else Do("Turn on two-step verification", TurnOnTwoStep);
        Say("A forgotten password cannot be recovered, and nobody can open the file without it. " +
            "The second step is a check made by ArBS; the password is what encrypts the file. " +
            "Files you export (CSV, PDF) are not locked.");
        return panel;
    }

    private void ShowForm(Form form) => form.ShowDialog();

    private const int ShortestPassword = 10;

    private string? Apply(Action change)
    {
        try
        {
            change();
            Status.Text = $"Saved {DateTime.Now:HH:mm}";
            AutoBackup();
            return null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    public Form PasswordChangeForm()
    {
        var had = _store.Locked;
        var f = new Form(had ? "Change password" : "Set a password", 500);
        var current = had ? f.Add("Current password", new PasswordBox()) : null;
        var first = f.Add("New password", new PasswordBox());
        var second = f.Add("Type it again", new PasswordBox());
        f.Note($"At least {ShortestPassword} characters; a few unrelated words work well. Write it down and keep it safe: it cannot be recovered.");
        f.Apply = () =>
        {
            if (current != null && !_store.CheckPassword(current.Password)) return "The current password is wrong.";
            if (first.Password.Length < ShortestPassword) return $"Use at least {ShortestPassword} characters.";
            if (first.Password != second.Password) return "The two do not match.";
            return Apply(() => _store.SetPassword(first.Password));
        };
        return f;
    }

    public Form PasswordRemoveForm()
    {
        var f = new Form("Remove password", 500);
        f.Note("The file and its backups will be stored unencrypted, and two-step verification is turned off.");
        var current = f.Add("Current password", new PasswordBox());
        var code = Db.Security.TwoStep ? f.Text("Authenticator code", "") : null;
        f.Ok.Content = "Remove password";
        f.Apply = () =>
        {
            if (!_store.CheckPassword(current.Password)) return "The password is wrong.";
            if (code != null && !Totp.Verify(Db.Security, code.Text, DateTimeOffset.UtcNow)) return "That code is not right.";
            Totp.Disable(Db.Security);
            return Apply(() => _store.SetPassword(null));
        };
        return f;
    }

    private Form LockTimeForm()
    {
        var f = new Form("Auto-lock", 460);
        var minutes = f.Text("Minutes without use", Db.Security.LockMinutes.ToString());
        f.Note("0 turns auto-lock off. What is typed in an open form is lost when ArBS locks.");
        f.Apply = () =>
        {
            if (!int.TryParse(minutes.Text.Trim(), out var m) || m is < 0 or > 240) return "Enter 0 to 240.";
            Db.Security.LockMinutes = m;
            return Apply(_store.Save);
        };
        return f;
    }

    public (Form, Func<List<string>?>) TwoStepForm(string secret)
    {
        var f = new Form("Turn on two-step verification", 600);
        f.Note("In Google Authenticator, Microsoft Authenticator or a similar app, choose Add account, then Enter a setup key. " +
               "Use the account name ArBS, the key below, and Time based.");
        f.Add("Setup key", new TextBox { Text = string.Join(" ", secret.Chunk(4).Select(c => new string(c))), IsReadOnly = true });
        var copy = f.Add("", new Button { Content = "Copy key", HorizontalAlignment = HorizontalAlignment.Left });
        copy.Click += (_, _) => Clipboard.SetText(secret);
        var password = f.Add("Your password", new PasswordBox());
        var code = f.Text("Code shown in the app", "");
        f.Ok.Content = "Turn on";
        List<string>? recovery = null;
        f.Apply = () =>
        {
            if (!_store.CheckPassword(password.Password)) return "The password is wrong.";
            if (Totp.Match(secret, code.Text, DateTimeOffset.UtcNow) is not { } step)
                return "That code does not match. Check the key and the phone's clock.";
            recovery = Totp.Enable(Db.Security, secret, step);
            return Apply(_store.Save);
        };
        return (f, () => recovery);
    }

    private void TurnOnTwoStep()
    {
        var (form, codes) = TwoStepForm(Totp.NewSecret());
        if (form.ShowDialog() != true) return;
        var f = new Form("Keep these recovery codes", 480);
        f.Note("If you lose your phone, each code lets you in once. Write them down and keep them away from this computer. They are not shown again.");
        f.Add("Recovery codes", new TextBox { Text = string.Join(Environment.NewLine, codes()!), IsReadOnly = true, Height = 170 });
        f.Ok.Content = "I have kept them";
        f.ShowDialog();
    }

    public Form TwoStepOffForm()
    {
        var f = new Form("Turn off two-step verification", 500);
        var password = f.Add("Password", new PasswordBox());
        var code = f.Text("Code or recovery code", "");
        f.Ok.Content = "Turn off";
        f.Apply = () =>
        {
            if (!_store.CheckPassword(password.Password)) return "The password is wrong.";
            if (!Totp.Verify(Db.Security, code.Text, DateTimeOffset.UtcNow)) return "That code is not right.";
            Totp.Disable(Db.Security);
            return Apply(_store.Save);
        };
        return f;
    }
}
