using System.Text;

namespace ArBS.Core;

/// <summary>What the annual tax statement (Form 26AS, or Form 168 from tax year 2026-27) shows for one party.</summary>
public class TdsCredit : Entity
{
    public string PartyKey { get; set; } = "";
    public int Year { get; set; }
    public decimal Amount { get; set; }
    public DateTime CheckedOn { get; set; } = DateTime.Today;
}

public record TdsEntry(string PartyKey, DateTime Date, string Nature, string Reference, decimal Value, decimal Tds);

public record TdsParty(string PartyKey, string Name, string Pan, string Tan, string Nature,
    decimal Q1, decimal Q2, decimal Q3, decimal Q4, decimal Books, decimal? Statement)
{
    public decimal? Difference => Statement is { } s ? s - Books : null;
    public string Status => Statement is null ? "Not checked"
        : Math.Abs(Difference!.Value) <= 1 ? "Matched"
        : Difference < 0 ? "Short in 26AS" : "More in 26AS than books";
}

/// <summary>TDS deducted from us, to be claimed against income tax.</summary>
public static class TdsReport
{
    private static string Nature(IncomeKind? kind) => kind switch
    {
        null => "Professional fee (old s.194J; s.393 from 2026-27)",
        IncomeKind.ResidentialRent or IncomeKind.CommercialRent => "Rent (194-I / 194-IB)",
        IncomeKind.Commission => "Commission (194H)",
        IncomeKind.Interest => "Interest (194A)",
        _ => "Other",
    };

    private static string Key(Database db, string? clientId, IncomeSource? source) =>
        db.Client(clientId) is { } c ? c.Id : "source:" + source?.Id;

    /// <summary>One entry for each payment that bore TDS, by the date it was received.</summary>
    public static List<TdsEntry> Entries(Database db, int fy)
    {
        var list = new List<TdsEntry>();
        foreach (var r in db.Receipts.Where(r => r.Tds > 0 && Billing.FinancialYear(r.Date) == fy))
        {
            if (db.Invoice(r.InvoiceId) is not { } inv) continue;
            var source = db.Source(inv.IncomeSourceId);
            // 26AS shows the value on which tax was deducted, which leaves out GST.
            var share = inv.Total == 0 ? 1 : (inv.Taxable + inv.NonTaxable) / inv.Total;
            list.Add(new TdsEntry(Key(db, inv.ClientId, source), r.Date, Nature(Income.KindOf(db, inv)), inv.Number, Money.Round((r.Amount + r.Tds + r.GstTds) * share), r.Tds));
        }
        foreach (var e in db.Incomes.Where(e => e.Tds > 0 && Billing.FinancialYear(e.Date) == fy))
        {
            var source = db.Source(e.SourceId);
            list.Add(new TdsEntry(Key(db, source?.ClientId, source), e.Date, Nature(source?.Kind), source?.Name ?? "", e.Amount, e.Tds));
        }
        return list.OrderBy(x => x.Date).ToList();
    }

    public static List<TdsParty> Parties(Database db, int fy)
    {
        var entries = Entries(db, fy).GroupBy(e => e.PartyKey).ToDictionary(g => g.Key, g => g.ToList());
        // A party entered from 26AS but missing from the books must still show.
        var keys = entries.Keys.Union(db.TdsCredits.Where(c => c.Year == fy).Select(c => c.PartyKey));
        return keys.Select(key =>
        {
            var list = entries.GetValueOrDefault(key) ?? [];
            var client = db.Client(key);
            var name = client?.Name ?? db.Source(key.Replace("source:", ""))?.Name ?? "(removed)";
            decimal Quarter(int q) => list.Where(e => (e.Date.Month + 8) % 12 / 3 == q).Sum(e => e.Tds);
            return new TdsParty(key, name, client?.Pan ?? "", client?.Tan ?? "",
                string.Join(", ", list.Select(e => e.Nature).Distinct()),
                Quarter(0), Quarter(1), Quarter(2), Quarter(3), list.Sum(e => e.Tds),
                db.TdsCredits.FirstOrDefault(c => c.PartyKey == key && c.Year == fy)?.Amount);
        }).OrderBy(p => p.Name).ToList();
    }

    public static void SetStatement(Database db, string partyKey, int fy, decimal? amount)
    {
        db.TdsCredits.RemoveAll(c => c.PartyKey == partyKey && c.Year == fy);
        if (amount is { } a) db.TdsCredits.Add(new TdsCredit { PartyKey = partyKey, Year = fy, Amount = a });
    }

    public static string Report(Database db, int fy)
    {
        db = Printable.Of(db);
        var parties = Parties(db, fy);
        var entries = Entries(db, fy);
        var sb = new StringBuilder();
        string Cell(string s) => s.Replace("|", "/").Replace("\n", " ");
        string M(decimal v) => Money.Format(v);
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# TDS receivable, party-wise");
        sb.AppendLine($"^ {db.Practice.Name} · PAN {db.Practice.Pan} · Financial year {Billing.FyLabel(fy)}");
        sb.AppendLine("## Match with Form 26AS / Form 168");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 5,3,3,3,3,3");
        sb.AppendLine("|! Party and TAN | TDS in books (₹) | In 26AS (₹) | Difference (₹) | Status | Nature |");
        foreach (var p in parties)
            sb.AppendLine($"| {Cell(p.Name)}{(p.Tan.Length > 0 ? ", " + p.Tan : ", TAN not entered")} | {M(p.Books)} | " +
                          $"{(p.Statement is { } s ? M(s) : "-")} | {(p.Difference is { } d ? M(d) : "-")} | {p.Status} | {p.Nature} |");
        sb.AppendLine($"|! Total | {M(parties.Sum(p => p.Books))} | {M(parties.Sum(p => p.Statement ?? 0))} | | | |");
        foreach (var p in parties.Where(p => p.Books > 0))
        {
            sb.AppendLine();
            sb.AppendLine($"## {Cell(p.Name)}{(p.Pan.Length > 0 ? ", PAN " + p.Pan : "")}");
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 3,4,5,3,3");
            sb.AppendLine("|! Date received | Bill / source | Nature | Value (₹) | TDS (₹) |");
            foreach (var e in entries.Where(e => e.PartyKey == p.PartyKey))
                sb.AppendLine($"| {e.Date:dd-MM-yyyy} | {Cell(e.Reference)} | {e.Nature} | {M(e.Value)} | {M(e.Tds)} |");
        }
        sb.AppendLine();
        sb.AppendLine("26AS dates TDS by when the party credited or paid it, which can differ from the date received here, especially around 31 March.");
        return sb.ToString();
    }
}
