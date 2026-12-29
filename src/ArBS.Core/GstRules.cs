using System.Text;

namespace ArBS.Core;

/// <summary>GST rules as they bear on an architect practising as a sole proprietor.</summary>
public static class GstRules
{
    /// <summary>Services have a ₹10 lakh registration limit only in Manipur, Mizoram, Nagaland and Tripura.</summary>
    public static decimal RegistrationLimit(string stateCode) =>
        stateCode is "13" or "14" or "15" or "16" ? 10_00_000m : 20_00_000m;

    public const decimal CompositionLimit = 50_00_000m;

    public static string Summary(Database db, DateTime today)
    {
        db = Printable.Of(db);
        var p = db.Practice;
        var fy = Billing.FinancialYear(today);
        var sb = new StringBuilder();
        sb.AppendLine("# GST rules for your practice");
        sb.AppendLine($"^ {(p.GstMode switch { GstMode.Regular => "Regular taxpayer", GstMode.Composition => "Composition scheme", _ => "Not registered" })} · {States.Name(p.StateCode)} · checked 29-12-2026");
        sb.AppendLine($"Turnover this year {Money.Rs(Reports.Turnover(db, fy))}; last year {Money.Rs(Reports.Turnover(db, fy - 1))} (as entered in ArBS).");

        void Head(string title, params string[] points)
        {
            sb.AppendLine("## " + title);
            foreach (var point in points) sb.AppendLine("• " + point);
        }

        Head("When registration is needed",
            $"Above {Money.Rs(RegistrationLimit(p.StateCode))} aggregate turnover in a year, counted across your PAN: fees, rent, commission and exempt income.",
            "Also if you have to pay GST under reverse charge, whatever the turnover.");

        if (p.GstMode == GstMode.Composition)
            Head("Composition scheme for services, section 10(2A)",
                "6% of turnover (3% CGST and 3% SGST), paid by you. Architects are not excluded as a profession.",
                "Only if last year's aggregate turnover was up to ₹50 lakh. The option lapses on the day this year's passes ₹50 lakh.",
                "No inter-state supply. A project or let property in another State rules the scheme out.",
                "Collect no tax from clients, take no input credit, and issue a Bill of Supply with the line \"composition taxable person, not eligible to collect tax on supplies\".",
                "Show \"composition taxable person\" on your signboard and notices at the place of business.",
                "Reverse charge on what you buy is payable at the normal rate, in addition.",
                "CMP-08 each quarter, by 18 April, July, October and January. GSTR-4 for the year by 30 June. Opt in with CMP-02 before the year starts.");
        else if (p.GstMode == GstMode.Regular)
            Head("Regular GST",
                "Architectural services, SAC 998321, at 18%.",
                "Place of supply is where the property is (IGST Act section 12(3)): another State means IGST.",
                "Invoice within 30 days of the service, numbered in one series of up to 16 characters each year, original for the client and duplicate for you.",
                "GST is due on an advance when it is received. Raise the invoice then; a proforma does not postpone it.",
                "Once an invoice is reported in GSTR-1, correct it with a credit note, not by cancelling. Use Credit note or Debit note on the invoice.",
                "Money received before billing is entered under Advances, which issues the receipt voucher and counts the tax.",
                "Purchases on reverse charge are marked on the expense, which issues the self-invoice.",
                "GSTR-1 by the 11th and GSTR-3B by the 20th of the next month. Up to ₹5 crore you may file quarterly (QRMP), paying monthly.",
                "Input credit only on purchases used for taxable supplies; exempt rent or interest calls for a proportionate reversal.");
        else
            Head("While unregistered",
                "Charge no GST and show no GSTIN. Use a plain invoice on your letterhead.",
                "Watch the limit above; apply within 30 days of crossing it.",
                "Composition is open once registered if turnover stays within ₹50 lakh.");

        Head("Rent and other income",
            "A house let for residence is exempt, except to a registered person, who pays under reverse charge.",
            "Commercial property let by an unregistered owner to a registered tenant is under reverse charge; a composition tenant is excluded.",
            "Interest on deposits and loans is exempt. It counts towards registration turnover but not towards the composition limit.");

        sb.AppendLine();
        sb.AppendLine("This is a working summary, not advice. Confirm with your accountant before filing; rules change by notification.");
        return sb.ToString();
    }
}
