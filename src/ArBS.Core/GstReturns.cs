using System.Text;

namespace ArBS.Core;

/// <summary>An amount of tax under its three heads.</summary>
public readonly record struct Gst(decimal I, decimal C, decimal S)
{
    public decimal Total => I + C + S;
    public static Gst operator +(Gst a, Gst b) => new(a.I + b.I, a.C + b.C, a.S + b.S);
    public static Gst operator -(Gst a, Gst b) => new(a.I - b.I, a.C - b.C, a.S - b.S);
    public static Gst Of(decimal tax, bool inter)
    {
        if (inter) return new(tax, 0, 0);
        var half = Money.Round(tax / 2);
        return new(0, half, tax - half);
    }
    public static Gst Sum(IEnumerable<Gst> list) => list.Aggregate(default(Gst), (a, b) => a + b);
}

/// <summary>One credit of input tax.</summary>
public record InputCredit(DateTime Date, string Supplier, string Gstin, string Number, decimal Value, Gst Tax, bool ReverseCharge,
    CreditUse Use = CreditUse.Common, bool Blocked = false, bool Capital = false);

/// <summary>The GSTR-1, GSTR-3B and CMP-08 working.</summary>
public static class GstReturns
{
    public const decimal LargeB2C = 1_00_000m;

    private static string Cell(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
    private static string M(decimal v) => Money.Format(v);
    private static string D(DateTime d) => d.ToString("dd-MM-yy");

    private static void Table(StringBuilder sb, string widths, string head, IEnumerable<string[]> rows)
    {
        var list = rows.ToList();
        if (list.Count == 0) { sb.AppendLine("None."); return; }
        sb.AppendLine("@grid");
        sb.AppendLine("@cols " + widths);
        sb.AppendLine("|! " + head.Replace(";", " | ") + " |");
        foreach (var r in list) sb.AppendLine("| " + string.Join(" | ", r.Select(Cell)) + " |");
        sb.AppendLine();
    }

    /// <summary>Whether a purchase was taxed as coming from outside the State.</summary>
    public static bool Inter(Database db, bool marked, string gstin) =>
        marked || gstin.Length >= 2 && gstin[..2] != db.Practice.StateCode;

    public static GstMode StatusOf(Database db, GstMode? kept) => kept ?? db.Practice.GstMode;

    /// <summary>The GST schemes the period's entries were made under.</summary>
    public static List<GstMode> Schemes(Database db, Period period)
    {
        var modes = db.Invoices.Concat(db.CreditNotes).Where(i => period.Has(i.Date)).Select(i => i.GstMode)
            .Concat(db.Incomes.Where(e => period.Has(e.Date)).Select(e => StatusOf(db, e.GstStatus)))
            .Concat(db.Advances.Where(a => period.Has(a.Date)).Select(a => StatusOf(db, a.GstStatus)))
            .Where(m => m != GstMode.Unregistered).Distinct().ToList();
        if (modes.Count == 0 && db.Practice.GstMode != GstMode.Unregistered) modes.Add(db.Practice.GstMode);
        return modes;
    }

    /// <summary>Issued bills and notes of a scheme, notes below zero. Notes past their tax date are left out.</summary>
    public static List<Invoice> Supplies(Database db, Period period, GstMode mode) =>
        db.Invoices.Where(i => i.Status == InvoiceStatus.Issued)
            .Concat(CreditNotes.Live(db).Where(n => !n.NoTaxAdjust).Select(CreditNotes.Negated))
            .Where(i => period.Has(i.Date) && i.GstMode == mode).OrderBy(i => i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).ToList();

    public static string SacOf(Database db, string sac, string? sourceId) =>
        sac.Length > 0 ? sac : db.Source(sourceId)?.Sac is { Length: > 0 } s ? s : db.Practice.Sac;

    /// <summary>Advances to be shown in a period: received and still open at its end, and earlier ones used in it.</summary>
    private static (List<(Advance A, decimal Amount)> Received, List<(Advance A, decimal Amount)> Used) AdvanceRows(Database db, Period period, GstMode mode)
    {
        var mine = db.Advances.Where(a => StatusOf(db, a.GstStatus) == mode).ToList();
        decimal UsedIn(Advance a, Func<DateTime, bool> when) =>
            db.Receipts.Where(r => r.AdvanceId == a.Id && when(r.Date)).Sum(r => r.Amount)
            + (a.RefundedOn is { } d && when(d) ? a.Amount : 0);
        var received = mine.Where(a => period.Has(a.Date)).Select(a => (A: a, Amount: a.Amount - UsedIn(a, d => d.Date <= period.To))).Where(x => x.Amount != 0).ToList();
        var used = mine.Where(a => a.Date.Date < period.From).Select(a => (A: a, Amount: UsedIn(a, period.Has))).Where(x => x.Amount != 0).ToList();
        return (received, used);
    }

    private static decimal TaxIn(Advance a, decimal amount) => a.Amount == 0 ? 0 : Money.Round(a.Gst * amount / a.Amount);

    private static string PlaceOf(Database db, Advance a) =>
        a.PlaceOfSupply.Length > 0 ? a.PlaceOfSupply : db.Project(a.ProjectId)?.SiteStateCode ?? db.Client(a.ClientId)?.StateCode ?? db.Practice.StateCode;

    public static RegularReturn Build(Database db, Period period)
    {
        var p = db.Practice;
        var unbilled = db.Incomes.Where(e => period.Has(e.Date) && StatusOf(db, e.GstStatus) == GstMode.Regular).Select(e =>
        {
            var place = db.Source(e.SourceId)?.StateCode ?? p.StateCode;
            var tax = e.Supply == Supply.Taxable ? Gst.Of(Money.Round(e.Amount * p.GstRate / 100m), place != p.StateCode) : default;
            return new Unbilled(e, place, tax, e.Supply == Supply.Taxable ? p.GstRate : 0m);
        }).ToList();
        var (received, used) = AdvanceRows(db, period, GstMode.Regular);
        List<AdvanceRow> Rows(List<(Advance A, decimal Amount)> list) => list.Select(x =>
            new AdvanceRow(x.A, PlaceOf(db, x.A), x.Amount - TaxIn(x.A, x.Amount), Gst.Of(TaxIn(x.A, x.Amount), x.A.InterState))).ToList();
        return new RegularReturn
        {
            Db = db, Period = period, All = Supplies(db, period, GstMode.Regular), Unbilled = unbilled, Received = Rows(received), Used = Rows(used),
        };
    }

    /// <summary>Exempt and total turnover for sharing out common credit. Interest does not count; supplies the client pays on do.</summary>
    public static (decimal Exempt, decimal Total) Turnover(Database db, Period period)
    {
        var r = Build(db, period);
        var interest = r.All.Where(i => i.Supply == Supply.Exempt && db.Source(i.IncomeSourceId)?.Kind == IncomeKind.Interest).Sum(i => i.Taxable)
            + r.Unbilled.Where(x => x.Entry.Supply == Supply.Exempt && db.Source(x.Entry.SourceId)?.Kind == IncomeKind.Interest).Sum(x => x.Entry.Amount);
        var exempt = Math.Max(0, r.Exempt.Sum(x => x.Value) - interest + r.OnClient);
        return (exempt, r.OutwardValue + r.ZeroValue + exempt);
    }

    public static List<InputCredit> Credits(Database db, Period period)
    {
        var linked = db.ConsultantFees.Select(f => f.ExpenseId).Concat(db.Salaries.Select(s => s.ExpenseId)).Where(id => id.Length > 0).ToHashSet();
        var list = new List<InputCredit>();
        foreach (var e in db.Expenses.Where(e => period.Has(e.Date) && !linked.Contains(e.Id) && (Books.Itc(db, e) || e.Blocked) && StatusOf(db, e.GstStatus) == GstMode.Regular))
        {
            var inter = Inter(db, e.InterState, e.SupplierGstin);
            if (e.ReverseCharge)
            {
                if (e.RcmTax > 0) list.Add(new InputCredit(e.Date, e.Vendor, e.SupplierGstin, e.SelfInvoice, e.Amount, Gst.Of(e.RcmTax, inter), true, e.Use, e.Blocked));
            }
            else if (e.GstPaid > 0 && (Books.IsExpense(db, e.Category) || e.Category == "Equipment and furniture (asset)"))
                list.Add(new InputCredit(e.Date, e.Vendor, e.SupplierGstin, e.SupplierInvoice, e.Amount - e.GstPaid, Gst.Of(e.GstPaid, inter), false, e.Use, e.Blocked));
        }
        // Credit arises when the service and its invoice are received, not when it is paid.
        foreach (var f in db.ConsultantFees.Where(f => f.PaidBy == PaidBy.Practice && f.Gst > 0 && period.Has(f.Date)
                     && (f.Itc ?? db.Practice.GstMode == GstMode.Regular) && StatusOf(db, f.GstStatus) == GstMode.Regular))
        {
            var c = db.Consultants.FirstOrDefault(c => c.Id == f.ConsultantId);
            list.Add(new InputCredit(f.Date, c?.Name ?? "", c?.Gstin ?? "", f.SupplierInvoice, f.Amount - f.Gst, Gst.Of(f.Gst, Inter(db, false, c?.Gstin ?? "")), false));
        }
        foreach (var a in db.Assets.Where(a => a.Gst > 0 && period.Has(a.Date)))
            list.Add(new InputCredit(a.Date, a.Name, a.SupplierGstin, a.SupplierInvoice, a.Cost, Gst.Of(a.Gst, Inter(db, a.InterState, a.SupplierGstin)), false, a.Use, Capital: true));
        return list.OrderBy(x => x.Date).ToList();
    }

    /// <summary>Uses credit in the order the law gives: IGST credit first, and CGST never against SGST.</summary>
    public static (Gst Cash, Gst Left) SetOff(Gst due, Gst credit)
    {
        decimal li = Math.Max(0, due.I), lc = Math.Max(0, due.C), ls = Math.Max(0, due.S);
        decimal ki = Math.Max(0, credit.I), kc = Math.Max(0, credit.C), ks = Math.Max(0, credit.S);
        // Reversals larger than the period's credit add to what is due.
        li += Math.Max(0, -credit.I); lc += Math.Max(0, -credit.C); ls += Math.Max(0, -credit.S);
        static void Use(ref decimal k, ref decimal l) { var u = Math.Min(k, l); k -= u; l -= u; }
        Use(ref ki, ref li); Use(ref ki, ref lc); Use(ref ki, ref ls);
        Use(ref kc, ref lc); Use(ref kc, ref li);
        Use(ref ks, ref ls); Use(ref ks, ref li);
        return (new Gst(li, lc, ls), new Gst(ki, kc, ks));
    }

    public static void Regular(StringBuilder sb, Database db, Period period)
    {
        var p = db.Practice;
        var r = Build(db, period);
        var all = r.All;
        string Client(Invoice i) => db.Client(i.ClientId)?.Name ?? "";
        string[] Heads(Gst g) => [M(g.I), M(g.C), M(g.S)];

        var wrong = all.Select(i => db.Client(i.ClientId)).Where(c => c is { Gstin.Length: > 0 } && !Compliance.IsGstin(c.Gstin)).Select(c => c!.Name).Distinct().ToList();
        if (wrong.Count > 0) sb.AppendLine("CORRECT BEFORE FILING: these clients have an invalid GSTIN and are shown as unregistered: " + string.Join(", ", wrong) + ".");
        if (r.Unbilled.Any(x => x.Entry.Supply == Supply.Taxable))
            sb.AppendLine($"CORRECT BEFORE FILING: taxable income of {Money.Rs(r.Unbilled.Where(x => x.Entry.Supply == Supply.Taxable).Sum(x => x.Entry.Amount))} has no invoice. It is shown with tax worked on top; issue the invoices.");
        var suspect = db.Expenses.Where(e => period.Has(e.Date) && e.GstPaid > 0 && Books.Itc(db, e) && GstCredit.BlockedReason(e) != null).ToList();
        if (suspect.Count > 0)
            sb.AppendLine("CHECK: credit is claimed on purchases that look blocked under section 17(5): "
                + string.Join(", ", suspect.Take(8).Select(e => $"{e.Vendor} {D(e.Date)} ({GstCredit.BlockedReason(e)})")) + ".");

        // GSTR-1
        var b2b = all.Where(i => !RegularReturn.Note(i) && r.Registered(i) && i.Supply is Supply.Taxable or Supply.ReverseCharge).ToList();
        sb.AppendLine("## GSTR-1 table 4: bills to registered clients (B2B)");
        Table(sb, "4,3,2,2,3,2,2,2,1", "GSTIN;Number;Date;Rate;Value (₹);IGST;CGST;SGST;RC",
            b2b.Select(i => (string[])[r.Gstin(i), i.Number, D(i.Date), $"{i.GstRate:0.##}%", M(i.Taxable), M(i.Igst), M(i.Cgst), M(i.Sgst), i.Supply == Supply.ReverseCharge ? "Y" : "N"]));

        sb.AppendLine("## GSTR-1 table 5: inter-State bills above ₹1 lakh to unregistered clients (B2C Large)");
        Table(sb, "3,2,4,2,3,3", "Number;Date;Place of supply;Rate;Value (₹);IGST",
            all.Where(i => !RegularReturn.Note(i) && r.Large(i)).Select(i => (string[])[i.Number, D(i.Date), States.Name(i.PlaceOfSupply), $"{i.GstRate:0.##}%", M(i.Taxable), M(i.Igst)]));

        var exports = all.Where(i => !RegularReturn.Note(i) && i.Supply == Supply.ZeroRated).ToList();
        if (exports.Count > 0)
        {
            sb.AppendLine("## GSTR-1 table 6: exports and SEZ supplies" + (p.Lut.Length > 0 ? " (LUT " + p.Lut + ")" : ""));
            Table(sb, "3,2,4,3,3,2,2", "Number;Date;Client;Country;Value (₹);IGST;Under",
                exports.Select(i => (string[])[i.Number, D(i.Date), Client(i), db.Client(i.ClientId)?.Country is { Length: > 0 } c ? c : "SEZ", M(i.Taxable), M(i.Igst), i.WithTax ? "With tax" : "LUT"]));
        }

        sb.AppendLine("## GSTR-1 table 7: other supplies to unregistered clients (B2C), by State and rate");
        Table(sb, "4,2,3,3,3,3", "Place of supply;Rate;Value (₹);IGST;CGST;SGST",
            r.Small.GroupBy(x => (x.Place, x.Rate)).Select(g => (string[])[States.Name(g.Key.Place), $"{g.Key.Rate:0.##}%", M(g.Sum(x => x.Value)), .. Heads(Gst.Sum(g.Select(x => x.Tax)))]));

        var exempt = r.Exempt;
        sb.AppendLine("## GSTR-1 table 8: exempt and nil-rated supplies");
        Table(sb, "7,3", "Description;Exempt (₹)",
            exempt.GroupBy(x => (x.Inter, x.Registered)).OrderBy(g => g.Key.Inter).Select(g => (string[])
                [$"{(g.Key.Inter ? "Inter" : "Intra")}-State supplies to {(g.Key.Registered ? "registered" : "unregistered")} persons", M(g.Sum(x => x.Value))]));

        string[] NoteRow(Invoice i) => [r.Gstin(i).Length > 0 ? r.Gstin(i) : States.Name(i.PlaceOfSupply), i.Number, D(i.Date), i.CreditFor != null ? "Credit" : "Debit",
            r.Original(i).Number, M(Math.Abs(i.Taxable)), M(Math.Abs(i.Igst)), M(Math.Abs(i.Cgst)), M(Math.Abs(i.Sgst))];
        sb.AppendLine("## GSTR-1 table 9B: credit and debit notes to registered clients");
        Table(sb, "4,3,2,2,3,3,2,2,2", "GSTIN;Note number;Date;Type;Against;Value (₹);IGST;CGST;SGST", all.Where(i => RegularReturn.Note(i) && r.Registered(i)).Select(NoteRow));
        var cdnur = all.Where(i => RegularReturn.Note(i) && !r.Registered(i) && (r.Large(i) || i.Supply == Supply.ZeroRated)).ToList();
        if (cdnur.Count > 0)
        {
            sb.AppendLine("## GSTR-1 table 9B: notes to unregistered clients (large and export)");
            Table(sb, "4,3,2,2,3,3,2,2,2", "Place;Note number;Date;Type;Against;Value (₹);IGST;CGST;SGST", cdnur.Select(NoteRow));
        }
        var late = CreditNotes.Live(db).Where(n => n.NoTaxAdjust && period.Has(n.Date)).Select(n => n.Number).ToList();
        if (late.Count > 0) sb.AppendLine("Credit notes past the date for adjusting tax, left out of the returns: " + string.Join(", ", late) + ".");

        foreach (var (title, list) in new[] { ("GSTR-1 table 11A: advances received and not yet billed", r.Received), ("GSTR-1 table 11B: earlier advances billed or refunded", r.Used) })
        {
            sb.AppendLine("## " + title);
            Table(sb, "4,2,3,3,3,3", "Place of supply;Rate;Value (₹);IGST;CGST;SGST",
                list.GroupBy(x => (x.Place, x.Advance.GstRate)).Select(g => (string[])[States.Name(g.Key.Place), $"{g.Key.GstRate:0.##}%", M(g.Sum(x => x.Value)), .. Heads(Gst.Sum(g.Select(x => x.Tax)))]));
        }

        sb.AppendLine("## GSTR-1 table 12: summary by service code");
        Table(sb, "2,3,2,3,2,2,2", "Table;SAC;Rate;Value (₹);IGST;CGST;SGST",
            r.Codes().Select(x => (string[])[x.To, x.Sac, $"{x.Rate:0.##}%", M(x.Value), .. Heads(x.Tax)]));

        sb.AppendLine("## GSTR-1 table 13: documents issued");
        Table(sb, "4,3,3,2,2", "Document;From;To;Number;Cancelled",
            r.Documents().Select(x => (string[])[x.Kind, x.From, x.To, x.Total.ToString(), x.Cancelled.ToString()]));

        // GSTR-3B
        sb.AppendLine("## GSTR-3B table 3.1: outward supplies and reverse charge");
        var outward = r.Outward;
        var rcmTax = r.RcmTax;
        Table(sb, "6,3,2,2,2", "Supplies;Value (₹);IGST;CGST;SGST",
        [
            ["3.1(a) Taxable supplies", M(r.OutwardValue), .. Heads(outward)],
            ["3.1(b) Zero rated", M(r.ZeroValue), M(r.ZeroTax), "-", "-"],
            ["3.1(c) Exempt supplies", M(exempt.Sum(x => x.Value)), "-", "-", "-"],
            ["3.1(d) Inward supplies on reverse charge", M(r.ReverseChargeBought.Sum(e => e.Amount)), .. Heads(rcmTax)],
            ["Our supplies on which the client pays", M(r.OnClient), "-", "-", "-"],
        ]);

        sb.AppendLine("## GSTR-3B table 3.2: inter-State supplies to unregistered persons");
        Table(sb, "5,3,3", "Place of supply;Value (₹);IGST",
            r.Far.Select(x => (string[])[States.Name(x.Place), M(x.Value), M(x.Igst)]));

        sb.AppendLine("## Input tax credit, to check against GSTR-2B");
        Table(sb, "4,3,2,4,3,2,2,2", "Supplier GSTIN;Invoice;Date;Supplier;Value (₹);IGST;CGST;SGST",
            r.Credits.Select(c => (string[])[c.Gstin.Length > 0 ? c.Gstin : c.ReverseCharge ? "Unregistered" : "MISSING", c.Number.Length > 0 ? c.Number : "MISSING",
                D(c.Date), c.Supplier + (c.Blocked ? " (blocked)" : ""), M(c.Value), .. Heads(c.Tax)]));

        var reversed = r.Reversed;
        var (unpaid, regained) = r.Unpaid;
        sb.AppendLine("## GSTR-3B table 4: input tax credit");
        var rows = new List<string[]>
        {
            (string[])["4(A) Credit available, with reverse charge and blocked credit", .. Heads(r.Claimed)],
            (string[])["4(B)(1) Reversed for exempt work, rule 42", .. Heads(reversed.Exempt)],
            (string[])["4(B)(1) Reversed on capital goods, rule 43", .. Heads(reversed.Capital)],
            (string[])["4(B)(1) Blocked credit, section 17(5)", .. Heads(r.Blocked)],
            (string[])["4(B)(2) Reversed, supplier unpaid after 180 days", .. Heads(unpaid)],
            (string[])["4(D)(1) Of which reclaimed now it is paid", .. Heads(regained)],
            (string[])["4(C) Net credit", .. Heads(r.NetCredit)],
        };
        if (reversed.YearEnd.Total != 0) rows.Insert(3, ["4(B)(1) Year-end recalculation, rule 42(2)", .. Heads(reversed.YearEnd)]);
        Table(sb, "6,2,2,2", "Item;IGST;CGST;SGST", rows);

        var (cash, left) = SetOff(r.Due, r.NetCredit);
        sb.AppendLine("## GSTR-3B table 6: payment of tax");
        Table(sb, "6,2,2,2", "Item;IGST;CGST;SGST",
        [
            ["Tax on supplies", .. Heads(r.Due)],
            ["Paid from credit, IGST credit first", .. Heads(r.Due - cash)],
            ["Pay in cash", .. Heads(cash)],
            ["Reverse charge, also in cash", .. Heads(rcmTax)],
            ["Credit carried forward", .. Heads(left)],
        ]);
        var gstTds = db.Receipts.Where(x => x.GstTds > 0 && period.Has(x.Date)).ToList();
        if (gstTds.Count > 0)
        {
            sb.AppendLine("## GST deducted by government clients, to accept on the portal");
            Table(sb, "3,3,5,3", "Date;Invoice;Client;GST TDS (₹)",
                gstTds.Select(x => (string[])[D(x.Date), db.Invoice(x.InvoiceId)?.Number ?? "", db.Client(db.Invoice(x.InvoiceId)?.ClientId)?.Name ?? "", M(x.GstTds)]));
        }
        sb.AppendLine("Not included: credit brought forward from earlier periods (see the electronic credit ledger), and interest and late fee (see GST returns).");
    }

    public static void Composition(StringBuilder sb, Database db, Period period)
    {
        var p = db.Practice;
        var bills = Supplies(db, period, GstMode.Composition).Where(i => i.Supply == Supply.Taxable).Sum(i => i.Taxable);
        var unbilled = db.Incomes.Where(e => period.Has(e.Date) && e.Supply == Supply.Taxable && StatusOf(db, e.GstStatus) == GstMode.Composition).Sum(e => e.Amount);
        var (received, used) = AdvanceRows(db, period, GstMode.Composition);
        var advances = received.Sum(x => x.Amount) - used.Sum(x => x.Amount);
        var turnover = bills + unbilled + advances;
        var tax = Gst.Of(Money.Round(turnover * p.CompositionRate / 100m), false);
        var rcm = db.Expenses.Where(e => e.ReverseCharge && e.RcmTax > 0 && period.Has(e.Date) && StatusOf(db, e.GstStatus) == GstMode.Composition).ToList();
        var rcmTax = Gst.Sum(rcm.Select(e => Gst.Of(e.RcmTax, Inter(db, e.InterState, e.SupplierGstin))));
        var due = tax + rcmTax;

        sb.AppendLine("## CMP-08 (quarter) and GSTR-4 (year)");
        Table(sb, "6,3,2,2,2", "Item;Value (₹);IGST;CGST;SGST",
        [
            ["Outward supplies, with advances", M(turnover), M(0), M(tax.C), M(tax.S)],
            ["Inward supplies on reverse charge", M(rcm.Sum(e => e.Amount)), M(rcmTax.I), M(rcmTax.C), M(rcmTax.S)],
            ["Tax payable", "", M(due.I), M(due.C), M(due.S)],
        ]);
        sb.AppendLine($"Total to pay: {Money.Rs(due.Total)}, at {p.CompositionRate:0.##}% on turnover and the normal rate on reverse charge.");
        if (advances != 0) sb.AppendLine($"Advances in the turnover: {Money.Rs(advances)}.");
        if (rcm.Count > 0)
        {
            sb.AppendLine("## GSTR-4: purchases on reverse charge");
            Table(sb, "3,2,5,3,3", "Supplier GSTIN;Date;Supplier;Value (₹);GST (₹)",
                rcm.Select(e => (string[])[e.SupplierGstin.Length > 0 ? e.SupplierGstin : "Unregistered", D(e.Date), e.Vendor, M(e.Amount), M(e.RcmTax)]));
        }
        sb.AppendLine("Not included: interest and late fee.");
    }
}
