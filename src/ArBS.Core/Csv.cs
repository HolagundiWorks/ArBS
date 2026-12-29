using System.Globalization;
using System.Text;

namespace ArBS.Core;

public static class Csv
{
    /// <summary>Reads comma separated text with quoted cells, which may hold commas and line breaks.</summary>
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        void EndCell()
        {
            var s = cell.ToString().Trim();
            // Undo the apostrophe that stops a spreadsheet reading a value as a formula.
            if (s.Length > 1 && s[0] == '\'' && "=+-@".Contains(s[1])) s = s[1..];
            row.Add(s);
            cell.Clear();
        }
        void EndRow()
        {
            EndCell();
            if (row.Any(c => c.Length > 0)) rows.Add([.. row]);
            row.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r' && c != '\uFEFF') cell.Append(c);
        }
        EndRow();
        return rows;
    }

    private static readonly string[] DateFormats =
        ["d-M-yyyy", "d/M/yyyy", "d.M.yyyy", "d-M-yy", "d/M/yy", "yyyy-M-d", "d-MMM-yyyy", "d-MMM-yy", "d MMM yyyy", "d MMM yy", "d-MMMM-yyyy"];

    public static bool TryDate(string s, out DateTime date)
    {
        s = s.Trim();
        // Some exports append a time.
        var colon = s.IndexOf(':');
        if (colon > 0) s = s[..s.LastIndexOf(' ', colon)].Trim();
        return DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>A figure as banks and spreadsheets write it. Blank or a dash is null.</summary>
    public static bool TryMoney(string s, out decimal? value, out string suffix)
    {
        value = null;
        suffix = "";
        s = s.Replace(",", "").Replace("₹", "").Replace("INR", "").Trim();
        foreach (var end in new[] { "cr", "dr" })
            if (s.TrimEnd('.', ')').EndsWith(end, StringComparison.OrdinalIgnoreCase))
            {
                suffix = end;
                s = s.TrimEnd('.', ')')[..^2].TrimEnd(' ', '(');
            }
        if (s is "" or "-") return true;
        if (s.StartsWith('(') && s.EndsWith(')')) s = "-" + s[1..^1];
        if (!decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return false;
        // A bigger figure is a damaged file, and adding such figures up would overflow.
        if (Math.Abs(v) > Billing.MaxAmount) return false;
        value = v;
        return true;
    }
}

public record BillImport(List<Invoice> Invoices, List<Client> NewClients, List<Receipt> Receipts, List<string> Skipped, List<string> Errors);

/// <summary>Bills as CSV, one row for each line of a bill. The export can be imported again.</summary>
public static class Bills
{
    public static readonly string[] Columns =
    [
        "Number", "Date", "Client", "Client GSTIN", "Project", "Income source", "Type of income", "GST status", "Supply", "Place of supply", "SAC",
        "Description", "Amount", "Pure agent", "Stage key", "GST rate", "CGST", "SGST", "IGST", "Round off", "Total",
        "Status", "Received", "TDS", "Received on", "Notes",
    ];

    public static IEnumerable<string[]> Export(Database db)
    {
        yield return Columns;
        static string N(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        foreach (var i in db.Invoices.OrderBy(i => i.Date).ThenBy(i => i.Number))
        {
            var client = db.Client(i.ClientId);
            var paid = db.Receipts.Where(r => r.InvoiceId == i.Id).ToList();
            foreach (var l in i.Lines)
                yield return
                [
                    i.Number, i.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), client?.Name ?? "", client?.Gstin ?? "",
                    db.Project(i.ProjectId)?.Title ?? "", db.Source(i.IncomeSourceId)?.Name ?? "", Income.TypeOf(db, i), i.GstMode.ToString(), i.Supply.ToString(),
                    i.PlaceOfSupply, i.Sac, l.Description, N(l.Amount), l.PureAgent ? "Yes" : "", l.StageKey ?? "", N(i.GstRate),
                    N(i.Cgst), N(i.Sgst), N(i.Igst), N(i.RoundOff), N(i.Total), i.Status.ToString(),
                    N(paid.Sum(r => r.Amount)), N(paid.Sum(r => r.Tds)),
                    paid.Count == 0 ? "" : paid.Max(r => r.Date).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture), i.Notes,
                ];
        }
    }

    /// <summary>A file to fill in, with one example row.</summary>
    public static IEnumerable<string[]> Template() =>
    [
        ["Number", "Date", "Client", "Description", "Amount", "CGST", "SGST", "IGST", "Total", "Received", "TDS", "Received on"],
        ["OLD/001", "15-04-2026", "Example Client", "Professional fee", "10000", "0", "0", "0", "10000", "9000", "1000", "30-04-2026"],
    ];

    /// <summary>
    /// Reads bills raised earlier. Numbers and tax are taken as they are in the file, not worked
    /// out afresh. Nothing is added until <see cref="Apply"/>; any error rejects the whole file.
    /// </summary>
    public static BillImport Read(Database db, string text)
    {
        var result = new BillImport([], [], [], [], []);
        var rows = Csv.Parse(text);
        if (rows.Count < 2) { result.Errors.Add("The file has no bills."); return result; }
        var head = rows[0].Select(h => h.ToLowerInvariant()).ToList();
        foreach (var need in new[] { "Number", "Date", "Client", "Description", "Amount" })
            if (!head.Contains(need.ToLowerInvariant())) result.Errors.Add($"The column \"{need}\" is missing.");
        if (result.Errors.Count > 0) return result;

        string Get(string[] row, string name)
        {
            var i = head.IndexOf(name.ToLowerInvariant());
            return i >= 0 && i < row.Length ? row[i] : "";
        }

        foreach (var group in rows.Skip(1).Select((row, i) => (row, Line: i + 2)).GroupBy(x => Get(x.row, "Number").ToUpperInvariant()))
        {
            var first = group.First().row;
            var at = $"Row {group.First().Line}";
            var number = Get(first, "Number");
            if (number.Length is 0 or > 30) { result.Errors.Add($"{at}: the bill number is missing or too long."); continue; }
            if (db.Invoices.Any(i => i.Number.Equals(number, StringComparison.OrdinalIgnoreCase))) { result.Skipped.Add(number); continue; }
            if (!Csv.TryDate(Get(first, "Date"), out var date)) { result.Errors.Add($"{at}: write the date as 15-04-2026."); continue; }
            var name = Get(first, "Client");
            if (name.Length == 0) { result.Errors.Add($"{at}: the client is missing."); continue; }

            var bad = false;
            decimal Money_(string[] row, string column)
            {
                if (Csv.TryMoney(Get(row, column), out var v, out _)) return v ?? 0;
                result.Errors.Add($"{at}: \"{column}\" is not a number.");
                bad = true;
                return 0;
            }
            T Choice<T>(string column, T fallback) where T : struct, Enum
            {
                var value = Get(first, column);
                if (value.Length == 0) return fallback;
                if (Enum.TryParse<T>(value, true, out var v) && Enum.IsDefined(v)) return v;
                result.Errors.Add($"{at}: \"{value}\" is not a valid {column.ToLowerInvariant()}.");
                bad = true;
                return fallback;
            }

            var lines = group.Select(x => new InvoiceLine
            {
                Description = Get(x.row, "Description"), Amount = Money_(x.row, "Amount"),
                PureAgent = Get(x.row, "Pure agent").Equals("yes", StringComparison.OrdinalIgnoreCase),
                StageKey = Get(x.row, "Stage key") is { Length: > 0 } key ? key : null,
            }).ToList();
            if (lines.Any(l => l.Amount <= 0 || l.Description.Length == 0))
            {
                result.Errors.Add($"{at}: every line of {number} needs a description and an amount above zero.");
                continue;
            }

            if (date.Date > DateTime.Today) { result.Errors.Add($"{at}: {number} is dated in the future."); continue; }
            if (Get(first, "Client GSTIN") is { Length: > 0 } g && !Compliance.IsGstin(g)) { result.Errors.Add($"{at}: \"{g}\" is not a GSTIN."); continue; }

            var client = db.Clients.Concat(result.NewClients).FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (client is null)
            {
                client = new Client { Name = name, Gstin = Get(first, "Client GSTIN"), StateCode = db.Practice.StateCode };
                result.NewClients.Add(client);
            }
            var inv = new Invoice
            {
                Number = number, Date = date, ClientId = client.Id, Lines = lines, Notes = Get(first, "Notes"), Sac = Get(first, "SAC"),
                ProjectId = db.Projects.FirstOrDefault(p => p.ClientId == client.Id && p.Title.Equals(Get(first, "Project"), StringComparison.OrdinalIgnoreCase))?.Id,
                IncomeSourceId = db.Sources.FirstOrDefault(s => s.Name.Equals(Get(first, "Income source"), StringComparison.OrdinalIgnoreCase))?.Id,
                Kind = Array.FindIndex(Income.KindNames, k => k.Equals(Get(first, "Type of income"), StringComparison.OrdinalIgnoreCase)) is var at_ and >= 0 ? (IncomeKind)at_ : null,
                GstMode = Choice("GST status", db.Practice.GstMode),
                Supply = Choice("Supply", Supply.Taxable),
                Status = Choice("Status", InvoiceStatus.Issued),
                PlaceOfSupply = Get(first, "Place of supply") is { Length: > 0 } pos ? pos.PadLeft(2, '0') : db.Practice.StateCode,
                Taxable = lines.Where(l => !l.PureAgent).Sum(l => l.Amount),
                NonTaxable = lines.Where(l => l.PureAgent).Sum(l => l.Amount),
                Cgst = Money_(first, "CGST"), Sgst = Money_(first, "SGST"), Igst = Money_(first, "IGST"),
                RoundOff = Money_(first, "Round off"), GstRate = Money_(first, "GST rate"), Total = Money_(first, "Total"),
            };
            var gross = inv.Taxable + inv.NonTaxable + inv.Cgst + inv.Sgst + inv.Igst;
            if (inv.Total == 0) inv.Total = gross + inv.RoundOff;
            if (inv.RoundOff == 0) inv.RoundOff = inv.Total - gross;
            if (Math.Abs(inv.Total - gross - inv.RoundOff) > 0.01m || Math.Abs(inv.RoundOff) > 1)
            {
                result.Errors.Add($"{at}: the total of {number} does not equal its lines plus tax.");
                continue;
            }
            if (inv.GstMode != GstMode.Regular && inv.Cgst + inv.Sgst + inv.Igst != 0)
            {
                result.Errors.Add($"{at}: {number} carries GST but is not a regular GST bill. Put Regular under GST status.");
                continue;
            }
            if (inv.GstRate == 0 && inv.Taxable > 0) inv.GstRate = Math.Round((inv.Cgst + inv.Sgst + inv.Igst) * 100 / inv.Taxable, 0);

            var received = Money_(first, "Received");
            var tds = Money_(first, "TDS");
            var paidOn = date;
            if (Get(first, "Received on") is { Length: > 0 } on && !Csv.TryDate(on, out paidOn))
            {
                result.Errors.Add($"{at}: write \"Received on\" as 30-04-2026.");
                continue;
            }
            if (received < 0 || tds < 0 || received + tds > inv.Total)
            {
                result.Errors.Add($"{at}: received and TDS of {number} are more than its total.");
                continue;
            }
            if (bad) continue;
            result.Invoices.Add(inv);
            if (received + tds > 0 && inv.Status == InvoiceStatus.Issued)
                result.Receipts.Add(new Receipt { InvoiceId = inv.Id, Date = paidOn, Amount = received, Tds = tds, Reference = "Imported" });
        }
        return result;
    }

    public static void Apply(Database db, BillImport import)
    {
        if (import.Errors.Count > 0) return;
        db.Clients.AddRange(import.NewClients);
        db.Invoices.AddRange(import.Invoices);
        db.Receipts.AddRange(import.Receipts);
    }
}
