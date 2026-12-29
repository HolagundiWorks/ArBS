using System.Globalization;
using System.Text.Json;

namespace ArBS.Core;

/// <summary>A file made for upload on the portal, with what stopped it or what to look at.</summary>
public record PortalFile(string? Error, string Json, string Name, List<string> Warnings);

/// <summary>
/// The GSTR-1 and GSTR-3B JSON files. The app only writes them; they are uploaded, checked and filed
/// on the GST portal.
/// </summary>
public static class GstFiles
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static string Day(DateTime d) => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
    private static string Fp(Period p) => p.To.ToString("MMyyyy", CultureInfo.InvariantCulture);

    private static string? Check(Database db, Period period)
    {
        if (db.Practice.GstMode != GstMode.Regular) return "These files are for a regular GST taxpayer.";
        if (!Compliance.IsGstin(db.Practice.Gstin)) return "Enter your GSTIN under Settings first.";
        var months = (period.To.Year - period.From.Year) * 12 + period.To.Month - period.From.Month + 1;
        return months is 1 or 3 ? null : "Choose a month or a quarter.";
    }

    private static PortalFile Fail(string error) => new(error, "", "", []);

    private static List<string> Warnings(RegularReturn r)
    {
        var list = new List<string>();
        foreach (var name in r.All.Select(i => r.Db.Client(i.ClientId)).Where(c => c is { Gstin.Length: > 0 } && !Compliance.IsGstin(c.Gstin)).Select(c => c!.Name).Distinct())
            list.Add($"{name}: the GSTIN is not valid, so their bills are shown as to an unregistered client.");
        if (r.Unbilled.Any(x => x.Entry.Supply == Supply.Taxable))
            list.Add("There is taxable income without an invoice. It is included with tax worked on top; issue the invoices.");
        if (r.Period.To >= DateTime.Today) list.Add("The period has not ended yet.");
        return list;
    }

    private static object Item(decimal rate, decimal value, Gst tax) => new
    {
        num = (int)(rate * 100) + 1,
        itm_det = new { rt = rate, txval = value, iamt = tax.I, camt = tax.C, samt = tax.S, csamt = 0m },
    };

    /// <summary>The tax a bill states, or what the client is to pay on reverse charge.</summary>
    private static Gst Tax(RegularReturn r, Invoice i)
    {
        if (i.Supply != Supply.ReverseCharge) return new Gst(i.Igst, i.Cgst, i.Sgst);
        var tax = Money.Round(Math.Abs(i.RcmTax)) * Math.Sign(i.Taxable);
        return Gst.Of(tax, r.Out(i.PlaceOfSupply));
    }

    private static string Kind(RegularReturn r, Invoice i) => i.Supply == Supply.ZeroRated && !r.Abroad(i) ? (i.WithTax ? "SEWP" : "SEWOP") : "R";

    public static PortalFile Gstr1(Database db, Period period)
    {
        if (Check(db, period) is { } error) return Fail(error);
        var r = GstReturns.Build(db, period);
        var warnings = Warnings(r);
        var sez = r.All.Where(i => i.Supply == Supply.ZeroRated && !r.Abroad(i) && !r.Registered(i)).Select(i => i.Number).ToList();
        if (sez.Count > 0) return Fail("A bill to a special economic zone needs the client's GSTIN; a client abroad needs the country: " + string.Join(", ", sez));

        var bills = r.All.Where(i => !RegularReturn.Note(i)).ToList();
        var notes = r.All.Where(RegularReturn.Note).ToList();
        bool ToRegistered(Invoice i) => r.Registered(i) && !r.Abroad(i) && i.Supply != Supply.Exempt;

        object Bill(Invoice i) => new
        {
            inum = i.Number, idt = Day(i.Date), val = i.Total, pos = i.PlaceOfSupply, rchrg = i.Supply == Supply.ReverseCharge ? "Y" : "N",
            inv_typ = Kind(r, i), itms = new[] { Item(i.GstRate, i.Taxable, Tax(r, i)) },
        };
        var b2b = bills.Where(ToRegistered).GroupBy(r.Gstin).Select(g => new { ctin = g.Key, inv = g.Select(Bill).ToList() }).ToList();
        var b2cl = bills.Where(r.Large).GroupBy(i => i.PlaceOfSupply).Select(g => new
        {
            pos = g.Key,
            inv = g.Select(i => new { inum = i.Number, idt = Day(i.Date), val = i.Total, itms = new[] { Item(i.GstRate, i.Taxable, Tax(r, i)) } }).ToList(),
        }).ToList();
        var b2cs = r.Small.GroupBy(x => (x.Place, x.Rate)).Select(g =>
        {
            var tax = Gst.Sum(g.Select(x => x.Tax));
            return new
            {
                sply_ty = r.Out(g.Key.Place) ? "INTER" : "INTRA", rt = g.Key.Rate, typ = "OE", pos = g.Key.Place,
                txval = g.Sum(x => x.Value), iamt = tax.I, camt = tax.C, samt = tax.S, csamt = 0m,
            };
        }).ToList();
        var exp = bills.Where(r.Abroad).GroupBy(i => i.WithTax ? "WPAY" : "WOPAY").Select(g => new
        {
            exp_typ = g.Key,
            inv = g.Select(i => new
            {
                inum = i.Number, idt = Day(i.Date), val = i.Total,
                itms = new[] { new { txval = i.Taxable, rt = i.WithTax ? i.GstRate : 0m, iamt = i.Igst, csamt = 0m } },
            }).ToList(),
        }).ToList();
        var nil = r.Exempt.GroupBy(x => (x.Inter, x.Registered)).Select(g => new
        {
            sply_ty = (g.Key.Inter ? "INTR" : "INTRA") + (g.Key.Registered ? "B2B" : "B2C"),
            expt_amt = g.Sum(x => x.Value), nil_amt = 0m, ngsup_amt = 0m,
        }).ToList();

        object Note(Invoice i) => new
        {
            ntty = i.CreditFor != null ? "C" : "D", nt_num = i.Number, nt_dt = Day(i.Date), pos = i.PlaceOfSupply,
            rchrg = i.Supply == Supply.ReverseCharge ? "Y" : "N", inv_typ = Kind(r, i), val = Math.Abs(i.Total),
            itms = new[] { Positive(i) },
        };
        object Positive(Invoice i)
        {
            var t = Tax(r, i);
            return Item(i.Supply == Supply.ZeroRated && !i.WithTax ? 0 : i.GstRate, Math.Abs(i.Taxable), new Gst(Math.Abs(t.I), Math.Abs(t.C), Math.Abs(t.S)));
        }
        var cdnr = notes.Where(ToRegistered).GroupBy(r.Gstin).Select(g => new { ctin = g.Key, nt = g.Select(Note).ToList() }).ToList();
        var cdnur = notes.Where(i => !r.Registered(i) && (r.Large(i) || r.Abroad(i))).Select(i => new
        {
            typ = r.Abroad(i) ? (i.WithTax ? "EXPWP" : "EXPWOP") : "B2CL",
            ntty = i.CreditFor != null ? "C" : "D", nt_num = i.Number, nt_dt = Day(i.Date), pos = i.PlaceOfSupply,
            val = Math.Abs(i.Total), itms = new[] { Positive(i) },
        }).ToList();

        List<object> Advances(List<AdvanceRow> rows) => rows.GroupBy(x => x.Place).Select(g => (object)new
        {
            pos = g.Key, sply_ty = r.Out(g.Key) ? "INTER" : "INTRA",
            itms = g.GroupBy(x => x.Advance.GstRate).Select(rate =>
            {
                var tax = Gst.Sum(rate.Select(x => x.Tax));
                return new { rt = rate.Key, ad_amt = rate.Sum(x => x.Value), iamt = tax.I, camt = tax.C, samt = tax.S, csamt = 0m };
            }).ToList(),
        }).ToList();

        var codes = r.Codes();
        List<object> Hsn(string to) => codes.Where(c => c.To == to).Select((c, n) => (object)new
        {
            num = n + 1, hsn_sc = c.Sac, desc = "", uqc = "NA", qty = 0m, rt = c.Rate, txval = c.Value,
            iamt = c.Tax.I, camt = c.Tax.C, samt = c.Tax.S, csamt = 0m,
        }).ToList();

        var docs = r.Documents().Select(d => new
        {
            doc_num = d.Code,
            docs = new[] { new { num = 1, from = d.From, to = d.To, totnum = d.Total, cancel = d.Cancelled, net_issue = d.Total - d.Cancelled } },
        }).ToList();

        var file = new Dictionary<string, object> { ["gstin"] = db.Practice.Gstin, ["fp"] = Fp(period), ["version"] = "GST3.2.4", ["hash"] = "hash" };
        void Add(string key, System.Collections.ICollection list) { if (list.Count > 0) file[key] = list; }
        Add("b2b", b2b);
        Add("b2cl", b2cl);
        Add("b2cs", b2cs);
        Add("exp", exp);
        if (nil.Count > 0) file["nil"] = new { inv = nil };
        Add("cdnr", cdnr);
        Add("cdnur", cdnur);
        Add("at", Advances(r.Received));
        Add("txpd", Advances(r.Used));
        if (codes.Count > 0) file["hsn"] = new { hsn_b2b = Hsn("B2B"), hsn_b2c = Hsn("B2C") };
        if (docs.Count > 0) file["doc_issue"] = new { doc_det = docs };
        return new(null, JsonSerializer.Serialize(file, Indented), $"GSTR1_{db.Practice.Gstin}_{Fp(period)}.json", warnings);
    }

    private static object Full(Gst g) => new { iamt = g.I, camt = g.C, samt = g.S, csamt = 0m };
    private static object Typed(string ty, Gst g) => new { ty, iamt = g.I, camt = g.C, samt = g.S, csamt = 0m };

    public static PortalFile Gstr3b(Database db, Period period, Gst interest = default)
    {
        if (Check(db, period) is { } error) return Fail(error);
        var r = GstReturns.Build(db, period);
        var warnings = Warnings(r);
        var outward = r.Outward;
        var rcm = r.RcmTax;
        var credits = r.Credits;
        var reversed = r.Reversed;
        var (unpaid, again) = r.Unpaid;

        var reverseCharge = Gst.Sum(credits.Where(c => c.ReverseCharge).Select(c => c.Tax));
        var other = r.Claimed - reverseCharge + again;
        var rules = reversed.Total + r.Blocked;
        // A year-end recalculation in the taxpayer's favour is claimed, not shown as a negative reversal.
        var back = new Gst(Math.Max(0, -rules.I), Math.Max(0, -rules.C), Math.Max(0, -rules.S));
        other += back;
        rules += back;
        var net = reverseCharge + other - rules - unpaid;
        var far = r.Far;

        var file = new
        {
            gstin = db.Practice.Gstin,
            ret_period = Fp(period),
            sup_details = new
            {
                osup_det = new { txval = r.OutwardValue, iamt = outward.I, camt = outward.C, samt = outward.S, csamt = 0m },
                osup_zero = new { txval = r.ZeroValue, iamt = r.ZeroTax, csamt = 0m },
                osup_nil_exmp = new { txval = r.Exempt.Sum(x => x.Value) },
                isup_rev = new { txval = r.ReverseChargeBought.Sum(e => e.Amount), iamt = rcm.I, camt = rcm.C, samt = rcm.S, csamt = 0m },
                osup_nongst = new { txval = 0m },
            },
            inter_sup = new
            {
                unreg_details = far.Select(x => new { pos = x.Place, txval = x.Value, iamt = x.Igst }).ToList(),
                comp_details = Array.Empty<object>(),
                uin_details = Array.Empty<object>(),
            },
            itc_elg = new
            {
                itc_avl = new[] { Typed("IMPG", default), Typed("IMPS", default), Typed("ISRC", reverseCharge), Typed("ISD", default), Typed("OTH", other) },
                itc_rev = new[] { Typed("RUL", rules), Typed("OTH", unpaid) },
                itc_net = Full(net),
                itc_inelg = new[] { Typed("RUL", again), Typed("OTH", default) },
            },
            inward_sup = new { isup_details = new[] { new { ty = "GST", inter = 0m, intra = 0m }, new { ty = "NONGST", inter = 0m, intra = 0m } } },
            intr_ltfee = new { intr_details = Full(interest) },
        };
        return new(null, JsonSerializer.Serialize(file, Indented), $"GSTR3B_{db.Practice.Gstin}_{Fp(period)}.json", warnings);
    }
}
