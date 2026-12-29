using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArBS.Core;

/// <summary>One JSON file, written atomically, with one backup per day.</summary>
public class Store
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        // A null where a value belongs means a damaged file: refuse it rather than fail later.
        RespectNullableAnnotations = true,
    };

    public string Folder { get; }
    public string FilePath => Path.Combine(Folder, "arbs-data.json");
    public Database Db { get; private set; } = new();
    private Vault? _vault;
    /// <summary>The books as last read or written, to tell what a save changes.</summary>
    private string _saved = "";

    public bool Locked => _vault != null;

    /// <summary>A locked file needs its password; a wrong one throws CryptographicException.</summary>
    public Store(string folder, string? password = null)
    {
        Folder = folder;
        if (password != null && IsLocked(folder)) _vault = Vault.Open(File.ReadAllText(FilePath), password).Vault;
        Load();
    }

    public static bool IsLocked(string folder)
    {
        var path = Path.Combine(folder, "arbs-data.json");
        return File.Exists(path) && Vault.IsEncrypted(File.ReadAllText(path));
    }

    public bool CheckPassword(string password) => _vault?.Matches(password) == true;

    /// <summary>Sets, changes or (with null) removes the password, on the file and every backup.</summary>
    public void SetPassword(string? password)
    {
        var old = _vault;
        _vault = password is null ? null : Vault.Create(password);
        try { Save(); }
        catch { _vault = old; throw; }
        var backups = Path.Combine(Folder, "backups");
        if (!Directory.Exists(backups)) return;
        foreach (var file in Directory.GetFiles(backups, "*.json"))
        {
            var text = File.ReadAllText(file);
            if (Vault.IsEncrypted(text))
            {
                // A copy made under some other password is left as it is.
                try { text = old!.Decrypt(text); }
                catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or NullReferenceException) { continue; }
            }
            File.WriteAllText(file, _vault?.Encrypt(text) ?? text);
        }
    }

    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("ARBS_DATA") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ArBS");

    /// <summary>Throws on a damaged file, so that it is never overwritten by an empty one.</summary>
    public void Load()
    {
        if (!File.Exists(FilePath)) { Db = new Database(); _saved = JsonSerializer.Serialize(Db, Json); return; }
        var text = File.ReadAllText(FilePath);
        if (Vault.IsEncrypted(text))
            text = _vault?.Decrypt(text) ?? throw new System.Security.Cryptography.CryptographicException("The file is locked.");
        Db = JsonSerializer.Deserialize<Database>(text, Json)
             ?? throw new InvalidDataException("The data file is empty.");
        var lists = typeof(Database).GetProperties().Select(p => p.GetValue(Db)).OfType<System.Collections.IList>();
        if (lists.Any(list => list.Cast<object?>().Any(item => item is null)))
            throw new InvalidDataException("The data file holds an empty record.");
        BankAccounts.Migrate(Db);
        Compliance.Freeze(Db);
        _saved = JsonSerializer.Serialize(Db, Json);
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        if (File.Exists(FilePath))
        {
            var backups = Path.Combine(Folder, "backups");
            Directory.CreateDirectory(backups);
            var today = Path.Combine(backups, $"arbs-data-{DateTime.Today:yyyy-MM-dd}.json");
            if (!File.Exists(today)) File.Copy(FilePath, today);
        }
        var temp = FilePath + ".tmp";
        Compliance.Freeze(Db);
        var json = JsonSerializer.Serialize(Db, Json);
        var changes = EditLog.Between(_saved, json, DateTime.Now);
        Compliance.CheckLock(Db.LockedUpTo, _saved, changes, json);
        if (changes.Count > 0)
        {
            Db.Log.AddRange(changes);
            json = JsonSerializer.Serialize(Db, Json);
        }
        File.WriteAllText(temp, _vault?.Encrypt(json) ?? json);
        File.Move(temp, FilePath, overwrite: true);
        _saved = json;
    }

    public static void WriteCsv(string path, IEnumerable<string[]> rows)
    {
        static string Cell(string s)
        {
            // Stops a spreadsheet from running a typed value as a formula.
            if (s.Length > 0 && "=+-@".Contains(s[0]) && !decimal.TryParse(s, out _)) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        File.WriteAllLines(path, rows.Select(r => string.Join(",", r.Select(Cell))), new UTF8Encoding(true));
    }
}
