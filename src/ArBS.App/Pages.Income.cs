using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// Rent, commission, interest and other income.
public partial class MainWindow
{
    private const string OtherRate = "Other rate";

    private static string[] TdsChoices(string first) =>
        [first, "No TDS", .. Tds.Rates.Where(r => r > 0).Select(r => $"{r:0.##}%"), OtherRate];

    /// <summary>The chosen rate, or null for the first entry of the list.</summary>
    private static decimal? TdsPercent(ComboBox rate, TextBox other) => Form.Picked<string>(rate) switch
    {
        "No TDS" => 0m,
        OtherRate => Form.Parse(other.Text) is { } v and < 100 ? v : 0m,
        { } s when s.EndsWith('%') => decimal.Parse(s.TrimEnd('%'), CultureInfo.InvariantCulture),
        _ => null,
    };

    private static readonly string[] Treatments =
        ["Automatic", "Forward charge: I charge GST", "Reverse charge: payer pays GST", "Exempt"];

    private UIElement SourcesPage() => new ListView<IncomeSource>(
            ["Source", "Type", "Tenant / payer", "SAC", ">Usual amount (₹)", "GST", ">TDS %", "Bill raised"],
            () => Db.Sources.OrderBy(s => s.Kind).ThenBy(s => s.Name),
            s => [s.Name, Income.Name(s.Kind), ClientName(s.ClientId), s.Sac, Money.Format(s.Amount),
                Income.SupplyName(Income.SupplyOf(Db, s)), s.TdsPercent.ToString("0.##"), s.RaiseBill ? "Yes" : "No"])
        .Button("New source", () => EditSource(null))
        .ButtonOn("Edit", s => EditSource(s))
        .ButtonOn("Raise bill", RaiseIncomeBill)
        .ButtonOn("Record without bill", s => { if (IncomeForm(s, null).ShowDialog() == true) Save(); })
        .ButtonOn("Delete", s =>
        {
            if (Db.Incomes.Any(e => e.SourceId == s.Id) || Db.Invoices.Any(i => i.IncomeSourceId == s.Id))
            {
                Tell("This source has income entered against it, so it cannot be deleted.");
                return;
            }
            if (!Confirm($"Delete {s.Name}?")) return;
            Db.Sources.Remove(s);
            Save();
        })
        .OnOpen(s => EditSource(s));

    public Form SourceForm(IncomeSource? existing)
    {
        var s = existing ?? new IncomeSource
        {
            StateCode = Db.Practice.StateCode, Sac = Income.DefaultSac(IncomeKind.ResidentialRent),
            TdsPercent = Income.DefaultTds(IncomeKind.ResidentialRent),
        };
        var f = new Form(existing is null ? "New source of income" : "Edit source of income", 620);
        var kind = f.Pick("Type", Income.KindNames, Income.Name(s.Kind));
        var name = f.Text("Name (property or payer)", s.Name);
        var none = new Client { Id = "", Name = "(none)" };
        var client = f.Choice("Tenant / payer", Db.Clients.OrderBy(c => c.Name).Prepend(none), Db.Client(s.ClientId) ?? none, c => c.Name);
        f.Note("Add the tenant on the Clients page first, with GSTIN if registered. It decides reverse charge.");
        var address = f.Text("Property address", s.Address, 2);
        var state = f.State("State", s.StateCode);
        var sac = f.Text("SAC code", s.Sac);
        var amount = f.Number("Usual amount (₹)", s.Amount);
        var treatment = f.Pick("GST", Treatments, Treatments[(int)s.Treatment]);
        f.Note("Automatic: house rent is exempt, or reverse charge if the tenant has a GSTIN; commercial rent is taxable, or reverse charge if you are unregistered and the tenant is registered; interest is exempt. A composition tenant is not liable on commercial rent, so choose by hand then.");
        var tds = f.Text("Usual TDS %", s.TdsPercent.ToString("0.##"));
        var bill = f.Check("I raise a bill", s.RaiseBill);
        kind.SelectionChanged += (_, _) =>
        {
            var k = (IncomeKind)Array.IndexOf(Income.KindNames, Form.Picked<string>(kind));
            sac.Text = Income.DefaultSac(k);
            tds.Text = Income.DefaultTds(k).ToString("0.##");
        };
        f.Apply = () =>
        {
            if (name.Text.Trim().Length == 0) return "Enter a name.";
            if (amount() is not { } a || Form.Parse(tds.Text) is not { } rate || rate >= 100) return "Amount and TDS % must be numbers.";
            var payer = Form.Picked<Client>(client)?.Id ?? "";
            if (bill.IsChecked == true && payer.Length == 0) return "Choose the tenant or payer to raise bills.";
            s.Kind = (IncomeKind)Array.IndexOf(Income.KindNames, Form.Picked<string>(kind));
            (s.Name, s.ClientId, s.Address) = (name.Text.Trim(), payer, address.Text.Trim());
            (s.StateCode, s.Sac, s.Amount, s.TdsPercent) = (Form.Picked<string>(state) ?? s.StateCode, sac.Text.Trim(), a, rate);
            s.Treatment = (GstTreatment)Math.Max(0, Array.IndexOf(Treatments, Form.Picked<string>(treatment)));
            s.RaiseBill = bill.IsChecked == true;
            if (existing is null) Db.Sources.Add(s);
            return null;
        };
        return f;
    }

