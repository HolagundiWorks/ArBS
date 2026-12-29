namespace ArBS.Core;

public record FeeCategory(string Name, decimal Percent);

public record Stage(string Key, string Name, decimal CumulativePercent);

/// <summary>
/// Council of Architecture "Scale of Charges" (minimum fee on cost of works) and the
/// stages of payment in "Conditions of Engagement for Comprehensive Architectural Services".
/// Checked against coa.gov.in on 29 Dec 2026.
/// </summary>
public static class Coa
{
    public static readonly FeeCategory[] Categories =
    [
        new("Individual house", 7.5m),
        new("Single block housing, site up to 0.5 ha", 5m),
        new("Housing, site over 0.5 up to 2.5 ha", 3.5m),
        new("Housing, site over 2.5 up to 5 ha", 2.5m),
        new("Housing, site over 5 ha", 2m),
        new("Projects other than housing", 5m),
        new("Repetition in same campus (excl. site development)", 2.5m),
        new("Repetition at a different site", 3.5m),
        new("Site development", 2.5m),
        new("Conservation, retrofitting, additions and alterations", 7.5m),
        new("Interior architecture, graphics and signage", 7.5m),
        new("Landscape architecture", 7.5m),
    ];

    public const string RetainerKey = "R";
    public const decimal RetainerMinimum = 20_000m;
    public const decimal RetainerPercent = 5m;

    public static readonly Stage[] Stages =
    [
        new(RetainerKey, "Retainer on appointment", 0),
        new("1", "Stage 1: Concept design and rough estimate", 10),
        new("2", "Stage 2: Preliminary design and estimate", 20),
        new("3a", "Stage 3a: Drawings for client / statutory approval", 30),
        new("3b", "Stage 3b: Approval needed to start construction", 35),
        new("4", "Stage 4: Working drawings and tender documents", 45),
        new("5", "Stage 5: Tender analysis and advice", 55),
        new("6a", "Stage 6a: Drawings for commencement of work", 65),
        new("6b-20", "Stage 6b: 20% of work done", 70),
        new("6b-40", "Stage 6b: 40% of work done", 75),
        new("6b-60", "Stage 6b: 60% of work done", 80),
        new("6b-80", "Stage 6b: 80% of work done", 85),
        new("6b-VC", "Stage 6b: Virtual completion", 90),
        new("7", "Stage 7: Completion drawings and certificate", 100),
    ];

    /// <summary>The stages a project is billed by: its own schedule if it has one, else the COA stages.</summary>
    public static IReadOnlyList<Stage> StagesFor(Project project)
    {
        if (project.Schedule.Count == 0) return Stages;
        var fee = project.TotalFee;
        decimal toDate = 0;
        return project.Schedule.Select(m =>
        {
            toDate += m.IsPercent ? fee * m.Value / 100m : m.Value;
            return new Stage(m.Key, m.Name, fee == 0 ? 0 : Math.Round(toDate * 100m / fee, 8));
        }).ToList();
    }

    public static decimal Retainer(decimal totalFee) =>
        Math.Min(totalFee, Math.Max(RetainerMinimum, Money.Round(totalFee * RetainerPercent / 100m)));

    /// <summary>Fee already billed on the project through stage lines of live invoices.</summary>
    public static decimal Billed(Database db, string projectId, bool includeRetainer) =>
        db.Invoices
            .Where(i => i.ProjectId == projectId && i.Status == InvoiceStatus.Issued)
            .SelectMany(i => i.Lines)
            .Where(l => l.StageKey != null && (includeRetainer || l.StageKey != RetainerKey))
            .Sum(l => l.Amount);

    /// <summary>
    /// Fee payable now for a stage: the cumulative share to date less what was already billed.
    /// The retainer is set off at the last stage, as the Conditions of Engagement provide.
    /// </summary>
    public static decimal Due(Database db, Project project, Stage stage)
    {
        var fee = project.TotalFee;
        if (stage.Key == RetainerKey)
            return IsBilled(db, project.Id, RetainerKey) ? 0 : Retainer(fee);
        // In an own schedule an advance is just another instalment, so everything billed counts.
        var last = project.Schedule.Count > 0 || stage.CumulativePercent >= 100;
        var due = Money.Round(fee * stage.CumulativePercent / 100m) - Billed(db, project.Id, includeRetainer: last);
        return Math.Max(0, due);
    }

    public static bool IsBilled(Database db, string projectId, string stageKey) =>
        db.Invoices.Any(i => i.ProjectId == projectId && i.Status == InvoiceStatus.Issued
                             && i.Lines.Any(l => l.StageKey == stageKey));
}

/// <summary>The own schedule is typed one instalment to a line: "Name = 25%" or "Name = 50000".</summary>
public static class Schedule
{
    public static string Text(IEnumerable<Milestone> list) =>
        string.Join("\n", list.Select(m => $"{m.Name} = {m.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}{(m.IsPercent ? "%" : "")}"));

    /// <summary>Instalments keep their key when the name is unchanged, so that billed ones stay billed.</summary>
    public static (List<Milestone> List, string? Error) Parse(string text, decimal fee, bool lumpSum, IReadOnlyList<Milestone> existing)
    {
        var list = new List<Milestone>();
        var spare = existing.ToList();
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var at = line.LastIndexOf('=');
            var name = at < 0 ? "" : line[..at].Trim();
            var value = at < 0 ? "" : line[(at + 1)..].Trim();
            var percent = value.EndsWith('%');
            if (name.Length == 0 || !decimal.TryParse(value.TrimEnd('%').Replace(",", "").Replace("₹", "").Trim(),
                    System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) || v <= 0)
                return (list, $"Write each instalment as Name = 25% or Name = 50000. Check: {line}");
            if (!percent && !lumpSum) return (list, "Amounts in rupees need a lump sum fee. Use % with a percentage fee.");
            var old = spare.FirstOrDefault(m => m.Name == name);
            var milestone = new Milestone { Name = name, Value = v, IsPercent = percent };
            if (old != null) { milestone.Key = old.Key; spare.Remove(old); }
            list.Add(milestone);
        }
        if (list.Count == 0) return (list, "Enter at least one instalment.");
        var total = list.Sum(m => m.IsPercent ? fee * m.Value / 100m : m.Value);
        if (Math.Abs(total - fee) >= 1)
            return (list, $"The instalments come to {Money.Rs(Money.Round(total))} but the fee is {Money.Rs(fee)}.");
        return (list, null);
    }
}
