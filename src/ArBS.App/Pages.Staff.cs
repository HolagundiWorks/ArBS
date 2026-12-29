using System.Globalization;
using System.Windows.Controls;
using System.Windows;
using ArBS.Core;

namespace ArBS;

// Employees, monthly salaries and third-party consultants.
public partial class MainWindow
{
    private string EmployeeName(string id) => Db.Employees.FirstOrDefault(e => e.Id == id)?.Name ?? "";
    private string ConsultantName(string id) => Db.Consultants.FirstOrDefault(c => c.Id == id)?.Name ?? "";
    private static string Figure(decimal v) => v == 0 ? "" : v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Reads the boxes as amounts; null if any of them is not a number.</summary>
    private static decimal[]? Amounts(params TextBox[] boxes)
    {
        var values = boxes.Select(b => Form.Parse(b.Text)).ToArray();
        return values.Any(v => v is null) ? null : values.Select(v => Money.Round(v!.Value)).ToArray();
    }

    private UIElement EmployeesPage() => new ListView<Employee>(
            ["Name", "Role", "PAN", ">Gross a month (₹)", "Paid as", "Working"],
            () => Db.Employees.OrderByDescending(e => e.Active).ThenBy(e => e.Name),
            e => [e.Name, e.Role, e.Pan, Money.Format(e.Gross), e.OnRolls ? "Salary" : "Expense", e.Active ? "Yes" : "Left"])
        .Button("New employee", () => EditEmployee(new Employee()))
        .ButtonOn("Edit", EditEmployee)
        .ButtonOn("Delete", e =>
        {
            if (Db.Salaries.Any(s => s.EmployeeId == e.Id)) { Tell("This person has salary entries. Edit and untick Working instead."); return; }
            if (!Confirm($"Delete {e.Name}?")) return;
            Db.Employees.Remove(e);
            Save();
        })
        .OnOpen(EditEmployee);

    private void EditEmployee(Employee e)
    {
        if (EmployeeForm(e).ShowDialog() == true) Save();
    }

