using System.Text;

namespace ArBS.Core;

public record Posting(string Account, decimal Debit, decimal Credit);
public record Voucher(DateTime Date, string Type, string Reference, string Narration, List<Posting> Postings);

/// <summary>Double-entry books made from the records, and the statements drawn from them.</summary>
public static class Books
{
    public const string Cash = "Cash", Bank = "Bank", Debtors = "Sundry debtors (clients)", Creditors = "Sundry creditors (consultants)",
        Fees = "Professional fees", Recovered = "Reimbursements recovered", Advances = "Advances from clients", Capital = "Capital account",
        Drawings = "Drawings (incl. own income tax)", FixedAssets = "Fixed assets", Depreciation = "Depreciation",
        HouseExpenses = "House property expenses", SupplierCreditors = "Sundry creditors (suppliers)", RcmPayable = "GST payable under reverse charge";

    public const string AdvanceMode = "Advance adjusted";

    /// <summary>Money paid out that is not a cost of the practice. Kept for entries made as expenses.</summary>
    public static readonly string[] Settlements =
        ["Deposit: TDS", "Deposit: PF", "Deposit: ESI", "Deposit: Professional tax", "Deposit: GST", Drawings, "Equipment and furniture (asset)"];

    public static readonly string[] ChallanKinds =
        ["TDS deposit", "PF", "ESI", "Professional tax", "GST", "Advance income tax", "Return filed"];

    private static readonly string[] AssetAccounts = [Cash, Bank, Debtors, "TDS receivable", "GST TDS receivable", "Input GST", FixedAssets, "Advance income tax paid", "GST paid to government"];
    private static readonly string[] LiabilityAccounts =
        [Creditors, "Output CGST", "Output SGST", "Output IGST", "TDS payable", "PF payable", "ESI payable", "Professional tax payable",
         "Other deductions from staff", "Other payables", Advances, RcmPayable, SupplierCreditors];

    public static AccountGroup Group(Database db, string account)
    {
        if (db.Accounts.FirstOrDefault(a => a.Name == account) is { } own) return own.Group;
        if (account is Fees or Recovered || account == Income.Name(IncomeKind.Commission)) return AccountGroup.ProfessionalIncome;
        if (account == Income.Name(IncomeKind.ResidentialRent) || account == Income.Name(IncomeKind.CommercialRent)) return AccountGroup.HouseProperty;
        if (account == Income.Name(IncomeKind.Interest) || account == Income.Name(IncomeKind.Other)) return AccountGroup.OtherSources;
        if (account is Capital or Drawings) return AccountGroup.Capital;
        if (account == HouseExpenses) return AccountGroup.HouseExpense;
        if (AssetAccounts.Contains(account) || account.StartsWith(Bank + ": ")) return AccountGroup.Asset;
        if (LiabilityAccounts.Contains(account)) return AccountGroup.Liability;
        return AccountGroup.Expense;
    }

    private static bool IsResult(AccountGroup g) => g is not (AccountGroup.Asset or AccountGroup.Liability or AccountGroup.Capital);

    /// <summary>Accounts offered for a journal entry.</summary>
    public static List<string> Chart(Database db) =>
        AssetAccounts.Concat(LiabilityAccounts).Append(Capital).Append(Drawings).Append(Fees).Append(Recovered)
            .Concat(Income.KindNames).Append(HouseExpenses).Append(Depreciation).Append("Bad debts written off")
            .Concat(db.Expenses.Select(e => e.Category).Where(c => !Settlements.Contains(c)))
            .Concat(db.Accounts.Select(a => a.Name)).Distinct().Order().ToList();

    /// <summary>Whether an expense belongs in the professional accounts.</summary>
    public static bool IsExpense(Database db, string category) =>
        category != HouseExpenses && (!Settlements.Contains(category)
            || category == "Deposit: GST" && db.Practice.GstMode == GstMode.Composition);

    public static bool Itc(Database db, Expense e) => !e.Blocked && (e.Itc ?? db.Practice.GstMode == GstMode.Regular);

