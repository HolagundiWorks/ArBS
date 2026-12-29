using System.Text;

namespace ArBS.Core;

public enum IncomeKind { ResidentialRent, CommercialRent, Commission, Interest, Other }
public enum GstTreatment { Automatic, ForwardCharge, ReverseCharge, Exempt }
public enum Supply { Taxable, ReverseCharge, Exempt, ZeroRated }

/// <summary>A property let out, a commission arrangement, a deposit: income other than professional fees.</summary>
public class IncomeSource : Entity
{
    public IncomeKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The tenant or payer, from the client list. Needed only to raise a bill.</summary>
    public string ClientId { get; set; } = "";
    public string Address { get; set; } = "";
    public string StateCode { get; set; } = "29";
    public string Sac { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal TdsPercent { get; set; }
    public GstTreatment Treatment { get; set; }
    public bool RaiseBill { get; set; }
}

/// <summary>Income received or due for which no bill is raised.</summary>
public class IncomeEntry : Entity
{
    public string SourceId { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today;
    /// <summary>Value before TDS.</summary>
    public decimal Amount { get; set; }
    public decimal Tds { get; set; }
    public string Mode { get; set; } = "Bank transfer";
    public string Reference { get; set; } = "";
    public Supply Supply { get; set; }
    public string Sac { get; set; } = "";
    public string Voucher { get; set; } = "";
    public GstMode? GstStatus { get; set; }
    public decimal Net => Amount - Tds;
}

public static class Tds
{
    public static readonly decimal[] Rates = [0m, 0.1m, 1m, 2m, 5m, 10m];

    public static decimal On(decimal value, decimal percent) =>
        Math.Round(value * percent / 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>TDS still to be deducted on a bill, after what earlier payments of it already bore.</summary>
    public static decimal Remaining(Database db, Invoice inv, decimal percent) =>
        Math.Max(0, On(inv.Taxable, percent) - db.Receipts.Where(r => r.InvoiceId == inv.Id).Sum(r => r.Tds));

    /// <summary>The value before TDS, when only the amount that reached the bank is known.</summary>
    public static (decimal Value, decimal Deducted) FromNet(decimal net, decimal percent)
    {
        if (percent <= 0 || percent >= 100) return (net, 0);
        var value = Math.Round(net * 100m / (100m - percent), 0, MidpointRounding.AwayFromZero);
        return (value, value - net);
    }
}

public record IncomeRow(DateTime Date, string Head, string Source, string Party, string Sac, string Bill,
    Supply Supply, decimal Value, decimal Gst, decimal RcmGst, decimal Tds, decimal Received);

public static class Income
{
    public static readonly string[] KindNames = ["Residential house rent", "Commercial rent", "Commission", "Interest", "Other income"];

    public static string Name(IncomeKind kind) => KindNames[(int)kind];

    /// <summary>What kind of income a bill is for.</summary>
    public static string TypeOf(Database db, Invoice bill) => TypeName(KindOf(db, bill));

    /// <summary>The bill's income source says; failing that, what was taken from the client. Null is professional fees.</summary>
    public static IncomeKind? KindOf(Database db, Invoice bill) => db.Source(bill.IncomeSourceId)?.Kind ?? bill.Kind;

    public static string TypeName(IncomeKind? kind) => kind is { } k ? Name(k) : Professional;

    public const string Professional = "Professional fees";

    /// <summary>The usual HSN/SAC code of a type of income.</summary>
    public static string CodeFor(Database db, IncomeKind? kind) =>
        kind is { } k && DefaultSac(k) is { Length: > 0 } code ? code : db.Practice.Sac;

    /// <summary>Services carry SAC codes (chapter 99), which stand where goods carry HSN.</summary>
    public static string DefaultSac(IncomeKind kind) => kind switch
    {
        IncomeKind.ResidentialRent => "997211",
        IncomeKind.CommercialRent => "997212",
        IncomeKind.Commission => "997222",
        IncomeKind.Interest => "997113",
        _ => "",
    };

    public static decimal DefaultTds(IncomeKind kind) => kind switch
    {
        IncomeKind.ResidentialRent or IncomeKind.CommercialRent or IncomeKind.Interest => 10m,
        IncomeKind.Commission => 2m,
        _ => 0m,
    };

    public static Supply SupplyOf(Database db, IncomeSource s)
    {
        if (s.Treatment == GstTreatment.ForwardCharge) return Supply.Taxable;
        if (s.Treatment == GstTreatment.ReverseCharge) return Supply.ReverseCharge;
        if (s.Treatment == GstTreatment.Exempt) return Supply.Exempt;
        var payerRegistered = db.Client(s.ClientId)?.Gstin.Length > 0;
        return s.Kind switch
        {
            IncomeKind.ResidentialRent => payerRegistered ? Supply.ReverseCharge : Supply.Exempt,
            IncomeKind.CommercialRent => db.Practice.GstMode == GstMode.Unregistered && payerRegistered
                ? Supply.ReverseCharge : Supply.Taxable,
            IncomeKind.Interest => Supply.Exempt,
            _ => Supply.Taxable,
        };
    }

    /// <summary>A registered practice must issue a tax invoice for a taxable supply.</summary>
    public static bool NeedsBill(Database db, IncomeSource s) => db.Practice.GstMode == GstMode.Regular && SupplyOf(db, s) == Supply.Taxable;