    private void EditSource(IncomeSource? s)
    {
        if (SourceForm(s).ShowDialog() == true) Save();
    }

    public (Form, Func<Invoice?>) IncomeBillForm(IncomeSource s)
    {
        var f = new Form("Raise bill: " + s.Name, 620);
        f.Ok.Content = "Issue bill";
        f.Note($"{Income.Name(s.Kind)}, SAC {s.Sac}. GST: {Income.SupplyName(Income.SupplyOf(Db, s)).ToLowerInvariant()}."
               + (s.RaiseBill ? "" : " This source is marked as not normally billed."));
        var date = f.Date("Date", DateTime.Today);
        var amount = f.Number("Amount before GST (₹)", s.Amount);
        var description = f.Text("Description", $"{Income.Name(s.Kind)}, {s.Name}, for {DateTime.Today.ToString("MMMM yyyy", Money.India)}", 2);
        date.SelectedDateChanged += (_, _) =>
        {
            if (date.SelectedDate is { } d) description.Text = $"{Income.Name(s.Kind)}, {s.Name}, for {d.ToString("MMMM yyyy", Money.India)}";
        };
        Invoice? made = null;
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } d || amount() is not { } a || a <= 0) return "Enter the date and amount.";
            if (Income.AlreadyEntered(Db, s.Id, d)
                && MessageBox.Show(f, "This source already has a bill or entry in that month. Add another?", "ArBS", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return "Not issued.";
            (var error, made) = Income.Bill(Db, s, d, Money.Round(a), description.Text.Trim());
            return error;
        };
        return (f, () => made);
    }

    private void RaiseIncomeBill(IncomeSource s)
    {
        var (form, made) = IncomeBillForm(s);
        if (form.ShowDialog() == true && Save()) ViewInvoice(made()!);
    }

    public Form IncomeForm(IncomeSource s, IncomeEntry? existing)
    {
        var f = new Form("Income without a bill: " + s.Name, 560);
        var date = f.Date("Date received", existing?.Date ?? DateTime.Today);
        var value = f.Text("Value before TDS (₹)", (existing?.Amount ?? s.Amount).ToString("0.##", CultureInfo.InvariantCulture));
        var usual = existing is null ? s.TdsPercent : 0;
        var tds = f.Text("TDS deducted (₹)", (existing?.Tds ?? Tds.On(s.Amount, usual)).ToString("0.##", CultureInfo.InvariantCulture));
        // A new entry follows the usual rate, so that TDS keeps up with the value typed.
        var usualChoice = $"{s.TdsPercent:0.##}%";
        var rate = f.Pick("Work out TDS at", TdsChoices("As entered"),
            existing is null && TdsChoices("As entered").Contains(usualChoice) ? usualChoice : "As entered");
        var otherRate = f.Text("Other TDS %", "");
        otherRate.IsEnabled = false;
        void Work()
        {
            otherRate.IsEnabled = Form.Picked<string>(rate) == OtherRate;
            if (TdsPercent(rate, otherRate) is { } percent && Form.Parse(value.Text) is { } v)
                tds.Text = Tds.On(v, percent).ToString("0.##", CultureInfo.InvariantCulture);
        }
        rate.SelectionChanged += (_, _) => Work();
        otherRate.TextChanged += (_, _) => Work();
        value.TextChanged += (_, _) => Work();
        var mode = f.Pick("Received by", PayModes, existing?.Mode ?? "Bank transfer");
        var reference = f.Text("Reference", existing?.Reference ?? "");
        f.Apply = () =>
        {
            if (date.SelectedDate is not { } d || Form.Parse(value.Text) is not { } v || v <= 0 || Form.Parse(tds.Text) is not { } t || t > v)
                return "Enter the date, value and TDS. TDS cannot exceed the value.";
            var by = Form.Picked<string>(mode) ?? "";
            if (existing is null && Income.NeedsBill(Db, s))
                return "This income is taxable, so it needs a tax invoice. Use Raise bill instead.";
            if (existing is null) Income.Record(Db, s, d, v, t, by, reference.Text.Trim());
            else (existing.Date, existing.Amount, existing.Tds, existing.Mode, existing.Reference) = (d, v, t, by, reference.Text.Trim());
            return null;
        };
        return f;
    }

    private UIElement IncomePage() => new ListView<IncomeEntry>(
            ["Date", "Source", "Type", ">Value (₹)", ">TDS (₹)", ">TDS %", ">Received (₹)", "GST", "Mode", "Reference"],
            () => Db.Incomes.OrderByDescending(e => e.Date),
            e => [Day(e.Date), Db.Source(e.SourceId)?.Name ?? "", Db.Source(e.SourceId) is { } s ? Income.Name(s.Kind) : "",
                Money.Format(e.Amount), Money.Format(e.Tds), e.Amount == 0 ? "" : Math.Round(e.Tds * 100m / e.Amount, 1).ToString("0.#"),
                Money.Format(e.Net), Income.SupplyName(e.Supply), e.Mode, e.Reference])
        .ButtonOn("Edit", EditIncome)
        .ButtonOn("Delete", e =>
        {
            if (!Confirm($"Delete the income of {Money.Rs(e.Amount)}?")) return;
            Db.Incomes.Remove(e);
            Save();
        })
        .Button("Income statement", () => ShowStatement(Billing.FinancialYear(DateTime.Today)))
        .Button("Previous year", () => ShowStatement(Billing.FinancialYear(DateTime.Today) - 1))
        .Button("Export CSV", () => ExportCsv("income",
            new[] { new[] { "Date", "Head", "Source", "Payer", "SAC", "Bill", "GST treatment", "Value", "GST charged", "GST by payer", "TDS", "Received" } }
                .Concat(Db.Invoices.Select(i => i.Date).Concat(Db.Incomes.Select(e => e.Date))
                    .Select(Billing.FinancialYear).Distinct().OrderBy(y => y)
                    .SelectMany(y => Income.Rows(Db, y))
                    .Select(r => new[]
                    {
                        Day(r.Date), r.Head, r.Source, r.Party, r.Sac, r.Bill, Income.SupplyName(r.Supply), r.Value.ToString("0.00"),
                        r.Gst.ToString("0.00"), r.RcmGst.ToString("0.00"), r.Tds.ToString("0.00"), r.Received.ToString("0.00"),
                    }))))
        .OnOpen(EditIncome);

    private void ShowStatement(int fy) => Printing.Preview("Income statement " + Billing.FyLabel(fy), Income.Statement(Db, fy));

    private void EditIncome(IncomeEntry e)
    {
        if (Db.Source(e.SourceId) is { } s && IncomeForm(s, e).ShowDialog() == true) Save();
    }
}
