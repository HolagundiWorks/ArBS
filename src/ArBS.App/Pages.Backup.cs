using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Copies of the company file, and putting one back.
public partial class MainWindow
{
    /// <summary>Set when the automatic copy last failed, to say so on the page and only once in a box.</summary>
    private string _backupProblem = "";

    private void AutoBackup()
    {
        if (!Db.Backups.Automatic || Db.Backups.Folder.Length == 0) return;
        try
        {
            Backup.Create(_store, Db.Backups.Folder, Backup.DailyName(DateTime.Now, _store.Folder));
            _backupProblem = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            var first = _backupProblem.Length == 0;
            _backupProblem = ex.Message;
            // The change itself is saved; only the copy is missing.
            if (first) Tell($"Your change is saved, but the backup to {Db.Backups.Folder} failed.\n\n{ex.Message}");
        }
    }

    private static string? ChooseBackupFolder(string current)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for backups" };
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private UIElement BackupPage()
    {
        var settings = Db.Backups;
        var panel = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        void Say(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        void Do(string text, Action action, bool main = false)
        {
            var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            if (main) button.Style = (Style)FindResource("Primary");
            button.Click += (_, _) => { action(); Reload(); };
            panel.Children.Add(button);
        }

        Say($"The company file is in {_store.Folder}. A backup is one zip file with the books, logo and letterhead" +
            (_store.Locked ? ", encrypted with your password as it was when the copy was made." : ". It is not encrypted; set a password under Security to protect it."));

        Say(settings.Folder.Length == 0 ? "No backup folder chosen." : "Backup folder: " + settings.Folder);
        Do("Choose backup folder", () =>
        {
            if (ChooseBackupFolder(settings.Folder) is not { } folder) return;
            if (Backup.CheckFolder(_store.Folder, folder) is { } error) { Tell(error); return; }
            settings.Folder = folder;
            Save();
        }, main: settings.Folder.Length == 0);

        var auto = new CheckBox { Content = "Back up automatically whenever something is saved (one file a day)", IsChecked = settings.Automatic, IsEnabled = settings.Folder.Length > 0, Margin = new Thickness(0, 0, 0, 12) };
        auto.Click += (_, _) => { settings.Automatic = auto.IsChecked == true; Save(); Reload(); };
        panel.Children.Add(auto);

        if (settings.Folder.Length > 0 && Directory.Exists(settings.Folder))
        {
            var latest = new DirectoryInfo(settings.Folder).GetFiles("arbs-backup-*.zip").OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
            Say(latest is null ? "No backup in this folder yet." : $"Latest backup: {latest.LastWriteTime:dd-MM-yyyy HH:mm}, {latest.Name}");
        }
        if (_backupProblem.Length > 0) panel.Children.Add(Note(Severity.Error, "The last automatic backup failed: " + _backupProblem));

        Do("Back up now", () =>
        {
            var folder = settings.Folder.Length > 0 ? settings.Folder : ChooseBackupFolder("");
            if (folder is null) return;
            if (Backup.CheckFolder(_store.Folder, folder) is { } error) { Tell(error); return; }
            try
            {
                // Saved first, so that a new company file exists to copy.
                if (!Save()) return;
                Tell("Backed up to " + Backup.Create(_store, folder, Backup.ManualName(DateTime.Now, _store.Folder)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Tell("The backup failed.\n\n" + ex.Message); }
        }, main: settings.Folder.Length > 0);

        Do("Restore from a backup", RestoreBackup);
        Say("Keep the folder on a different disk or a synced drive: a copy on the same disk is lost with it. " +
            "Old backups are never deleted by ArBS.");
        return panel;
    }

    private void RestoreBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "ArBS backup|*.zip", Title = "Restore from a backup" };
        if (Directory.Exists(Db.Backups.Folder)) dialog.InitialDirectory = Db.Backups.Folder;
        if (dialog.ShowDialog(this) != true) return;
        var theirs = Companies.NameIn(dialog.FileName);
        if (theirs != null && Db.Practice.Name.Length > 0 && !theirs.Equals(Db.Practice.Name, StringComparison.OrdinalIgnoreCase)
            && !Confirm($"This backup is of \"{theirs}\", but the company open is \"{Db.Practice.Name}\". Its books would be replaced. Continue?")) return;
        if (!Confirm($"Replace the books now open with this backup?\n\n{Path.GetFileName(dialog.FileName)}\nmade {File.GetLastWriteTime(dialog.FileName):dd-MM-yyyy HH:mm}\n\n" +
                     "Anything entered after it was made will not be in the books. A copy of the present file is kept, and ArBS then closes.")) return;
        string? kept;
        try { kept = Backup.Restore(dialog.FileName, _store.Folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Tell("Nothing was restored.\n\n" + ex.Message);
            return;
        }
        Tell("Restored. Open ArBS again to continue; a locked file asks for the password it had when the backup was made." +
             (kept is null ? "" : "\n\nThe previous file is kept at " + kept));
        // Closing now, so that nothing held in memory is saved over the restored file.
        Application.Current.Shutdown();
    }
}
