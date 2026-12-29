using System.Globalization;
using ExcelDataReader;

namespace ArBS.Core;

/// <summary>The rows of a CSV or Excel file (.csv, .xlsx, .xls). Only the first sheet is read.</summary>
public static class Spreadsheet
{
    private const int MostRows = 20000;

    public static (List<string[]> Rows, string? Error) Read(string path)
    {
        try
        {
            // Excel keeps an open workbook locked for writing, so share that.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > 20_000_000) return ([], "The file is over 20 MB. A list of clients is far smaller.");
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".xlsx" or ".xls"))
            {
                using var text = new StreamReader(stream);
                var lines = Csv.Parse(text.ReadToEnd());
                return lines.Count > MostRows ? ([], "The file has too many rows.") : (lines, null);
            }
            // The old .xls format names its text encoding by Windows code page.
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            using var reader = ExcelReaderFactory.CreateReader(stream);
            var rows = new List<string[]>();
            while (reader.Read())
            {
                var row = new string[reader.FieldCount];
                for (var i = 0; i < row.Length; i++) row[i] = Cell(reader.GetValue(i));
                if (row.Any(c => c.Length > 0)) rows.Add(row);
                if (rows.Count > MostRows) return ([], "The file has too many rows.");
            }
            return (rows, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ([], ex.Message); }
        // A damaged or password protected workbook can fail in many ways inside the reader.
        catch (Exception) { return ([], "This file could not be read as a spreadsheet. If it has a password, save a copy without one."); }
    }

    private static string Cell(object? value) => value switch
    {
        null => "",
        // Phone numbers and PIN codes are stored as numbers; they must not turn into 9.8E+09.
        double number => number.ToString("0.##########", CultureInfo.InvariantCulture),
        DateTime date => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "",
    };
}

public record ClientImport(List<Client> Clients, List<string> Skipped, List<string> Errors);

/// <summary>Clients from a spreadsheet, one row each.</summary>
public static class Clients
{
    public static readonly string[] Columns =
        ["Name", "Type of income", "HSN/SAC", "Contact person", "Address", "Town", "PIN code", "State", "Country", "Phone", "Email", "PAN", "GSTIN", "TAN"];

    /// <summary>The format to fill in, with one example row.</summary>
    public static IEnumerable<string[]> Template() =>
    [
        Columns,
        ["Example Client (delete this row)", "Professional fees", "", "A. Person", "12 Example Road", "Hosapete", "583201", "Karnataka", "", "9000000000", "client@example.com", "", "", ""],
    ];

    /// <summary>Nothing is added until <see cref="Apply"/>; any error rejects the whole file.</summary>
    public static ClientImport Read(Database db, List<string[]> rows)
    {
        var result = new ClientImport([], [], []);
        if (rows.Count < 2) { result.Errors.Add("The file has no clients."); return result; }
        var head = rows[0].Select(h => h.Replace("*", "").Trim().ToLowerInvariant()).ToList();
        if (!head.Contains("name")) { result.Errors.Add("The first row must name the columns, and one must be \"Name\"."); return result; }

        for (var n = 1; n < rows.Count; n++)
        {
            var row = rows[n];
            string Get(string column)
            {
                var i = head.IndexOf(column.ToLowerInvariant());
                return i >= 0 && i < row.Length ? row[i].Trim() : "";
            }
            var at = $"Row {n + 1}";
            var name = Get("Name");
            if (name.StartsWith("Example Client (delete", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.Length == 0) { result.Errors.Add($"{at}: the name is missing."); continue; }
            if (db.Clients.Concat(result.Clients).Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { result.Skipped.Add(name); continue; }

            var gstin = Get("GSTIN").ToUpperInvariant();
            var state = Get("State");
            // The State may be its name or its GST code; failing both, the GSTIN or the practice's own.
            var code = state.Length == 0
                ? gstin.Length >= 2 && States.All.Any(s => s.Code == gstin[..2]) ? gstin[..2] : db.Practice.StateCode
                : States.All.FirstOrDefault(s => s.Code == state.PadLeft(2, '0') || s.Name.Equals(state, StringComparison.OrdinalIgnoreCase)).Code;
            if (code is null) { result.Errors.Add($"{at}: \"{state}\" is not a State. Write its name, such as Karnataka, or its GST code, such as 29."); continue; }
            if (Compliance.CheckGstin(gstin, code) is { } wrong) { result.Errors.Add($"{at}: {wrong}"); continue; }

            var type = Get("Type of income");
            var kind = Array.FindIndex(Income.KindNames, k => k.Equals(type, StringComparison.OrdinalIgnoreCase));
            if (kind < 0 && type.Length > 0 && !type.Equals(Income.Professional, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add($"{at}: \"{type}\" is not a type of income. Use {Income.Professional}, {string.Join(", ", Income.KindNames)}.");
                continue;
            }
            var sac = Get("HSN/SAC");
            if (sac.Length > 0 && !(sac.Length is >= 4 and <= 8 && sac.All(char.IsAsciiDigit)))
            {
                result.Errors.Add($"{at}: the HSN/SAC code is 4 to 8 digits.");
                continue;
            }

            result.Clients.Add(new Client
            {
                IncomeType = kind < 0 ? null : (IncomeKind)kind, Sac = sac,
                Name = name, ContactPerson = Get("Contact person"), Address = Get("Address"), City = Get("Town"), Pin = Get("PIN code"),
                StateCode = code, Country = Get("Country"), Phone = Get("Phone"), Email = Get("Email"),
                Pan = Get("PAN").ToUpperInvariant(), Gstin = gstin, Tan = Get("TAN").ToUpperInvariant(),
            });
        }
        return result;
    }

    public static void Apply(Database db, ClientImport import)
    {
        if (import.Errors.Count == 0) db.Clients.AddRange(import.Clients);
    }
}
