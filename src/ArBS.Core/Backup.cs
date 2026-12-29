using System.IO.Compression;

namespace ArBS.Core;

public class BackupSettings
{
    /// <summary>Where copies go; best on another disk or a synced folder.</summary>
    public string Folder { get; set; } = "";
    public bool Automatic { get; set; }
}

/// <summary>A copy of the company file and its pictures in one zip. A locked file stays locked inside it.</summary>
public static class Backup
{
    private const string Data = "arbs-data.json";

    private static IEnumerable<string> Files(Database db) =>
        new[] { Data, db.Practice.LogoImage, db.Practice.LetterheadImage, db.Practice.Design.WatermarkImage }.Where(f => f.Length > 0 && f == Path.GetFileName(f)).Distinct();

    public static string ManualName(DateTime now, string dataFolder) => $"arbs-{Companies.Tag(dataFolder)}-{now:yyyy-MM-dd-HHmmss}.zip";

    /// <summary>One file a day, replaced at each save, so that it holds the day's latest.</summary>
    public static string DailyName(DateTime now, string dataFolder) => $"arbs-{Companies.Tag(dataFolder)}-{now:yyyy-MM-dd}.zip";

    public static string? CheckFolder(string dataFolder, string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) return "Choose a folder.";
        var data = Path.GetFullPath(dataFolder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return target.StartsWith(data, StringComparison.OrdinalIgnoreCase)
            ? "Choose a folder outside the data folder, so that losing one does not lose both." : null;
    }

    public static string Create(Store store, string folder, string name)
    {
        if (!File.Exists(store.FilePath)) throw new IOException("There is nothing saved to back up yet.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        // Written aside first, so that a full or unplugged disk never spoils an earlier copy.
        var temp = path + ".tmp";
        File.Delete(temp);
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            foreach (var file in Files(store.Db))
            {
                var source = Path.Combine(store.Folder, file);
                if (File.Exists(source)) zip.CreateEntryFromFile(source, file);
            }
        {
            var attached = Path.Combine(store.Folder, "attachments");
            if (Directory.Exists(attached))
            {
                using var more = ZipFile.Open(temp, ZipArchiveMode.Update);
                foreach (var file in Directory.GetFiles(attached)) more.CreateEntryFromFile(file, "attachments/" + Path.GetFileName(file));
            }
        }
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>
    /// Puts a backup in place of the company file, after keeping a copy of the present one.
    /// Returns where that copy is. Nothing changes if the backup cannot be read.
    /// </summary>
    public static string? Restore(string zipPath, string dataFolder)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        // Only plain file names are taken, so an entry cannot write outside the data folder.
        var entries = zip.Entries.Where(e => e.Name.Length > 0 && e.Name == e.FullName
            && (e.Name == Data || Path.GetExtension(e.Name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif")).ToList();
        var data = entries.FirstOrDefault(e => e.Name == Data)
                   ?? throw new InvalidDataException("This is not an ArBS backup: it has no company file.");
        if (data.Length > 200_000_000) throw new InvalidDataException("The company file in this backup is too large.");

        var check = Path.Combine(Path.GetTempPath(), "arbs-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(check);
        try
        {
            var trial = Path.Combine(check, Data);
            data.ExtractToFile(trial);
            // A locked file can only be checked for its envelope; its password is asked on opening.
            if (!Vault.IsEncrypted(File.ReadAllText(trial))) _ = new Store(check);
        }
        finally { Directory.Delete(check, true); }

        Directory.CreateDirectory(dataFolder);
        var current = Path.Combine(dataFolder, Data);
        string? kept = null;
        if (File.Exists(current))
        {
            var backups = Path.Combine(dataFolder, "backups");
            Directory.CreateDirectory(backups);
            kept = Path.Combine(backups, $"before-restore-{DateTime.Now:yyyy-MM-dd-HHmmss}.json");
            File.Copy(current, kept, overwrite: true);
        }
        foreach (var bill in zip.Entries.Where(e => e.Name.Length > 0 && e.FullName == "attachments/" + e.Name
                     && Path.GetExtension(e.Name).ToLowerInvariant() is ".pdf" or ".jpg" or ".jpeg" or ".png"))
        {
            Directory.CreateDirectory(Path.Combine(dataFolder, "attachments"));
            bill.ExtractToFile(Path.Combine(dataFolder, "attachments", bill.Name), overwrite: true);
        }
        // The company file last: if a picture fails, the books are untouched.
        foreach (var entry in entries.OrderBy(e => e.Name == Data))
        {
            var target = Path.Combine(dataFolder, entry.Name);
            entry.ExtractToFile(target + ".tmp", overwrite: true);
            File.Move(target + ".tmp", target, overwrite: true);
        }
        return kept;
    }
}
