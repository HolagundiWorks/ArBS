using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// TDS receivable against 26AS, and the GST rules page.
public partial class MainWindow
{
    private int _tdsYear = Billing.FinancialYear(DateTime.Today);

    private UIElement TdsPage()
    {
        Heading.Text = $"TDS receivable, {Billing.FyLabel(_tdsYear)}";
        return new ListView<TdsParty>(
            ["Party", "PAN", "TAN", "Nature", ">Q1 (₹)", ">Q2 (₹)", ">Q3 (₹)", ">Q4 (₹)", ">TDS in books (₹)", ">In 26AS (₹)", ">Difference (₹)", "Status"],
            () => TdsReport.Parties(Db, _tdsYear),
            p => [p.Name, p.Pan, p.Tan, p.Nature, Money.Format(p.Q1), Money.Format(p.Q2), Money.Format(p.Q3), Money.Format(p.Q4),
                Money.Format(p.Books), p.Statement is { } s ? Money.Format(s) : "", p.Difference is { } d ? Money.Format(d) : "", p.Status])
        .ButtonOn("Enter 26AS amount", EnterStatement)
        .Button("Print report", () => Printing.Preview("TDS receivable " + Billing.FyLabel(_tdsYear), TdsReport.Report(Db, _tdsYear)))
        .Button("Previous year", () => ChangeYear(-1))
        .Button("Next year", () => ChangeYear(1))
        .Button("Export CSV", () => ExportCsv("tds-" + Billing.FyLabel(_tdsYear),
            new[] { new[] { "Party", "PAN", "TAN", "Date", "Bill or source", "Nature", "Value", "TDS" } }
                .Concat(TdsReport.Entries(Db, _tdsYear).Select(e =>
                {
                    var p = TdsReport.Parties(Db, _tdsYear).First(x => x.PartyKey == e.PartyKey);
                    return new[] { p.Name, p.Pan, p.Tan, Day(e.Date), e.Reference, e.Nature, e.Value.ToString("0.00"), e.Tds.ToString("0.00") };
                }))))
        .OnOpen(EnterStatement);
    }

    private void ChangeYear(int by)
    {
        _tdsYear += by;
        Reload();
    }

    public Form StatementForm(TdsParty p)
    {
        var f = new Form("26AS amount: " + p.Name, 520);
        f.Note($"Financial year {Billing.FyLabel(_tdsYear)}. TDS in your books: {Money.Rs(p.Books)}.\nEnter the total tax deducted that Form 26AS (Form 168 from 2026-27) shows for this party. Leave blank to mark it not checked.");
        var amount = f.Text("TDS in 26AS (₹)", p.Statement?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "");
        f.Apply = () =>
        {
            decimal? value = null;
            if (amount.Text.Trim().Length > 0 && (value = Form.Parse(amount.Text)) is null) return "Enter a number.";
            TdsReport.SetStatement(Db, p.PartyKey, _tdsYear, value);
            return null;
        };
        return f;
    }

    private void EnterStatement(TdsParty p)
    {
        if (StatementForm(p).ShowDialog() == true) Save();
    }

    private UIElement GstRulesPage()
    {
        var document = Printing.Render(GstRules.Summary(Db, DateTime.Today));
        document.PagePadding = new Thickness(0, 4, 16, 4);
        return new FlowDocumentScrollViewer { Document = document, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