    private static string Payable(Database db, Expense e) => e.Category switch
    {
        "Deposit: TDS" => "TDS payable",
        "Deposit: PF" => "PF payable",
        "Deposit: ESI" => "ESI payable",
        "Deposit: Professional tax" => "Professional tax payable",
        // Composition tax is the practice's own cost; a regular taxpayer's deposit settles what it collected.
        "Deposit: GST" => Itc(db, e) ? "GST paid to government" : "GST (composition tax)",
        "Equipment and furniture (asset)" => FixedAssets,
        _ => e.Category,
    };

    /// <summary>The bank an entry went through is known once it is matched with a statement line.</summary>
    private static string Through(Dictionary<string, string> matched, string id, string mode) =>
        mode.Equals("Cash", StringComparison.OrdinalIgnoreCase) ? Cash
        : matched.TryGetValue(id, out var account) && account.Length > 0 ? Bank + ": " + account : Bank;

    /// <summary>Depreciation of one asset for each financial year up to the given one.</summary>
    public static IEnumerable<(int Year, decimal Charge, decimal Closing)> Depreciate(Asset asset, int upToYear)
    {
        var value = asset.Cost;
        var first = Billing.FinancialYear(asset.Date);
        for (var year = first; year <= upToYear && value > 0; year++)
        {
            // Used for under 180 days in the year of purchase: half the rate.
            var half = year == first && (new DateTime(year + 1, 3, 31) - asset.Date.Date).Days + 1 < 180;
            var charge = Money.Round(value * asset.Rate / (half ? 200m : 100m));
            value -= charge;
            yield return (year, charge, value);
        }
    }

