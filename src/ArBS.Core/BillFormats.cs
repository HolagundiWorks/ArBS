using System.Text;

namespace ArBS.Core;

/// <summary>
/// The four bill layouts. Without GST: a bill on the practice's letterhead. Composition: a Bill of
/// Supply. Regular GST: a Tax Invoice with the tax broken up. Proforma: a request for payment.
/// </summary>
public static partial class Documents
{
    public static string InvoiceTitle(GstMode mode) => mode switch
    {
        GstMode.Regular => "TAX INVOICE",
        GstMode.Composition => "BILL OF SUPPLY",
        _ => "INVOICE",
    };

    public static string Title(Invoice inv) =>
        inv.GstMode == GstMode.Regular && inv.Supply == Supply.Exempt ? "BILL OF SUPPLY"
        : inv.DebitFor != null ? "DEBIT NOTE" : InvoiceTitle(inv.GstMode);


    private static void ReverseCharge(StringBuilder sb, Invoice inv)
    {
        if (inv.Supply == Supply.ReverseCharge)
            sb.AppendLine($"Tax payable on reverse charge: Yes. GST of {Money.Rs(inv.RcmTax)} at {inv.GstRate:0.##}% is payable by the recipient and is not included above.");
    }

    public static string Invoice(Database db, Invoice inv) => InvoiceFrom(Printable.Of(db), Printable.Of(inv));

    private static string InvoiceFrom(Database db, Invoice inv) => inv.GstMode switch
    {
        // A service invoice goes in duplicate: the original to the client, the second copy kept.
        GstMode.Regular => inv.Supply == Supply.Exempt ? BillOfSupply(db, inv) : Copies(TaxInvoice(db, inv)),
        GstMode.Composition => BillOfSupply(db, inv),
        _ => LetterheadInvoice(Unregistered(db), inv),
    };

    private static Database Unregistered(Database copy)
    {
        (copy.Practice.Gstin, copy.Practice.GstMode) = ("", GstMode.Unregistered);
        return copy;
    }

    private static string Copies(string original) =>
        original + "@newcopy\n" + original.Replace("> Original for recipient", "> Duplicate for supplier");

    /// <summary>Typed text must not be taken for a layout command.</summary>
    private static string Plain(string s) => string.Join("\n", s.Replace("\r", "").Split('\n')
        // A leading space is enough: every layout command must start the line.
        .Select(line => line.Length > 0 && "@#|^>-".Contains(line[0]) ? " " + line : line));

    private static string OneLine(string s) => s.Replace("\r", "").Replace("\n", ", ");
    private static string State(string code) => $"{States.Name(code)} ({code})";
    private static string Cancelled(Invoice inv) => inv.Status == InvoiceStatus.Cancelled ? " (CANCELLED)" : "";

    private static string Describe(InvoiceLine l) =>
        l.Description + (l.PureAgent ? " (reimbursement as pure agent)" : "");

    private static void Payment(StringBuilder sb, Database db, Invoice inv)
    {
        sb.AppendLine("Amount in words: " + Money.InWords(inv.Total));
        if (inv.Notes.Length > 0) sb.AppendLine(Plain(inv.Notes));
        if (BankAccounts.For(db, inv) is not { } account || !account.Lines().Any()) return;
        sb.AppendLine("## Payment details");
        foreach (var line in account.Lines()) sb.AppendLine(Plain(line));
        if (BankAccounts.UpiLink(db, inv) is { } link)
        {
            sb.AppendLine("Scan the code to pay by UPI" + (inv.QrAmount ? "" : " (enter the amount)"));
            sb.AppendLine("@qr 24 " + link);
        }
    }

    /// <summary>Where the stages billed stand against the whole fee of the project.</summary>
    private static void FeeStatement(StringBuilder sb, Invoice inv)
    {
        if (inv.FeeTotal <= 0) return;
        var now = inv.Lines.Where(l => l.StageKey != null).Sum(l => l.Amount);
        sb.AppendLine("## Professional fee statement");
        sb.AppendLine("Fee basis: " + OneLine(inv.FeeBasis));
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 1,1,1,1");
        sb.AppendLine("|! Total fee (₹) | Billed earlier (₹) | This bill (₹) | Balance (₹) |");
        Row(sb, Money.Format(inv.FeeTotal), Money.Format(inv.FeeBefore), Money.Format(now), Money.Format(Math.Max(0, inv.FeeTotal - inv.FeeBefore - now)));
    }

