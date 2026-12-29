using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace ArBS.Core;

/// <summary>Matches the credit in the books with a list taken from GSTR-2B.</summary>
public static class Gstr2b
{
    public static readonly string[] Columns = ["Supplier GSTIN", "Invoice number", "Invoice date", "Taxable value", "IGST", "CGST", "SGST"];

    private record Line(string Gstin, string Number, decimal Tax);

    private static string Key(string gstin, string number) =>
        gstin.Trim().ToUpperInvariant() + "|" + new string(number.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray()).TrimStart('0');

    /// <summary>The GSTR-2B as downloaded from the portal: the JSON file, or the zip that holds it.</summary>
    public static (string? Error, string? Report) MatchFile(Database db, string path, Period period)
    {
        try
        {
            string text;
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
                if (entry is null) return ("The zip file holds no JSON file.", null);
                if (entry.Length > 100_000_000) return ("The file is too large.", null);
                using var reader = new StreamReader(entry.Open());
                text = reader.ReadToEnd();
            }
            else
            {
                if (new FileInfo(path).Length > 100_000_000) return ("The file is too large.", null);
                text = File.ReadAllText(path);
            }
            return path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Match(db, text, period) : MatchJson(db, text, period);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return (e.Message, null); }
    }

    private static JsonElement? Find(JsonElement node, string name)
    {
        if (node.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in node.EnumerateObject())
        {
            if (property.Name == name) return property.Value;
            if (Find(property.Value, name) is { } found) return found;
        }
        return null;
    }

    private static string Text(JsonElement node, params string[] names) =>
        names.Select(n => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null)
            .FirstOrDefault(v => v != null) ?? "";

    private static decimal Number(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : 0;

    private static IEnumerable<JsonElement> Items(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    /// <summary>Tax of a document, given on itself or line by line.</summary>
    private static decimal TaxOf(JsonElement document)
    {
        var lines = Items(document, "items").ToList();
        return (lines.Count > 0 ? lines : [document]).Sum(x => Number(x, "igst") + Number(x, "cgst") + Number(x, "sgst"));
    }

    public static (string? Error, string? Report) MatchJson(Database db, string json, Period period)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (Find(doc.RootElement, "docdata") is not { ValueKind: JsonValueKind.Object } data)
                return ("This is not a GSTR-2B JSON file from the portal.", null);
            var portal = new List<Line>();
            var notes = new List<string>();
            foreach (var section in new[] { "b2b", "b2ba" })
                foreach (var supplier in Items(data, section))
                    foreach (var inv in Items(supplier, "inv"))
                    {
                        portal.Add(new Line(Text(supplier, "ctin"), Text(inv, "inum"), TaxOf(inv)));
                        if (Text(inv, "itcavl") == "N") notes.Add($"{Text(supplier, "ctin")} invoice {Text(inv, "inum")}: the portal says credit is not available.");
                    }
            foreach (var section in new[] { "cdnr", "cdnra" })
                foreach (var supplier in Items(data, section))
                    foreach (var note in Items(supplier, "nt"))
                        notes.Add($"{Text(supplier, "ctin")} {(Text(note, "typ") == "D" ? "debit" : "credit")} note {Text(note, "ntnum", "nt_num")}: GST {Money.Rs(TaxOf(note))}. Adjust it by hand.");
            return Compare(db, portal, notes, period);
        }
        catch (JsonException) { return ("The file is not readable JSON.", null); }
    }

    public static (string? Error, string? Report) Match(Database db, string csv, Period period)
    {
        var rows
 = Csv.Parse(csv);
        if (rows.Count == 0) return ("The file is empty.", null);
        var head = rows[0].Select(h => h.Trim()).ToList();
        var at = Columns.Select(c => head.FindIndex(h => h.Equals(c, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (at[0] < 0 || at[1] < 0 || at[4] < 0 || at[5] < 0 || at[6] < 0)
            return ("The first row must name these columns: " + string.Join(", ", Columns) + ".", null);
        var portal = new List<Line>();
        for (var i = 1; i < rows.Count; i++)
        {
            string Get(int column) => at[column] >= 0 && at[column] < rows[i].Length ? rows[i][at[column]].Trim() : "";
            if (rows[i].All(string.IsNullOrWhiteSpace)) continue;
            decimal tax = 0;
            for (var c = 4; c <= 6; c++)
            {
                if (Get(c).Length == 0) continue;
                if (!Csv.TryMoney(Get(c), out var value, out _)) return ($"Row {i + 1}: \"{Get(c)}\" is not an amount.", null);
                tax += value ?? 0;
            }
            portal.Add(new Line(Get(0), Get(1), tax));
        }

        return Compare(db, portal, [], period);
    }

    private static (string? Error, string? Report) Compare(Database db, List<Line> portal, List<string> notes, Period period)
    {
        var books = GstReturns.Credits(db, period).Where(c => !c.ReverseCharge && !c.Blocked)
            .GroupBy(c => Key(c.Gstin, c.Number)).ToDictionary(g => g.Key, g => (First: g.First(), Tax: g.Sum(c => c.Tax.Total)));
        var theirs = portal.GroupBy(l => Key(l.Gstin, l.Number)).ToDictionary(g => g.Key, g => (First: g.First(), Tax: g.Sum(l => l.Tax)));

        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# GSTR-2B match");
        sb.AppendLine("^ " + period.Label);
        void Section(string title, IEnumerable<(string Gstin, string Number, decimal? Books, decimal? Portal)> list)
        {
            var found = list.ToList();
            sb.AppendLine($"## {title} ({found.Count})");
            if (found.Count == 0) { sb.AppendLine("None."); return; }
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 4,3,3,3");
            sb.AppendLine("|! Supplier GSTIN | Invoice | Tax in books (₹) | Tax in GSTR-2B (₹) |");
            foreach (var x in found)
                sb.AppendLine($"| {Clean(x.Gstin)} | {Clean(x.Number)} | {(x.Books is { } b ? Money.Format(b) : "-")} | {(x.Portal is { } t ? Money.Format(t) : "-")} |");
        }
        static string Clean(string s) => s.Length == 0 ? "MISSING" : s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
        var both = books.Keys.Intersect(theirs.Keys).ToList();
        Section("In the books, not in GSTR-2B: do not claim yet", books.Where(x => !theirs.ContainsKey(x.Key))
            .Select(x => (x.Value.First.Gstin, x.Value.First.Number, (decimal?)x.Value.Tax, (decimal?)null)));
        Section("Amounts differ", both.Where(k => Math.Abs(books[k].Tax - theirs[k].Tax) > 1)
            .Select(k => (books[k].First.Gstin, books[k].First.Number, (decimal?)books[k].Tax, (decimal?)theirs[k].Tax)));
        Section("In GSTR-2B, not in the books", theirs.Where(x => !books.ContainsKey(x.Key))
            .Select(x => (x.Value.First.Gstin, x.Value.First.Number, (decimal?)null, (decimal?)x.Value.Tax)));
        Section("Matched", both.Where(k => Math.Abs(books[k].Tax - theirs[k].Tax) <= 1)
            .Select(k => (books[k].First.Gstin, books[k].First.Number, (decimal?)books[k].Tax, (decimal?)theirs[k].Tax)));
        if (notes.Count > 0)
        {
            sb.AppendLine($"## To look at ({notes.Count})");
            foreach (var note in notes) sb.AppendLine(Clean(note));
        }
        return (null, sb.ToString());
    }
}
