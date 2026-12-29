using System.Text;

namespace ArBS.Core;

public enum GstForm { Gstr1, Gstr3B, Cmp08, Gstr4, Gstr9 }

public record Charges(DateTime Due, int DaysLate, decimal LateFee, decimal Interest, string Basis);

/// <summary>Due dates, late fee and interest. Rates can change by notification; check before paying.</summary>
public static class Penalty
{
    public static DateTime DueDate(Database db, GstForm form, Period period)
    {
        var next = period.To.AddDays(1);
        var months = (period.To.Year - period.From.Year) * 12 + period.To.Month - period.From.Month + 1;
        var early = new[] { "22", "23", "24", "26", "27", "29", "30", "31", "32", "33", "34", "35", "36", "37" }.Contains(db.Practice.StateCode);
        var fy = Billing.FinancialYear(period.To);
        return form switch
        {
            GstForm.Gstr1 => new DateTime(next.Year, next.Month, months >= 3 ? 13 : 11),
            GstForm.Gstr3B => new DateTime(next.Year, next.Month, months >= 3 ? (early ? 22 : 24) : 20),
            GstForm.Cmp08 => new DateTime(next.Year, next.Month, 18),
            GstForm.Gstr4 => new DateTime(fy + 1, 6, 30),
            _ => new DateTime(fy + 1, 12, 31),
        };
    }

    /// <param name="cash">Tax paid in cash, on which interest runs.</param>
    /// <param name="turnover">Turnover of the year before, which caps the late fee; for GSTR-9, of the year itself.</param>
    public static Charges Work(Database db, GstForm form, Period period, DateTime filed, decimal cash, decimal turnover, bool nil)
    {
        var due = DueDate(db, form, period);
        var days = Math.Max(0, (filed.Date - due).Days);
        decimal fee = 0;
        var basis = "";
        switch (form)
        {
            case GstForm.Gstr1 or GstForm.Gstr3B:
                var cap = nil ? 500m : turnover <= 1_50_00_000m ? 2000m : turnover <= 5_00_00_000m ? 5000m : 10000m;
                fee = Math.Min(days * (nil ? 20m : 50m), cap);
                basis = $"₹{(nil ? 20 : 50)} a day, at most {Money.Rs(cap)}";
                break;
            case GstForm.Gstr4:
                var most = nil ? 500m : 2000m;
                fee = Math.Min(days * (nil ? 20m : 50m), most);
                basis = $"₹{(nil ? 20 : 50)} a day, at most {Money.Rs(most)}";
                break;
            case GstForm.Gstr9:
                var (rate, share) = turnover <= 5_00_00_000m ? (50m, 0.0004m) : turnover <= 20_00_00_000m ? (100m, 0.0004m) : (200m, 0.005m);
                var limit = Money.Round(turnover * share);
                fee = Math.Min(days * rate, limit);
                basis = $"{Money.Rs(rate)} a day, at most {share * 100:0.##}% of turnover";
                break;
            default:
                basis = "CMP-08 carries no late fee, only interest";
                break;
        }
        // GSTR-1 and GSTR-9 pay no tax, so nothing runs interest.
        var interest = form is GstForm.Gstr3B or GstForm.Cmp08 or GstForm.Gstr4 ? Money.Round(cash * 0.18m * days / 365m) : 0;
        return new(due, days, fee, interest, basis);
    }

    public static string Report(Database db, GstForm form, Period period, DateTime filed, decimal cash, decimal turnover, bool nil)
    {
        db = Printable.Of(db);
        var c = Work(db, form, period, filed, cash, turnover, nil);
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Interest and late fee");
        sb.AppendLine($"^ {Name(form)} · {period.Label}");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 6,4");
        sb.AppendLine("|! Item | |");
        sb.AppendLine($"| Due date | {c.Due:dd-MM-yyyy} |");
        sb.AppendLine($"| Date of filing | {filed:dd-MM-yyyy} |");
        sb.AppendLine($"| Days late | {c.DaysLate} |");
        sb.AppendLine($"| Late fee, half CGST and half SGST | {Money.Rs(c.LateFee)} |");
        sb.AppendLine($"| Interest at 18% a year on {Money.Rs(cash)} paid in cash | {Money.Rs(c.Interest)} |");
        sb.AppendLine();
        sb.AppendLine(c.Basis + ".");
        sb.AppendLine("The portal works out the late fee itself. Waivers and extended due dates are not known to ArBS: check the notifications.");
        return sb.ToString();
    }

