using System.Text.RegularExpressions;

namespace ArBS.Core;

/// <summary>Credit given back for one month or period, and why.</summary>
public record Reversal(Gst Exempt, Gst Capital, Gst YearEnd)
{
    public Gst Total => Exempt + Capital + YearEnd;
}

/// <summary>Blocked credit and the reversals of rules 37, 42 and 43.</summary>
public static class GstCredit
{
    private static readonly (string Pattern, string Why)[] BlockedWords =
    [
        (@"food|meals?|lunch|dinner|catering|caterer|restaurant|beverages?|snacks", "food and drink"),
        (@"motor car|car (purchase|lease|rental|hire|insurance|repairs?|service)|vehicle (insurance|repairs?|purchase)|cab hire", "motor vehicles carrying persons"),
        (@"club|gym|fitness|health (centre|club)", "club or fitness membership"),
        (@"health insurance|life insurance|mediclaim", "health or life insurance"),
        (@"gifts?|free samples?", "gifts and free samples"),
        (@"personal|holiday|vacation|leave travel", "personal use or holiday travel"),
        (@"beauty|cosmetic|plastic surgery", "beauty treatment"),
    ];

    /// <summary>Why the credit on a purchase looks blocked under section 17(5), or null. A prompt to check, not a ruling.</summary>
    public static string? BlockedReason(string text) =>
        BlockedWords.FirstOrDefault(w => Regex.IsMatch(text, $@"\b({w.Pattern})\b", RegexOptions.IgnoreCase)).Why;

    public static string? BlockedReason(Expense e) => BlockedReason($"{e.Category} {e.Vendor} {e.Description}");

    private static DateTime MonthOf(DateTime d) => new(d.Year, d.Month, 1);

    private static Gst Share(Gst g, decimal ratio) => new(Money.Round(g.I * ratio), Money.Round(g.C * ratio), Money.Round(g.S * ratio));

    /// <summary>The part of turnover that is exempt. A month without turnover takes the last month that had some.</summary>
    public static decimal Ratio(Database db, DateTime month)
    {
        for (var back = 0; back <= 12; back++)
        {
            var (exempt, total) = GstReturns.Turnover(db, Period.Month(MonthOf(month).AddMonths(-back)));
            if (total > 0) return Math.Clamp(exempt / total, 0, 1);
        }
        return 0;
    }

    private static Reversal Month(Database db, DateTime month)
    {
        var period = Period.Month(month);
        var ratio = Ratio(db, month);
        var credits = GstReturns.Credits(db, period).Where(c => !c.Capital && !c.Blocked).ToList();
        // Rule 42: what is only for exempt work goes back whole, what is common in proportion.
        var exempt = Gst.Sum(credits.Where(c => c.Use == CreditUse.ExemptOnly).Select(c => c.Tax))
                     + Share(Gst.Sum(credits.Where(c => c.Use == CreditUse.Common).Select(c => c.Tax)), ratio);
        // Rule 43: common capital goods are spread over sixty months.
        Gst capital = default;
        foreach (var a in db.Assets.Where(a => a.Gst > 0))
        {
            var age = (month.Year - a.Date.Year) * 12 + month.Month - a.Date.Month;
            var tax = Gst.Of(a.Gst, GstReturns.Inter(db, a.InterState, a.SupplierGstin));
            if (a.Use == CreditUse.ExemptOnly && age == 0) capital += tax;
            else if (a.Use == CreditUse.Common && age is >= 0 and < 60) capital += Share(tax, ratio / 60);
        }
        return new(exempt, capital, default);
    }

    /// <summary>Rule 42(2): the year worked as a whole, less what was reversed month by month. Above zero is more to give back.</summary>
    public static Gst YearEnd(Database db, int fy)
    {
        var year = Period.Year(fy);
        var (exempt, total) = GstReturns.Turnover(db, year);
        if (total <= 0) return default;
        var common = GstReturns.Credits(db, year).Where(c => !c.Capital && !c.Blocked && c.Use == CreditUse.Common).ToList();
        var whole = Share(Gst.Sum(common.Select(c => c.Tax)), Math.Clamp(exempt / total, 0, 1));
        var monthly = Gst.Sum(Enumerable.Range(0, 12).Select(i =>
        {
            var month = Period.Month(year.From.AddMonths(i));
            return Share(Gst.Sum(common.Where(c => month.Has(c.Date)).Select(c => c.Tax)), Ratio(db, month.From));
        }));
        return whole - monthly;
    }

    /// <summary>The reversals of a period of whole months. The year-end figure falls in the period ending 31 March.</summary>
    public static Reversal For(Database db, Period period)
    {
        var sum = new Reversal(default, default, default);
        for (var month = MonthOf(period.From); month <= period.To; month = month.AddMonths(1))
        {
            var one = Month(db, month);
            sum = new(sum.Exempt + one.Exempt, sum.Capital + one.Capital, sum.YearEnd);
            if (month.Month == 3) sum = sum with { YearEnd = sum.YearEnd + YearEnd(db, month.Year - 1) };
        }
        return sum;
    }

    /// <summary>
    /// Rule 37: credit given back because a supplier is unpaid 180 days after the bill, and taken again
    /// once paid. Tax paid on reverse charge is not affected.
    /// </summary>
    public static (Gst Back, Gst Again) Unpaid(Database db, Period period)
    {
        Gst back = default, again = default;
        void One(DateTime billed, DateTime? paid, Gst tax)
        {
            var day = billed.Date.AddDays(180);
            if (paid is { } p && p.Date <= day) return;
            if (period.Has(day) && day <= DateTime.Today) back += tax;
            if (paid is { } later && period.Has(later)) again += tax;
        }
        foreach (var f in db.ConsultantFees.Where(f => f.PaidBy == PaidBy.Practice && f.Gst > 0 && (f.Itc ?? db.Practice.GstMode == GstMode.Regular)))
            One(f.Date, f.Paid ? f.PaidOn : null, Gst.Of(f.Gst, GstReturns.Inter(db, false, db.Consultants.FirstOrDefault(c => c.Id == f.ConsultantId)?.Gstin ?? "")));
        foreach (var e in db.Expenses.Where(e => !e.ReverseCharge && e.GstPaid > 0 && (e.Unpaid || e.PaidLater != null) && Books.Itc(db, e)
                     && GstReturns.StatusOf(db, e.GstStatus) == GstMode.Regular))
            One(e.Date, e.Unpaid ? null : e.PaidLater, Gst.Of(e.GstPaid, GstReturns.Inter(db, e.InterState, e.SupplierGstin)));
        return (back, again);
    }
}
