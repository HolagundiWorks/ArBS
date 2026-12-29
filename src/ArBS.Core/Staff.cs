using System.Text;

namespace ArBS.Core;

public class Employee : Entity
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Pan { get; set; } = "";
    public string Uan { get; set; } = "";
    public string BankAccount { get; set; } = "";
    public bool Active { get; set; } = true;
    /// <summary>On the payroll: paid as salary. Otherwise each payment is simply an expense.</summary>
    public bool OnRolls { get; set; } = true;
    // The usual monthly figures, copied into each month's salary and changed there if need be.
    public decimal Gross { get; set; }
    public decimal Pf { get; set; }
    public decimal Esi { get; set; }
    public decimal ProfessionalTax { get; set; }
    public decimal Tds { get; set; }
    public decimal EmployerPf { get; set; }
    public decimal EmployerEsi { get; set; }
}

/// <summary>One month's salary of one person, with the figures as they were paid.</summary>
public class Salary : Entity
{
    public string EmployeeId { get; set; } = "";
    /// <summary>First day of the month the salary is for.</summary>
    public DateTime Month { get; set; }
    public DateTime PaidOn { get; set; } = DateTime.Today;
    public bool OnRolls { get; set; } = true;
    public decimal Gross { get; set; }
    public decimal Pf { get; set; }
    public decimal Esi { get; set; }
    public decimal ProfessionalTax { get; set; }
    public decimal Tds { get; set; }
    public decimal OtherDeduction { get; set; }
    public decimal EmployerPf { get; set; }
    public decimal EmployerEsi { get; set; }
    public string Mode { get; set; } = "Bank transfer";
    /// <summary>The expense entry made from this salary, if it has been marked as one.</summary>
    public string ExpenseId { get; set; } = "";

    public decimal Deductions => Pf + Esi + ProfessionalTax + Tds + OtherDeduction;
    public decimal Net => Gross - Deductions;
    /// <summary>What the month cost the practice.</summary>
    public decimal Cost => Gross + EmployerPf + EmployerEsi;
}

public class Consultant : Entity
{
    public string Name { get; set; } = "";
    public string Speciality { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Pan { get; set; } = "";
    public string Gstin { get; set; } = "";
}

public enum PaidBy { Practice, Client }

public class ConsultantFee : Entity
{
    public string SupplierInvoice { get; set; } = "";
    public GstMode? GstStatus { get; set; }
    public string ConsultantId { get; set; } = "";
    public string? ProjectId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string Description { get; set; } = "";
    /// <summary>The consultant's bill including any GST.</summary>
    public decimal Amount { get; set; }
    public decimal Gst { get; set; }
    public PaidBy PaidBy { get; set; }
    public bool Paid { get; set; }
    public DateTime PaidOn { get; set; } = DateTime.Today;
    /// <summary>TDS held back by the practice when it pays.</summary>
    public decimal Tds { get; set; }
    public string Mode { get; set; } = "Bank transfer";
    public bool Recoverable { get; set; }
    public bool? Itc { get; set; }
    public string ExpenseId { get; set; } = "";
}

public static class Staff
{
    public const string SalaryCategory = "Salaries and fees to assistants";
    public const string WagesCategory = "Wages (not on payroll)";
    public const string ConsultantCategory = "Consultant fees";

    /// <summary>A month's salary from the person's figures and the company's rates.</summary>
    public static Salary Draft(Database db, Employee e, DateTime month)
    {
        var s = new Salary { EmployeeId = e.Id, Month = new DateTime(month.Year, month.Month, 1), Gross = e.Gross, OnRolls = e.OnRolls };
        // Statutory deductions belong to the payroll.
        if (!e.OnRolls) return s;
        var u = db.Practice.Uses;
        static decimal Rupees(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);
        // A figure typed for the person overrides the company's rate.
        decimal Or(decimal typed, decimal worked) => typed > 0 ? typed : worked;
        if (u.Pf)
        {
            var wage = u.PfCeiling > 0 ? Math.Min(e.Gross, u.PfCeiling) : e.Gross;
            s.Pf = Or(e.Pf, Rupees(wage * u.PfRate / 100m));
            s.EmployerPf = Or(e.EmployerPf, Rupees(wage * u.EmployerPfRate / 100m));
        }
        if (u.Esi && e.Gross <= u.EsiLimit)
        {
            s.Esi = Or(e.Esi, Math.Ceiling(e.Gross * u.EsiRate / 100m));
            s.EmployerEsi = Or(e.EmployerEsi, Math.Ceiling(e.Gross * u.EmployerEsiRate / 100m));
        }
        if (u.ProfessionalTax) s.ProfessionalTax = Or(e.ProfessionalTax, e.Gross >= u.ProfessionalTaxFrom ? u.ProfessionalTaxAmount : 0);
        if (u.Tds) s.Tds = e.Tds;
        return s;
    }

