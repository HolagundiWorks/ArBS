using System.Globalization;

namespace ArBS.Core;

public static class Money
{
    public static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static string Format(decimal v) => v.ToString("N2", India);

    public static string Rs(decimal v) => "₹" + Format(v);

    private static readonly string[] Ones =
    [
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven",
        "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen",
    ];
    private static readonly string[] Tens =
        ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    private static string Number(long n)
    {
        var parts = new List<string>();
        if (n >= 10_000_000) { parts.Add(Number(n / 10_000_000) + " Crore"); n %= 10_000_000; }
        if (n >= 100_000) { parts.Add(Number(n / 100_000) + " Lakh"); n %= 100_000; }
        if (n >= 1000) { parts.Add(Number(n / 1000) + " Thousand"); n %= 1000; }
        if (n >= 100) { parts.Add(Ones[n / 100] + " Hundred"); n %= 100; }
        if (n >= 20) { parts.Add(Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "")); }
        else if (n > 0) parts.Add(Ones[n]);
        return string.Join(" ", parts);
    }

    public static string InWords(decimal amount)
    {
        amount = Round(Math.Abs(amount));
        // Far beyond any bill: give figures rather than overflow.
        if (amount >= 1_000_000_000_000_000m) return "Rupees " + Format(amount) + " Only";
        var rupees = (long)Math.Truncate(amount);
        var paise = (long)((amount - rupees) * 100);
        var words = "Rupees " + (rupees == 0 ? "Zero" : Number(rupees));
        if (paise > 0) words += " and " + Number(paise) + " Paise";
        return words + " Only";
    }
}