    private static void Signature(StringBuilder sb, Practice p)
    {
        sb.AppendLine("> For " + (p.Name.Length > 0 ? p.Name : p.Architect));
        sb.AppendLine("@space 9");
        var architect = p.Architect.Length == 0 ? "" : $": Ar. {p.Architect}" + (p.CoaNumber.Length > 0 ? $", COA Reg. No. {p.CoaNumber}" : "");
        sb.AppendLine("> Authorised signatory" + architect);
    }

    /// <summary>Supplier, document and recipient boxes shared by the two GST formats.</summary>
    private static void GstHeader(StringBuilder sb, Database db, Invoice inv, string title, string declaration)
    {
        var p = db.Practice;
        var c = db.Client(inv.ClientId) ?? new Client();
        var prj = db.Project(inv.ProjectId);
        var design = p.Design;
        if (design.Template == Template.Classic)
        {
            sb.AppendLine("# " + title + Cancelled(inv));
            if (declaration.Length > 0) sb.AppendLine("^ " + declaration);
        }
        else
        {
            // Logo (or name) to the left, the title large to the right.
            sb.AppendLine("@split");
            sb.AppendLine("@align Left");
            if (p.Letterhead == LetterheadStyle.Typed && design.HeaderText.Trim().Length == 0)
                sb.AppendLine(design.ShowLogo && p.LogoImage.Length > 0
                    ? $"@image {Math.Clamp(design.LogoHeightMm, 8, 60)} {p.LogoImage}"
                    : "# " + (p.Name.Length > 0 ? p.Name : p.Architect));
            sb.AppendLine("@column");
            sb.AppendLine("@align Right");
            sb.AppendLine("# " + title + Cancelled(inv));
            sb.AppendLine($"^ No. {inv.Number} · {inv.Date:dd-MM-yyyy}");
            sb.AppendLine("@endsplit");
            sb.AppendLine("@align Centre");
            if (declaration.Length > 0) sb.AppendLine("^ " + declaration);
        }
        sb.AppendLine("> Original for recipient");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 3,2");
        sb.AppendLine($"|! {Cell(p.Name.Length > 0 ? p.Name : p.Architect)} | {title} details |");
        Row(sb, $"{p.Architect}, Architect (COA {p.CoaNumber})", "Number: " + inv.Number);
        Row(sb, OneLine(p.Address), "Date: " + inv.Date.ToString("dd-MM-yyyy"));
        Row(sb, "GSTIN: " + p.Gstin + (p.Pan.Length > 0 ? "   PAN: " + p.Pan : ""), "State: " + State(p.StateCode));
        Row(sb, string.Join("   ", new[] { p.Phone, p.Email }.Where(s => s.Length > 0)), "Place of supply: " + State(inv.PlaceOfSupply));
        sb.AppendLine("@space 2");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 3,2");
        var source = db.Source(inv.IncomeSourceId);
        sb.AppendLine($"|! Details of recipient | {(source is null ? "Project" : Income.Name(source.Kind))} |");
        Row(sb, c.Name, source?.Name ?? prj?.Title ?? "-");
        Row(sb, OneLine(c.Address), OneLine(source?.Address ?? prj?.SiteAddress ?? ""));
        Row(sb, "GSTIN: " + (c.Gstin.Length > 0 ? c.Gstin : "Unregistered"), "Type of income: " + Income.TypeOf(db, inv));
        Row(sb, c.Country.Length > 0 ? "Country: " + c.Country : "State: " + State(c.StateCode), "");
        sb.AppendLine("@space 2");
        if (inv.Irn.Length > 0)
        {
            sb.AppendLine($"IRN: {inv.Irn}");
            if (inv.AckNo.Length > 0) sb.AppendLine($"Acknowledgement no. {inv.AckNo}" + (inv.AckDate is { } at ? $" dated {at:dd-MM-yyyy}" : ""));
            if (inv.SignedQr.Length > 0) sb.AppendLine("@qr 40 " + inv.SignedQr);
        }
    }

