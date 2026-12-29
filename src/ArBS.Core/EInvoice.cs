using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArBS.Core;

/// <summary>
/// The JSON for bulk upload on the e-invoice portal, and recording what the portal gives back. An
/// e-invoice is needed for bills to registered clients and exports once turnover passes ₹5 crore.
/// </summary>
public static class EInvoice
{
    public const decimal Threshold = 5_00_00_000m;

    private static string Day(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Bills and notes of a period that an e-invoice is made for and that have no IRN yet.</summary>
    public static List<Invoice> Pending(Database db, Period period) =>
        db.Invoices.Concat(db.CreditNotes)
            .Where(i => i.Status == InvoiceStatus.Issued && i.Irn.Length == 0 && period.Has(i.Date) && i.GstMode == GstMode.Regular && i.Supply != Supply.Exempt
                        && db.Client(i.ClientId) is { } c && (Compliance.IsGstin(c.Gstin) || c.Country.Length > 0 && i.Supply == Supply.ZeroRated))
            .OrderBy(i => i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).ToList();

    private static string Clean(string s, int most)
    {
        var text = Regex.Replace(s.Replace('"', ' ').Replace('\\', ' '), @"\s+", " ").Trim();
        return text.Length > most ? text[..most] : text;
    }

    private static int Pin(string s) => s.Trim() is { Length: 6 } t && int.TryParse(t, out var n) && n >= 100000 ? n : 0;

    private static List<string> Missing(Database db, Invoice i)
    {
        var p = db.Practice;
        var c = db.Client(i.ClientId)!;
        var abroad = c.Country.Length > 0 && i.Supply == Supply.ZeroRated;
        var list = new List<string>();
        if (!Regex.IsMatch(i.Number, "^[a-zA-Z1-9][a-zA-Z0-9/-]{0,15}$")) list.Add("the bill number (16 letters, digits, / or - at most)");
        if (Clean(p.Address, 100).Length == 0) list.Add("your address");
        if (p.City.Trim().Length < 3) list.Add("your town");
        if (Pin(p.Pin) == 0) list.Add("your PIN code");
        if (Clean(c.Address, 100).Length == 0) list.Add("the client's address");
        if (c.City.Trim().Length < 3) list.Add("the client's town");
        if (!abroad && Pin(c.Pin) == 0) list.Add("the client's PIN code");
        return list;
    }

    private static object Invoice(Database db, Invoice i)
    {
        var p = db.Practice;
        var c = db.Client(i.ClientId)!;
        var abroad = c.Country.Length > 0 && i.Supply == Supply.ZeroRated;
        var reverse = i.Supply == Supply.ReverseCharge;
        var inter = i.Supply == Supply.ZeroRated || i.PlaceOfSupply != p.StateCode;
        var tax = reverse ? Gst.Of(Money.Round(i.RcmTax), inter) : new Gst(i.Igst, i.Cgst, i.Sgst);
        var rate = i.Supply == Supply.ZeroRated && !i.WithTax ? 0 : i.GstRate;
        var lines = i.Lines.Where(l => !l.PureAgent && l.Amount != 0).ToList();
        if (lines.Count == 0 || lines.Sum(l => l.Amount) != i.Taxable) lines = [new InvoiceLine { Description = "Professional services", Amount = i.Taxable }];

        var items = new List<object>();
        Gst given = default;
        for (var n = 0; n < lines.Count; n++)
        {
            var share = i.Taxable == 0 ? 0 : lines[n].Amount / i.Taxable;
            // The last line takes what rounding left over, so that the lines add up to the bill.
            var mine = n == lines.Count - 1 ? tax - given : new Gst(Money.Round(tax.I * share), Money.Round(tax.C * share), Money.Round(tax.S * share));
            given += mine;
            items.Add(new
            {
                SlNo = (n + 1).ToString(CultureInfo.InvariantCulture), PrdDesc = Clean(lines[n].Description, 300), IsServc = "Y",
                HsnCd = GstReturns.SacOf(db, i.Sac, i.IncomeSourceId), Qty = 1m, Unit = "OTH", UnitPrice = lines[n].Amount, TotAmt = lines[n].Amount,
                AssAmt = lines[n].Amount, GstRt = rate, IgstAmt = mine.I, CgstAmt = mine.C, SgstAmt = mine.S,
                TotItemVal = lines[n].Amount + (reverse ? 0 : mine.Total),
            });
        }

        var supply = abroad ? (i.WithTax ? "EXPWP" : "EXPWOP") : i.Supply == Supply.ZeroRated ? (i.WithTax ? "SEZWP" : "SEZWOP") : "B2B";
        var file = new Dictionary<string, object>
        {
            ["Version"] = "1.1",
            ["TranDtls"] = new { TaxSch = "GST", SupTyp = supply, RegRev = reverse ? "Y" : "N", IgstOnIntra = "N" },
            ["DocDtls"] = new { Typ = i.CreditFor != null ? "CRN" : i.DebitFor != null ? "DBN" : "INV", No = i.Number, Dt = Day(i.Date) },
            ["SellerDtls"] = new
            {
                Gstin = p.Gstin, LglNm = Clean(p.Name.Length > 0 ? p.Name : p.Architect, 100), Addr1 = Clean(p.Address, 100),
                Loc = Clean(p.City, 50), Pin = Pin(p.Pin), Stcd = p.StateCode,
            },
            ["BuyerDtls"] = new
            {
                Gstin = abroad ? "URP" : c.Gstin, LglNm = Clean(c.Name, 100), Pos = abroad ? "96" : i.PlaceOfSupply, Addr1 = Clean(c.Address, 100),
                Loc = Clean(c.City, 50), Pin = abroad ? 999999 : Pin(c.Pin), Stcd = abroad ? "96" : c.Gstin[..2],
            },
            ["ItemList"] = items,
            ["ValDtls"] = new
            {
                AssVal = i.Taxable, CgstVal = tax.C, SgstVal = tax.S, IgstVal = tax.I, OthChrg = i.NonTaxable,
                RndOffAmt = i.RoundOff, TotInvVal = i.Total,
            },
        };
        if (db.Invoice(i.CreditFor ?? i.DebitFor) is { } original)
            file["RefDtls"] = new { PrecDocDtls = new[] { new { InvNo = original.Number, InvDt = Day(original.Date) } } };
        if (abroad) file["ExpDtls"] = new { CntCode = c.Country.Trim().Length == 2 ? c.Country.Trim().ToUpperInvariant() : null };
        return file;
    }

    public static PortalFile File(Database db, Period period)
    {
        if (db.Practice.GstMode != GstMode.Regular || !Compliance.IsGstin(db.Practice.Gstin))
            return new("E-invoices are for a regular taxpayer with a GSTIN.", "", "", []);
        var warnings = new List<string>();
        var ready = new List<object>();
        foreach (var i in Pending(db, period))
        {
            var missing = Missing(db, i);
            if (missing.Count > 0) warnings.Add($"{i.Number} is left out. Enter {string.Join(", ", missing)}.");
            else ready.Add(Invoice(db, i));
        }
        if (ready.Count == 0)
            return new(warnings.Count > 0 ? string.Join("\n", warnings) : "No bill of this period needs an e-invoice file.", "", "", warnings);
        return new(null, JsonSerializer.Serialize(ready, new JsonSerializerOptions { WriteIndented = true }),
            $"einvoice_{db.Practice.Gstin}_{period.To:MMyyyy}.json", warnings);
    }

    public record Registered(string Number, string Irn, string AckNo, DateTime? AckDate, string SignedQr);

    private static string Value(JsonElement node, string name) =>
        node.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "" : "";

    /// <summary>The document number inside the portal's signed QR code, which is a signed token.</summary>
    private static string NumberIn(string token)
    {
        try
        {
            var part = token.Split('.') is { Length: 3 } parts ? parts[1].Replace('-', '+').Replace('_', '/') : "";
            if (part.Length == 0) return "";
            using var body = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '='))));
            if (!body.RootElement.TryGetProperty("data", out var data)) return "";
            using var inner = JsonDocument.Parse(data.ValueKind == JsonValueKind.String ? data.GetString()! : data.GetRawText());
            return Value(inner.RootElement, "DocNo") is { Length: > 0 } n ? n
                : inner.RootElement.TryGetProperty("DocDtls", out var d) ? Value(d, "No") : "";
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException) { return ""; }
    }

    /// <summary>Reads the file of generated e-invoices that the portal gives back.</summary>
    public static (string? Error, List<Registered> Found) Read(string json)
    {
        var found = new List<Registered>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            void Walk(JsonElement node)
            {
                if (node.ValueKind == JsonValueKind.Array) { foreach (var item in node.EnumerateArray()) Walk(item); return; }
                if (node.ValueKind != JsonValueKind.Object) return;
                if (Value(node, "Irn") is { Length: > 0 } irn)
                {
                    var qr = Value(node, "SignedQRCode");
                    var number = Value(node, "DocNo");
                    if (number.Length == 0 && node.TryGetProperty("DocDtls", out var d) && d.ValueKind == JsonValueKind.Object) number = Value(d, "No");
                    if (number.Length == 0) number = NumberIn(qr);
                    if (number.Length == 0) number = NumberIn(Value(node, "SignedInvoice"));
                    DateTime? when = DateTime.TryParse(Value(node, "AckDt"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
                    found.Add(new Registered(number, irn, Value(node, "AckNo"), when, qr));
                    return;
                }
                foreach (var property in node.EnumerateObject()) Walk(property.Value);
            }
            Walk(doc.RootElement);
        }
        catch (JsonException) { return ("The file is not readable JSON.", found); }
        return found.Count == 0 ? ("No IRN is in this file.", found) : (null, found);
    }

    public static bool IsIrn(string s) => Regex.IsMatch(s, "^[0-9a-fA-F]{64}$");

    /// <summary>Puts IRNs on the bills they belong to; returns the numbers not found or refused.</summary>
    public static (int Recorded, List<string> Not) Record(Database db, IEnumerable<Registered> list)
    {
        var count = 0;
        var not = new List<string>();
        foreach (var r in list)
        {
            var bill = db.Invoices.Concat(db.CreditNotes).FirstOrDefault(i => i.Number.Equals(r.Number, StringComparison.OrdinalIgnoreCase));
            if (bill is null || !IsIrn(r.Irn)) { not.Add(r.Number.Length > 0 ? r.Number : r.Irn); continue; }
            (bill.Irn, bill.AckNo, bill.AckDate, bill.SignedQr) = (r.Irn, r.AckNo, r.AckDate, r.SignedQr);
            count++;
        }
        return (count, not);
    }
}
