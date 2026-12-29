using System.Text;

namespace ArBS.Core;

public static class Advances
{
    public static decimal Adjusted(Database db, Advance a) => db.Receipts.Where(r => r.AdvanceId == a.Id).Sum(r => r.Amount);

    public static decimal Left(Database db, Advance a) => a.RefundedOn is null ? a.Amount - Adjusted(db, a) : 0;

    public static (string? Error, Advance? Advance) Receive(Database db, string clientId, string? projectId, DateTime date, decimal amount, string mode)
    {
        var client = db.Client(clientId);
        if (client is null) return ("Choose the client.", null);
        amount = Money.Round(amount);
        if (amount <= 0 || amount > Billing.MaxAmount) return ("Enter the amount.", null);
        if (date.Date > DateTime.Today) return ("The date cannot be in the future.", null);
        if (mode == "Cash" && amount >= Compliance.CashReceiptLimit) return ($"{Money.Rs(Compliance.CashReceiptLimit)} or more may not be received in cash.", null);
        var p = db.Practice;
        var a = new Advance { ClientId = clientId, ProjectId = projectId, Date = date, Amount = amount, Mode = mode };
        var place = db.Project(projectId)?.SiteStateCode ?? client.StateCode;
        (a.PlaceOfSupply, a.GstStatus) = (place, p.GstMode);
        // Nothing is charged on an advance for an export.
        if (p.GstMode == GstMode.Regular && client.Country.Length == 0)
        {
            // GST on an advance for services falls due on receipt, taken as included in the amount.
            (a.GstRate, a.InterState) = (p.GstRate, place != p.StateCode);
            a.Gst = Money.Round(amount * p.GstRate / (100m + p.GstRate));
        }
        db.Advances.Add(a);
        Compliance.Freeze(db);
        return (null, a);
    }

    /// <summary>Sets part of an advance against a bill of the same client.</summary>
    public static string? Adjust(Database db, Advance a, Invoice bill, DateTime date, decimal amount)
    {
        amount = Money.Round(amount);
        if (bill.ClientId != a.ClientId) return "That bill is another client's.";
        if (bill.Status == InvoiceStatus.Cancelled) return "That bill is cancelled.";
        if (date.Date < a.Date.Date || date.Date < bill.Date.Date) return "Date it on or after both the advance and the bill.";
        var most = Math.Min(Left(db, a), Billing.Outstanding(db, bill));
        if (amount <= 0 || amount > most) return $"Adjust up to {Money.Rs(Math.Max(0, most))}.";
        db.Receipts.Add(new Receipt { InvoiceId = bill.Id, Date = date, Amount = amount, Mode = Books.AdvanceMode, Reference = a.Number, AdvanceId = a.Id });
        return null;
    }

    public static string? Refund(Database db, Advance a, DateTime date)
    {
        if (a.RefundedOn != null) return "This advance has been refunded.";
        if (Adjusted(db, a) > 0) return "Part of it is set against a bill. Delete that adjustment first.";
        if (date.Date < a.Date.Date) return "The refund cannot be dated before the advance.";
        a.RefundedOn = date;
        Compliance.Freeze(db);
        return null;
    }

    /// <summary>Issued when an advance is returned without any supply (rule 51).</summary>
    public static string RefundVoucher(Database db, Advance a)
    {
        db = Printable.Of(db);
        a = Printable.Of(a);
        var client = db.Client(a.ClientId) ?? new Client();
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Refund Voucher");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,4");
        void Row(string x, string y) => sb.AppendLine($"| {x} | {y.Replace("|", "/").Replace("\r", "").Replace("\n", ", ")} |");
        Row("Number and date", $"{a.RefundNumber} dated {a.RefundedOn:dd-MM-yyyy}");
        Row("Against receipt voucher", $"{a.Number} dated {a.Date:dd-MM-yyyy}");
        GstParticulars.Supplier(sb, db.Practice);
        Row("Refunded to", client.Name + ", " + client.Address);
        if (client.Gstin.Length > 0) Row("GSTIN", client.Gstin);
        if (a.Gst > 0) GstParticulars.Place(sb, a.PlaceOfSupply.Length > 0 ? a.PlaceOfSupply : client.StateCode);
        Row("Towards", "Advance for architectural services, not supplied");
        if (a.Gst > 0)
        {
            Row("Value", Money.Format(a.Amount - a.Gst));
            GstParticulars.Tax(sb, a.GstRate, a.Gst, a.InterState);
            Row("Tax payable on reverse charge", "No");
        }
        sb.AppendLine($"|! Amount refunded | {Money.Format(a.Amount)} |");
        sb.AppendLine();
        sb.AppendLine(Money.InWords(a.Amount));
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }

    public static string Voucher(Database db, Advance a)
    {
        db = Printable.Of(db);
        a = Printable.Of(a);
        var client = db.Client(a.ClientId) ?? new Client();
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine(a.RefundedOn is null ? "# Receipt Voucher" : "# Receipt Voucher (REFUNDED)");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,4");
        void Row(string x, string y) => sb.AppendLine($"| {x} | {y.Replace("|", "/").Replace("\r", "").Replace("\n", ", ")} |");
        Row("Number and date", $"{a.Number} dated {a.Date:dd-MM-yyyy}");
        GstParticulars.Supplier(sb, db.Practice);
        Row("Received from", client.Name + ", " + client.Address);
        if (client.Gstin.Length > 0) Row("GSTIN", client.Gstin);
        Row("Towards", "Advance for architectural services" + (db.Project(a.ProjectId) is { } p ? ": " + p.Title : ""));
        Row("Mode", a.Mode);
        if (db.Practice.Gstin.Length > 0)
        {
            var at = a.PlaceOfSupply.Length > 0 ? a.PlaceOfSupply : client.StateCode;
            Row("Place of supply", $"{States.Name(at)} ({at})");
            Row("Tax payable on reverse charge", "No");
        }
        if (a.Gst > 0)
        {
            Row("Value", Money.Format(a.Amount - a.Gst));
            GstParticulars.Tax(sb, a.GstRate, a.Gst, a.InterState);
        }
        sb.AppendLine($"|! Amount received | {Money.Format(a.Amount)} |");
        sb.AppendLine();
        sb.AppendLine(Money.InWords(a.Amount));
        if (a.RefundedOn is { } back) sb.AppendLine($"Refunded on {back:dd-MM-yyyy}.");
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }
}