    public static string? Check(Database db, Salary s)
    {
        if (db.Employees.All(e => e.Id != s.EmployeeId)) return "Choose the employee.";
        if (db.Salaries.Any(x => x.Id != s.Id && x.EmployeeId == s.EmployeeId && x.Month == s.Month))
            return "This month's salary for this person is already entered.";
        if (new[] { s.Gross, s.Pf, s.Esi, s.ProfessionalTax, s.Tds, s.OtherDeduction, s.EmployerPf, s.EmployerEsi }.Any(v => v < 0 || v > Billing.MaxAmount))
            return "Figures must be zero or more.";
        if (s.Gross <= 0) return "Enter the gross salary.";
        return s.Net < 0 ? "The deductions are more than the salary." : null;
    }

    private static void Remove(Database db, ref string expenseId)
    {
        var id = expenseId;
        db.Expenses.RemoveAll(e => e.Id == id);
        expenseId = "";
    }

    /// <summary>Makes, updates or removes the expense entry of a salary.</summary>
    public static void Mark(Database db, Salary s, bool asExpense)
    {
        var id = s.ExpenseId;
        // Off the payroll the expense entry is the record in the books, so it is always made.
        asExpense |= !s.OnRolls && db.Salaries.Contains(s);
        if (!asExpense) { Remove(db, ref id); s.ExpenseId = id; return; }
        var expense = db.Expenses.FirstOrDefault(e => e.Id == s.ExpenseId);
        if (expense is null) db.Expenses.Add(expense = new Expense());
        expense.Date = s.PaidOn;
        expense.Category = s.OnRolls ? SalaryCategory : WagesCategory;
        expense.Vendor = db.Employees.FirstOrDefault(e => e.Id == s.EmployeeId)?.Name ?? "";
        expense.Description = (s.OnRolls ? "Salary for " : "Payment for ") + s.Month.ToString("MMMM yyyy", Money.India);
        expense.Amount = s.Cost;
        // The bank shows what reached the employee, not the full cost.
        expense.BankAmount = s.Net;
        expense.Mode = s.Mode;
        s.ExpenseId = expense.Id;
    }

    public static void Delete(Database db, Salary s)
    {
        db.Salaries.Remove(s);
        Mark(db, s, false);
    }

    /// <summary>A fee the practice has paid is its expense; one the client pays directly is only recorded.</summary>
    public static void Post(Database db, ConsultantFee fee)
    {
        if (fee.PaidBy == PaidBy.Client)
        {
            (fee.Tds, fee.Recoverable) = (0, false);
        }
        if (fee.PaidBy == PaidBy.Client || !fee.Paid)
        {
            var id = fee.ExpenseId;
            Remove(db, ref id);
            fee.ExpenseId = id;
            return;
        }
        var expense = db.Expenses.FirstOrDefault(e => e.Id == fee.ExpenseId);
        if (expense is null) db.Expenses.Add(expense = new Expense());
        expense.Date = fee.PaidOn;
        expense.Category = ConsultantCategory;
        expense.Vendor = db.Consultants.FirstOrDefault(c => c.Id == fee.ConsultantId)?.Name ?? "";
        expense.Description = fee.Description;
        expense.Amount = fee.Amount;
        expense.GstPaid = fee.Gst;
        expense.ProjectId = fee.ProjectId;
        expense.Billable = fee.Recoverable;
        expense.BankAmount = fee.Amount - fee.Tds;
        expense.Mode = fee.Mode;
        fee.ExpenseId = expense.Id;
    }

    public static string Payslip(Database db, Salary s)
    {
        db = Printable.Of(db);
        s = Printable.Of(s);
        var e = db.Employees.FirstOrDefault(x => x.Id == s.EmployeeId) ?? new Employee();
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Payslip");
        sb.AppendLine("^ " + s.Month.ToString("MMMM yyyy", Money.India));
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 2,3");
        void Row(string a, string b) => sb.AppendLine($"| {a} | {b.Replace("|", "/").Replace("\n", " ")} |");
        Row("Employee", e.Name);
        if (e.Role.Length > 0) Row("Role", e.Role);
        if (e.Pan.Length > 0) Row("PAN", e.Pan);
        if (e.Uan.Length > 0) Row("UAN", e.Uan);
        if (e.BankAccount.Length > 0) Row("Paid into", e.BankAccount);
        Row("Paid on", s.PaidOn.ToString("dd-MM-yyyy") + ", " + s.Mode);
        sb.AppendLine();
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 5,3");
        sb.AppendLine("|! Earnings and deductions | Amount (₹) |");
        Row("Gross salary", Money.Format(s.Gross));
        foreach (var (name, value) in new[] { ("Provident fund", s.Pf), ("ESI", s.Esi), ("Professional tax", s.ProfessionalTax), ("Income tax (TDS)", s.Tds), ("Other deduction", s.OtherDeduction) })
            if (value > 0) Row("Less: " + name, Money.Format(value));
        sb.AppendLine($"|! Net pay | {Money.Format(s.Net)} |");
        sb.AppendLine();
        sb.AppendLine("Net pay in words: " + Money.InWords(s.Net));
        if (s.EmployerPf + s.EmployerEsi > 0)
            sb.AppendLine($"Employer's contribution, in addition: provident fund {Money.Rs(s.EmployerPf)}, ESI {Money.Rs(s.EmployerEsi)}.");
        sb.AppendLine("@space 10");
        sb.AppendLine("> Authorised signatory");
        return sb.ToString();
    }
}
