namespace ArBS.Core;

/// <summary>The figures the dashboard draws.</summary>
public static class Insights
{
    public record Slice(string Name, decimal Value, int Count = 0);

    /// <summary>Money still due, by the age of the bill.</summary>
    public static List<Slice> Ageing(Database db, DateTime today)
    {
        var open = db.Invoices.Select(i => (Days: (today.Date - i.Date.Date).Days, Due: Billing.Outstanding(db, i))).Where(x => x.Due > 0).ToList();
        return new (string Name, int From, int To)[] { ("0–30 days", int.MinValue, 30), ("31–60 days", 31, 60), ("61–90 days", 61, 90), ("Over 90 days", 91, int.MaxValue) }
            .Select(b => (b.Name, In: open.Where(x => x.Days >= b.From && x.Days <= b.To).ToList()))
            .Select(b => new Slice(b.Name, b.In.Sum(x => x.Due), b.In.Count)).ToList();
    }

    /// <summary>The largest heads of expense in a financial year, with the rest together.</summary>
    public static List<Slice> Spending(Database db, int fy, int show = 5)
    {
        var heads = db.Expenses.Where(e => Billing.FinancialYear(e.Date) == fy && Books.IsExpense(db, e.Category))
            .GroupBy(e => e.Category).Select(g => new Slice(g.Key, g.Sum(e => e.Amount), g.Count()))
            .OrderByDescending(x => x.Value).ToList();
        if (heads.Count <= show + 1) return heads;
        return [.. heads.Take(show), new Slice("All other heads", heads.Skip(show).Sum(x => x.Value), heads.Skip(show).Sum(x => x.Count))];
    }

    /// <summary>A round figure at or above the value, for the top of a chart's scale.</summary>
    public static decimal Ceiling(decimal value)
    {
        if (value <= 0) return 1000;
        var unit = 1m;
        while (unit * 10 <= value) unit *= 10;
        return new[] { 1m, 2m, 2.5m, 5m, 10m }.Select(m => m * unit).First(x => x >= value);
    }

    /// <summary>Short rupees in thousands, lakhs and crores, for axis labels.</summary>
    public static string Short(decimal value) => value switch
    {
        >= 1_00_00_000m => $"₹{value / 1_00_00_000m:0.##}Cr",
        >= 1_00_000m => $"₹{value / 1_00_000m:0.##}L",
        >= 1_000m => $"₹{value / 1_000m:0.##}K",
        _ => $"₹{value:0.##}",
    };
}
