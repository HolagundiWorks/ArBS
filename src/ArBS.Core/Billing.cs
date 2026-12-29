namespace ArBS.Core;

public static class States
{
    public static readonly (string Code, string Name)[] All =
    [
        ("01", "Jammu and Kashmir"), ("02", "Himachal Pradesh"), ("03", "Punjab"), ("04", "Chandigarh"),
        ("05", "Uttarakhand"), ("06", "Haryana"), ("07", "Delhi"), ("08", "Rajasthan"), ("09", "Uttar Pradesh"),
        ("10", "Bihar"), ("11", "Sikkim"), ("12", "Arunachal Pradesh"), ("13", "Nagaland"), ("14", "Manipur"),
        ("15", "Mizoram"), ("16", "Tripura"), ("17", "Meghalaya"), ("18", "Assam"), ("19", "West Bengal"),
        ("20", "Jharkhand"), ("21", "Odisha"), ("22", "Chhattisgarh"), ("23", "Madhya Pradesh"), ("24", "Gujarat"),
        ("26", "Dadra and Nagar Haveli and Daman and Diu"), ("27", "Maharashtra"), ("29", "Karnataka"),
        ("30", "Goa"), ("31", "Lakshadweep"), ("32", "Kerala"), ("33", "Tamil Nadu"), ("34", "Puducherry"),
        ("35", "Andaman and Nicobar Islands"), ("36", "Telangana"), ("37", "Andhra Pradesh"), ("38", "Ladakh"),
    ];

    public static string Name(string code) =>
        code == "96" ? "Outside India" : code == "96" ? "Outside India" : All.FirstOrDefault(s => s.Code == code).Name ?? code;
}

public record Totals(decimal Taxable, decimal NonTaxable, decimal Cgst, decimal Sgst, decimal Igst,
    decimal RoundOff, decimal Total);

public static class Billing
{
    public static Totals Calculate(GstMode mode, decimal gstRate, bool interState, IEnumerable<InvoiceLine> lines,
        Supply supply = Supply.Taxable, bool withTax = false)
    {
        var list = lines.ToList();
        var taxable = list.Where(l => !l.PureAgent).Sum(l => l.Amount);
        var non = list.Where(l => l.PureAgent).Sum(l => l.Amount);
        decimal cgst = 0, sgst = 0, igst = 0;
        // Only a regular taxpayer may collect GST. Composition and unregistered bills carry none.
        // Exports and SEZ supplies under a letter of undertaking carry no tax.
        if (mode == GstMode.Regular && (supply == Supply.Taxable || supply == Supply.ZeroRated && withTax))
        {
            // Exports and supplies to an SEZ are inter-State by law.
            if (interState || supply == Supply.ZeroRated) igst = Money.Round(taxable * gstRate / 100m);
            else cgst = sgst = Money.Round(taxable * gstRate / 200m);
        }
        var gross = taxable + non + cgst + sgst + igst;
        var total = Math.Round(gross, 0, MidpointRounding.AwayFromZero);
        return new Totals(taxable, non, cgst, sgst, igst, total - gross, total);
    }

    /// <summary>For architectural work tied to a property, the place of supply is where the property is.</summary>
    public static string PlaceOfSupply(Database db, Invoice inv) =>
        db.Source(inv.IncomeSourceId)?.StateCode
        ?? db.Project(inv.ProjectId)?.SiteStateCode
        ?? db.Client(inv.ClientId)?.StateCode
        ?? db.Practice.StateCode;

    /// <summary>No single line or bill comes near a thousand crore; anything larger is a slip of the keyboard.</summary>
    public const decimal MaxAmount = 1000_00_00_000m;

    public static int FinancialYear(DateTime d) => d.Month >= 4 ? d.Year : d.Year - 1;

    public static string FyLabel(int startYear) => $"{startYear}-{(startYear + 1) % 100:00}";

    public static string NextNumber(Database db, DateTime date) => Next(db.Invoices, db.Practice.InvoicePrefix, date);

