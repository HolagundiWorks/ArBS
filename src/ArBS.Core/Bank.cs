using System.Globalization;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace ArBS.Core;

public enum BankMatch { None, Receipt, Expense, Ignored, Income }

public class BankLine : Entity
{
    public string Account { get; set; } = "";
    public DateTime Date { get; set; }
    public string Narration { get; set; } = "";
    public decimal Amount { get; set; }
    public bool Credit { get; set; }
    public decimal? Balance { get; set; }
    /// <summary>True when the running balance on the statement proves the amount and its direction.</summary>
    public bool Checked { get; set; }
    public BankMatch Match { get; set; }
    public string MatchId { get; set; } = "";
}

public record PdfWord(string Text, double Left, double Right, double Baseline, int Page);

/// <summary>Reads a bank statement PDF on this computer. Nothing is sent anywhere.</summary>
public static partial class Statement
{
    public class PasswordNeeded : Exception;

    public static List<BankLine> Read(string path, string password = "")
    {
        var words = new List<PdfWord>();
        try
        {
            using var pdf = PdfDocument.Open(path, new ParsingOptions { Password = password });
            foreach (var page in pdf.GetPages())
                words.AddRange(page.GetWords().Select(w =>
                    new PdfWord(w.Text, w.BoundingBox.Left, w.BoundingBox.Right, w.Letters[0].StartBaseLine.Y, page.Number)));
        }
        catch (PdfDocumentEncryptedException) { throw new PasswordNeeded(); }
        return Parse(words);
    }

