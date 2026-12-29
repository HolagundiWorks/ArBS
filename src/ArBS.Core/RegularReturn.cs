using System.Text;

namespace ArBS.Core;

public record Unbilled(IncomeEntry Entry, string Place, Gst Tax, decimal Rate);
public record AdvanceRow(Advance Advance, string Place, decimal Value, Gst Tax);

/// <summary>Everything a regular taxpayer's returns for a period are made from.</summary>
public class RegularReturn
{
    public required Database Db { get; init; }
    public required Period Period { get; init; }
    /// <summary>Issued bills and notes, notes below zero.</summary>
    public required List<Invoice> All { get; init; }
    public required List<Unbilled> Unbilled { get; init; }
    public required List<AdvanceRow> Received { get; init; }
    public required List<AdvanceRow> Used { get; init; }

    public Invoice Original(Invoice i) => Db.Invoice(i.CreditFor ?? i.DebitFor) ?? i;
    public static bool Note(Invoice i) => i.CreditFor != null || i.DebitFor != null;
    public string Gstin(Invoice i) => Db.Client(i.ClientId)?.Gstin ?? "";
    public bool Registered(Invoice i) => Compliance.IsGstin(Gstin(i));
    public bool Out(string place) => place != Db.Practice.StateCode;
    public bool Large(Invoice i) => !Registered(i) && i.Supply == Supply.Taxable && Out(i.PlaceOfSupply) && Original(i).Total > GstReturns.LargeB2C;
    /// <summary>Outside India, as against a unit in a special economic zone.</summary>
    public bool Abroad(Invoice i) => i.Supply == Supply.ZeroRated && Db.Client(i.ClientId) is { Country.Length: > 0 };

    public static Gst TaxOf(IEnumerable<Invoice> list) => Gst.Sum(list.Select(i => new Gst(i.Igst, i.Cgst, i.Sgst)));

    /// <summary>Bills and notes to unregistered clients that go in table 7, and unbilled income.</summary>
    public List<(string Place, decimal Rate, decimal Value, Gst Tax)> Small =>
        All.Where(i => i.Supply == Supply.Taxable && !Registered(i) && !Large(i))
            .Select(i => (i.PlaceOfSupply, i.GstRate, i.Taxable, new Gst(i.Igst, i.Cgst, i.Sgst)))
            .Concat(Unbilled.Where(x => x.Entry.Supply == Supply.Taxable).Select(x => (x.Place, x.Rate, x.Entry.Amount, x.Tax))).ToList();

    public List<(bool Inter, bool Registered, decimal Value)> Exempt =>
        All.Where(i => i.Supply == Supply.Exempt)
            .Select(i => (Out(i.PlaceOfSupply), Registered(i), i.Taxable))
            .Concat(Unbilled.Where(x => x.Entry.Supply == Supply.Exempt).Select(x => (Out(x.Place), false, x.Entry.Amount))).ToList();

    private IEnumerable<Invoice> Taxed => All.Where(i => i.Supply == Supply.Taxable);
    private IEnumerable<Unbilled> UnbilledTaxed => Unbilled.Where(x => x.Entry.Supply == Supply.Taxable);

    public Gst Outward => TaxOf(Taxed) + Gst.Sum(UnbilledTaxed.Select(x => x.Tax)) + Gst.Sum(Received.Select(x => x.Tax)) - Gst.Sum(Used.Select(x => x.Tax));
    public decimal OutwardValue => Taxed.Sum(i => i.Taxable) + UnbilledTaxed.Sum(x => x.Entry.Amount) + Received.Sum(x => x.Value) - Used.Sum(x => x.Value);
    public decimal ZeroValue => All.Where(i => i.Supply == Supply.ZeroRated).Sum(i => i.Taxable);
    public decimal ZeroTax => All.Where(i => i.Supply == Supply.ZeroRated).Sum(i => i.Igst);
    public decimal OnClient => All.Where(i => i.Supply == Supply.ReverseCharge).Sum(i => i.Taxable)
                               + Unbilled.Where(x => x.Entry.Supply == Supply.ReverseCharge).Sum(x => x.Entry.Amount);

    public List<Expense> ReverseChargeBought =>
        Db.Expenses.Where(e => e.ReverseCharge && e.RcmTax > 0 && Period.Has(e.Date) && GstReturns.StatusOf(Db, e.GstStatus) == GstMode.Regular).ToList();
    public Gst RcmTax => Gst.Sum(ReverseChargeBought.Select(e => Gst.Of(e.RcmTax, GstReturns.Inter(Db, e.InterState, e.SupplierGstin))));