    public static string Name(GstForm form) => form switch { GstForm.Gstr1 => "GSTR-1", GstForm.Gstr3B => "GSTR-3B", GstForm.Cmp08 => "CMP-08", GstForm.Gstr4 => "GSTR-4", _ => "GSTR-9" };
}

/// <summary>The working for the annual return of a regular taxpayer, table by table.</summary>
public static class Gstr9
{
    public const decimal Threshold = 2_00_00_000m;

    public static string Report(Database db, int fy)
    {
        db = Printable.Of(db);
        var year = Period.Year(fy);
        var r = GstReturns.Build(db, year);
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# GSTR-9 working");
        sb.AppendLine("^ " + year.Label);

        void Table(string title, IEnumerable<(string Item, decimal Value, Gst Tax)> rows)
        {
            sb.AppendLine("## " + title);
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 7,3,2,2,2");
            sb.AppendLine("|! Item | Value (₹) | IGST | CGST | SGST |");
            foreach (var x in rows)
                sb.AppendLine($"| {x.Item} | {Money.Format(x.Value)} | {Money.Format(x.Tax.I)} | {Money.Format(x.Tax.C)} | {Money.Format(x.Tax.S)} |");
            sb.AppendLine();
        }
        (string, decimal, Gst) Of(string item, IEnumerable<Invoice> list) { var l = list.ToList(); return (item, l.Sum(i => i.Taxable), RegularReturn.TaxOf(l)); }

        var bills = r.All.Where(i => !RegularReturn.Note(i)).ToList();
        var notes = r.All.Where(i => RegularReturn.Note(i) && i.Supply is Supply.Taxable or Supply.ZeroRated).ToList();
        var taxed = bills.Where(i => i.Supply == Supply.Taxable).ToList();
        var rcm = r.ReverseChargeBought;
        Table("4: supplies on which tax is paid",
        [
            ("4A To unregistered persons", taxed.Where(i => !r.Registered(i)).Sum(i => i.Taxable) + r.Unbilled.Where(x => x.Entry.Supply == Supply.Taxable).Sum(x => x.Entry.Amount),
                RegularReturn.TaxOf(taxed.Where(i => !r.Registered(i))) + Gst.Sum(r.Unbilled.Select(x => x.Tax))),
            Of("4B To registered persons", taxed.Where(r.Registered)),
            Of("4C Exports with tax", bills.Where(i => i.Supply == Supply.ZeroRated && i.WithTax && r.Abroad(i))),
            Of("4D SEZ with tax", bills.Where(i => i.Supply == Supply.ZeroRated && i.WithTax && !r.Abroad(i))),
            ("4F Advances not yet billed", r.Received.Sum(x => x.Value) - r.Used.Sum(x => x.Value), Gst.Sum(r.Received.Select(x => x.Tax)) - Gst.Sum(r.Used.Select(x => x.Tax))),
            ("4G Inward supplies on reverse charge", rcm.Sum(e => e.Amount), r.RcmTax),
            Of("4I Credit notes (negative)", notes.Where(i => i.CreditFor != null)),
            Of("4J Debit notes", notes.Where(i => i.DebitFor != null)),
        ]);
        Table("5: supplies on which no tax is paid",
        [
            Of("5A Exports without tax", r.All.Where(i => i.Supply == Supply.ZeroRated && !i.WithTax && r.Abroad(i))),
            Of("5B SEZ without tax", r.All.Where(i => i.Supply == Supply.ZeroRated && !i.WithTax && !r.Abroad(i))),
            ("5C Our supplies on which the client pays", r.OnClient, default),
            ("5D Exempt", r.Exempt.Sum(x => x.Value), default),
        ]);

        var credits = r.Credits;
        (string, decimal, Gst) Credit(string item, Func<InputCredit, bool> which) { var l = credits.Where(which).ToList(); return (item, l.Sum(c => c.Value), Gst.Sum(l.Select(c => c.Tax))); }
        Table("6: input tax credit taken",
        [
            Credit("6B Inward supplies, services and inputs", c => !c.ReverseCharge && !c.Capital),
            Credit("6B Capital goods", c => !c.ReverseCharge && c.Capital),
            Credit("6C Reverse charge, unregistered suppliers", c => c.ReverseCharge && !Compliance.IsGstin(c.Gstin)),
            Credit("6D Reverse charge, registered suppliers", c => c.ReverseCharge && Compliance.IsGstin(c.Gstin)),
        ]);
        var reversed = r.Reversed;
        var (back, again) = r.Unpaid;
        Table("7: credit reversed",
        [
            ("7A Rule 37, unpaid after 180 days (less reclaimed)", 0, back - again),
            ("7C Rule 42, with the year-end recalculation", 0, reversed.Exempt + reversed.YearEnd),
            ("7D Rule 43, capital goods", 0, reversed.Capital),
            ("7E Section 17(5), blocked", 0, r.Blocked),
        ]);
        var yearEnd = GstCredit.YearEnd(db, fy);
        if (yearEnd.Total != 0)
            sb.AppendLine($"Year-end recalculation under rule 42(2): {Money.Rs(Math.Abs(yearEnd.Total))} {(yearEnd.Total > 0 ? "more to reverse" : "to take back")}. ArBS puts it in the return for March; " +
                          "if March is already filed, enter it in a return up to September. Interest runs from April on credit to be reversed.");

        // Table 9: month by month, carrying unused credit forward.
        Gst due = default, byCredit = default, inCash = default, carried = default;
        for (var i = 0; i < 12; i++)
        {
            var month = GstReturns.Build(db, Period.Month(year.From.AddMonths(i)));
            var (cash, left) = GstReturns.SetOff(month.Due, month.NetCredit + carried);
            (due, byCredit, inCash, carried) = (due + month.Due, byCredit + (month.Due - cash), inCash + cash + month.RcmTax, left);
        }
        sb.AppendLine("## 9: tax payable and paid, worked month by month");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 7,2,2,2");
        sb.AppendLine("|! Item | IGST | CGST | SGST |");
        foreach (var (item, g) in new[] { ("Tax on supplies", due), ("Paid from credit", byCredit), ("Paid in cash, with reverse charge", inCash), ("Credit left at the year's end", carried) })
            sb.AppendLine($"| {item} | {Money.Format(g.I)} | {Money.Format(g.C)} | {Money.Format(g.S)} |");
        sb.AppendLine();

        sb.AppendLine("## 17: outward supplies by service code");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 3,2,3,2,2,2");
        sb.AppendLine("|! SAC | Rate | Value (₹) | IGST | CGST | SGST |");
        foreach (var g in r.Codes().GroupBy(c => (c.Sac, c.Rate)))
        {
            var tax = Gst.Sum(g.Select(x => x.Tax));
            sb.AppendLine($"| {g.Key.Sac} | {g.Key.Rate:0.##}% | {Money.Format(g.Sum(x => x.Value))} | {Money.Format(tax.I)} | {Money.Format(tax.C)} | {Money.Format(tax.S)} |");
        }
        sb.AppendLine();
        var turnover = Reports.Turnover(db, fy);
        sb.AppendLine(turnover > Threshold ? "GSTR-9 is due by 31 December." : $"Turnover is {Money.Rs(turnover)}: GSTR-9 is optional up to {Money.Rs(Threshold)}.");
        sb.AppendLine("Compare with the figures the portal fills in from GSTR-1, GSTR-3B and GSTR-2B before filing. Amendments made on the portal are not known to ArBS.");
        return sb.ToString();
    }
}