    private static string Next(List<Invoice> list, string prefix, DateTime date)
    {
        var fy = FinancialYear(date);
        var head = $"{prefix}/{fy % 100:00}-{(fy + 1) % 100:00}/";
        var last = list
            .Where(i => i.Number.StartsWith(head, StringComparison.Ordinal))
            .Select(i => int.TryParse(i.Number[head.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        return head + (last + 1).ToString("000");
    }

    private static string? CheckDraft(Database db, Invoice inv)
    {
        var p = db.Practice;
        if (db.Client(inv.ClientId) is null) return "Choose a client.";
        if (inv.Lines.Count == 0) return "Add at least one line.";
        if (inv.Date.Date > DateTime.Today) return "A bill cannot be dated in the future.";
        var client = db.Client(inv.ClientId)!;
        if (p.GstMode == GstMode.Regular)
        {
            if (Compliance.CheckGstin(client.Gstin, client.StateCode) is { } wrong) return "The client's GSTIN needs correcting. " + wrong;
            if (client.Gstin.Length > 0 && client.Address.Trim().Length == 0)
                return "A tax invoice to a registered client must show their address. Add it under Clients.";
            if (client.Gstin.Length == 0 && client.Address.Trim().Length == 0 && inv.Lines.Sum(l => l.Amount) >= 50_000m)
                return "A bill of ₹50,000 or more to an unregistered client needs the client's address.";
        }
        if (p.GstMode != GstMode.Unregistered && (inv.Sac.Length > 0 ? inv.Sac : p.Sac).Trim().Length == 0)
            return "Enter the SAC in Settings: a GST bill must carry it.";
        if (p.GstMode == GstMode.Regular && inv.Supply == Supply.ZeroRated && !inv.WithTax && p.Lut.Trim().Length == 0)
            return "A supply without tax needs a letter of undertaking. Enter its number in Company setup, or charge IGST.";
        if (p.GstMode == GstMode.Composition)
        {
            var fy = FinancialYear(inv.Date);
            if (Reports.Turnover(db, fy - 1) > GstRules.CompositionLimit || Reports.Turnover(db, fy) + inv.Lines.Where(l => !l.PureAgent).Sum(l => l.Amount) > GstRules.CompositionLimit)
                return "Turnover is above \u20b950 lakh, so the composition scheme has ended. Change the GST status in Settings to regular.";
        }
        if (inv.Lines.Any(l => l.Amount <= 0 || string.IsNullOrWhiteSpace(l.Description)))
            return "Every line needs a description and an amount above zero.";
        if (inv.Lines.Any(l => l.Amount > MaxAmount) || inv.Lines.Sum(l => l.Amount) > MaxAmount)
            return "The amount is too large. Check the figures.";
        if (p.GstMode != GstMode.Unregistered && p.Gstin.Trim().Length != 15)
            return "Enter your 15-character GSTIN in Settings.";
        var pos = PlaceOfSupply(db, inv);
        if (p.GstMode == GstMode.Composition && pos != p.StateCode)
            return $"A composition taxpayer cannot make inter-state supplies. The place of supply is {States.Name(pos)}.";
        return null;
    }

    private static void SetTax(Database db, Invoice inv)
    {
        var p = db.Practice;
        var pos = PlaceOfSupply(db, inv);
        if (inv.Supply == Supply.ZeroRated && db.Client(inv.ClientId)?.Country.Length > 0) pos = "96";
        if (inv.Supply != Supply.ZeroRated) inv.WithTax = false;
        var t = Calculate(p.GstMode, p.GstRate, pos != p.StateCode, inv.Lines, inv.Supply, inv.WithTax);
        inv.GstMode = p.GstMode;
        inv.PlaceOfSupply = pos;
        inv.GstRate = inv.Supply == Supply.ReverseCharge || (p.GstMode == GstMode.Regular && (inv.Supply == Supply.Taxable || inv.WithTax))
             ? p.GstRate : 0;
        inv.RcmTax = inv.Supply == Supply.ReverseCharge ? Money.Round(t.Taxable * p.GstRate / 100m) : 0;
        (inv.Taxable, inv.NonTaxable, inv.Cgst, inv.Sgst, inv.Igst, inv.RoundOff, inv.Total) =
            (t.Taxable, t.NonTaxable, t.Cgst, t.Sgst, t.Igst, t.RoundOff, t.Total);
    }

    /// <summary>
    /// What the client's declared type of income makes of a new bill. A bill for a project is always
    /// professional fees, and a bill raised from an income source follows the source.
    /// </summary>
    public static (IncomeKind? Kind, string Sac, Supply Supply) ClientTerms(Database db, Invoice inv)
    {
        var own = (inv.Kind, inv.Sac, inv.Supply);
        // A debit note or a bill from a proforma already carries what was settled before.
        if (inv.IncomeSourceId != null || inv.ProjectId != null || inv.DebitFor != null || inv.Kind != null
            || db.Client(inv.ClientId) is not { } client) return own;
        var code = inv.Sac.Length > 0 ? inv.Sac : client.Sac.Length > 0 ? client.Sac
            : client.IncomeType is null ? "" : Income.CodeFor(db, client.IncomeType);
        var supply = client.IncomeType is { } kind && inv.Supply == Supply.Taxable
            ? Income.SupplyOf(db, new IncomeSource { Kind = kind, ClientId = client.Id }) : inv.Supply;
        return (client.IncomeType, code, supply);
    }

    /// <summary>Applies the client's terms and checks the draft; a refused draft is left as it was.</summary>
    private static string? Prepare(Database db, Invoice inv, bool settled = false)
    {
        var before = (inv.Kind, inv.Sac, inv.Supply);
        // A bill from a proforma keeps the terms the proforma was made on.
        if (!settled) (inv.Kind, inv.Sac, inv.Supply) = ClientTerms(db, inv);
        var error = CheckDraft(db, inv);
        if (error != null) (inv.Kind, inv.Sac, inv.Supply) = before;
        return error;
    }

    private static void RecordFeeTerms(Database db, Invoice inv)
    {
        if (inv.DebitFor != null || db.Project(inv.ProjectId) is not { TotalFee: > 0 } project || !inv.Lines.Any(l => l.StageKey != null)) return;
        var basis = project.LumpSumFee > 0 ? "Lump sum fee"
            : $"{project.FeePercent:0.##}% of the cost of works, estimated at {Money.Rs(project.CostOfWorks)}";
        inv.FeeBasis = project.Category.Length > 0 ? $"{basis} · {project.Category}" : basis;
        inv.FeeTotal = project.TotalFee;
        inv.FeeBefore = Coa.Billed(db, project.Id, includeRetainer: true);
    }

    /// <summary>Checks the draft, numbers it, freezes its tax and adds it to the books.</summary>
    public static string? Issue(Database db, Invoice inv) => Issue(db, inv, settled: false);

    private static string? Issue(Database db, Invoice inv, bool settled)
    {
        var before = (inv.Kind, inv.Sac, inv.Supply);
        if (Prepare(db, inv, settled) is { } error) return error;
        var latest = db.Invoices
            .Where(i => FinancialYear(i.Date) == FinancialYear(inv.Date))
            .Select(i => (DateTime?)i.Date.Date).Max();
        if (latest > inv.Date.Date) (inv.Kind, inv.Sac, inv.Supply) = before;
        if (latest > inv.Date.Date)
            return $"Invoice numbers run in date order. Use {latest:dd-MM-yyyy} or a later date.";

        var number = NextNumber(db, inv.Date);
        if (number.Length > 16) return "The invoice number exceeds 16 characters. Shorten the prefix in Settings.";
        inv.Number = number;
        RecordFeeTerms(db, inv);
        SetTax(db, inv);
        BankAccounts.Settle(db, inv);
        db.Invoices.Add(inv);
        return null;
    }

    /// <summary>A proforma has its own numbers and is not counted as billed or taxed.</summary>
    public static string? IssueProforma(Database db, Invoice inv)
    {
        if (Prepare(db, inv) is { } error) return error;
        inv.Number = Next(db.Proformas, "PI", inv.Date);
        RecordFeeTerms(db, inv);
        SetTax(db, inv);
        BankAccounts.Settle(db, inv);
        db.Proformas.Add(inv);
        return null;
    }

    public static bool IsConverted(Database db, Invoice proforma) =>
        db.Invoices.Any(i => i.Id == proforma.ConvertedTo && i.Status == InvoiceStatus.Issued);

    public static (string? Error, Invoice? Invoice) Convert(Database db, Invoice proforma, DateTime date)
    {
        if (IsConverted(db, proforma)) return ("An invoice has already been raised from this proforma.", null);
        if (proforma.Lines.Any(l => l.StageKey != null && proforma.ProjectId != null && Coa.IsBilled(db, proforma.ProjectId, l.StageKey)))
            return ("The stage on this proforma has already been billed.", null);
        var inv = new Invoice
        {
            Date = date, ClientId = proforma.ClientId, ProjectId = proforma.ProjectId, Notes = proforma.Notes,
            IncomeSourceId = proforma.IncomeSourceId, Kind = proforma.Kind, Supply = proforma.Supply, WithTax = proforma.WithTax, Sac = proforma.Sac,
            BankAccountId = proforma.BankAccountId, QrAmount = proforma.QrAmount,
            Lines = proforma.Lines.Select(l => new InvoiceLine
                { Description = l.Description, Amount = l.Amount, PureAgent = l.PureAgent, StageKey = l.StageKey }).ToList(),
        };
        if (Issue(db, inv, settled: true) is { } error) return (error, null);
        proforma.ConvertedTo = inv.Id;
        return (null, inv);
    }

    public static decimal Settled(Database db, Invoice inv) =>
        db.Receipts.Where(r => r.InvoiceId == inv.Id).Sum(r => r.Amount + r.Tds + r.GstTds);

    public static decimal Outstanding(Database db, Invoice inv) =>
        inv.Status == InvoiceStatus.Cancelled ? 0 : inv.Total - Settled(db, inv) - CreditNotes.Credited(db, inv);

    /// <summary>The last day for filing GSTR-1 for a bill of this date.</summary>
    public static DateTime ReturnDue(Database db, DateTime date)
    {
        var month = new DateTime(date.Year, date.Month, 1);
        return db.Reminding.Quarterly
            ? month.AddMonths(3 - (date.Month - 1) % 3).AddDays(12)
            : month.AddMonths(1).AddDays(10);
    }

    public static string? Cancel(Database db, Invoice inv)
    {
        if (inv.Status == InvoiceStatus.Cancelled) return "This invoice is already cancelled.";
        if (db.Receipts.Any(r => r.InvoiceId == inv.Id))
            return "Money has been received against this invoice. Delete those receipts first.";
        if (CreditNotes.Live(db).Any(n => n.CreditFor == inv.Id))
            return "A credit note has been issued against this invoice, so it cannot be cancelled.";
        if (db.Invoices.Any(i => i.DebitFor == inv.Id && i.Status == InvoiceStatus.Issued))
            return "A debit note has been raised against this invoice. Cancel that first.";
        if (inv.GstMode == GstMode.Regular && DateTime.Today > ReturnDue(db, inv.Date))
            return "GSTR-1 for that period has fallen due, so the invoice is taken as reported. Use a credit note.";
        inv.Status = InvoiceStatus.Cancelled;
        return null;
    }
}

public record YearSummary(
    decimal Billed, decimal TaxableTurnover, decimal Received, decimal Tds, decimal Outstanding,
    decimal Expenses, decimal GstCollected, decimal InputCredit, decimal CompositionTax, decimal OtherIncome);

public static class Reports
{
    public static YearSummary Year(Database db, int fy)
    {
        var inv = db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && Billing.FinancialYear(i.Date) == fy).ToList();
        inv.AddRange(CreditNotes.Live(db).Where(n => Billing.FinancialYear(n.Date) == fy).Select(CreditNotes.Negated));
        var rec = db.Receipts.Where(r => Billing.FinancialYear(r.Date) == fy).ToList();
        var exp = db.Expenses.Where(e => Billing.FinancialYear(e.Date) == fy && Books.IsExpense(db, e.Category)).ToList();
        var other = db.Incomes.Where(e => Billing.FinancialYear(e.Date) == fy).ToList();
        var composition = inv.Where(i => i.GstMode == GstMode.Composition && i.Supply == Supply.Taxable).Sum(i => i.Taxable)
            + (db.Practice.GstMode == GstMode.Composition ? other.Where(e => e.Supply == Supply.Taxable).Sum(e => e.Amount) : 0);
        return new YearSummary(
            inv.Sum(i => i.Total),
            inv.Sum(i => i.Taxable),
            rec.Sum(r => r.Amount) + other.Sum(e => e.Net),
            rec.Sum(r => r.Tds) + other.Sum(e => e.Tds),
            db.Invoices.Sum(i => Billing.Outstanding(db, i)),
            exp.Sum(e => e.Amount),
            inv.Sum(i => i.Cgst + i.Sgst + i.Igst),
            db.Practice.GstMode == GstMode.Regular ? exp.Sum(e => e.GstPaid) : 0,
            Money.Round(composition * db.Practice.CompositionRate / 100m),
            inv.Where(i => Income.KindOf(db, i) != null).Sum(i => i.Taxable) + other.Sum(e => e.Amount));
    }

    /// <summary>
    /// Aggregate turnover: bills and income without bills, taxable or not. Interest is left out
    /// for a composition taxpayer.
    /// </summary>
    public static decimal Turnover(Database db, int fy) =>
        db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && Billing.FinancialYear(i.Date) == fy
                && !(db.Practice.GstMode == GstMode.Composition && Income.KindOf(db, i) == IncomeKind.Interest)).Sum(i => i.Taxable)
        - CreditNotes.Live(db).Where(n => Billing.FinancialYear(n.Date) == fy).Sum(n => n.Taxable)
        + db.Incomes.Where(e => Billing.FinancialYear(e.Date) == fy
                && !(db.Practice.GstMode == GstMode.Composition && db.Source(e.SourceId)?.Kind == IncomeKind.Interest))
            .Sum(e => e.Amount);

    /// <summary>Warnings on the GST turnover limits that apply to a service provider.</summary>
    public static string? TurnoverWarning(Database db, int fy)
    {
        var turnover = Turnover(db, fy);
        var limit = GstRules.RegistrationLimit(db.Practice.StateCode);
        if (db.Practice.GstMode == GstMode.Composition && Turnover(db, fy - 1) > GstRules.CompositionLimit)
            return $"Last year's turnover was above ₹50 lakh, so composition is not available this year.";
        return db.Practice.GstMode switch
        {
            GstMode.Unregistered when turnover >= limit * 0.8m =>
                $"Turnover is {Money.Rs(turnover)}. GST registration is required above {Money.Rs(limit)}.",
            GstMode.Composition when turnover >= GstRules.CompositionLimit * 0.8m =>
                $"Turnover is {Money.Rs(turnover)}. The composition limit for services is ₹50 lakh.",
            _ => null,
        };
    }
}