    public static List<Voucher> Journal(Database db)
    {
        var all = new List<Voucher>();
        var cashBasis = db.Practice.Basis == AccountingBasis.Cash;
        var matched = db.BankLines.Where(l => l.MatchId.Length > 0).GroupBy(l => l.MatchId).ToDictionary(g => g.Key, g => g.First().Account);
        void Add(DateTime date, string type, string reference, string narration, params (string Account, decimal Amount)[] parts)
        {
            // Above zero is a debit, below zero a credit.
            var postings = parts.GroupBy(p => p.Account).Select(g => (Account: g.Key, Amount: g.Sum(p => p.Amount))).Where(p => p.Amount != 0)
                .Select(p => new Posting(p.Account, Math.Max(p.Amount, 0), Math.Max(-p.Amount, 0))).ToList();
            if (postings.Count > 0) all.Add(new Voucher(date.Date, type, reference, narration, postings));
        }
        string IncomeHead(IncomeKind? kind) => kind is { } k ? Income.Name(k) : Fees;
        string ClientName(string? id) => db.Client(id)?.Name ?? "";

        void Sale(Invoice i, string type, int sign) =>
            Add(i.Date, type, i.Number, ClientName(i.ClientId),
                (Debtors, sign * i.Total), (IncomeHead(Income.KindOf(db, i)), -sign * (i.NoTaxAdjust ? i.Taxable + i.Cgst + i.Sgst + i.Igst : i.Taxable)), (Recovered, -sign * i.NonTaxable),
                ("Output CGST", i.NoTaxAdjust ? 0 : -sign * i.Cgst), ("Output SGST", i.NoTaxAdjust ? 0 : -sign * i.Sgst), ("Output IGST", i.NoTaxAdjust ? 0 : -sign * i.Igst), ("Round off", -sign * i.RoundOff));

        if (!cashBasis)
        {
            foreach (var i in db.Invoices.Where(i => i.Status == InvoiceStatus.Issued)) Sale(i, i.DebitFor is null ? "Sales" : "Debit note", 1);
            foreach (var n in CreditNotes.Live(db)) Sale(n, "Credit note", -1);
        }
        foreach (var r in db.Receipts)
        {
            var bill = db.Invoice(r.InvoiceId);
            var money = r.Mode == AdvanceMode ? Advances : Through(matched, r.Id, r.Mode);
            if (!cashBasis)
                Add(r.Date, r.Amount < 0 ? "Refund" : "Receipt", r.Voucher.Length > 0 ? r.Voucher : bill?.Number ?? "", ClientName(bill?.ClientId),
                    (money, r.Amount), ("TDS receivable", r.Tds), ("GST TDS receivable", r.GstTds), (Debtors, -r.Amount - r.Tds - r.GstTds));
            // On cash basis an advance was income when it came in, so setting it against a bill adds nothing.
            else if (bill is { Total: not 0 } && r.Mode != AdvanceMode)
            {
                var got = r.Amount + r.Tds + r.GstTds;
                decimal Share(decimal part) => Money.Round(part * got / bill.Total);
                var (other, cg, sg, ig) = (Share(bill.NonTaxable), Share(bill.Cgst), Share(bill.Sgst), Share(bill.Igst));
                Add(r.Date, "Receipt", r.Voucher.Length > 0 ? r.Voucher : bill.Number, ClientName(bill.ClientId),
                    (money, r.Amount), ("TDS receivable", r.Tds), ("GST TDS receivable", r.GstTds), (IncomeHead(Income.KindOf(db, bill)), -(got - other - cg - sg - ig)),
                    (Recovered, -other), ("Output CGST", -cg), ("Output SGST", -sg), ("Output IGST", -ig));
            }
        }
        foreach (var a in db.Advances)
        {
            var half = Money.Round(a.Gst / 2);
            var (ig, cg) = a.InterState ? (a.Gst, 0m) : (0m, half);
            var sg = a.InterState ? 0m : a.Gst - half;
            var held = cashBasis ? Fees : Advances;
            var money = Through(matched, a.Id, a.Mode);
            if (cashBasis) Add(a.Date, "Receipt", a.Number, ClientName(a.ClientId), (money, a.Amount), (held, -(a.Amount - a.Gst)), ("Output CGST", -cg), ("Output SGST", -sg), ("Output IGST", -ig));
            else Add(a.Date, "Receipt", a.Number, ClientName(a.ClientId), (money, a.Amount), (held, -a.Amount));
            if (a.RefundedOn is { } back)
            {
                if (cashBasis) Add(back, "Refund", a.Number, ClientName(a.ClientId), (held, a.Amount - a.Gst), ("Output CGST", cg), ("Output SGST", sg), ("Output IGST", ig), (money, -a.Amount));
                else Add(back, "Refund", a.Number, ClientName(a.ClientId), (held, a.Amount), (money, -a.Amount));
            }
        }
        foreach (var e in db.Incomes)
            Add(e.Date, "Receipt", e.Voucher.Length > 0 ? e.Voucher : e.Reference, db.Source(e.SourceId)?.Name ?? "",
                (Through(matched, e.Id, e.Mode), e.Net), ("TDS receivable", e.Tds), (IncomeHead(db.Source(e.SourceId)?.Kind), -e.Amount));

        var linked = db.Salaries.Select(s => s.ExpenseId).Concat(db.ConsultantFees.Select(f => f.ExpenseId)).Where(id => id.Length > 0).ToHashSet();
        foreach (var e in db.Expenses.Where(e => !linked.Contains(e.Id)))
        {
            var itc = Itc(db, e) && IsExpense(db, e.Category);
            var input = itc && !e.ReverseCharge ? e.GstPaid : 0;
            var paid = e.BankAmount ?? e.Amount;
            var account = Payable(db, e);
            var about = (e.Vendor + " " + e.Description).Trim();
            var later = e.Unpaid || e.PaidLater != null;
            var bank = Through(matched, e.Id, e.Mode);
            if (later && cashBasis)
            {
                // On cash basis a bill counts only when it is paid.
                if (!e.Unpaid && e.PaidLater is { } on)
                    Add(on, "Payment", e.Voucher, about, (account, e.Amount - input), ("Input GST", input), (bank, -paid), ("Other payables", paid - e.Amount));
            }
            else if (later)
            {
                Add(e.Date, "Purchase", e.Voucher, about, (account, e.Amount - input), ("Input GST", input), (SupplierCreditors, -e.Amount));
                if (!e.Unpaid && e.PaidLater is { } on)
                    Add(on, "Payment", e.Voucher, about, (SupplierCreditors, e.Amount), (bank, -paid), ("Other payables", paid - e.Amount));
            }
            else
                Add(e.Date, "Payment", e.Voucher, about,
                    (account, e.Amount - input), ("Input GST", input), (bank, -paid), ("Other payables", paid - e.Amount));
            // Tax the practice must pay itself on what it bought from an unregistered or notified supplier.
            if (e.ReverseCharge && e.RcmTax > 0)
                Add(e.Date, "Journal", e.SelfInvoice, "Reverse charge: " + e.Vendor, (itc ? "Input GST" : account, e.RcmTax), (RcmPayable, -e.RcmTax));
        }
        foreach (var s in db.Salaries.Where(s => db.Expenses.Any(e => e.Id == s.ExpenseId)))
            Add(s.PaidOn, "Journal", "", (db.Employees.FirstOrDefault(e => e.Id == s.EmployeeId)?.Name ?? "") + ", " + s.Month.ToString("MMMM yyyy", Money.India),
                (s.OnRolls ? Staff.SalaryCategory : Staff.WagesCategory, s.Cost), (Through(matched, s.ExpenseId, s.Mode), -s.Net),
                ("PF payable", -s.Pf - s.EmployerPf), ("ESI payable", -s.Esi - s.EmployerEsi), ("Professional tax payable", -s.ProfessionalTax),
                ("TDS payable", -s.Tds), ("Other deductions from staff", -s.OtherDeduction));
        foreach (var f in db.ConsultantFees.Where(f => f.PaidBy == PaidBy.Practice))
        {
            var name = db.Consultants.FirstOrDefault(c => c.Id == f.ConsultantId)?.Name ?? "";
            var input = f.Itc ?? db.Practice.GstMode == GstMode.Regular ? f.Gst : 0;
            var bank = Through(matched, f.ExpenseId, f.Mode);
            if (!cashBasis)
            {
                Add(f.Date, "Purchase", "", name + ", " + f.Description, (Staff.ConsultantCategory, f.Amount - input), ("Input GST", input), (Creditors, -f.Amount));
                if (f.Paid) Add(f.PaidOn, "Payment", "", name + ", " + f.Description, (Creditors, f.Amount), (bank, -(f.Amount - f.Tds)), ("TDS payable", -f.Tds));
            }
            else if (f.Paid)
                Add(f.PaidOn, "Payment", "", name + ", " + f.Description, (Staff.ConsultantCategory, f.Amount - input), ("Input GST", input), (bank, -(f.Amount - f.Tds)), ("TDS payable", -f.Tds));
        }
        foreach (var a in db.Assets)
        {
            Add(a.Date, "Payment", "", a.Name, (FixedAssets, a.Cost), ("Input GST", a.Gst), (Through(matched, a.Id, a.Mode), -a.Cost - a.Gst));
            foreach (var (year, charge, _) in Depreciate(a, Billing.FinancialYear(DateTime.Today)))
                Add(new DateTime(year + 1, 3, 31), "Journal", "", "Depreciation: " + a.Name, (Depreciation, charge), (FixedAssets, -charge));
        }
        foreach (var c in db.Challans.Where(c => c.Amount > 0))
        {
            var account = c.Kind switch
            {
                "TDS deposit" => "TDS payable",
                "PF" => "PF payable",
                "ESI" => "ESI payable",
                "Professional tax" => "Professional tax payable",
                "GST" => db.Practice.GstMode == GstMode.Composition ? "GST (composition tax)" : "GST paid to government",
                _ => "Advance income tax paid",
            };
            Add(c.Date, "Payment", c.Reference, c.Kind + " " + c.Period, (account, c.Amount), (Through(matched, c.Id, c.Mode), -c.Amount));
        }
        foreach (var j in db.Journals)
            Add(j.Date, "Journal", j.Number, j.Narration, (j.Debit, j.Amount), (j.Credit, -j.Amount));
        return all.OrderBy(v => v.Date).ToList();
    }

