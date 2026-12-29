using System.Text;

namespace ArBS.Core;

/// <summary>Credit notes against issued bills (section 34 of the CGST Act).</summary>
public static class CreditNotes
{
    public static IEnumerable<Invoice> Live(Database db) => db.CreditNotes.Where(n => n.Status == InvoiceStatus.Issued);

    public static decimal Credited(Database db, Invoice inv) => Live(db).Where(n => n.CreditFor == inv.Id).Sum(n => n.Total);

    /// <summary>A note made in error stays in the books, marked cancelled.</summary>
    public static string? Cancel(Database db, Invoice note)
    {
        if (note.Status == InvoiceStatus.Cancelled) return "This credit note is already cancelled.";
        if (db.Receipts.Any(r => r.InvoiceId == note.CreditFor && r.Amount < 0)) return "Money has been refunded on this bill. Delete the refund first.";
        note.Status = InvoiceStatus.Cancelled;
        return null;
    }

    /// <summary>What is due back to the client after credit notes on money already received.</summary>
    public static string? Refund(Database db, Invoice bill, DateTime date, decimal amount, string mode)
    {
        var owed = -Billing.Outstanding(db, bill);
        amount = Money.Round(amount);
        if (amount <= 0 || amount > owed) return owed <= 0 ? "Nothing is due back on this bill." : $"Refund up to {Money.Rs(owed)}.";
        db.Receipts.Add(new Receipt { InvoiceId = bill.Id, Date = date, Amount = -amount, Mode = mode, Reference = "Refund" });
        return null;
    }

    /// <summary>The last date for a note's tax to be adjusted: 30 November after the year of supply.</summary>
    public static DateTime TaxDeadline(Invoice inv) => new(Billing.FinancialYear(inv.Date) + 1, 11, 30);

    public static (string? Error, Invoice? Note) Issue(Database db, Invoice bill, DateTime date, decimal value, string reason)
    {
        if (bill.Status == InvoiceStatus.Cancelled) return ("This invoice is cancelled.", null);
        if (date.Date < bill.Date.Date) return ("A credit note cannot be dated before its invoice.", null);
        if (reason.Trim().Length == 0) return ("Give the reason.", null);
        var earlier = Live(db).Where(n => n.CreditFor == bill.Id).ToList();
        var left = bill.Taxable - earlier.Sum(n => n.Taxable);
        value = Money.Round(value);
        if (value <= 0 || value > left) return ($"The value must be above zero and at most {Money.Rs(left)}.", null);
        var share = value / bill.Taxable;
        var note = new Invoice
        {
            Date = date, CreditFor = bill.Id, ClientId = bill.ClientId, ProjectId = bill.ProjectId, IncomeSourceId = bill.IncomeSourceId, Kind = bill.Kind,
            Supply = bill.Supply, Sac = bill.Sac, Notes = reason.Trim(), GstMode = bill.GstMode, GstRate = bill.GstRate, PlaceOfSupply = bill.PlaceOfSupply,
            Taxable = value, Cgst = Money.Round(bill.Cgst * share), Sgst = Money.Round(bill.Sgst * share), Igst = Money.Round(bill.Igst * share),
        };
        // Crediting all that is left takes the bill's rounding with it, so nothing stays due.
        if (value == left && bill.NonTaxable == 0) note.RoundOff = bill.RoundOff - earlier.Sum(n => n.RoundOff);
        note.Total = note.Taxable + note.Cgst + note.Sgst + note.Igst + note.RoundOff;
        note.WithTax = bill.WithTax;
        note.NoTaxAdjust = date.Date > TaxDeadline(bill) && note.Cgst + note.Sgst + note.Igst > 0;
        var fy = Billing.FinancialYear(date);
        var serial = db.CreditNotes.Count(n => Billing.FinancialYear(n.Date) == fy) + 1;
        note.Number = $"CN/{fy % 100:00}-{(fy + 1) % 100:00}/{serial:000}";
        db.CreditNotes.Add(note);
        return (null, note);
    }

    /// <summary>The note with its amounts below zero, for adding into totals.</summary>
    public static Invoice Negated(Invoice n) => new()
    {
        Id = n.Id, Number = n.Number, Date = n.Date, ClientId = n.ClientId, ProjectId = n.ProjectId, IncomeSourceId = n.IncomeSourceId, Kind = n.Kind,
        Supply = n.Supply, Sac = n.Sac, GstMode = n.GstMode, GstRate = n.GstRate, PlaceOfSupply = n.PlaceOfSupply, CreditFor = n.CreditFor,
        WithTax = n.WithTax, NoTaxAdjust = n.NoTaxAdjust, Taxable = -n.Taxable, Cgst = -n.Cgst, Sgst = -n.Sgst, Igst = -n.Igst, RoundOff = -n.RoundOff, Total = -n.Total,
    };

    public static string Document(Database db, Invoice note)
    {
        db = Printable.Of(db);
        note = Printable.Of(note);
        var bill = db.Invoice(note.CreditFor);
        var client = db.Client(note.ClientId) ?? new Client();
        if (note.GstMode == GstMode.Unregistered) (db.Practice.Gstin, db.Practice.GstMode) = ("", GstMode.Unregistered);
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Credit Note" + (note.Status == InvoiceStatus.Cancelled ? " (CANCELLED)" : ""));
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,4");
        void Row(string a, string b) => sb.AppendLine($"| {a} | {b.Replace("|", "/").Replace("\r", "").Replace("\n", ", ")} |");
        Row("Number and date", $"{note.Number} dated {note.Date:dd-MM-yyyy}");
        Row("Against invoice", $"{bill?.Number} dated {bill?.Date:dd-MM-yyyy}");
        if (db.Practice.Gstin.Length > 0) GstParticulars.Supplier(sb, db.Practice);
        Row("Issued to", client.Name + ", " + client.Address);
        if (client.Gstin.Length > 0) Row("Recipient GSTIN", client.Gstin);
        if (db.Practice.Gstin.Length > 0)
        {
            Row("Recipient's State", client.Country.Length > 0 ? client.Country : $"{States.Name(client.StateCode)} ({client.StateCode})");
            GstParticulars.Place(sb, note.PlaceOfSupply);
            Row("HSN/SAC", GstReturns.SacOf(db, note.Sac, note.IncomeSourceId));
        }
        Row("Reason", note.Notes);
        sb.AppendLine();
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 5,3");
        sb.AppendLine("|! Particulars | Amount (₹) |");
        Row("Value of service credited", Money.Format(note.Taxable));
        foreach (var (name, value) in new[] { ("CGST", note.Cgst), ("SGST", note.Sgst), ("IGST", note.Igst) })
            if (value != 0) Row($"{name} at {(name == "IGST" ? note.GstRate : note.GstRate / 2):0.##}%", Money.Format(value));
        if (note.RoundOff != 0) Row("Round off", Money.Format(note.RoundOff));
        sb.AppendLine($"|! Total | {Money.Format(note.Total)} |");
        sb.AppendLine();
        sb.AppendLine(Money.InWords(note.Total));
        if (note.NoTaxAdjust) sb.AppendLine("Issued after the date for adjusting tax: the GST liability is not reduced by this note.");
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }
}