    [GeneratedRegex(@"^(\d{1,2}[-/.]\d{1,2}[-/.](\d{4}|\d{2})|\d{4}-\d{2}-\d{2}|\d{1,2}[- ](Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*[- ,]*(\d{4}|\d{2}))(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex DateAtStart();

    [GeneratedRegex(@"^(-?)(?:₹|Rs\.?)?((?:\d{1,3}(?:,\d{2,3})+|\d+)\.\d{2})(?:\(?(Cr|Dr)\.?\)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    private static readonly string[] DateFormats =
        ["d-M-yyyy", "d/M/yyyy", "d.M.yyyy", "d-M-yy", "d/M/yy", "d.M.yy", "yyyy-MM-dd", "d-MMM-yyyy", "d-MMM-yy", "d-MMMM-yyyy"];

    private record Money_(decimal Value, double Right, string Suffix);

    private class Draft
    {
        public DateTime Date;
        public List<string> Text = [];
        public decimal Amount;
        public Money_ AmountWord = null!;
        public decimal? Balance;
        public bool? Credit;
        public bool Checked;
        public double Baseline;
        public int Page;
    }

    private static bool TryDate(string s, out DateTime date)
    {
        s = Regex.Replace(s.Trim(), @"[ ,]+", "-").Trim('-');
        return DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static string WithoutSerial(string s) => Regex.Replace(s, @"^\d{1,5}\s+(?=\d{1,2}[-/. ])", "");

    private static bool StartsEntry(List<PdfWord> row) =>
        DateAtStart().IsMatch(WithoutSerial(string.Join(" ", row.Select(w => w.Text))))
        && row.Any(w => Amount().IsMatch(w.Text));

    public static List<BankLine> Parse(IEnumerable<PdfWord> words)
    {
        var rows = new List<List<PdfWord>>();
        foreach (var w in words.OrderBy(w => w.Page).ThenByDescending(w => w.Baseline).ThenBy(w => w.Left))
        {
            var row = rows.Count > 0 ? rows[^1] : null;
            if (row != null && row[0].Page == w.Page && Math.Abs(row[0].Baseline - w.Baseline) < 3) row.Add(w);
            else rows.Add([w]);
        }

        var drafts = new List<Draft>();
        double? debitColumn = null, creditColumn = null;
        decimal? opening = null;
        Draft? open = null;

        foreach (var row in rows) row.Sort((a, b) => a.Left.CompareTo(b.Left));
        var above = new List<string>();

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var line = string.Join(" ", row.Select(w => w.Text));
            var lower = line.ToLowerInvariant();

            // Column headings tell which side an amount sits on.
            var debit = row.FirstOrDefault(w => Regex.IsMatch(w.Text, "^(withdrawals?|debits?|dr)\\b", RegexOptions.IgnoreCase));
            var credit = row.FirstOrDefault(w => Regex.IsMatch(w.Text, "^(deposits?|credits?|cr)\\b", RegexOptions.IgnoreCase));
            if (debit != null && credit != null && lower.Contains("balance") && !row.Any(w => Amount().IsMatch(w.Text)))
            {
                (debitColumn, creditColumn) = (debit.Right, credit.Right);
                open = null;
                continue;
            }

            var money = new List<Money_>();
            var rest = new List<string>();
            foreach (var w in row)
            {
                var m = Amount().Match(w.Text);
                if (m.Success)
                    money.Add(new Money_(decimal.Parse(m.Groups[2].Value, NumberStyles.Number, CultureInfo.InvariantCulture) * (m.Groups[1].Value == "-" ? -1 : 1),
                        w.Right, m.Groups[3].Value.ToLowerInvariant()));
                else if (money.Count > 0 && w.Text.Trim('(', ')', '.').ToLowerInvariant() is "cr" or "dr")
                    money[^1] = money[^1] with { Suffix = w.Text.Trim('(', ')', '.').ToLowerInvariant() };
                else rest.Add(w.Text);
            }

            if (lower.Contains("opening balance") && money.Count > 0)
            {
                opening = money[^1].Value;
                open = null;
                continue;
            }
            if (lower.Contains("closing balance") || lower.StartsWith("total") || lower.StartsWith("page "))
            {
                open = null;
                continue;
            }

            // A transaction begins with a date, at most after a serial number.
            // A lone dash marks an empty column.
            var text = WithoutSerial(string.Join(" ", rest.Where(x => x != "-")));
            var dated = DateAtStart().Match(text);
            if (dated.Success && TryDate(dated.Value, out var date) && money.Count > 0)
            {
                var narration = text[dated.Length..].Trim();
                // Drop the value date that many banks print beside the transaction date.
                while (DateAtStart().Match(narration) is { Success: true } second && TryDate(second.Value, out _))
                    narration = narration[second.Length..].Trim();
                var amounts = money.Where(x => x.Value != 0).ToList();
                if (amounts.Count == 0) continue;
                var hasBalance = money.Count > 1;
                var amount = hasBalance ? money.Take(money.Count - 1).LastOrDefault(x => x.Value != 0) : money[0];
                if (amount is null) continue;
                var balance = hasBalance ? money[^1] : null;
                open = new Draft
                {
                    Date = date, Text = [.. above, narration], Amount = Math.Abs(amount.Value), AmountWord = amount,
                    Balance = balance is null ? null : balance.Suffix == "dr" ? -Math.Abs(balance.Value) : balance.Value,
                    Baseline = row[0].Baseline, Page = row[0].Page,
                };
                drafts.Add(open);
                above.Clear();
                continue;
            }

            // Narration wrapped above its amounts: nearer to the transaction below than to the one above.
            var next = index + 1 < rows.Count ? rows[index + 1] : null;
            if (money.Count == 0 && !dated.Success && next != null && next[0].Page == row[0].Page
                && row[0].Baseline - next[0].Baseline is var gap and <= 8
                && (open is null || open.Page != row[0].Page || gap < open.Baseline - row[0].Baseline)
                && StartsEntry(next))
            {
                above.Add(line);
                continue;
            }
            above.Clear();

            // Narration wrapped below carries no amounts.
            if (open != null && money.Count == 0 && !dated.Success && row[0].Page == open.Page && open.Baseline - row[0].Baseline < 16)
            {
                open.Text.Add(line);
                open.Baseline = row[0].Baseline;
            }
            else open = null;
        }

        // Banks list oldest first or newest first; take the order in which the balances add up.
        int Fits(List<Draft> list)
        {
            var count = 0;
            var previous = opening;
            foreach (var d in list)
            {
                if (previous is { } p && d.Balance is { } b && (p + d.Amount == b || p - d.Amount == b)) count++;
                previous = d.Balance;
            }
            return count;
        }
        var reversed = Enumerable.Reverse(drafts).ToList();
        if (Fits(reversed) > Fits(drafts)) drafts = reversed;

        var last = opening;
        foreach (var d in drafts)
        {
            if (last is { } p && d.Balance is { } b && (p + d.Amount == b || p - d.Amount == b))
            {
                d.Credit = p + d.Amount == b;
                d.Checked = true;
            }
            else if (d.AmountWord.Suffix.Length > 0) d.Credit = d.AmountWord.Suffix == "cr";
            else if (debitColumn is { } dr && creditColumn is { } cr)
                d.Credit = Math.Abs(d.AmountWord.Right - cr) < Math.Abs(d.AmountWord.Right - dr);
            last = d.Balance;
        }

        return drafts.Select(d => new BankLine
        {
            Date = d.Date, Narration = string.Join(" ", d.Text).Trim(), Amount = d.Amount,
            Credit = d.Credit ?? false, Balance = d.Balance, Checked = d.Checked,
        }).ToList();
    }
}

public record Candidate(string Label, BankMatch Kind, string Id, bool Exact);

public static class Reconcile
{
    private static string Key(BankLine l) =>
        $"{l.Account}|{l.Date:yyyyMMdd}|{l.Amount}|{l.Credit}|{l.Balance}|{Regex.Replace(l.Narration, @"\s+", "").ToUpperInvariant()}";

    /// <summary>Adds the lines not already imported. Identical rows inside one statement are all kept.</summary>
    public static int Add(Database db, IEnumerable<BankLine> lines, string account)
    {
        var have = db.BankLines.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
        var added = 0;
        foreach (var line in lines)
        {
            line.Account = account;
            var key = Key(line);
            if (have.TryGetValue(key, out var n) && n > 0) { have[key] = n - 1; continue; }
            db.BankLines.Add(line);
            added++;
        }
        return added;
    }

    public static bool IsSettled(Database db, BankLine l) => l.Match switch
    {
        BankMatch.Receipt => db.Receipts.Any(r => r.Id == l.MatchId),
        BankMatch.Expense => db.Expenses.Any(e => e.Id == l.MatchId),
        BankMatch.Ignored => true,
        BankMatch.Income => db.Incomes.Any(e => e.Id == l.MatchId),
        _ => false,
    };

    private static HashSet<string> Taken(Database db, BankMatch kind) =>
        db.BankLines.Where(l => l.Match == kind && IsSettled(db, l)).Select(l => l.MatchId).ToHashSet();

    /// <summary>Entries in the books with the same amount and a date within a week.</summary>
    public static List<Candidate> Candidates(Database db, BankLine line)
    {
        bool Near(DateTime d) => Math.Abs((d.Date - line.Date.Date).Days) <= 7;
        if (line.Credit)
        {
            var taken = Taken(db, BankMatch.Receipt);
            var takenIncome = Taken(db, BankMatch.Income);
            var other = db.Incomes
                .Where(e => !takenIncome.Contains(e.Id) && e.Mode != "Cash" && e.Net == line.Amount && Near(e.Date))
                .Select(e => new Candidate($"Income {e.Date:dd-MM-yyyy}, {db.Source(e.SourceId)?.Name}, {Money.Rs(e.Net)}", BankMatch.Income, e.Id, true));
            return db.Receipts
                .Where(r => !taken.Contains(r.Id) && r.Mode != "Cash" && r.Amount == line.Amount && Near(r.Date))
                .OrderBy(r => Math.Abs((r.Date - line.Date).Days))
                .Select(r =>
                {
                    var inv = db.Invoice(r.InvoiceId);
                    return new Candidate($"Receipt {r.Date:dd-MM-yyyy}, {inv?.Number}, {db.Client(inv?.ClientId)?.Name}, {Money.Rs(r.Amount)}",
                        BankMatch.Receipt, r.Id, true);
                }).Concat(other).ToList();
        }
        var used = Taken(db, BankMatch.Expense);
        return db.Expenses
            .Where(e => !used.Contains(e.Id) && !e.Unpaid && e.Mode != "Cash" && (e.BankAmount ?? e.Amount) == line.Amount && Near(e.PaidLater ?? e.Date))
            .OrderBy(e => Math.Abs(((e.PaidLater ?? e.Date) - line.Date).Days))
            .Select(e => new Candidate($"Expense {e.Date:dd-MM-yyyy}, {e.Vendor} {e.Category}, {Money.Rs(e.Amount)}", BankMatch.Expense, e.Id, true))
            .ToList();
    }

    /// <summary>
    /// Unpaid invoices a credit could be paying in full. With no rate given, each usual TDS rate on
    /// the value before GST is tried; with a rate, only that one.
    /// </summary>
    public static List<(Invoice Invoice, decimal Tds)> InvoiceSuggestions(Database db, BankLine line, decimal? percent = null)
    {
        var list = new List<(Invoice, decimal)>();
        if (!line.Credit) return list;
        foreach (var inv in db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && i.Date.Date <= line.Date.Date))
        {
            var due = Billing.Outstanding(db, inv);
            foreach (var rate in percent is { } only ? [only] : ArBS.Core.Tds.Rates)
            {
                var tds = ArBS.Core.Tds.Remaining(db, inv, rate);
                if (due > 0 && Math.Abs(due - tds - line.Amount) <= 1m) { list.Add((inv, due - line.Amount)); break; }
            }
        }
        return list;
    }

    /// <summary>Unpaid invoices this credit could be part-paying, with TDS at the chosen rate on the whole value.</summary>
    public static List<(Invoice Invoice, decimal Tds)> PartPayments(Database db, BankLine line, decimal percent) =>
        !line.Credit ? [] : db.Invoices
            .Where(i => i.Status == InvoiceStatus.Issued && i.Date.Date <= line.Date.Date)
            .Select(i => (Invoice: i, Due: Billing.Outstanding(db, i), Left: ArBS.Core.Tds.Remaining(db, i, percent)))
            .Where(x => x.Due - x.Left > 0 && line.Amount < x.Due - x.Left - 1m)
            // A part payment carries TDS in proportion to what it pays.
            .Select(x => (x.Invoice, Math.Round(line.Amount * x.Left / (x.Due - x.Left), 0, MidpointRounding.AwayFromZero)))
            .ToList();

    /// <summary>Matches only where one bank line and one book entry can mean nothing else.</summary>
    public static int AutoMatch(Database db)
    {
        var open = db.BankLines.Where(l => !IsSettled(db, l)).ToList();
        var found = open.Select(l => (Line: l, Options: Candidates(db, l))).Where(x => x.Options.Count == 1).ToList();
        var count = 0;
        foreach (var group in found.GroupBy(x => x.Options[0].Id).Where(g => g.Count() == 1))
        {
            var (line, options) = group.First();
            line.Match = options[0].Kind;
            line.MatchId = options[0].Id;
            count++;
        }
        return count;
    }

    /// <summary>
    /// Words separated by spaces must all be in the narration; a comma starts another choice,
    /// so "upi ravi, rent" shows lines with both UPI and Ravi, and lines with rent.
    /// </summary>
    public static bool HasKeywords(string narration, string keywords)
    {
        var choices = keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return choices.Length == 0 || choices.Any(choice => choice.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => narration.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
    }

    /// <summary>For one account, or for all of them when none is named.</summary>
    public static string Report(Database db, DateTime from, DateTime to, string? account = null)
    {
        db = Printable.Of(db);
        var lines = db.BankLines.Where(l => l.Date >= from && l.Date <= to && (account is null || l.Account == account)).OrderBy(l => l.Date).ToList();
        var open = lines.Where(l => !IsSettled(db, l)).ToList();
        var receipts = Taken(db, BankMatch.Receipt);
        var expenses = Taken(db, BankMatch.Expense);
        var incomes = Taken(db, BankMatch.Income);
        var sb = new System.Text.StringBuilder();
        string Cell(string s) => s.Replace("|", "/");
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Bank reconciliation");
        sb.AppendLine("^ " + Cell(account ?? "All accounts"));
        sb.AppendLine($"^ {from:dd-MM-yyyy} to {to:dd-MM-yyyy}");
        sb.AppendLine($"Statement lines: {lines.Count}. Reconciled: {lines.Count - open.Count}. Open: {open.Count}.");

        void Table(string title, IEnumerable<(DateTime Date, string Text, decimal Amount)> rows)
        {
            var list = rows.ToList();
            sb.AppendLine("## " + title);
            if (list.Count == 0) { sb.AppendLine("None."); return; }
            sb.AppendLine("@cols 2,7,3");
            sb.AppendLine("|! Date | Details | Amount (₹) |");
            foreach (var r in list) sb.AppendLine($"| {r.Date:dd-MM-yyyy} | {Cell(r.Text)} | {Money.Format(r.Amount)} |");
            sb.AppendLine($"|! | Total | {Money.Format(list.Sum(r => r.Amount))} |");
            sb.AppendLine();
        }
        Table("Money in on the statement, not in the books", open.Where(l => l.Credit).Select(l => (l.Date, l.Narration, l.Amount)));
        Table("Money out on the statement, not in the books", open.Where(l => !l.Credit).Select(l => (l.Date, l.Narration, l.Amount)));
        Table("Receipts in the books, not on the statement",
            db.Receipts.Where(r => r.Mode != "Cash" && r.Date >= from && r.Date <= to && !receipts.Contains(r.Id))
                .Select(r => (r.Date, db.Invoice(r.InvoiceId)?.Number ?? "", r.Amount)));
        Table("Other income in the books, not on the statement",
            db.Incomes.Where(e => e.Mode != "Cash" && e.Date >= from && e.Date <= to && !incomes.Contains(e.Id))
                .Select(e => (e.Date, db.Source(e.SourceId)?.Name ?? "", e.Net)));
        Table("Expenses in the books, not on the statement",
            db.Expenses.Where(e => !e.Unpaid && e.Mode != "Cash" && (e.PaidLater ?? e.Date) >= from && (e.PaidLater ?? e.Date) <= to && !expenses.Contains(e.Id))
                .Select(e => (e.PaidLater ?? e.Date, e.Vendor + " " + e.Category, e.BankAmount ?? e.Amount)));
        return sb.ToString();
    }
}
