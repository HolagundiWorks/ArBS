namespace ArBS.Core;

public enum Repeat { Once, Monthly, Quarterly, Yearly }

/// <summary>A reminder the user adds, such as COA renewal or an insurance premium.</summary>
public class Reminder : Entity
{
    public string Title { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today.AddDays(7);
    public Repeat Repeat { get; set; }
}

public class ReminderSettings
{
    public bool Notify { get; set; } = true;
    public bool KeepRunning { get; set; }
    /// <summary>Days before a due date from which it is notified.</summary>
    public int NoticeDays { get; set; } = 7;
    public int CreditDays { get; set; } = 15;
    public bool Quarterly { get; set; }
    public bool Presumptive { get; set; }
    public bool Statutory { get; set; } = true;
}

/// <summary>Key is null for items that clear themselves, such as a bill once paid.</summary>
public record DueItem(string? Key, DateTime Date, string Kind, string Title)
{
    public int Days(DateTime today) => (Date.Date - today.Date).Days;
    public string When(DateTime today) => Days(today) switch
    {
        < -1 and var d => $"{-d} days overdue",
        -1 => "1 day overdue",
        0 => "Due today",
        1 => "Tomorrow",
        var d => $"In {d} days",
    };
}

public static class Reminders
{
    /// <summary>A statutory or repeating date not marked done is dropped after this long.</summary>
    public const int KeepOverdueDays = 45;

    /// <summary>Everything overdue or due within the given days, earliest first.</summary>
    public static List<DueItem> Due(Database db, DateTime today, int ahead = 30)
    {
        today = today.Date;
        var from = today.AddDays(-KeepOverdueDays);
        var to = today.AddDays(ahead);
        var list = new List<DueItem>();

        if (db.Reminding.Statutory)
            list.AddRange(Statutory(db, from, to).Where(i => !db.DoneReminders.Contains(i.Key!)));

        foreach (var r in db.Reminders)
        {
            void Offer(DateTime date)
            {
                var key = $"own:{r.Id}:{date:yyyy-MM-dd}";
                if (date <= to && !db.DoneReminders.Contains(key)) list.Add(new DueItem(key, date, "Reminder", r.Title));
            }
            var step = r.Repeat switch { Repeat.Monthly => 1, Repeat.Quarterly => 3, Repeat.Yearly => 12, _ => 0 };
            // A one-time reminder stays until it is marked done.
            if (step == 0) { Offer(r.Date.Date); continue; }

            static int Months(DateTime d) => d.Year * 12 + d.Month - 1;
            // Begin near the window, however long ago the reminder began. Each date is counted
            // from the first one, so that the 31st does not drift to the 28th.
            for (var n = Math.Max(0, (Months(from) - Months(r.Date)) / step); Months(r.Date) + n * step <= Months(to); n++)
            {
                var date = r.Date.Date.AddMonths(n * step);
                if (date >= from) Offer(date);
            }
        }

        foreach (var inv in db.Invoices.Where(i => i.Date.Date <= to))
        {
            var due = inv.Date.Date.AddDays(db.Reminding.CreditDays);
            var owed = Billing.Outstanding(db, inv);
            if (owed > 0 && due <= to)
                list.Add(new DueItem(null, due, "Payment", $"{inv.Number} from {db.Client(inv.ClientId)?.Name}: {Money.Rs(owed)}"));
        }

        foreach (var a in db.Appointments.Where(a => a.Status == "Scheduled" && a.When.Date >= today && a.When.Date <= to))
            list.Add(new DueItem(null, a.When, "Appointment", $"{a.When:HH:mm} {db.Client(a.ClientId)?.Name}: {a.Purpose}"));

        return list.OrderBy(i => i.Date).ToList();
    }