    private static string Cell(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
    private static string Blank(decimal v) => v == 0 ? "" : Money.Format(v);
    private static string DrCr(decimal v) => v == 0 ? Money.Format(0) : Money.Format(Math.Abs(v)) + (v > 0 ? " Dr" : " Cr");
    private static string BasisName(Database db) => db.Practice.Basis == AccountingBasis.Cash ? "cash basis" : "mercantile basis";

    private static StringBuilder Start(Database db, string title, string sub)
    {
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# " + title);
        sb.AppendLine("^ " + sub);
        sb.AppendLine("@grid");
        return sb;
    }

    public static string DayBook(Database db, Period period)
    {
        db = Printable.Of(db);
        var sb = Start(db, "Day book (journal)", period.Label + " · " + BasisName(db));
        sb.AppendLine("@cols 2,2,3,6,3,3");
        sb.AppendLine("|! Date | Voucher | Ref | Account and narration | Debit (₹) | Credit (₹) |");
        var vouchers = Journal(db).Where(v => period.Has(v.Date)).ToList();
        foreach (var v in vouchers)
        {
            var first = true;
            foreach (var p in v.Postings.OrderByDescending(p => p.Debit))
            {
                sb.AppendLine($"| {(first ? v.Date.ToString("dd-MM-yyyy") : "")} | {(first ? v.Type : "")} | {(first ? Cell(v.Reference) : "")} | {(p.Debit > 0 ? "" : "To ")}{Cell(p.Account)} | {Blank(p.Debit)} | {Blank(p.Credit)} |");
                first = false;
            }
            if (v.Narration.Length > 0) sb.AppendLine($"|  |  |  | ({Cell(v.Narration)}) |  |  |");
        }
        sb.AppendLine($"|! | | | Total | {Money.Format(vouchers.SelectMany(v => v.Postings).Sum(p => p.Debit))} | {Money.Format(vouchers.SelectMany(v => v.Postings).Sum(p => p.Credit))} |");
        return sb.ToString();
    }

    /// <summary>The cash book, or the bank book of all accounts together.</summary>
    public static string MoneyBook(Database db, string account, Period period)
    {
        db = Printable.Of(db);
        bool Ours(string a) => a == account || account == Bank && a.StartsWith(Bank + ": ");
        var lines = Journal(db).SelectMany(v => v.Postings.Where(p => Ours(p.Account)).Select(p => (Voucher: v, Posting: p))).ToList();
        var balance = lines.Where(l => l.Voucher.Date < period.From).Sum(l => l.Posting.Debit - l.Posting.Credit);
        var within = lines.Where(l => period.Has(l.Voucher.Date)).ToList();
        var sb = Start(db, account + " book", period.Label);
        sb.AppendLine("@cols 2,7,3,3,3");
        sb.AppendLine("|! Date | Particulars | Received (₹) | Paid (₹) | Balance (₹) |");
        sb.AppendLine($"| {period.From:dd-MM-yyyy} | Opening balance |  |  | {DrCr(balance)} |");
        foreach (var (v, p) in within)
        {
            balance += p.Debit - p.Credit;
            var other = string.Join(", ", v.Postings.Where(x => !Ours(x.Account)).Select(x => x.Account));
            var bank = p.Account.StartsWith(Bank + ": ") ? " [" + p.Account[(Bank.Length + 2)..] + "]" : "";
            sb.AppendLine($"| {v.Date:dd-MM-yyyy} | {Cell(other + " · " + v.Narration + " " + v.Reference + bank)} | {Blank(p.Debit)} | {Blank(p.Credit)} | {DrCr(balance)} |");
        }
        sb.AppendLine($"|! | Total and closing balance | {Money.Format(within.Sum(l => l.Posting.Debit))} | {Money.Format(within.Sum(l => l.Posting.Credit))} | {DrCr(balance)} |");
        return sb.ToString();
    }

    /// <summary>The balance in the books against the closing balance on the imported statements.</summary>
    public static string BankReconciliation(Database db, DateTime upTo)
    {
        db = Printable.Of(db);
        var balances = Balances(db, upTo);
        var all = balances.Where(x => x.Account == Bank || x.Account.StartsWith(Bank + ": ")).Sum(x => x.Balance);
        // What no statement line has been matched to stays in the plain bank account.
        var unseen = balances.Where(x => x.Account == Bank).Sum(x => x.Balance);
        var lines = db.BankLines.Where(l => l.Date <= upTo).ToList();
        var missing = lines.Where(l => l.Match is BankMatch.None or BankMatch.Ignored).OrderBy(l => l.Date).ToList();
        var credits = missing.Where(l => l.Credit).Sum(l => l.Amount);
        var debits = missing.Where(l => !l.Credit).Sum(l => l.Amount);
        var expected = all - unseen + credits - debits;

        var sb = Start(db, "Bank reconciliation statement", "As at " + upTo.ToString("dd-MM-yyyy"));
        sb.AppendLine("@cols 9,3");
        sb.AppendLine("|! Particulars | Amount (₹) |");
        sb.AppendLine($"| Balance as per books, all bank accounts | {DrCr(all)} |");
        sb.AppendLine($"| Less: entries in the books not found on a statement | {Money.Format(unseen)} |");
        sb.AppendLine($"| Add: receipts on the statements not entered in the books | {Money.Format(credits)} |");
        sb.AppendLine($"| Less: payments on the statements not entered in the books | {Money.Format(debits)} |");
        sb.AppendLine($"|! Balance the statements should show | {Money.Format(expected)} |");
        decimal closing = 0;
        var known = lines.Count > 0;
        foreach (var account in lines.GroupBy(l => l.Account).OrderBy(g => g.Key))
        {
            // Statements run oldest first or newest first; the running balance shows which.
            var day = account.Where(l => l.Date == account.Max(x => x.Date)).ToList();
            var last = day.FirstOrDefault(l => l.Balance is { } b && !day.Any(o => o != l && o.Balance == b + (o.Credit ? o.Amount : -o.Amount))) ?? day[^1];
            if (last.Balance is { } balance) closing += balance;
            else known = false;
            sb.AppendLine($"| Closing balance on the statement of {Cell(account.Key.Length > 0 ? account.Key : "bank")}, {last.Date:dd-MM-yyyy} | {(last.Balance is { } x ? Money.Format(x) : "not given")} |");
        }
        if (known) sb.AppendLine($"|! Difference not explained | {Money.Format(closing - expected)} |");
        else sb.AppendLine("The difference needs a statement with a running balance for every account.");
        if (missing.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## On the statements but not in the books");
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 2,8,3,3");
            sb.AppendLine("|! Date | Narration | Received (₹) | Paid (₹) |");
            foreach (var l in missing) sb.AppendLine($"| {l.Date:dd-MM-yyyy} | {Cell(l.Narration)} | {Blank(l.Credit ? l.Amount : 0)} | {Blank(l.Credit ? 0 : l.Amount)} |");
        }
        sb.AppendLine("Enter the opening balance of each bank account as a journal voucher, or the difference will include it.");
        return sb.ToString();
    }

    /// <summary>Balances on a date. Income and expense of earlier years are closed to capital.</summary>
    public static List<(string Account, decimal Balance)> Balances(Database db, DateTime upTo)
    {
        var start = new DateTime(Billing.FinancialYear(upTo), 4, 1);
        return Journal(db).Where(v => v.Date <= upTo)
            .SelectMany(v => v.Postings.Select(p => (Account: v.Date < start && IsResult(Group(db, p.Account)) ? Capital : p.Account, Net: p.Debit - p.Credit)))
            .GroupBy(p => p.Account).Select(g => (Account: g.Key, Balance: g.Sum(p => p.Net))).Where(x => x.Balance != 0).OrderBy(x => x.Account).ToList();
    }

    public static string TrialBalance(Database db, DateTime upTo)
    {
        db = Printable.Of(db);
        var balances = Balances(db, upTo);
        var sb = Start(db, "Trial balance", "As at " + upTo.ToString("dd-MM-yyyy") + " · " + BasisName(db));
        sb.AppendLine("@cols 8,3,3");
        sb.AppendLine("|! Account | Debit (₹) | Credit (₹) |");
        foreach (var (account, balance) in balances)
            sb.AppendLine($"| {Cell(account)} | {Blank(Math.Max(balance, 0))} | {Blank(Math.Max(-balance, 0))} |");
        sb.AppendLine($"|! Total | {Money.Format(balances.Where(x => x.Balance > 0).Sum(x => x.Balance))} | {Money.Format(-balances.Where(x => x.Balance < 0).Sum(x => x.Balance))} |");
        sb.AppendLine("Income and expense of earlier years are included in the capital account.");
        return sb.ToString();
    }

    public static string BalanceSheet(Database db, DateTime upTo)
    {
        db = Printable.Of(db);
        var balances = Balances(db, upTo);
        decimal Of(Func<AccountGroup, bool> pick) => balances.Where(x => pick(Group(db, x.Account))).Sum(x => x.Balance);
        // Credit balances are positive on the liabilities side.
        var left = new List<(string, decimal)>
        {
            ("Capital account", -balances.Where(x => x.Account == Capital).Sum(x => x.Balance)),
            ("Add: surplus of this year, all heads", -Of(IsResult)),
            ("Less: drawings", -balances.Where(x => x.Account == Drawings).Sum(x => x.Balance)),
        };
        left.AddRange(balances.Where(x => Group(db, x.Account) == AccountGroup.Capital && x.Account is not (Capital or Drawings)).Select(x => (x.Account, -x.Balance)));
        left.AddRange(balances.Where(x => Group(db, x.Account) == AccountGroup.Liability).Select(x => (x.Account, -x.Balance)));
        var right = balances.Where(x => Group(db, x.Account) == AccountGroup.Asset).Select(x => (x.Account, x.Balance)).ToList();

        var sb = Start(db, "Balance sheet", "As at " + upTo.ToString("dd-MM-yyyy") + " · " + BasisName(db));
        sb.AppendLine("@cols 6,3,6,3");
        sb.AppendLine("|! Capital and liabilities | Amount (₹) | Assets | Amount (₹) |");
        for (var i = 0; i < Math.Max(left.Count, right.Count); i++)
        {
            var (a, b) = i < left.Count ? (Cell(left[i].Item1), Money.Format(left[i].Item2)) : ("", "");
            var (c, d) = i < right.Count ? (Cell(right[i].Account), Money.Format(right[i].Balance)) : ("", "");
            sb.AppendLine($"| {a} | {b} | {c} | {d} |");
        }
        sb.AppendLine($"|! Total | {Money.Format(left.Sum(x => x.Item2))} | Total | {Money.Format(right.Sum(x => x.Balance))} |");
        sb.AppendLine("Opening balances are those entered as journal vouchers. Depreciation is charged at each year end.");
        return sb.ToString();
    }

    /// <summary>Professional receipts and the share in cash, on which presumptive tax and audit limits turn.</summary>
    public static (decimal Total, decimal InCash) GrossReceipts(Database db, int fy)
    {
        var fees = db.Receipts.Where(r => Billing.FinancialYear(r.Date) == fy && r.Mode != AdvanceMode && db.Invoice(r.InvoiceId) is var billed && (billed is null || Income.KindOf(db, billed) is null))
            .Select(r => (r.Mode, Value: r.Amount + r.Tds + r.GstTds))
            .Concat(db.Advances.Where(a => Billing.FinancialYear(a.Date) == fy && a.RefundedOn is null).Select(a => (a.Mode, Value: a.Amount)))
            .Concat(db.Incomes.Where(e => Billing.FinancialYear(e.Date) == fy && db.Source(e.SourceId)?.Kind == IncomeKind.Commission).Select(e => (e.Mode, Value: e.Amount)))
            .ToList();
        return (fees.Sum(x => x.Value), fees.Where(x => x.Mode == "Cash").Sum(x => x.Value));
    }
}
