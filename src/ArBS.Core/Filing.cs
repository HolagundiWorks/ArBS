using System.Text;

namespace ArBS.Core;

public record Period(DateTime From, DateTime To, string Label)
{
    public bool Has(DateTime d) => d.Date >= From && d.Date <= To;

    public static Period Month(DateTime any)
    {
        var from = new DateTime(any.Year, any.Month, 1);
        var to = new DateTime(any.Year, any.Month, DateTime.DaysInMonth(any.Year, any.Month));
        return new(from, to, from.ToString("MMMM yyyy", Money.India));
    }

    /// <summary>Quarter 1 is April to June of the financial year.</summary>
    public static Period Quarter(int fy, int quarter)
    {
        var from = new DateTime(fy, 4, 1).AddMonths((quarter - 1) * 3);
        var to = from.AddMonths(3).AddDays(-1);
        return new(from, to, $"Q{quarter} {Billing.FyLabel(fy)} ({from.ToString("MMM", Money.India)} to {to.ToString("MMM yyyy", Money.India)})");
    }

    public static Period Year(int fy) => new(new DateTime(fy, 4, 1), new DateTime(fy + 1, 3, 31), "Financial year " + Billing.FyLabel(fy));
}

/// <summary>The figures to copy into GST and income tax returns for a period. Nothing is filed by the app.</summary>
public static class Filing
{
    private static string Cell(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
    private static string M(decimal v) => Money.Format(v);

    private static void Table(StringBuilder sb, string widths, string head, IReadOnlyList<string[]> rows, string none = "None.")
    {
        if (rows.Count == 0) { sb.AppendLine(none); return; }
        sb.AppendLine("@grid");
        sb.AppendLine("@cols " + widths);
        sb.AppendLine("|! " + head.Replace(",", " | ") + " |");
        foreach (var r in rows) sb.AppendLine("| " + string.Join(" | ", r.Select(Cell)) + " |");
        sb.AppendLine();
    }

    public static string Report(Database db, Period period)
    {
        db = Printable.Of(db);
        var p = db.Practice;
        var bills = db.Invoices.Where(i => period.Has(i.Date)).OrderBy(i => i.Date).ThenBy(i => i.Number).ToList();
        var issued = bills.Where(i => i.Status == InvoiceStatus.Issued).ToList();
        var other = db.Incomes.Where(e => period.Has(e.Date)).ToList();
        var expenses = db.Expenses.Where(e => period.Has(e.Date) && Books.IsExpense(db, e.Category)).ToList();
        var notes = CreditNotes.Live(db).Where(n => period.Has(n.Date)).OrderBy(n => n.Date).ToList();
        issued.AddRange(notes.Select(CreditNotes.Negated));
        var sb = new StringBuilder();
        Documents.ReportHead(sb, p);
        sb.AppendLine("# Filing report");
        sb.AppendLine($"^ {period.Label} · {period.From:dd-MM-yyyy} to {period.To:dd-MM-yyyy}");
        sb.AppendLine("^ " + p.GstMode switch { GstMode.Regular => "Regular GST, GSTIN " + p.Gstin, GstMode.Composition => "Composition scheme, GSTIN " + p.Gstin, _ => "Not registered under GST" });

        // Each entry is reported under the scheme it was made in, whatever the setting is now.
        var schemes = GstReturns.Schemes(db, period);
        foreach (var mode in schemes)
        {
            if (mode == GstMode.Regular) GstReturns.Regular(sb, db, period);
            else GstReturns.Composition(sb, db, period);
        }
        if (schemes.Count == 0)
        {
            var fy = Billing.FinancialYear(period.To);
            sb.AppendLine("## Turnover for registration");
            sb.AppendLine($"In this period: {Money.Rs(issued.Sum(i => i.Taxable) + other.Sum(e => e.Amount))}. " +
                          $"Financial year {Billing.FyLabel(fy)} so far: {Money.Rs(Reports.Turnover(db, fy))} of {Money.Rs(GstRules.RegistrationLimit(p.StateCode))}.");
        }

        sb.AppendLine("## Bills raised");
        Table(sb, "3,2,5,3,2,3", "Number,Date,Client,Value (₹),GST (₹),Total (₹)",
            bills.Select(i => new[]
            {
                i.Number, i.Date.ToString("dd-MM-yyyy"), (db.Client(i.ClientId)?.Name ?? "") + (i.Status == InvoiceStatus.Cancelled ? " (CANCELLED)" : ""),
                M(i.Taxable + i.NonTaxable), M(i.Cgst + i.Sgst + i.Igst), M(i.Total),
            }).ToList());
        if (bills.Count > 0)
            sb.AppendLine($"Documents issued: {bills.Count}, of which cancelled {bills.Count(i => i.Status == InvoiceStatus.Cancelled)}. " +
                          $"Numbers {bills.Min(i => i.Number)} to {bills.Max(i => i.Number)}.");

        if (notes.Count > 0)
        {
            sb.AppendLine("## Credit notes (already deducted in the totals)");
            Table(sb, "3,2,3,5,3,2", "Number,Date,Against,Client,Value (₹),GST (₹)",
                notes.Select(n => new[]
                {
                    n.Number, n.Date.ToString("dd-MM-yyyy"), db.Invoice(n.CreditFor)?.Number ?? "", db.Client(n.ClientId)?.Name ?? "",
                    M(n.Taxable), M(n.Cgst + n.Sgst + n.Igst),
                }).ToList());
        }

        if (other.Count > 0)
        {
            sb.AppendLine("## Income without a bill");
            Table(sb, "2,5,3,3,3", "Date,Source,GST treatment,Value (₹),TDS (₹)",
                other.OrderBy(e => e.Date).Select(e => new[]
                {
                    e.Date.ToString("dd-MM-yyyy"), db.Source(e.SourceId)?.Name ?? "",
                    e.Supply switch { Supply.Exempt => "Exempt", Supply.ReverseCharge => "Reverse charge", _ => "Taxable" },
                    M(e.Amount), M(e.Tds),
                }).ToList());
        }

        sb.AppendLine("## TDS deducted by others");
        var tds = TdsReport.Entries(db, Billing.FinancialYear(period.From)).Where(e => period.Has(e.Date)).ToList();
        var parties = TdsReport.Parties(db, Billing.FinancialYear(period.From)).ToDictionary(x => x.PartyKey);
        Table(sb, "5,3,3,3", "Party,TAN,Value (₹),TDS (₹)",
            tds.GroupBy(e => e.PartyKey).Select(g => new[] { parties[g.Key].Name, parties[g.Key].Tan, M(g.Sum(e => e.Value)), M(g.Sum(e => e.Tds)) }).ToList());

        var salaries = db.Salaries.Where(x => x.OnRolls && period.Has(x.PaidOn)).ToList();
        if (salaries.Count > 0)
        {
            sb.AppendLine("## Salaries paid");
            Table(sb, "5,3,2,2,2,2,3", "Employee,Gross (₹),PF,ESI,Prof. tax,TDS,Net (₹)",
                salaries.GroupBy(x => x.EmployeeId).Select(g => new[]
                {
                    db.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? "", M(g.Sum(x => x.Gross)), M(g.Sum(x => x.Pf)), M(g.Sum(x => x.Esi)),
                    M(g.Sum(x => x.ProfessionalTax)), M(g.Sum(x => x.Tds)), M(g.Sum(x => x.Net)),
                }).ToList());
            sb.AppendLine($"Employer's contribution: PF {Money.Rs(salaries.Sum(x => x.EmployerPf))}, ESI {Money.Rs(salaries.Sum(x => x.EmployerEsi))}.");
        }
        var fees = db.ConsultantFees.Where(x => x.Paid && period.Has(x.PaidOn)).ToList();
        if (fees.Count > 0)
        {
            sb.AppendLine("## Consultants paid");
            Table(sb, "5,3,3,3,3", "Consultant,Paid by,PAN,Amount (₹),TDS held back",
                fees.GroupBy(x => (x.ConsultantId, x.PaidBy)).Select(g =>
                {
                    var c = db.Consultants.FirstOrDefault(c => c.Id == g.Key.ConsultantId);
                    return new[] { c?.Name ?? "", g.Key.PaidBy == PaidBy.Practice ? "Practice" : "Client direct", c?.Pan ?? "", M(g.Sum(x => x.Amount)), M(g.Sum(x => x.Tds)) };
                }).ToList());
        }
        var receipts = db.Receipts.Where(r => period.Has(r.Date)).ToList();
        sb.AppendLine("## Money and expenses, for income tax");
        var lines = new List<string[]>
        {
            new[] { "Received against bills", M(receipts.Sum(r => r.Amount)) },
            new[] { "Received without a bill", M(other.Sum(e => e.Net)) },
            new[] { "TDS deducted", M(receipts.Sum(r => r.Tds) + other.Sum(e => e.Tds)) },
            new[] { "Expenses paid", M(expenses.Sum(e => e.Amount)) },
        };
        lines.AddRange(expenses.GroupBy(e => e.Category).OrderBy(g => g.Key).Select(g => new[] { "   of which " + g.Key, M(g.Sum(e => e.Amount)) }));
        Table(sb, "7,3", "Head,Amount (₹)", lines);

        var (gross, inCash) = Books.GrossReceipts(db, Billing.FinancialYear(period.From));
        sb.AppendLine($"Professional gross receipts in the financial year: {Money.Rs(gross)}, of which in cash {(gross == 0 ? 0 : Math.Round(inCash * 100 / gross, 1)):0.#}%. Presumptive taxation and tax audit limits turn on these; confirm them with your accountant.");
        var filed = db.Challans.Where(c => period.Has(c.Date)).OrderBy(c => c.Date).ToList();
        if (filed.Count > 0)
        {
            sb.AppendLine("## Tax payments and returns recorded in this period");
            Table(sb, "2,4,3,3,4", "Date,Kind,For,Amount (₹),Challan / ARN",
                filed.Select(c => new[] { c.Date.ToString("dd-MM-yyyy"), c.Kind, c.Period, c.Amount == 0 ? "-" : M(c.Amount), c.Reference }).ToList());
        }
        sb.AppendLine("Prepared from the entries in the books. Check it with your accountant before filing; returns are filed on the GST and income tax portals.");
        return sb.ToString();
    }

}
