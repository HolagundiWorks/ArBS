using System.Text.RegularExpressions;

namespace ArBS.Core;

public static partial class Statement
{
    /// <summary>
    /// Reads an account statement saved as CSV. The heading row is found by its names, so the
    /// lines a bank prints above it do not matter. Either separate withdrawal and deposit columns,
    /// or one amount column with Cr/Dr or a sign.
    /// </summary>
    public static List<BankLine> ReadCsv(string text)
    {
        var rows = Csv.Parse(text);
        for (var h = 0; h < rows.Count; h++)
        {
            var head = rows[h].Select(c => c.ToLowerInvariant()).ToList();
            int Find(string pattern, string not = "$^") =>
                head.FindIndex(c => Regex.IsMatch(c, pattern) && !Regex.IsMatch(c, not));

            var date = Find("date");
            var type = Find(@"^(type|dr ?/ ?cr|cr ?/ ?dr|debit ?/ ?credit|credit ?/ ?debit|transaction type)\b");
            var debit = Find(@"withdraw|debit|\bdr\b", @"date|cr ?/|/ ?cr|/ ?credit|credit ?/");
            var credit = Find(@"deposit|credit|\bcr\b", @"date|dr ?/|/ ?dr|/ ?debit|debit ?/|card");
            var amount = Find("amount", "withdraw|debit|deposit|credit|balance");
            var balance = Find("balance");
            var narration = Find("narration|description|particulars|remarks|details", "date");
            if (date < 0 || (amount < 0 && (debit < 0 || credit < 0))) continue;

            var lines = new List<BankLine>();
            foreach (var row in rows.Skip(h + 1))
            {
                string Cell(int i) => i >= 0 && i < row.Length ? row[i] : "";
                if (!Csv.TryDate(Cell(date), out var day)) continue;
                decimal? Read(int column, out string suffix)
                {
                    if (Csv.TryMoney(Cell(column), out var v, out suffix)) return v;
                    throw new FormatException($"\"{Cell(column)}\" on {Cell(date)} is not an amount.");
                }

                decimal value;
                bool isCredit;
                if (debit >= 0 && credit >= 0)
                {
                    var paid = Math.Abs(Read(debit, out _) ?? 0);
                    var got = Math.Abs(Read(credit, out _) ?? 0);
                    if (paid == 0 && got == 0) continue;
                    if (paid != 0 && got != 0) throw new FormatException($"A row dated {Cell(date)} has both a withdrawal and a deposit.");
                    (value, isCredit) = got != 0 ? (got, true) : (paid, false);
                }
                else
                {
                    var v = Read(amount, out var suffix) ?? 0;
                    if (v == 0) continue;
                    var mark = suffix.Length > 0 ? suffix : Cell(type).Trim().ToLowerInvariant();
                    if (mark.StartsWith('c')) isCredit = true;
                    else if (mark.StartsWith('d') || mark.StartsWith('w') || v < 0) isCredit = false;
                    else if (type < 0) isCredit = true;
                    else throw new FormatException($"A row dated {Cell(date)} does not say whether it is Cr or Dr.");
                    value = Math.Abs(v);
                }
                var total = Read(balance, out var sign);
                lines.Add(new BankLine
                {
                    Date = day, Narration = Cell(narration), Amount = value, Credit = isCredit,
                    Balance = total is { } b && sign == "dr" ? -Math.Abs(b) : total,
                });
            }

            // The direction comes from the columns; the balance, where given, is a second check.
            int Fits(List<BankLine> list) => list.Skip(1).Where((l, i) => Follows(list[i], l)).Count();
            static bool Follows(BankLine before, BankLine l) =>
                before.Balance is { } p && l.Balance is { } b && p + (l.Credit ? l.Amount : -l.Amount) == b;
            var reversed = Enumerable.Reverse(lines).ToList();
            if (Fits(reversed) > Fits(lines)) lines = reversed;
            for (var i = 0; i < lines.Count; i++)
                lines[i].Checked = i == 0 || lines[i].Balance is null || lines[i - 1].Balance is null || Follows(lines[i - 1], lines[i]);
            return lines;
        }
        throw new FormatException("No heading row was found. It needs a Date column, and Withdrawal and Deposit columns or an Amount column.");
    }
}