    public Form EmployeeForm(Employee e)
    {
        var f = new Form("Employee", 560);
        var name = f.Text("Name", e.Name);
        var role = f.Text("Role", e.Role);
        var pan = f.Text("PAN", e.Pan);
        var uan = f.Text("UAN (PF)", e.Uan);
        var bank = f.Text("Paid into account", e.BankAccount);
        var active = f.Check("Working here", e.Active);
        var onRolls = f.Check("On payroll (paid as salary)", e.OnRolls);
        f.Note("Off payroll: each payment is entered in the books as an expense, with no payslip or statutory deductions.");
        f.Note("Usual monthly figures. Leave PF, ESI and professional tax blank to have them worked out from the company setup; income tax is what you enter.");
        var gross = f.Text("Gross salary (₹)", Figure(e.Gross));
        var pf = f.Text("PF deducted", Figure(e.Pf));
        var esi = f.Text("ESI deducted", Figure(e.Esi));
        var pt = f.Text("Professional tax", Figure(e.ProfessionalTax));
        var tds = f.Text("TDS deducted", Figure(e.Tds));
        var employerPf = f.Text("Employer's PF", Figure(e.EmployerPf));
        var employerEsi = f.Text("Employer's ESI", Figure(e.EmployerEsi));
        void Enable()
        {
            var u = Db.Practice.Uses;
            var on = onRolls.IsChecked == true;
            (pf.IsEnabled, employerPf.IsEnabled, esi.IsEnabled, employerEsi.IsEnabled) = (on && u.Pf, on && u.Pf, on && u.Esi, on && u.Esi);
            (pt.IsEnabled, tds.IsEnabled) = (on && u.ProfessionalTax, on && u.Tds);
        }
        onRolls.Click += (_, _) => Enable();
        Enable();
        f.Apply = () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter the name.";
            if (Amounts(gross, pf, esi, pt, tds, employerPf, employerEsi) is not { } v) return "Figures must be numbers, zero or more.";
            if (v[1] + v[2] + v[3] + v[4] > v[0]) return "The deductions are more than the salary.";
            (e.Name, e.Role, e.Pan, e.Uan, e.BankAccount) = (name.Text.Trim(), role.Text.Trim(), pan.Text.Trim().ToUpperInvariant(), uan.Text.Trim(), bank.Text.Trim());
            e.Active = active.IsChecked == true;
            e.OnRolls = onRolls.IsChecked == true;
            (e.Gross, e.Pf, e.Esi, e.ProfessionalTax, e.Tds, e.EmployerPf, e.EmployerEsi) = (v[0], v[1], v[2], v[3], v[4], v[5], v[6]);
            if (!Db.Employees.Contains(e)) Db.Employees.Add(e);
            return null;
        };
        return f;
    }

    private UIElement SalariesPage() => new ListView<Salary>(
            ["Month", "Employee", ">Gross (₹)", ">Deductions (₹)", ">Net (₹)", ">Cost (₹)", "Paid on", "Paid as", "In expenses"],
            () => Db.Salaries.OrderByDescending(s => s.Month).ThenBy(s => EmployeeName(s.EmployeeId)),
            s => [s.Month.ToString("MMM yyyy", Money.India), EmployeeName(s.EmployeeId), Money.Format(s.Gross), Money.Format(s.Deductions),
                Money.Format(s.Net), Money.Format(s.Cost), Day(s.PaidOn), s.OnRolls ? "Salary" : "Expense", Db.Expenses.Any(x => x.Id == s.ExpenseId) ? "Yes" : "No"])
        .Button("Run month's salaries", RunMonth)
        .ButtonOn("Edit", EditSalary)
        .ButtonOn("Payslip", s => { if (!s.OnRolls) Tell("This payment is off the payroll; it has no payslip."); else Printing.Preview("Payslip " + EmployeeName(s.EmployeeId) + " " + s.Month.ToString("MMM yyyy", Money.India), Staff.Payslip(Db, s)); })
        .Button("One salary", () =>
        {
            if (!Db.Employees.Any(e => e.Active)) { Tell("Add an employee first."); return; }
            EditSalary(new Salary { Month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1) });
        })
        .ButtonOn("Mark as expense", s =>
        {
            Staff.Mark(Db, s, true);
            Save();
        })
        .ButtonOn("Remove from expenses", s =>
        {
            Staff.Mark(Db, s, false);
            Save();
        })
        .ButtonOn("Delete", s =>
        {
            if (!Confirm($"Delete the salary of {EmployeeName(s.EmployeeId)} for {s.Month.ToString("MMMM yyyy", Money.India)}, and its expense entry?")) return;
            Staff.Delete(Db, s);
            Save();
        })
        .OnOpen(EditSalary);

    private static List<DateTime> RecentMonths()
    {
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        return Enumerable.Range(0, 15).Select(n => first.AddMonths(1 - n)).ToList();
    }

    private static ComboBox MonthBox(Form f, DateTime selected)
    {
        var months = RecentMonths();
        if (!months.Contains(selected)) months.Add(selected);
        var names = months.Select(m => m.ToString("MMMM yyyy", Money.India)).ToList();
        return f.Pick("Salary for", names, selected.ToString("MMMM yyyy", Money.India));
    }

    private static DateTime PickedMonth(ComboBox box) => DateTime.Parse("1 " + Form.Picked<string>(box), Money.India);

    public Form RunMonthForm()
    {
        var f = new Form("Run a month's salaries", 520);
        var month = MonthBox(f, new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
        var paid = f.Date("Paid on", DateTime.Today);
        var mode = f.Pick("Paid by", PayModes, "Bank transfer");
        var expense = f.Check("Mark as expenses", true);
        f.Note("Enters the usual figures for everyone working here who has no entry for that month. Edit any that differ.");
        f.Ok.Content = "Enter salaries";
        f.Apply = () =>
        {
            if (paid.SelectedDate is not { } day) return "Pick the date paid.";
            var chosen = PickedMonth(month);
            var due = Db.Employees.Where(e => e.Active && e.Gross > 0 && !Db.Salaries.Any(s => s.EmployeeId == e.Id && s.Month == chosen)).ToList();
            if (due.Count == 0) return "No one is left to pay for that month.";
            foreach (var e in due)
            {
                var salary = Staff.Draft(Db, e, chosen);
                (salary.PaidOn, salary.Mode) = (day, Form.Picked<string>(mode) ?? "Bank transfer");
                if (Staff.Check(Db, salary) is { } error) return e.Name + ": " + error;
                Db.Salaries.Add(salary);
                Staff.Mark(Db, salary, expense.IsChecked == true);
            }
            return null;
        };
        return f;
    }

    private void RunMonth()
    {
        if (RunMonthForm().ShowDialog() == true) Save();
    }

    private void EditSalary(Salary s)
    {
        if (SalaryForm(s).ShowDialog() == true) Save();
    }

    public Form SalaryForm(Salary s)
    {
        var isNew = !Db.Salaries.Contains(s);
        var f = new Form("Salary", 560);
        var person = f.Choice("Employee", Db.Employees.OrderBy(e => e.Name), Db.Employees.FirstOrDefault(e => e.Id == s.EmployeeId), e => e.Name);
        var month = MonthBox(f, s.Month);
        var paid = f.Date("Paid on", s.PaidOn);
        var mode = f.Pick("Paid by", PayModes, s.Mode);
        var gross = f.Text("Gross salary (₹)", Figure(s.Gross));
        var pf = f.Text("PF deducted", Figure(s.Pf));
        var esi = f.Text("ESI deducted", Figure(s.Esi));
        var pt = f.Text("Professional tax", Figure(s.ProfessionalTax));
        var tds = f.Text("TDS deducted", Figure(s.Tds));
        var less = f.Text("Other deduction", Figure(s.OtherDeduction));
        var employerPf = f.Text("Employer's PF", Figure(s.EmployerPf));
        var employerEsi = f.Text("Employer's ESI", Figure(s.EmployerEsi));
        var expense = f.Check("Mark as expense", isNew || s.ExpenseId.Length > 0);
        person.SelectionChanged += (_, _) =>
        {
            if (!isNew || Form.Picked<Employee>(person) is not { } e) return;
            var draft = Staff.Draft(Db, e, DateTime.Today);
            (gross.Text, pf.Text, esi.Text, pt.Text) = (Figure(draft.Gross), Figure(draft.Pf), Figure(draft.Esi), Figure(draft.ProfessionalTax));
            (tds.Text, employerPf.Text, employerEsi.Text) = (Figure(draft.Tds), Figure(draft.EmployerPf), Figure(draft.EmployerEsi));
        };
        f.Apply = () =>
        {
            if (Form.Picked<Employee>(person) is not { } e) return "Choose the employee.";
            if (paid.SelectedDate is not { } day) return "Pick the date paid.";
            if (Amounts(gross, pf, esi, pt, tds, less, employerPf, employerEsi) is not { } v) return "Figures must be numbers, zero or more.";
            var draft = new Salary
            {
                Id = s.Id, OnRolls = isNew ? e.OnRolls : s.OnRolls, EmployeeId = e.Id, Month = PickedMonth(month), PaidOn = day, Mode = Form.Picked<string>(mode) ?? s.Mode, ExpenseId = s.ExpenseId,
                Gross = v[0], Pf = v[1], Esi = v[2], ProfessionalTax = v[3], Tds = v[4], OtherDeduction = v[5], EmployerPf = v[6], EmployerEsi = v[7],
            };
            if (Staff.Check(Db, draft) is { } error) return error;
            if (!draft.OnRolls) (draft.Pf, draft.Esi, draft.ProfessionalTax, draft.Tds, draft.EmployerPf, draft.EmployerEsi) = (0, 0, 0, 0, 0, 0);
            var at = Db.Salaries.IndexOf(s);
            if (at >= 0) Db.Salaries[at] = draft;
            else Db.Salaries.Add(draft);
            Staff.Mark(Db, draft, expense.IsChecked == true);
            return null;
        };
        return f;
    }

    private UIElement ConsultantsPage() => new ListView<Consultant>(
            ["Name", "Speciality", "Phone", "PAN", ">Unpaid by practice (₹)", ">Paid by practice (₹)", ">Paid by client (₹)"],
            () => Db.Consultants.OrderBy(c => c.Name),
            c =>
            {
                decimal Total(PaidBy by, bool done) => Db.ConsultantFees.Where(x => x.ConsultantId == c.Id && x.PaidBy == by && x.Paid == done).Sum(x => x.Amount);
                return [c.Name, c.Speciality, c.Phone, c.Pan, Money.Format(Total(PaidBy.Practice, false)), Money.Format(Total(PaidBy.Practice, true)), Money.Format(Total(PaidBy.Client, true))];
            })
        .Button("New consultant", () => EditConsultant(new Consultant()))
        .ButtonOn("Edit", EditConsultant)
        .ButtonOn("Delete", c =>
        {
            if (Db.ConsultantFees.Any(x => x.ConsultantId == c.Id)) { Tell("This consultant has fee entries, so cannot be deleted."); return; }
            if (!Confirm($"Delete {c.Name}?")) return;
            Db.Consultants.Remove(c);
            Save();
        })
        .OnOpen(EditConsultant);

    private void EditConsultant(Consultant c)
    {
        var f = new Form("Consultant", 500);
        var name = f.Text("Name", c.Name);
        var kind = f.Text("Speciality", c.Speciality);
        var phone = f.Text("Phone", c.Phone);
        var pan = f.Text("PAN", c.Pan);
        var gstin = f.Text("GSTIN", c.Gstin);
        f.Apply = () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter the name.";
            (c.Name, c.Speciality, c.Phone) = (name.Text.Trim(), kind.Text.Trim(), phone.Text.Trim());
            (c.Pan, c.Gstin) = (pan.Text.Trim().ToUpperInvariant(), gstin.Text.Trim().ToUpperInvariant());
            if (!Db.Consultants.Contains(c)) Db.Consultants.Add(c);
            return null;
        };
        if (f.ShowDialog() == true) Save();
    }

    private UIElement ConsultantFeesPage() => new ListView<ConsultantFee>(
            ["Date", "Consultant", "Project", "Work", "Paid by", ">Amount (₹)", ">TDS (₹)", "Status"],
            () => Db.ConsultantFees.OrderByDescending(x => x.Date),
            x => [Day(x.Date), ConsultantName(x.ConsultantId), ProjectName(x.ProjectId), x.Description, x.PaidBy == PaidBy.Practice ? "Practice" : "Client",
                Money.Format(x.Amount), x.Tds > 0 ? Money.Format(x.Tds) : "", x.Paid ? "Paid " + Day(x.PaidOn) : "Unpaid"])
        .Button("New fee", () =>
        {
            if (Db.Consultants.Count == 0) { Tell("Add a consultant first."); return; }
            EditFee(new ConsultantFee());
        })
        .ButtonOn("Edit", EditFee)
        .ButtonOn("Delete", x =>
        {
            if (!Confirm("Delete this consultant fee, and its expense entry if any?")) return;
            x.Paid = false;
            Staff.Post(Db, x);
            Db.ConsultantFees.Remove(x);
            Save();
        })
        .OnOpen(EditFee);

    private void EditFee(ConsultantFee x)
    {
        if (FeeForm(x).ShowDialog() == true) Save();
    }

    public Form FeeForm(ConsultantFee x)
    {
        var f = new Form("Consultant fee", 580);
        var who = f.Choice("Consultant", Db.Consultants.OrderBy(c => c.Name), Db.Consultants.FirstOrDefault(c => c.Id == x.ConsultantId), c => c.Name);
        var none = new Project { Id = "", Title = "(no project)" };
        var project = f.Choice("Project", Db.Projects.OrderBy(p => p.Title).Prepend(none), Db.Project(x.ProjectId) ?? none, p => p.Title);
        var date = f.Date("Bill date", x.Date);
        var work = f.Text("Work", x.Description);
        var amount = f.Text("Amount with GST (₹)", Figure(x.Amount));
        var gst = f.Text("of which GST", Figure(x.Gst));
        var theirBill = f.Text("Consultant's invoice no.", x.SupplierInvoice);
        const string practice = "The practice", client = "The client, directly";
        var by = f.Pick("Paid by", [practice, client], x.PaidBy == PaidBy.Client ? client : practice);
        var paid = f.Check("Paid", x.Paid);
        var on = f.Date("Paid on", x.PaidOn);
        var tds = f.Text("TDS held back", Figure(x.Tds));
        var mode = f.Pick("Payment mode", PayModes, x.Mode);
        var recover = f.Check("To be recovered from client", x.Recoverable);
        var work_out = f.Add("", new Button { Content = "Work out TDS from company setup", HorizontalAlignment = HorizontalAlignment.Left });
        work_out.Click += (_, _) =>
        {
            if (Form.Picked<Consultant>(who) is not { } c || Form.Parse(amount.Text) is not { } a) { Tell("Choose the consultant and enter the amount first."); return; }
            var due = Compliance.ConsultantTds(Db, c.Id, date.SelectedDate ?? DateTime.Today, a, Form.Parse(gst.Text) ?? 0, x.Id);
            tds.Text = Figure(due);
            if (due == 0) Tell("No TDS by these rules: it applies when last year's turnover was above ₹50 lakh and the year's fees to this consultant pass the limit.");
        };
        f.Note("Paid by the practice: entered in your expenses once paid. Paid by the client: recorded only, not your expense.");
        void Enable()
        {
            var ours = Form.Picked<string>(by) == practice;
            tds.IsEnabled = recover.IsEnabled = ours;
        }
        by.SelectionChanged += (_, _) => Enable();
        Enable();
        f.Apply = () =>
        {
            if (Form.Picked<Consultant>(who) is not { } c) return "Choose the consultant.";
            if (date.SelectedDate is not { } billed || on.SelectedDate is not { } settled) return "Pick the dates.";
            if (Amounts(amount, gst, tds) is not { } v || v[0] <= 0) return "Enter the amount.";
            if (v[1] > v[0] || v[2] > v[0]) return "GST and TDS cannot exceed the amount.";
            if (work.Text.Trim().Length == 0) return "Describe the work.";
            (x.ConsultantId, x.Date, x.Description, x.Amount, x.Gst) = (c.Id, billed, work.Text.Trim(), v[0], v[1]);
            x.SupplierInvoice = theirBill.Text.Trim();
            x.ProjectId = Form.Picked<Project>(project) is { Id.Length: > 0 } p ? p.Id : null;
            x.PaidBy = Form.Picked<string>(by) == client ? PaidBy.Client : PaidBy.Practice;
            (x.Paid, x.PaidOn, x.Tds, x.Mode, x.Recoverable) = (paid.IsChecked == true, settled, v[2], Form.Picked<string>(mode) ?? x.Mode, recover.IsChecked == true);
            if (!Db.ConsultantFees.Contains(x)) Db.ConsultantFees.Add(x);
            Staff.Post(Db, x);
            return null;
        };
        return f;
    }
}