    private static IEnumerable<DueItem> Statutory(Database db, DateTime from, DateTime to)
    {
        var items = new List<DueItem>();
        var s = db.Reminding;
        void Add(string code, DateTime date, string kind, string title)
        {
            if (date >= from && date <= to) items.Add(new DueItem($"{code}:{date:yyyy-MM-dd}", date, kind, title));
        }
        // States whose quarterly GSTR-3B falls on the 22nd; the others have the 24th.
        var early = new[] { "22", "23", "24", "26", "27", "29", "30", "31", "32", "33", "34", "35", "36", "37" }.Contains(db.Practice.StateCode);

        for (var month = new DateTime(from.Year, from.Month, 1).AddMonths(-2); month <= to; month = month.AddMonths(1))
        {
            DateTime Next(int day) => new(month.AddMonths(1).Year, month.AddMonths(1).Month, day);
            var quarterEnd = month.Month % 3 == 0;
            var name = month.ToString("MMMM yyyy", Money.India);
            var quarter = $"{month.AddMonths(-2).ToString("MMM", Money.India)} to {month.ToString("MMM yyyy", Money.India)}";

            if (db.Practice.GstMode == GstMode.Regular && !s.Quarterly)
            {
                Add("gstr1", Next(11), "GST", $"GSTR-1 for {name}");
                Add("gstr3b", Next(20), "GST", $"GSTR-3B and tax for {name}");
            }
            if (db.Practice.GstMode == GstMode.Regular && s.Quarterly)
            {
                if (quarterEnd)
                {
                    Add("gstr1", Next(13), "GST", $"GSTR-1 for {quarter}");
                    Add("gstr3b", Next(early ? 22 : 24), "GST", $"GSTR-3B for {quarter}");
                }
                else Add("pmt06", Next(25), "GST", $"PMT-06 tax payment for {name}");
            }
            if (db.Practice.GstMode == GstMode.Composition)
            {
                if (quarterEnd) Add("cmp08", Next(18), "GST", $"CMP-08 and tax for {quarter}");
                if (month.Month == 3) Add("gstr4", new DateTime(month.Year, 6, 30), "GST", $"GSTR-4 for {Billing.FyLabel(month.Year - 1)}");
            }
        }

        for (var year = from.Year - 1; year <= to.Year; year++)
        {
            if (db.Practice.GstMode == GstMode.Regular && db.Practice.Lut.Length > 0)
                Add("lut", new DateTime(year, 3, 31), "GST", "Renew the letter of undertaking (RFD-11) for the coming year");
            if (db.Practice.GstMode == GstMode.Regular && Reports.Turnover(db, year - 1) > 2_00_00_000m)
                Add("gstr9", new DateTime(year, 12, 31), "GST", $"GSTR-9 for {Billing.FyLabel(year - 1)}");
        }

        // Deposits of what was held back from staff and consultants, only for months with some.
        for (var month = new DateTime(from.Year, from.Month, 1).AddMonths(-2); month <= to; month = month.AddMonths(1))
        {
            bool In(DateTime d) => d.Year == month.Year && d.Month == month.Month;
            var next = month.AddMonths(1);
            var name = month.ToString("MMMM yyyy", Money.India);
            if (db.Salaries.Any(x => In(x.PaidOn) && x.Tds > 0) || db.ConsultantFees.Any(x => x.Paid && In(x.PaidOn) && x.Tds > 0))
                Add("tdsdep", month.Month == 3 ? new DateTime(next.Year, 4, 30) : new DateTime(next.Year, next.Month, 7), "Income tax", $"Deposit the TDS held back in {name}");
            if (db.Practice.Uses.Payroll && (db.Practice.Uses.Pf || db.Practice.Uses.Esi) && db.Salaries.Any(x => x.Month == month && x.Pf + x.EmployerPf + x.Esi + x.EmployerEsi > 0))
                Add("pfesi", new DateTime(next.Year, next.Month, 15), "Payroll", $"PF and ESI for {name}");
            // Karnataka asks for professional tax by the 20th of the next month.
            if (db.Practice.Uses.ProfessionalTax && db.Salaries.Any(x => x.Month == month && x.ProfessionalTax > 0))
                Add("ptax", new DateTime(next.Year, next.Month, 20), "Payroll", $"Professional tax for {name}");
        }

        for (var year = from.Year - 1; year <= to.Year; year++)
        {
            var label = Billing.FyLabel(year);
            if (!s.Presumptive)
            {
                Add("advance", new DateTime(year, 6, 15), "Income tax", $"Advance tax {label}: 15% of the year's tax");
                Add("advance", new DateTime(year, 9, 15), "Income tax", $"Advance tax {label}: 45% in all");
                Add("advance", new DateTime(year, 12, 15), "Income tax", $"Advance tax {label}: 75% in all");
                Add("advance", new DateTime(year + 1, 3, 15), "Income tax", $"Advance tax {label}: 100%");
            }
            else Add("advance", new DateTime(year + 1, 3, 15), "Income tax", $"Advance tax {label}: the whole year's tax");
            Add("itr", new DateTime(year + 1, 8, 31), "Income tax", $"Income tax return for {label} (accounts not audited)");
        }
        return items;
    }

    /// <summary>What deserves a notification: overdue, or within the notice period.</summary>
    public static List<DueItem> ToNotify(Database db, DateTime today) =>
        Due(db, today, db.Reminding.NoticeDays)
            .Where(i => i.Kind != "Appointment" || i.Days(today) <= 1).ToList();
}