    private static string TaxInvoice(Database db, Invoice inv)
    {
        var p = db.Practice;
        var sb = new StringBuilder();
        Artwork(sb, p);
        GstHeader(sb, db, inv, inv.DebitFor != null ? "DEBIT NOTE" : "TAX INVOICE",
            (inv.Supply == Supply.ZeroRated ? "Supply meant for export or to SEZ " + (inv.WithTax ? "on payment of integrated tax." : "under letter of undertaking " + p.Lut + " without payment of integrated tax.")
            : db.Invoice(inv.DebitFor) is { } original ? $"Against invoice {original.Number} dated {original.Date:dd-MM-yyyy}" : ""));
        var inter = inv.Igst > 0;
        var half = inv.GstRate / 2;
        sb.AppendLine("@grid");
        sb.AppendLine(inter ? "@cols 1,7,2,3,3,3" : "@cols 1,6,2,3,2.5,2.5,3");
        sb.AppendLine(inter
            ? $"|! No. | Description of service | HSN/SAC | Value (₹) | IGST {inv.GstRate:0.##}% | Amount (₹) |"
            : $"|! No. | Description of service | HSN/SAC | Value (₹) | CGST {half:0.##}% | SGST {half:0.##}% | Amount (₹) |");
        var n = 1;
        decimal cgstLeft = inv.Cgst, sgstLeft = inv.Sgst, igstLeft = inv.Igst;
        var lastTaxed = inv.Lines.FindLastIndex(l => !l.PureAgent);
        for (var i = 0; i < inv.Lines.Count; i++)
        {
            var l = inv.Lines[i];
            // The last taxed line takes the remainder, so that the columns add up to the totals.
            decimal Share(decimal rate, ref decimal left)
            {
                var v = l.PureAgent ? 0 : i == lastTaxed ? left : Money.Round(l.Amount * rate / 100m);
                left -= v;
                return v;
            }
            if (inter)
            {
                var ig = Share(inv.GstRate, ref igstLeft);
                Row(sb, (n++).ToString(), Describe(l), GstReturns.SacOf(db, inv.Sac, inv.IncomeSourceId), Money.Format(l.Amount), Money.Format(ig), Money.Format(l.Amount + ig));
            }
            else
            {
                var cg = Share(half, ref cgstLeft);
                var sg = Share(half, ref sgstLeft);
                Row(sb, (n++).ToString(), Describe(l), GstReturns.SacOf(db, inv.Sac, inv.IncomeSourceId), Money.Format(l.Amount), Money.Format(cg), Money.Format(sg), Money.Format(l.Amount + cg + sg));
            }
        }
        sb.AppendLine("@space 2");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 3,1");
        Row(sb, "Taxable value", Money.Format(inv.Taxable));
        if (inv.NonTaxable > 0) Row(sb, "Reimbursements as pure agent (not taxable)", Money.Format(inv.NonTaxable));
        if (inter) Row(sb, $"IGST @ {inv.GstRate:0.##}%", Money.Format(inv.Igst));
        else
        {
            Row(sb, $"CGST @ {half:0.##}%", Money.Format(inv.Cgst));
            Row(sb, $"SGST @ {half:0.##}%", Money.Format(inv.Sgst));
        }
        if (inv.RoundOff != 0) Row(sb, "Round off", Money.Format(inv.RoundOff));
        sb.AppendLine($"|! Invoice total (₹) | {Money.Format(inv.Total)} |");
        sb.AppendLine("@space 2");
        if (inv.Supply == Supply.ReverseCharge) ReverseCharge(sb, inv);
        else sb.AppendLine("Tax payable on reverse charge: No");
        FeeStatement(sb, inv);
        Payment(sb, db, inv);
        Signature(sb, p);
        return sb.ToString();
    }

