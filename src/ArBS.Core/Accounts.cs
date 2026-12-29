using System.Text;

namespace ArBS.Core;

public record LedgerLine(DateTime Date, string Particulars, string Voucher, decimal Debit, decimal Credit);

public enum LedgerKind { Client, Consultant, Employee, ExpenseHead }

/// <summary>Books in the usual account formats: ledgers, salary register, income and expenditure.</summary>
public static class Accounts
{
    private static string Cell(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
    private static string M(decimal v) => Money.Format(v);
    private static string Blank(decimal v) => v == 0 ? "" : M(v);
    private static string DrCr(decimal balance) => balance == 0 ? M(0) : M(Math.Abs(balance)) + (balance > 0 ? " Dr" : " Cr");

    public static List<(string Id, string Name)> Parties(Database db, LedgerKind kind) => kind switch
    {
        LedgerKind.Client => db.Clients.OrderBy(c => c.Name).Select(c => (c.Id, c.Name)).ToList(),
        LedgerKind.Consultant => db.Consultants.OrderBy(c => c.Name).Select(c => (c.Id, c.Name)).ToList(),
        LedgerKind.Employee => db.Employees.OrderBy(e => e.Name).Select(e => (e.Id, e.Name)).ToList(),
        _ => db.Expenses.Select(e => e.Category).Distinct().Order().Select(c => (c, c)).ToList(),
    };

    public static List<LedgerLine> Lines(Database db, LedgerKind kind, string id)
    {
        var lines = new List<LedgerLine>();
        void Add(DateTime date, string text, string voucher, decimal debit, decimal credit)
        {
            if (debit != 0 || credit != 0) lines.Add(new LedgerLine(date, text, voucher, debit, credit));
        }
        if (kind == LedgerKind.Client)
        {
            foreach (var i in db.Invoices.Where(i => i.ClientId == id && i.Status == InvoiceStatus.Issued))
            {
                Add(i.Date, "By professional fee, bill " + i.Number, "Sales", i.Total, 0);
                foreach (var r in db.Receipts.Where(r => r.InvoiceId == i.Id))
                {
                    Add(r.Date, "Received against " + i.Number, "Receipt", 0, r.Amount);
                    Add(r.Date, "TDS deducted on " + i.Number, "Journal", 0, r.Tds);
                }
            }
            foreach (var n in CreditNotes.Live(db).Where(n => n.ClientId == id))
                Add(n.Date, "Credit note " + n.Number, "Credit note", 0, n.Total);
        }
        else if (kind == LedgerKind.Consultant)
        {
            // Fees the client pays directly are not owed by the practice.
            foreach (var f in db.ConsultantFees.Where(f => f.ConsultantId == id && f.PaidBy == PaidBy.Practice))
            {
                Add(f.Date, f.Description, "Purchase", 0, f.Amount);
                if (!f.Paid) continue;
                Add(f.PaidOn, "Paid: " + f.Description, "Payment", f.Amount - f.Tds, 0);
                Add(f.PaidOn, "TDS held back: " + f.Description, "Journal", f.Tds, 0);
            }
        }
        else if (kind == LedgerKind.Employee)
        {
            foreach (var s in db.Salaries.Where(s => s.EmployeeId == id))
            {
                var month = s.Month.ToString("MMMM yyyy", Money.India);
                Add(s.PaidOn, (s.OnRolls ? "Salary for " : "Payment for ") + month, "Journal", 0, s.Gross);
                Add(s.PaidOn, "Deductions for " + month, "Journal", s.Deductions, 0);
                Add(s.PaidOn, "Paid for " + month, "Payment", s.Net, 0);
            }
        }
        else
        {
            foreach (var e in db.Expenses.Where(e => e.Category == id))
                Add(e.Date, (e.Vendor + " " + e.Description).Trim(), "Payment", e.Amount, 0);
        }
        // Stable, so that a bill stays above its receipt on the same day.
        return lines.OrderBy(l => l.Date.Date).ToList();
    }

    public static string Ledger(Database db, LedgerKind kind, string id, Period period)
    {
        db = Printable.Of(db);
        var name = Parties(db, kind).FirstOrDefault(p => p.Id == id).Name ?? id;
        var all = Lines(db, kind, id);
        var opening = all.Where(l => l.Date.Date < period.From).Sum(l => l.Debit - l.Credit);
        var within = all.Where(l => period.Has(l.Date)).ToList();
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Ledger account");
        sb.AppendLine("^ " + Cell(name));
        sb.AppendLine($"^ {period.Label} · {period.From:dd-MM-yyyy} to {period.To:dd-MM-yyyy}");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,6,2,2,2,3");
        sb.AppendLine("|! Date | Particulars | Vch type | Debit (₹) | Credit (₹) | Balance (₹) |");
        var balance = opening;
        sb.AppendLine($"| {period.From:dd-MM-yyyy} | Opening balance |  |  |  | {DrCr(balance)} |");
        foreach (var l in within)
        {
            balance += l.Debit - l.Credit;
            sb.AppendLine($"| {l.Date:dd-MM-yyyy} | {Cell(l.Particulars)} | {l.Voucher} | {Blank(l.Debit)} | {Blank(l.Credit)} | {DrCr(balance)} |");
        }
        sb.AppendLine($"|! | Total and closing balance | | {M(within.Sum(l => l.Debit))} | {M(within.Sum(l => l.Credit))} | {DrCr(balance)} |");
        return sb.ToString();
    }

    /// <summary>Those on the payroll only; payments off the payroll appear as expenses.</summary>
    public static string SalaryRegister(Database db, Period period)
    {
        db = Printable.Of(db);
        // Paise only where there are some, so that eleven columns fit the page.
        static string M(decimal v) => v == 0 ? "-" : v.ToString("#,##,##0.##", Money.India);
        var rows = db.Salaries.Where(s => s.OnRolls && period.Has(s.Month))
            .OrderBy(s => s.Month).ThenBy(s => db.Employees.FirstOrDefault(e => e.Id == s.EmployeeId)?.Name).ToList();
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Salary register");
        sb.AppendLine($"^ {period.Label}");
        if (rows.Count == 0) { sb.AppendLine("No salaries for this period."); return sb.ToString(); }
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 4,2,3,2,2,2,2,2,3,2,2");
        sb.AppendLine("|! Employee | Month | Gross | PF | ESI | PT | TDS | Other | Net pay | Empr PF | Empr ESI |");
        foreach (var s in rows)
            sb.AppendLine($"| {Cell(db.Employees.FirstOrDefault(e => e.Id == s.EmployeeId)?.Name ?? "")} | {s.Month:MM-yy} | {M(s.Gross)} | {M(s.Pf)} | {M(s.Esi)} | " +
                          $"{M(s.ProfessionalTax)} | {M(s.Tds)} | {M(s.OtherDeduction)} | {M(s.Net)} | {M(s.EmployerPf)} | {M(s.EmployerEsi)} |");
        sb.AppendLine($"|! Total | | {M(rows.Sum(s => s.Gross))} | {M(rows.Sum(s => s.Pf))} | {M(rows.Sum(s => s.Esi))} | {M(rows.Sum(s => s.ProfessionalTax))} | " +
                      $"{M(rows.Sum(s => s.Tds))} | {M(rows.Sum(s => s.OtherDeduction))} | {M(rows.Sum(s => s.Net))} | {M(rows.Sum(s => s.EmployerPf))} | {M(rows.Sum(s => s.EmployerEsi))} |");
        return sb.ToString();
    }

    /// <summary>The professional account in the two-sided form, with other heads of income apart from it.</summary>
    public static string IncomeAndExpenditure(Database db, Period period)
    {
        db = Printable.Of(db);
        var sums = Books.Journal(db).Where(v => period.Has(v.Date)).SelectMany(v => v.Postings)
            .GroupBy(p => p.Account).Select(g => (Account: g.Key, Net: g.Sum(p => p.Debit - p.Credit))).Where(x => x.Net != 0).ToList();
        List<(string Head, decimal Amount)> Of(AccountGroup group, int sign) =>
            sums.Where(x => Books.Group(db, x.Account) == group).OrderBy(x => x.Account).Select(x => (x.Account, sign * x.Net)).ToList();

        var income = Of(AccountGroup.ProfessionalIncome, -1);
        var spending = Of(AccountGroup.Expense, 1);
        var totalIn = income.Sum(x => x.Amount);
        var totalOut = spending.Sum(x => x.Amount);
        var surplus = totalIn - totalOut;
        var left = spending.ToList();
        if (surplus > 0) left.Add(("To surplus (excess of income over expenditure)", surplus));
        if (surplus < 0) income.Add(("By deficit (excess of expenditure over income)", -surplus));

        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Income and Expenditure Account");
        sb.AppendLine($"^ Professional account for {period.Label} · {(db.Practice.Basis == AccountingBasis.Cash ? "cash" : "mercantile")} basis");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 6,3,6,3");
        sb.AppendLine("|! Expenditure | Amount (₹) | Income | Amount (₹) |");
        for (var i = 0; i < Math.Max(left.Count, income.Count); i++)
        {
            var (a, b) = i < left.Count ? (Cell(left[i].Head), M(left[i].Amount)) : ("", "");
            var (c, d) = i < income.Count ? (Cell(income[i].Head), M(income[i].Amount)) : ("", "");
            sb.AppendLine($"| {a} | {b} | {c} | {d} |");
        }
        var side = Math.Max(totalIn, totalOut);
        sb.AppendLine($"|! Total | {M(side)} | Total | {M(side)} |");

        var other = Of(AccountGroup.HouseProperty, -1).Select(x => (Under: "House property", x.Head, x.Amount))
            .Concat(Of(AccountGroup.HouseExpense, -1).Select(x => (Under: "House property", x.Head, x.Amount)))
            .Concat(Of(AccountGroup.OtherSources, -1).Select(x => (Under: "Other sources", x.Head, x.Amount))).ToList();
        if (other.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Other heads of income, not part of the professional account");
            sb.AppendLine("@grid");
            sb.AppendLine("@cols 4,8,3");
            sb.AppendLine("|! Head | Account | Amount (₹) |");
            foreach (var (under, head, amount) in other) sb.AppendLine($"| {under} | {Cell(head)} | {M(amount)} |");
        }
        sb.AppendLine("Income is without GST. Statutory deductions under each head (such as 30% of house property income) are not applied here.");
        var unmarked = db.Salaries.Count(s => period.Has(s.PaidOn) && !db.Expenses.Any(e => e.Id == s.ExpenseId));
        if (unmarked > 0) sb.AppendLine($"{unmarked} salary entry(ies) not marked as expense are left out.");
        return sb.ToString();
    }
}
