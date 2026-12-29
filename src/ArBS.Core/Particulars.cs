using System.Text;

namespace ArBS.Core;

/// <summary>Rows that GST documents must carry, whatever the letterhead shows (rules 46 to 53).</summary>
internal static class GstParticulars
{
    private static void Row(StringBuilder sb, string label, string value) =>
        sb.AppendLine($"| {label} | {value.Replace("|", "/").Replace("\r", "").Replace("\n", ", ")} |");

    /// <summary>Our name, address and GSTIN: a letterhead picture or printed paper cannot be relied on for them.</summary>
    public static void Supplier(StringBuilder sb, Practice p, string label = "Issued by")
    {
        Row(sb, label, (p.Name.Length > 0 ? p.Name : p.Architect) + (p.Address.Length > 0 ? ", " + p.Address : ""));
        if (p.Gstin.Length > 0) Row(sb, "Our GSTIN", p.Gstin);
    }

    public static void Place(StringBuilder sb, string code) => Row(sb, "Place of supply", $"{States.Name(code)} ({code})");

    /// <summary>Each tax head on its own row, with its rate.</summary>
    public static void Tax(StringBuilder sb, decimal rate, decimal tax, bool interState)
    {
        if (interState) { Row(sb, $"IGST @ {rate:0.##}%", Money.Format(tax)); return; }
        var central = Money.Round(tax / 2);
        Row(sb, $"CGST @ {rate / 2:0.##}%", Money.Format(central));
        Row(sb, $"SGST @ {rate / 2:0.##}%", Money.Format(tax - central));
    }
}