    private static string BillOfSupply(Database db, Invoice inv)
    {
        var p = db.Practice;
        var sb = new StringBuilder();
        Artwork(sb, p);
        GstHeader(sb, db, inv, "BILL OF SUPPLY", inv.GstMode == GstMode.Composition
            ? "Composition taxable person, not eligible to collect tax on supplies." : "Exempt supply");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 1,8,2,3");
        sb.AppendLine("|! No. | Description of service | HSN/SAC | Value (₹) |");
        var n = 1;
        foreach (var l in inv.Lines) Row(sb, (n++).ToString(), Describe(l), GstReturns.SacOf(db, inv.Sac, inv.IncomeSourceId), Money.Format(l.Amount));
        if (inv.RoundOff != 0) Row(sb, "", "Round off", "", Money.Format(inv.RoundOff));
        sb.AppendLine($"|! | Total | | {Money.Format(inv.Total)} |");
        sb.AppendLine();
        ReverseCharge(sb, inv);
        FeeStatement(sb, inv);
        Payment(sb, db, inv);
        Signature(sb, p);
        return sb.ToString();
    }

    private static decimal Rate(Expense e) => e.Amount == 0 ? 0 : Math.Round(e.RcmTax * 100 / e.Amount, 1);

    /// <summary>The practice's own invoice for a purchase on which it pays the tax.</summary>
    public static string SelfInvoice(Database db, Expense e)
    {
        db = Printable.Of(db);
        e = Printable.Of(e);
        var p = db.Practice;
        var sb = new StringBuilder();
        Letterhead(sb, p);
        sb.AppendLine("# Self-invoice (reverse charge)");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,4");
        Row(sb, "Number and date", $"{e.SelfInvoice} dated {e.Date:dd-MM-yyyy}");
        Row(sb, "Supplier", e.Vendor + (e.SupplierGstin.Length > 0 ? ", GSTIN " + e.SupplierGstin : ", unregistered"));
        if (e.SupplierAddress.Length > 0) Row(sb, "Supplier's address", OneLine(e.SupplierAddress));
        Row(sb, "Recipient", p.Name + ", " + OneLine(p.Address) + ", GSTIN " + p.Gstin);
        Row(sb, "Description", (e.Category + " " + e.Description).Trim());
        if (e.Sac.Length > 0) Row(sb, "HSN/SAC", e.Sac);
        GstParticulars.Place(sb, p.StateCode);
        Row(sb, "Value", Money.Format(e.Amount));
        GstParticulars.Tax(sb, Rate(e), e.RcmTax, GstReturns.Inter(db, e.InterState, e.SupplierGstin));
        Row(sb, "Tax payable on reverse charge", "Yes, by the recipient");
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }

    /// <summary>Given to a supplier paid for a purchase on reverse charge (section 31(3)(g)).</summary>
    public static string PaymentVoucher(Database db, Expense e)
    {
        db = Printable.Of(db);
        e = Printable.Of(e);
        var p = db.Practice;
        var sb = new StringBuilder();
        Letterhead(sb, p);
        sb.AppendLine("# Payment voucher");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,4");
        Row(sb, "Number and date", $"{e.Voucher} dated {e.Date:dd-MM-yyyy}");
        Row(sb, "Paid to", e.Vendor + (e.SupplierGstin.Length > 0 ? ", GSTIN " + e.SupplierGstin : ", unregistered"));
        if (e.SupplierAddress.Length > 0) Row(sb, "Supplier's address", OneLine(e.SupplierAddress));
        Row(sb, "Paid by", p.Name + ", " + OneLine(p.Address) + ", GSTIN " + p.Gstin);
        GstParticulars.Place(sb, p.StateCode);
        Row(sb, "Towards", (e.Category + " " + e.Description).Trim());
        Row(sb, "Against self-invoice", e.SelfInvoice);
        Row(sb, "Amount paid", Money.Format(e.Amount));
        GstParticulars.Tax(sb, Rate(e), e.RcmTax, GstReturns.Inter(db, e.InterState, e.SupplierGstin));
        Row(sb, "Tax payable on reverse charge", "Yes, by us");
        Row(sb, "Mode", e.Mode);
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }

