using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ArBS.Core;

public class PeriodLockedException(string message) : IOException(message);

/// <summary>Checks that keep the books and returns in order.</summary>
public static partial class Compliance
{
    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")]
    private static partial Regex GstinShape();

    public static bool IsGstin(string gstin) => GstinShape().IsMatch(gstin);

    /// <summary>Null when blank or well formed and of the given State.</summary>
    public static string? CheckGstin(string gstin, string stateCode)
    {
        if (gstin.Length == 0) return null;
        if (!IsGstin(gstin)) return $"\"{gstin}\" is not a GSTIN: 2 digits of the State, the PAN, then 3 characters such as 1Z5.";
        return gstin[..2] == stateCode ? null : $"The GSTIN begins {gstin[..2]}, but the State chosen is {States.Name(stateCode)} ({stateCode}).";
    }

    /// <summary>Cash payments to one person above this in a day are not allowed as expense.</summary>
    public const decimal CashPaymentLimit = 10_000m;
    /// <summary>Receiving this much or more in cash is prohibited.</summary>
    public const decimal CashReceiptLimit = 2_00_000m;

    /// <summary>TDS to hold back on a consultant's fee, when the practice is liable to.</summary>
    public static decimal ConsultantTds(Database db, string consultantId, DateTime date, decimal amount, decimal gst, string? excluding = null)
    {
        var u = db.Practice.Uses;
        var fy = Billing.FinancialYear(date);
        // An individual must deduct when last year's professional turnover was above ₹50 lakh.
        if (!u.Tds || Reports.Turnover(db, fy - 1) <= 50_00_000m) return 0;
        var earlier = db.ConsultantFees.Where(f => f.Id != excluding && f.ConsultantId == consultantId && f.PaidBy == PaidBy.Practice && Billing.FinancialYear(f.Date) == fy)
            .Sum(f => f.Amount - f.Gst);
        return earlier + amount - gst > u.ConsultantTdsAbove ? Tds.On(amount - gst, u.ConsultantTdsRate) : 0;
    }

    /// <summary>Fixes what must not change later, and numbers vouchers.</summary>
    public static void Freeze(Database db)
    {
        var regular = db.Practice.GstMode == GstMode.Regular;
        foreach (var e in db.Expenses) e.Itc ??= regular;
        foreach (var f in db.ConsultantFees) f.Itc ??= regular;
        var now = db.Practice.GstMode;
        foreach (var e in db.Expenses) e.GstStatus ??= now;
        foreach (var e in db.Incomes) e.GstStatus ??= now;
        foreach (var a in db.Advances) a.GstStatus ??= now;
        foreach (var f in db.ConsultantFees) f.GstStatus ??= now;

        void Number<T>(IEnumerable<T> list, string prefix, Func<T, DateTime> date, Func<T, string> get, Action<T, string> set)
        {
            var all = list.ToList();
            foreach (var group in all.GroupBy(x => Billing.FinancialYear(date(x))))
            {
                var head = $"{prefix}/{group.Key % 100:00}-{(group.Key + 1) % 100:00}/";
                var last = all.Select(get).Where(n => n.StartsWith(head, StringComparison.Ordinal))
                    .Select(n => int.TryParse(n[head.Length..], out var v) ? v : 0).DefaultIfEmpty(0).Max();
                foreach (var item in group.Where(x => get(x).Length == 0).OrderBy(date)) set(item, head + (++last).ToString("000"));
            }
        }
        Number(db.Receipts, "RC", x => x.Date, x => x.Voucher, (x, n) => x.Voucher = n);
        Number(db.Incomes, "OI", x => x.Date, x => x.Voucher, (x, n) => x.Voucher = n);
        Number(db.Expenses, "PV", x => x.Date, x => x.Voucher, (x, n) => x.Voucher = n);
        Number(db.Expenses.Where(e => e.ReverseCharge), "SI", x => x.Date, x => x.SelfInvoice, (x, n) => x.SelfInvoice = n);
        Number(db.Journals, "JV", x => x.Date, x => x.Number, (x, n) => x.Number = n);
        Number(db.Advances, "RV", x => x.Date, x => x.Number, (x, n) => x.Number = n);
        Number(db.Advances.Where(a => a.RefundedOn != null), "RF", x => x.RefundedOn!.Value, x => x.RefundNumber, (x, n) => x.RefundNumber = n);
    }

    private static readonly Dictionary<string, string[]> Dated = new()
    {
        ["Invoices"] = ["Date"], ["CreditNotes"] = ["Date"], ["Receipts"] = ["Date"], ["Expenses"] = ["Date"], ["Incomes"] = ["Date"],
        ["Salaries"] = ["PaidOn"], ["ConsultantFees"] = ["Date", "PaidOn"], ["Journals"] = ["Date"], ["Assets"] = ["Date"],
        ["Challans"] = ["Date"], ["Advances"] = ["Date"],
    };

    // Changes to these do not alter the books.
    private static readonly string[] Harmless = ["Itc", "Voucher", "Number", "SelfInvoice", "GstStatus", "RefundNumber", "ConvertedTo", "BankAccountId", "QrAmount", "Attachment", "RefundedOn", "Paid", "PaidOn", "Mode", "Tds", "ExpenseId", "Unpaid", "PaidLater", "Irn", "AckNo", "AckDate", "SignedQr"];

    /// <summary>Refuses a save that would alter anything dated in the locked period.</summary>
    public static void CheckLock(DateTime? lockedUpTo, string before, IEnumerable<AuditEntry> changes, string after)
    {
        if (lockedUpTo is not { } locked || changes.Any(c => c.Record == "Practice" && c.Detail.StartsWith("Basis")) == false && !changes.Any(c => Dated.ContainsKey(c.Record))) return;
        var was = JsonNode.Parse(before)!.AsObject();
        var now = JsonNode.Parse(after)!.AsObject();
        static JsonObject? Find(JsonObject root, string list, string id) =>
            (root[list] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(o => (string?)o["Id"] == id);
        bool In(JsonObject? item, string field) => item?[field] is JsonValue v && DateTime.TryParse(v.ToString(), out var d) && d.Date <= locked.Date;

        foreach (var change in changes.Where(c => Dated.ContainsKey(c.Record)))
        {
            var old = Find(was, change.Record, change.Id);
            var fresh = Find(now, change.Record, change.Id);
            var fields = Dated[change.Record];
            // The bill or first date decides; a payment made later does not reopen it, unless the payment itself is locked.
            var touched = In(old, fields[0]) || In(fresh, fields[0]);
            if (change.Action == "Changed" && old != null && fresh != null)
            {
                var altered = old.Select(p => p.Key).Union(fresh.Select(p => p.Key)).Where(k => !JsonNode.DeepEquals(old[k], fresh[k])).ToList();
                touched = touched && altered.Any(k => !Harmless.Contains(k));
                if (fields.Length > 1 && altered.Any(k => k is "Paid" or "PaidOn" or "Tds") && (old["Paid"]?.GetValue<bool>() == true && In(old, "PaidOn") || fresh["Paid"]?.GetValue<bool>() == true && In(fresh, "PaidOn")))
                    touched = true;
                // Paying a supplier later is allowed, but not on a date inside the locked period.
                if (altered.Contains("PaidLater") && (In(old, "PaidLater") || In(fresh, "PaidLater")))
                    touched = true;
            }
            if (touched)
                throw new PeriodLockedException($"The books are locked up to {locked:dd-MM-yyyy}. Use a later date, or correct it with a credit note or journal entry dated after the lock.");
        }
    }
}