    /// <summary>Table 3.2: inter-State supplies to unregistered persons, by State.</summary>
    public List<(string Place, decimal Value, decimal Igst)> Far =>
        Taxed.Where(i => !Registered(i) && Out(i.PlaceOfSupply)).Select(i => (Place: i.PlaceOfSupply, Value: i.Taxable, i.Igst))
            .Concat(UnbilledTaxed.Where(x => Out(x.Place)).Select(x => (x.Place, Value: x.Entry.Amount, Igst: x.Tax.I)))
            .Concat(Received.Where(x => x.Advance.InterState && !Compliance.IsGstin(Db.Client(x.Advance.ClientId)?.Gstin ?? "")).Select(x => (x.Place, x.Value, Igst: x.Tax.I)))
            .Concat(Used.Where(x => x.Advance.InterState && !Compliance.IsGstin(Db.Client(x.Advance.ClientId)?.Gstin ?? "")).Select(x => (x.Place, Value: -x.Value, Igst: -x.Tax.I)))
            .GroupBy(x => x.Place).OrderBy(g => g.Key).Select(g => (g.Key, g.Sum(x => x.Value), g.Sum(x => x.Igst))).ToList();

    public List<InputCredit> Credits => GstReturns.Credits(Db, Period);
    /// <summary>Table 4(A), blocked credit included, as the portal expects it to be shown and then reversed.</summary>
    public Gst Claimed => Gst.Sum(Credits.Select(c => c.Tax));
    public Gst Blocked => Gst.Sum(Credits.Where(c => c.Blocked).Select(c => c.Tax));
    public Reversal Reversed => GstCredit.For(Db, Period);
    public (Gst Back, Gst Again) Unpaid => GstCredit.Unpaid(Db, Period);
    public Gst NetCredit => Claimed - Reversed.Total - Blocked - Unpaid.Back + Unpaid.Again;
    public Gst Due => Outward + new Gst(ZeroTax, 0, 0);

    /// <summary>Documents issued, for table 13: the portal's number for the kind, then each series.</summary>
    public List<(int Code, string Kind, string From, string To, int Total, int Cancelled)> Documents()
    {
        var issued = Db.Invoices.Concat(Db.CreditNotes).Where(i => Period.Has(i.Date))
            .Select(i => (Code: i.CreditFor != null ? 5 : i.DebitFor != null ? 4 : 1, i.Number, Cancelled: i.Status == InvoiceStatus.Cancelled))
            .Concat(Db.Advances.Where(a => Period.Has(a.Date)).Select(a => (Code: 6, a.Number, Cancelled: false)))
            .Concat(Db.Advances.Where(a => a.RefundedOn is { } d && Period.Has(d)).Select(a => (Code: 8, Number: a.RefundNumber, Cancelled: false)))
            .Concat(Db.Expenses.Where(e => e.ReverseCharge && Period.Has(e.Date)).SelectMany(e => new[]
                { (Code: 2, Number: e.SelfInvoice, Cancelled: false), (Code: 7, Number: e.Voucher, Cancelled: false) }))
            .Where(x => x.Number.Length > 0).ToList();
        string Name(int code) => code switch { 1 => "Invoices", 2 => "Self-invoices", 4 => "Debit notes", 5 => "Credit notes", 6 => "Receipt vouchers", 7 => "Payment vouchers", _ => "Refund vouchers" };
        return issued.GroupBy(x => x.Code).OrderBy(g => g.Key).Select(g => (g.Key, Name(g.Key), g.Select(x => x.Number).Order(StringComparer.Ordinal).First(),
            g.Select(x => x.Number).Order(StringComparer.Ordinal).Last(), g.Count(), g.Count(x => x.Cancelled))).ToList();
    }

    /// <summary>Table 12, by B2B or B2C, service code and rate.</summary>
    public List<(string To, string Sac, decimal Rate, decimal Value, Gst Tax)> Codes()
    {
        var p = Db.Practice;
        return All.Select(i => (To: Registered(i) ? "B2B" : "B2C", Sac: GstReturns.SacOf(Db, i.Sac, i.IncomeSourceId),
                Rate: i.Supply == Supply.ReverseCharge ? i.GstRate : i.Igst + i.Cgst + i.Sgst == 0 ? 0 : i.GstRate, Value: i.Taxable, Tax: new Gst(i.Igst, i.Cgst, i.Sgst)))
            .Concat(Unbilled.Select(x => (To: "B2C", Sac: GstReturns.SacOf(Db, x.Entry.Sac, x.Entry.SourceId), x.Rate, Value: x.Entry.Amount, x.Tax)))
            .GroupBy(x => (x.To, x.Sac, x.Rate)).OrderBy(g => g.Key)
            .Select(g => (g.Key.To, g.Key.Sac, g.Key.Rate, g.Sum(x => x.Value), Gst.Sum(g.Select(x => x.Tax)))).ToList();
    }
}