    private static string LetterheadInvoice(Database db, Invoice inv)
    {
        var p = db.Practice;
        var sb = new StringBuilder();
        Letterhead(sb, p);
        sb.AppendLine("## INVOICE" + Cancelled(inv));
        Addressed(sb, db, inv, "Invoice no: ");
        sb.AppendLine("Dear Sir/Madam,");
        sb.AppendLine("Kindly arrange payment of the following" + (Income.KindOf(db, inv) is null ? " towards professional services." : "."));
        Particulars(sb, db, inv);
        FeeStatement(sb, inv);
        Payment(sb, db, inv);
        sb.AppendLine("Not registered under GST; no tax is charged.");
        ReverseCharge(sb, inv);
        Closing(sb, p);
        return sb.ToString();
    }

    public static string Proforma(Database db, Invoice inv)
    {
        db = Printable.Of(db);
        inv = Printable.Of(inv);
        if (inv.GstMode == GstMode.Unregistered) (db.Practice.Gstin, db.Practice.GstMode) = ("", GstMode.Unregistered);
        var p = db.Practice;
        var sb = new StringBuilder();
        Letterhead(sb, p);
        sb.AppendLine("## PROFORMA INVOICE");
        Addressed(sb, db, inv, "Proforma no: ");
        sb.AppendLine("This is not a tax invoice or a bill. The invoice will be issued when the payment is received or the service is billed.");
        Particulars(sb, db, inv);
        FeeStatement(sb, inv);
        Payment(sb, db, inv);
        if (inv.GstMode == GstMode.Regular) sb.AppendLine("GST is shown at the present rate; the tax invoice will carry the rate on its date of issue.");
        if (inv.GstMode == GstMode.Composition) sb.AppendLine("Composition taxable person, not eligible to collect tax on supplies.");
        Closing(sb, p);
        return sb.ToString();
    }

    private static void Addressed(StringBuilder sb, Database db, Invoice inv, string numberLabel)
    {
        var c = db.Client(inv.ClientId) ?? new Client();
        sb.AppendLine("@cols 3,2");
        Row(sb, "To: " + c.Name, numberLabel + inv.Number);
        Row(sb, OneLine(c.Address), "Date: " + inv.Date.ToString("dd-MM-yyyy"));
        Row(sb, "", "Type of income: " + Income.TypeOf(db, inv));
        if (inv.GstMode != GstMode.Unregistered && c.Gstin.Length > 0) Row(sb, "GSTIN " + c.Gstin, "");
        sb.AppendLine();
        if (db.Project(inv.ProjectId) is { } prj)
            sb.AppendLine($"Subject: Professional fee for {prj.Title}" + (prj.SiteAddress.Length > 0 ? ", " + OneLine(prj.SiteAddress) : ""));
    }

    private static void Particulars(StringBuilder sb, Database db, Invoice inv)
    {
        sb.AppendLine("@cols 1,7,2,3");
        sb.AppendLine("|! No. | Particulars | HSN/SAC | Amount (₹) |");
        var n = 1;
        foreach (var l in inv.Lines) Row(sb, (n++).ToString(), Describe(l), GstReturns.SacOf(db, inv.Sac, inv.IncomeSourceId), Money.Format(l.Amount));
        if (inv.Igst > 0) Row(sb, "", $"IGST @ {inv.GstRate:0.##}%", "", Money.Format(inv.Igst));
        if (inv.Cgst > 0)
        {
            Row(sb, "", $"CGST @ {inv.GstRate / 2:0.##}%", "", Money.Format(inv.Cgst));
            Row(sb, "", $"SGST @ {inv.GstRate / 2:0.##}%", "", Money.Format(inv.Sgst));
        }
        if (inv.RoundOff != 0) Row(sb, "", "Round off", "", Money.Format(inv.RoundOff));
        sb.AppendLine($"|! | Total | | {Money.Format(inv.Total)} |");
        sb.AppendLine();
    }

    private static void Closing(StringBuilder sb, Practice p)
    {
        sb.AppendLine();
        sb.AppendLine("Yours faithfully,");
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine($"{p.Architect}, Architect");
    }
}
