using System.Globalization;

namespace ArBS.Core;

/// <summary>One of the practice's own bank accounts.</summary>
public class BankAccount : Entity
{
    public string Label { get; set; } = "";
    public string Holder { get; set; } = "";
    public string BankName { get; set; } = "";
    public string Number { get; set; } = "";
    public string Ifsc { get; set; } = "";
    public string Branch { get; set; } = "";
    public string UpiId { get; set; } = "";
    /// <summary>Further lines to print, as typed.</summary>
    public string Details { get; set; } = "";

    public IEnumerable<string> Lines()
    {
        if (Holder.Length > 0) yield return "Account name: " + Holder;
        if (BankName.Length > 0) yield return "Bank: " + BankName + (Branch.Length > 0 ? ", " + Branch : "");
        if (Number.Length > 0) yield return "Account no: " + Number;
        if (Ifsc.Length > 0) yield return "IFSC: " + Ifsc;
        foreach (var line in Details.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)) yield return line;
        if (UpiId.Length > 0) yield return "UPI: " + UpiId;
    }
}

public static class BankAccounts
{
    /// <summary>A bill's choice to print no account at all.</summary>
    public const string None = "none";

    public static BankAccount? Default(Database db) =>
        db.BankAccounts.FirstOrDefault(a => a.Id == db.Practice.DefaultBankAccountId) ?? db.BankAccounts.FirstOrDefault();

    public static BankAccount? For(Database db, Invoice inv) =>
        inv.BankAccountId == None ? null : db.BankAccounts.FirstOrDefault(a => a.Id == inv.BankAccountId) ?? Default(db);

    /// <summary>Fixes the account at the time of issue, so that a later default does not change the bill.</summary>
    public static void Settle(Database db, Invoice inv)
    {
        if (inv.BankAccountId.Length == 0) inv.BankAccountId = Default(db)?.Id ?? "";
    }

    /// <summary>The text a UPI app reads from the QR code. Null when there is nothing to pay by UPI.</summary>
    public static string? UpiLink(Database db, Invoice inv)
    {
        if (For(db, inv) is not { UpiId.Length: > 0 } account || inv.Status == InvoiceStatus.Cancelled) return null;
        var paid = db.Receipts.Where(r => r.InvoiceId == inv.Id).Sum(r => r.Amount + r.Tds);
        var due = inv.Total - paid;
        if (due <= 0) return null;
        var p = db.Practice;
        var payee = account.Holder.Length > 0 ? account.Holder : p.Name.Length > 0 ? p.Name : p.Architect;
        // A long name in Indian script grows ninefold in a link; keep the QR code small enough to scan.
        while (Uri.EscapeDataString(payee).Length > 120) payee = payee[..^(char.IsLowSurrogate(payee[^1]) ? 2 : 1)];
        return "upi://pay?pa=" + Uri.EscapeDataString(account.UpiId).Replace("%40", "@")
             + "&pn=" + Uri.EscapeDataString(payee)
             + (inv.QrAmount ? "&am=" + due.ToString("0.00", CultureInfo.InvariantCulture) : "")
             + "&cu=INR&tn=" + Uri.EscapeDataString(inv.Number);
    }

    /// <summary>Carries the single bank details box of earlier versions into the list of accounts.</summary>
    public static void Migrate(Database db)
    {
        var p = db.Practice;
        if (db.BankAccounts.Count == 0 && (p.BankDetails.Length > 0 || p.Upi.Length > 0))
            db.BankAccounts.Add(new BankAccount { Id = "first", Label = "Main account", Details = p.BankDetails, UpiId = p.Upi });
        (p.BankDetails, p.Upi) = ("", "");
    }
}
