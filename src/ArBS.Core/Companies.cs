using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArBS.Core;

public class Company
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Opened { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Found => File.Exists(Path.Combine(Folder, Companies.FileName));
}

/// <summary>
/// Each company is a folder with its own file, pictures, attachments and daily copies. The list of
/// them is kept beside the first company; the list holds no books.
/// </summary>
public static class Companies
{
    public const string FileName = "arbs-data.json";

    private static string Index(string root) => Path.Combine(root, "companies.json");

    private static string Full(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static bool Same(string a, string b) => Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase);

    private static List<Company> Read(string root)
    {
        try
        {
            if (!File.Exists(Index(root))) return [];
            return JsonSerializer.Deserialize<List<Company>>(File.ReadAllText(Index(root)))?
                .Where(c => c is { Folder.Length: > 0 } && Path.IsPathFullyQualified(c.Folder)).ToList() ?? [];
        }
        // A damaged list loses no books: companies can be opened again from their files.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return []; }
    }

    private static void Write(string root, List<Company> list)
    {
        Directory.CreateDirectory(root);
        var temp = Index(root) + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, Index(root), overwrite: true);
    }

    /// <summary>The known companies, the last used first. Books already kept in the root folder count as one.</summary>
    public static List<Company> List(string root)
    {
        var list = Read(root);
        var first = new Company { Folder = Full(root) };
        if (first.Found && !list.Any(c => Same(c.Folder, root)))
        {
            first.Name = NameIn(Path.Combine(root, FileName)) ?? "My practice";
            list.Add(first);
        }
        return list.OrderByDescending(c => c.Opened).ThenBy(c => c.Name).ToList();
    }

    public static Company? Last(string root) => List(root).FirstOrDefault(c => c.Found && c.Opened != default);

    /// <summary>Notes that a company was opened, and under what name.</summary>
    public static void Remember(string root, string folder, string name)
    {
        var list = List(root);
        var entry = list.FirstOrDefault(c => Same(c.Folder, folder));
        if (entry is null) list.Add(entry = new Company { Folder = Full(folder) });
        if (name.Trim().Length > 0) entry.Name = name.Trim();
        else if (entry.Name.Length == 0) entry.Name = Path.GetFileName(Full(folder));
        entry.Opened = DateTime.Now;
        Write(root, list);
    }

    /// <summary>Takes a company off the list. Its files are not touched.</summary>
    public static void Forget(string root, string folder)
    {
        var list = List(root);
        list.RemoveAll(c => Same(c.Folder, folder));
        Write(root, list);
    }

    private static string Safe(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Trim().Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Trim(' ', '.');
        return clean.Length > 40 ? clean[..40].TrimEnd(' ', '.') : clean;
    }

    /// <summary>Makes a new company in a folder of its own inside <paramref name="parent"/>.</summary>
    public static (string? Error, string Folder) Create(string root, string parent, string name)
    {
        var leaf = Safe(name);
        if (leaf.Length == 0) return ("Enter the company's name.", "");
        if (!Path.IsPathFullyQualified(parent)) return ("Choose where to keep it.", "");
        if (List(root).Any(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) return ("There is already a company of that name.", "");
        var folder = Path.Combine(Full(parent), leaf);
        // Device names such as CON cannot be folders.
        if (System.Text.RegularExpressions.Regex.IsMatch(leaf, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return ("Choose another name.", "");
        for (var n = 2; Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(); n++)
            folder = Path.Combine(Full(parent), $"{leaf} {n}");
        var store = new Store(folder);
        store.Db.Practice.Name = name.Trim();
        store.Save();
        Remember(root, folder, name);
        return (null, folder);
    }

    /// <summary>The practice name inside a company file or backup; null when it is locked or unreadable.</summary>
    public static string? NameIn(string path)
    {
        try
        {
            string text;
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.GetEntry(FileName);
                if (entry is null || entry.Length > 200_000_000) return null;
                using var reader = new StreamReader(entry.Open());
                text = reader.ReadToEnd();
            }
            else text = File.ReadAllText(path);
            if (Vault.IsEncrypted(text)) return null;
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("Practice", out var p) && p.TryGetProperty("Name", out var n)
                   && n.GetString() is { Length: > 0 } name ? name : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException) { return null; }
    }

    /// <summary>Tells companies apart in file names, so that their backups can share a folder.</summary>
    public static string Tag(string folder)
    {
        var full = Full(folder);
        var mark = System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())))[..4];
        return $"{Safe(Path.GetFileName(full)).Replace(' ', '-')}-{mark}";
    }
}