    public static bool AlreadyEntered(Database db, string sourceId, DateTime date) =>
        db.Invoices.Any(i => i.IncomeSourceId == sourceId && i.Status == InvoiceStatus.Issued && i.Date.Year == date.Year && i.Date.Month == date.Month)
        || db.Incomes.Any(e => e.SourceId == sourceId && e.Date.Year == date.Year && e.Date.Month == date.Month);

    public static (string? Error, Invoice? Invoice) Bill(Database db, IncomeSource s, DateTime date, decimal amount, string description)
    {
        if (db.Client(s.ClientId) is null) return ("Choose the tenant or payer on this source before raising a bill.", null);
        var inv = new Invoice
        {
            Date = date, ClientId = s.ClientId, IncomeSourceId = s.Id, Supply = SupplyOf(db, s), Sac = s.Sac,
            Lines = [new InvoiceLine { Description = description, Amount = amount }],
        };
        var error = Billing.Issue(db, inv);
        return error is null ? (null, inv) : (error, null);
    }

    public static IncomeEntry Record(Database db, IncomeSource s, DateTime date, decimal value, decimal tds, string mode, string reference)
    {
        var entry = new IncomeEntry
        {
            SourceId = s.Id, Date = date, Amount = value, Tds = tds, Mode = mode, Reference = reference,
            Supply = SupplyOf(db, s), Sac = s.Sac,
        };
        db.Incomes.Add(entry);
        return entry;
    }

    /// <summary>Every item of income in the year, fees and other sources alike, by the date billed or recorded.</summary>
    public static List<IncomeRow> Rows(Database db, int fy)
    {
        var rows = new List<IncomeRow>();
        foreach (var i in db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && Billing.FinancialYear(i.Date) == fy))
        {
            var source = db.Source(i.IncomeSourceId);
            var receipts = db.Receipts.Where(r => r.InvoiceId == i.Id).ToList();
            rows.Add(new IncomeRow(i.Date, TypeOf(db, i),
                source?.Name ?? db.Project(i.ProjectId)?.Title ?? "", db.Client(i.ClientId)?.Name ?? "",
                i.Sac.Length > 0 ? i.Sac : db.Practice.Sac, i.Number, i.Supply, i.Taxable + i.NonTaxable,
                i.Cgst + i.Sgst + i.Igst, i.RcmTax, receipts.Sum(r => r.Tds), receipts.Sum(r => r.Amount)));
        }
        foreach (var e in db.Incomes.Where(e => Billing.FinancialYear(e.Date) == fy))
        {
            var source = db.Source(e.SourceId);
            var rcm = e.Supply == Supply.ReverseCharge ? Money.Round(e.Amount * db.Practice.GstRate / 100m) : 0;
            rows.Add(new IncomeRow(e.Date, source is null ? Name(IncomeKind.Other) : Name(source.Kind), source?.Name ?? "",
                db.Client(source?.ClientId)?.Name ?? "", e.Sac, "-", e.Supply, e.Amount, 0, rcm, e.Tds, e.Net));
        }
        return rows.OrderBy(r => r.Date).ToList();
    }

    public static string SupplyName(Supply s) => s switch
    {
        Supply.ReverseCharge => "Reverse charge",
        Supply.Exempt => "Exempt",
        _ => "Taxable",
    };

    public static string Statement(Database db, int fy)
    {
        db = Printable.Of(db);
        var rows = Rows(db, fy);
        var sb = new StringBuilder();
        string Cell(string s) => s.Replace("|", "/").Replace("\n", " ");
        string M(decimal v) => Money.Format(v);
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Income statement");
        sb.AppendLine($"^ {db.Practice.Name} · Financial year {Billing.FyLabel(fy)}");
        sb.AppendLine("## Summary by source of income");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 5,3,3,3,3,3");
        sb.AppendLine("|! Source | Value (₹) | GST charged (₹) | GST by payer (₹) | TDS (₹) | Received (₹) |");
        foreach (var g in rows.GroupBy(r => r.Head))
            sb.AppendLine($"| {g.Key} | {M(g.Sum(r => r.Value))} | {M(g.Sum(r => r.Gst))} | {M(g.Sum(r => r.RcmGst))} | {M(g.Sum(r => r.Tds))} | {M(g.Sum(r => r.Received))} |");
        sb.AppendLine($"|! Total | {M(rows.Sum(r => r.Value))} | {M(rows.Sum(r => r.Gst))} | {M(rows.Sum(r => r.RcmGst))} | {M(rows.Sum(r => r.Tds))} | {M(rows.Sum(r => r.Received))} |");
        foreach (var g in rows.GroupBy(r => r.Head))
        {
            sb.AppendLine();
            sb.AppendLine("## " + g.Key);
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 3,5,2,4,3,3,2");
            sb.AppendLine("|! Date | Source / payer | SAC | Bill and GST | Value (₹) | TDS (₹) | TDS % |");
            foreach (var r in g)
                sb.AppendLine($"| {r.Date:dd-MM-yyyy} | {Cell(string.Join(", ", new[] { r.Source, r.Party }.Where(x => x.Length > 0)))} | {r.Sac} | " +
                              $"{(r.Bill == "-" ? "No bill" : r.Bill)}, {SupplyName(r.Supply).ToLowerInvariant()} | {M(r.Value)} | {M(r.Tds)} | " +
                              $"{(r.Value == 0 ? 0 : Math.Round(r.Tds * 100m / r.Value, 1)):0.#}% |");
        }
        sb.AppendLine();
        sb.AppendLine("Items are listed by the date billed or recorded; TDS and receipts are those entered against them. Check TDS with Form 26AS before filing.");
        return sb.ToString();
    }
}
