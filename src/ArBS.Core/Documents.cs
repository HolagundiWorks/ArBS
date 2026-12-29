using System.Text;

namespace ArBS.Core;

/// <summary>
/// Builds printable text in a small markup the app renders:
/// "# title", "## heading", "@cols 1,4,2" then "| a | b |" rows ("|!" for a bold row),
/// "&gt; " right aligned, "^ " centred, "---" rule, anything else a paragraph.
/// </summary>
public static partial class Documents
{
    public static readonly string[] LetterKinds =
    [
        "Letter of appointment (client to architect)",
        "Acceptance of appointment",
        "Fee proposal",
        "Submission of drawings",
        "Payment reminder",
        "Site visit report",
        "Meeting minutes",
        "General letter",
    ];

    private static string D(DateTime d) => d.ToString("dd MMMM yyyy", Money.India);
    private static string Cell(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
    private static void Row(StringBuilder sb, params string[] cells) =>
        sb.AppendLine("| " + string.Join(" | ", cells.Select(Cell)) + " |");

    /// <summary>The practice's heading on reports.</summary>
    internal static void ReportHead(StringBuilder sb, Practice p) => Letterhead(sb, p);

    /// <summary>GST bills name the supplier in their own table, so they take the artwork, and a header only if one is written.</summary>
    private static void Artwork(StringBuilder sb, Practice p)
    {
        LetterDesign.EveryPage(sb, p);
        if (p.Letterhead == LetterheadStyle.PrePrinted) sb.AppendLine($"@space {p.LetterheadHeightMm}");
        else if (p.Letterhead == LetterheadStyle.Image && p.LetterheadImage.Length > 0) sb.AppendLine($"@image {p.LetterheadHeightMm} {p.LetterheadImage}");
        // Other templates put the logo beside the document's title, unless a header has been written.
        else if (p.Design.Template == Template.Classic || p.Design.HeaderText.Trim().Length > 0) LetterDesign.Header(sb, p, []);
    }

    private static void Letterhead(StringBuilder sb, Practice p, bool correspondence = false)
    {
        LetterDesign.EveryPage(sb, p);
        // Printing on the practice's own stationery, or with an image of it: no typed heading.
        if (p.Letterhead == LetterheadStyle.PrePrinted) { sb.AppendLine($"@space {p.LetterheadHeightMm}"); return; }
        if (p.Letterhead == LetterheadStyle.Image && p.LetterheadImage.Length > 0)
        {
            sb.AppendLine($"@image {p.LetterheadHeightMm} {p.LetterheadImage}");
            return;
        }
        var lines = new List<string> { "# " + (p.Name.Length > 0 ? p.Name : p.Architect) };
        if (p.Architect.Length > 0)
            lines.Add($"^ {p.Architect}, Architect" + (p.CoaNumber.Length > 0 ? $" · COA Reg. No. {p.CoaNumber}" : ""));
        if (p.Address.Length > 0) lines.Add("^ " + p.Address.Replace("\r", "").Replace("\n", ", "));
        var contact = new[] { p.Phone, p.Email, p.Design.Website }.Where(s => s.Length > 0);
        if (contact.Any()) lines.Add("^ " + string.Join(" · ", contact));
        var ids = new List<string>();
        if (p.GstMode != GstMode.Unregistered) ids.Add("GSTIN " + p.Gstin);
        if (p.Pan.Length > 0) ids.Add("PAN " + p.Pan);
        if (ids.Count > 0) lines.Add("^ " + string.Join(" · ", ids));
        LetterDesign.Header(sb, p, lines, correspondence);
    }

    /// <summary>Starting text of a letter. The architect edits it before saving.</summary>
    public static (string Subject, string Body) Draft(Database db, string kind, Client c, Project? prj)
    {
        var p = db.Practice;
        var title = prj?.Title ?? "[project]";
        var site = prj?.SiteAddress is { Length: > 0 } s ? s.Replace("\r", "").Replace("\n", ", ") : "[site address]";
        var fee = prj is null ? "[fee]" : Money.Rs(prj.TotalFee);
        var basis = prj is null ? "[basis]"
            : prj.LumpSumFee > 0 ? "a lump sum"
            : $"{prj.FeePercent:0.##}% of the cost of works, now estimated at {Money.Rs(prj.CostOfWorks)}";
        var tax = p.GstMode == GstMode.Regular ? $" GST at {p.GstRate:0.##}% is payable in addition." : "";
        var due = db.Invoices.Where(i => i.ClientId == c.Id && (prj is null || i.ProjectId == prj.Id))
            .Select(i => (Inv: i, Due: Billing.Outstanding(db, i))).Where(x => x.Due > 0).ToList();

        return kind switch
        {
            "Letter of appointment (client to architect)" => ($"Appointment as Architect for {title}",
                $"To: Ar. {p.Architect}\n\nI/We hereby appoint you as Architect for comprehensive architectural services for {title} at {site}.\n\nYour professional fee will be {fee}, being {basis}, with documentation and communication charges, reimbursable expenses and applicable taxes in addition. The services and payments will follow the Council of Architecture's Conditions of Engagement and Scale of Charges, as set out in the agreement between us.\n\nKindly confirm your acceptance.\n\nSignature of client: ____________________\nName: {c.Name}"),
            "Acceptance of appointment" => ($"Acceptance of appointment for {title}",
                $"Dear Sir/Madam,\n\nThank you for appointing me as Architect for {title} at {site}. I am pleased to accept the assignment.\n\nMy professional fee is {fee}, being {basis}.{tax} Please release the retainer of {(prj is null ? "[retainer]" : Money.Rs(Coa.Retainer(prj.TotalFee)))} so that work can begin.\n\nTo start the design, please send the ownership documents, site survey, soil report if available, and your requirements."),
            "Fee proposal" => ($"Fee proposal for {title}",
                $"Dear Sir/Madam,\n\nThank you for your enquiry about {title} at {site}. I propose to provide comprehensive architectural services from concept design to completion.\n\nProfessional fee: {fee}, being {basis}.\nDocumentation and communication charges: {prj?.DocumentationPercent ?? 10:0.##}% of the fee.\nReimbursable expenses: travel, boarding and lodging for outstation visits, and presentation models or views asked for separately, at actuals.{tax}\n\n{Terms(prj)} This proposal is open for 30 days."),
            "Submission of drawings" => ($"Submission of drawings: {title}",
                "Dear Sir/Madam,\n\nPlease find enclosed the following drawings for your review and approval:\n\n1. \n2. \n\nKindly send your comments or approval within 7 days so that the next stage can proceed."),
            "Payment reminder" => ($"Payment reminder: {title}",
                "Dear Sir/Madam,\n\nThe following invoices are awaiting payment:\n\n"
                + (due.Count == 0 ? "[no unpaid invoices found]" : string.Join("\n",
                    due.Select(x => $"{x.Inv.Number} dated {x.Inv.Date:dd-MM-yyyy}: {Money.Rs(x.Due)}")))
                + $"\n\nTotal due: {Money.Rs(due.Sum(x => x.Due))}\n\nPlease arrange payment at the earliest. If it has already been made, please share the reference."),
            "Site visit report" => ($"Site visit report: {title}",
                $"Date of visit: {D(DateTime.Today)}\nSite: {site}\nPresent: \n\nProgress observed:\n\nInstructions to contractor:\n\nDecisions needed from client:"),
            "Meeting minutes" => ($"Minutes of meeting: {title}",
                $"Date: {D(DateTime.Today)}\nPresent: \n\nPoints discussed:\n1. \n\nDecisions:\n1. \n\nActions, owner and date:\n1. "),
            _ => ($"Regarding {title}", "Dear Sir/Madam,\n\n"),
        };
    }

    private static string Terms(Project? prj) => prj is { Schedule.Count: > 0 }
        ? "The fee is payable as follows:\n" + string.Concat(prj.Schedule.Select(m => $"{m.Name}: {(m.IsPercent ? $"{m.Value:0.##}%" : Money.Rs(m.Value))}\n"))
        : "The fee is payable in stages as laid down by the Council of Architecture.";

    /// <summary>The payment schedule with the invoices raised against each instalment.</summary>
    public static string PaymentSchedule(Database db, Project prj)
    {
        db = Printable.Of(db);
        prj = Printable.Of(prj);
        var fee = prj.TotalFee;
        var sb = new StringBuilder();
        Letterhead(sb, db.Practice);
        sb.AppendLine("## Payment schedule: " + Cell(prj.Title));
        sb.AppendLine("Client: " + (db.Client(prj.ClientId)?.Name ?? ""));
        sb.AppendLine($"Fee: {Money.Rs(fee)} ({(prj.LumpSumFee > 0 ? "lump sum" : $"{prj.FeePercent:0.##}% of cost of works")}), before charges and tax.");
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 6,3,4,2");
        sb.AppendLine("|! Instalment | Fee (₹) | Invoice raised | Status |");
        decimal before = 0;
        foreach (var s in Coa.StagesFor(prj))
        {
            var share = s.Key == Coa.RetainerKey ? Coa.Retainer(fee) : Money.Round(fee * s.CumulativePercent / 100m) - before;
            if (s.Key != Coa.RetainerKey) before = Money.Round(fee * s.CumulativePercent / 100m);
            var raised = db.Invoices.FirstOrDefault(i => i.ProjectId == prj.Id && i.Status == InvoiceStatus.Issued && i.Lines.Any(l => l.StageKey == s.Key));
            var due = Coa.Due(db, prj, s);
            if (raised is null)
                // Part of an instalment may already be covered by what was billed before.
                Row(sb, s.Name, Money.Format(due > 0 ? Math.Min(share, due) : share), "-", due > 0 ? "To be raised" : "Covered");
            else
                Row(sb, s.Name, Money.Format(raised.Lines.Where(l => l.StageKey == s.Key).Sum(l => l.Amount)),
                    $"{raised.Number}, {raised.Date:dd-MM-yyyy}", Billing.Outstanding(db, raised) <= 0 ? "Paid" : "Unpaid");
        }
        var keys = Coa.StagesFor(prj).Select(s => s.Key).ToHashSet();
        foreach (var inv in db.Invoices.Where(i => i.ProjectId == prj.Id && i.Status == InvoiceStatus.Issued))
            foreach (var l in inv.Lines.Where(l => l.StageKey != null && !keys.Contains(l.StageKey)))
                Row(sb, "Invoiced under an earlier schedule", Money.Format(l.Amount), $"{inv.Number}, {inv.Date:dd-MM-yyyy}",
                    Billing.Outstanding(db, inv) <= 0 ? "Paid" : "Unpaid");
        sb.AppendLine();
        var billed = Coa.Billed(db, prj.Id, true);
        sb.AppendLine($"Fee invoiced: {Money.Rs(billed)}. Fee yet to be invoiced: {Money.Rs(Math.Max(0, fee - billed))}.");
        return sb.ToString();
    }

    public static string Letter(Database db, Letter l)
    {
        db = Printable.Of(db);
        l = Printable.Of(l);
        var p = db.Practice;
        var c = db.Client(l.ClientId) ?? new Client();
        var fromClient = l.Kind == LetterKinds[0];
        var sb = new StringBuilder();
        if (fromClient)
        {
            sb.AppendLine("From: " + c.Name);
            sb.AppendLine(Plain(c.Address));
        }
        else Letterhead(sb, p, correspondence: true);
        sb.AppendLine("> Date: " + D(l.Date));
        if (!fromClient)
        {
            sb.AppendLine("To: " + c.Name);
            sb.AppendLine(Plain(c.Address));
        }
        sb.AppendLine();
        sb.AppendLine("## Subject: " + l.Subject.Replace("\n", " "));
        sb.AppendLine(l.Body);
        if (!fromClient)
        {
            sb.AppendLine();
            sb.AppendLine("Yours faithfully,");
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine($"{p.Architect}, Architect");
        }
        return sb.ToString();
    }

    public static string Agreement(Database db, Project prj, DateTime date)
    {
        db = Printable.Of(db);
        prj = Printable.Of(prj);
        var p = db.Practice;
        var c = db.Client(prj.ClientId) ?? new Client();
        var fee = prj.TotalFee;
        var sb = new StringBuilder();
        Letterhead(sb, p, correspondence: true);
        sb.AppendLine("## AGREEMENT FOR ARCHITECTURAL SERVICES");
        sb.AppendLine($"This agreement is made on {D(date)} between {c.Name}, {c.Address.Replace("\r", "").Replace("\n", ", ")} (the Client) and {p.Architect}, Architect, COA Registration No. {p.CoaNumber}, practising as sole proprietor of {p.Name} (the Architect).");
        sb.AppendLine($"The Client appoints the Architect for the project \"{prj.Title}\" at {prj.SiteAddress.Replace("\r", "").Replace("\n", ", ")}. Category: {prj.Category}.");
        sb.AppendLine("This agreement follows the Council of Architecture's Conditions of Engagement and Scale of Charges.");

        sb.AppendLine("## 1. Scope of work");
        sb.AppendLine("Comprehensive architectural services: taking the Client's brief, site evaluation, concept and preliminary design, estimates, drawings for statutory approval, working drawings, specifications and schedule of quantities, tender documents and advice, periodic site inspection, and completion drawings. Day-to-day site supervision and measurement of work are not included; the Client appoints a construction manager for these.");

        sb.AppendLine("## 2. Professional fee");
        sb.AppendLine(prj.LumpSumFee > 0
            ? $"A lump sum of {Money.Rs(fee)} ({Money.InWords(fee)})."
            : $"{prj.FeePercent:0.##}% of the cost of works, excluding land. On the present estimate of {Money.Rs(prj.CostOfWorks)} the fee is {Money.Rs(fee)} ({Money.InWords(fee)}). The fee is revised with the preliminary estimate, the accepted tender cost and the actual cost at completion.");
        if (p.GstMode == GstMode.Regular) sb.AppendLine($"GST at {p.GstRate:0.##}%, and any change in it, is payable by the Client in addition.");
        else if (p.GstMode == GstMode.Composition) sb.AppendLine("The Architect is a composition taxable person under GST and will not charge tax on the fee.");
        else sb.AppendLine("The Architect is not registered under GST. If registration becomes compulsory, GST is payable by the Client in addition from that date.");

        sb.AppendLine("## 3. Stages of payment");
        sb.AppendLine("@cols 7,2,3");
        sb.AppendLine("|! Stage | Cumulative | Fee to date (₹) |");
        if (prj.Schedule.Count == 0)
            Row(sb, "Retainer on appointment (set off at the last stage)", "-", Money.Format(Coa.Retainer(fee)));
        foreach (var s in Coa.StagesFor(prj).Where(s => s.Key != Coa.RetainerKey))
            Row(sb, s.Name, $"{s.CumulativePercent:0.##}%", Money.Format(Money.Round(fee * s.CumulativePercent / 100m)));
        sb.AppendLine();
        sb.AppendLine("Each stage payment is the fee to date less the amounts already paid. Bills are payable within one month. On-account payments may be agreed.");

        sb.AppendLine("## 4. Documentation charges and reimbursable expenses");
        sb.AppendLine($"Documentation and communication charges of {prj.DocumentationPercent:0.##}% of the professional fee are payable at all stages. Travel, boarding, lodging and local transport for site visits, and models or presentation material asked for separately, are reimbursed at actual cost.");

        sb.AppendLine("## 5. Client's responsibilities");
        sb.AppendLine("Give the requirements; the ownership or lease documents; a site plan with boundaries, levels and services, with survey and soil investigation at the Client's cost; pay statutory fees and deposits; make no change to the design without the Architect's consent; honour bills on time; and appoint a construction manager on the Architect's advice.");

        sb.AppendLine("## 6. Architect's responsibilities");
        sb.AppendLine("Exercise reasonable skill, care and diligence; keep the Client informed of progress; appoint and coordinate specialist consultants in consultation with the Client, who remain responsible for their own design; and supply up to six sets of drawings free of cost.");

        sb.AppendLine("## 7. Changes and curtailment");
        sb.AppendLine("Revisions asked for after approval are additional services, charged at 50% of the fee for the stage concerned. If services are curtailed beyond Stage 2, the Client pays at least 20% of the fee for the remaining stages.");

        sb.AppendLine("## 8. Time schedule, indemnity and copyright");
        sb.AppendLine("The time schedule is agreed in writing at the start and is extended for delays outside the Architect's control. The Client indemnifies the Architect against claims arising from use of the drawings other than for this project or from changes made without consent. Copyright in the design and drawings remains with the Architect; they shall not be used for another project except as allowed for repetition in the Scale of Charges.");

        sb.AppendLine("## 9. Termination");
        sb.AppendLine("Either party may terminate by giving not less than 30 days' written notice if the other fails substantially to perform. Unless the termination is due to the Architect, the Architect is paid for the services performed and the charges due under this agreement.");

        sb.AppendLine("## 10. Disputes");
        sb.AppendLine("The Council of Architecture's interpretation of the Conditions of Engagement is final. Any dispute is referred to arbitration through the Council of Architecture under the Arbitration and Conciliation Act, 1996.");

        sb.AppendLine();
        sb.AppendLine("Signed by both parties:");
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine("@cols 1,1");
        Row(sb, "____________________", "____________________");
        Row(sb, "Client: " + c.Name, "Architect: " + p.Architect);
        sb.AppendLine();
        sb.AppendLine("@cols 1,1");
        Row(sb, "Witness 1: ______________", "Witness 2: ______________");
        return sb.ToString();
    }
}
