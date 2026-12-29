using System.Text;
using System.Text.RegularExpressions;

namespace ArBS.Core;

public enum Place { Left, Centre, Right }
public enum WatermarkKind { None, Text, Picture }
public enum Template { Classic, Modern, Studio, SideBand }

/// <summary>How the practice's letterhead looks: header, footer and watermark.</summary>
public class LetterDesign
{
    public Template Template { get; set; } = Template.Modern;
    public string Website { get; set; } = "";
    public bool ShowLogo { get; set; } = true;
    public Place LogoPlace { get; set; } = Place.Centre;
    public int LogoHeightMm { get; set; } = 18;
    /// <summary>Lines of the header, the first one large. Blank: made from the practice's details.</summary>
    public string HeaderText { get; set; } = "";
    public Place HeaderAlign { get; set; } = Place.Centre;
    public bool HeaderRule { get; set; } = true;
    /// <summary>The company's accent colour, as #RRGGBB: documents and the app take it.</summary>
    public string Accent { get; set; } = "#FF7631";

    public string FooterText { get; set; } = "";
    public Place FooterAlign { get; set; } = Place.Centre;
    public bool FooterRule { get; set; } = true;
    public bool PageNumbers { get; set; } = true;

    public WatermarkKind Watermark { get; set; }
    public string WatermarkText { get; set; } = "";
    public string WatermarkImage { get; set; } = "";
    /// <summary>How strong the watermark is, in percent.</summary>
    public int WatermarkStrength { get; set; } = 8;

    public static bool IsColour(string s) => Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$");

    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    /// <summary>What goes on every page: footer, page numbers and watermark.</summary>
    internal static void EveryPage(StringBuilder sb, Practice p)
    {
        var d = p.Design;
        var accent = IsColour(d.Accent) ? d.Accent : "#FF7631";
        sb.AppendLine("@colour " + accent);
        if (d.PageNumbers) sb.AppendLine("@pagenumbers");
        if (d.Template != Template.Classic) sb.AppendLine("@template " + d.Template.ToString().ToLowerInvariant());
        // Pre-printed paper carries its own footer and artwork.
        var printed = p.Letterhead == LetterheadStyle.PrePrinted;
        if (printed) return;
        sb.AppendLine($"@footstyle {d.FooterAlign} {(d.FooterRule ? "rule" : "plain")} {accent}");
        foreach (var line in Lines(d.FooterText).Take(5)) sb.AppendLine("@foot " + line);
        // The studio footer sets out the contacts in labelled columns, unless lines are written for it.
        if (d.Template == Template.Studio && !Lines(d.FooterText).Any())
            foreach (var (label, value) in new[] { ("Phone", p.Phone), ("Email", p.Email), ("Address", string.Join(", ", Lines(p.Address))), ("Website", d.Website) })
                if (value.Trim().Length > 0) sb.AppendLine($"@footcol {label}|{value.Trim().Replace("|", "/")}");
        if (d.Watermark == WatermarkKind.Text && d.WatermarkText.Trim().Length > 0)
            sb.AppendLine($"@watermark text {d.WatermarkStrength} {string.Join(" ", Lines(d.WatermarkText))}");
        else if (d.Watermark == WatermarkKind.Picture && d.WatermarkImage.Length > 0)
            sb.AppendLine($"@watermark picture {d.WatermarkStrength} {d.WatermarkImage}");
    }

    /// <summary>The logo and the header lines.</summary>
    internal static void Header(StringBuilder sb, Practice p, IEnumerable<string> automatic, bool correspondence = false)
    {
        var d = p.Design;
        var own = Lines(d.HeaderText).Take(8).Select((l, i) => (i == 0 ? "# " : "^ ") + l).ToList();
        var text = own.Count > 0 ? own : automatic.ToList();
        var logo = d.ShowLogo && p.LogoImage.Length > 0;
        var height = Math.Clamp(d.LogoHeightMm, 8, 60);
        if (d.Template == Template.SideBand && correspondence && text.Count > 0)
        {
            // Drawn down the side of every page, so nothing goes in the text.
            if (logo) sb.AppendLine("@bandlogo " + p.LogoImage);
            foreach (var line in text) sb.AppendLine("@band " + line[2..]);
            return;
        }
        if (d.Template == Template.Studio && text.Count > 0)
        {
            // Logo and name on the left, the details small on the right, one rule under both.
            sb.AppendLine("@split");
            sb.AppendLine("@align Left");
            if (logo) sb.AppendLine($"@image {height} {p.LogoImage}");
            sb.AppendLine(text[0]);
            sb.AppendLine("@column");
            sb.AppendLine("@align Right");
            foreach (var line in text.Skip(1)) sb.AppendLine(line);
            sb.AppendLine("@endsplit");
            sb.AppendLine("@align Centre");
            if (d.HeaderRule) sb.AppendLine("---");
            return;
        }
        var modern = d.Template is Template.Modern or Template.SideBand;

        var place = modern ? Place.Left : d.LogoPlace;
        var align = modern ? Place.Left : d.HeaderAlign;
        var beside = logo && place != Place.Centre;
        if (logo && !beside) sb.AppendLine($"@image {height} {p.LogoImage}");
        if (beside) sb.AppendLine($"@side {place} {height} {p.LogoImage}");
        if (text.Count > 0)
        {
            sb.AppendLine("@align " + align);
            foreach (var line in text) sb.AppendLine(line);
            sb.AppendLine("@align Centre");
        }
        if (beside) sb.AppendLine("@endside");
        if (d.HeaderRule && text.Count > 0) sb.AppendLine("---");
    }
}
