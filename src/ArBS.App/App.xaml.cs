using System.IO;
using System.Windows;
using System.Windows.Markup;
using ArBS.Core;

namespace ArBS;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // An error that was not foreseen is reported, and the app stays open; saved data is already on disk.
        DispatcherUnhandledException += (_, error) =>
        {
            error.Handled = true;
            MessageBox.Show("Something went wrong, and that action was not completed.\n\n" + error.Exception.Message, "ArBS", MessageBoxButton.OK, MessageBoxImage.Error);
            // With no window there is nothing to go back to.
            if (MainWindow is not ArBS.MainWindow) Shutdown(1);
        };
        // Date pickers follow the Indian day-month-year order.
        Thread.CurrentThread.CurrentCulture = Money.India;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("en-IN")));

        // Two copies running would overwrite each other's changes, so a second one shows the first.
        var folder = Store.DefaultFolder;
        var name = "ArBS-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder.ToUpperInvariant())));
        _single = new Mutex(true, name, out var first);
        var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open");
        if (!first)
        {
            wake.Set();
            Shutdown();
            return;
        }

        // Nothing is shown yet but the choosing and unlocking windows; closing one must not end the app by itself.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var tray = e.Args.Contains("--tray");
        // Started at sign-in, the company last worked on is opened without asking.
        var company = tray ? Companies.Last(folder)?.Folder : null;
        Store? store = null;
        while (store is null)
        {
            company ??= CompanyChooser.Ask(folder);
            if (company is null)
            {
                Shutdown();
                return;
            }
            store = Unlock(company);
            company = null;
        }

        var window = new MainWindow(store, folder);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Restart = () =>
        {
            // The new copy must find the way clear.
            _single.ReleaseMutex();
            _single.Dispose();
            _single = null;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false });
        };
        window.StartNotifications();
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(window.Open), null, Timeout.Infinite, executeOnlyOnce: false);
        // Started at sign-in: stay in the notification area.
        if (!tray) window.Show();
    }

    /// <summary>Opens a company's file, asking for its password and code if it is locked. Null if not opened.</summary>
    private static Store? Unlock(string folder)
    {
        try
        {
            if (!File.Exists(Path.Combine(folder, Companies.FileName))) throw new IOException("The company file is not there.");
            if (!Store.IsLocked(folder)) return new Store(folder);
            Store? store = null;
            var open = Lock.PasswordForm(password =>
            {
                try { store = new Store(folder, password); return true; }
                catch (System.Security.Cryptography.CryptographicException) { return false; }
            }).ShowDialog() == true && (!store!.Db.Security.TwoStep || Lock.CodeForm(store).ShowDialog() == true);
            return open ? store : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show($"The company file in {folder} could not be opened, so nothing was changed.\n" +
                            $"A recent copy is in its backups folder.\n\n{ex.Message}", "ArBS");
            return null;
        }
    }
}
