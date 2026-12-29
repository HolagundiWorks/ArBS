using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

// The design of the letterhead: logo, header, footer and watermark.
public partial class MainWindow
{
    private static readonly string[] HeadStyles = ["Designed here", "My letterhead picture", "I print on pre-printed letterhead paper"];
    private static readonly string[] Places = ["Left", "Centre", "Right"];
    private static readonly string[] Watermarks = ["None", "Words", "Picture"];

    private UIElement LetterheadPage()
    {
        var panel = new DockPanel();
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var change = new Button { Content = "Change branding", Style = (Style)FindResource("Primary"), Margin = new Thickness(0, 0, 8, 0) };
        change.Click += (_, _) =>
        {
            if (LetterheadForm().ShowDialog() != true || !Save()) return;
            Theme.Apply(Db.Practice.Design.Accent);
            ShowPage(_current);
        };
        var preview = new Button { Content = "Preview as printed" };
        preview.Click += (_, _) => Printing.Preview("Letterhead", SampleLetter());
        row.Children.Add(change);
        row.Children.Add(preview);
        DockPanel.SetDock(row, Dock.Top);
        panel.Children.Add(row);
        var page = Printing.Pages(SampleLetter())[0];
        panel.Children.Add(new Viewbox
        {
            HorizontalAlignment = HorizontalAlignment.Left, Stretch = System.Windows.Media.Stretch.Uniform,
            Child = new Border
            {
                Width = 794, Height = 1123, Background = new System.Windows.Media.VisualBrush(page),
                BorderBrush = (System.Windows.Media.Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            },
        });
        return panel;
    }

    private string SampleLetter() => Documents.Letter(Db, new Letter
    {
        Date = DateTime.Today, Subject = "Sample letter", Body = "Dear Sir or Madam,\n\nThis shows how your letterhead prints.",
    });

    public Form LetterheadForm()
    {
        var p = Db.Practice;
        var d = p.Design;
        var f = new Form("Company branding", 640);
        var colour = f.Text("Accent colour", d.Accent);
        var swatches = new WrapPanel();
        foreach (var (name, hex) in new[] { ("Orange", "#FF7631"), ("Blue", "#0F62FE"), ("Teal", "#007D79"), ("Green", "#198038"), ("Purple", "#8A3FFC"), ("Red", "#DA1E28"), ("Black", "#161616") })
        {
            var swatch = new Button { Width = 28, Height = 28, Margin = new Thickness(0, 0, 6, 0), ToolTip = name, Background = new System.Windows.Media.SolidColorBrush(Theme.Parse(hex)) };
            System.Windows.Automation.AutomationProperties.SetName(swatch, name);
            swatch.Click += (_, _) => colour.Text = hex;
            swatches.Children.Add(swatch);
        }
        f.Add("", swatches);
        f.Note("For your name, lines and table headings on documents, and for buttons and highlights in the app. Pick one or type it as #RRGGBB.");
        string[] templates = ["Classic: centred, boxed tables", "Modern: logo left, title right", "Studio: details right, footer columns", "Side band: coloured band (letters)"];
        var template = f.Pick("Template", templates, templates[(int)d.Template]);
        var website = f.Text("Website", d.Website);
        var head = f.Pick("Letterhead", HeadStyles, HeadStyles[(int)p.Letterhead]);

        // A chosen picture is copied into the company's folder when the form is saved.
        Func<string, (string Current, Func<string?> Chosen)> Picture(string label, string current)
        {
            string? chosen = null;
            var button = f.Add(label, new Button { Content = current.Length > 0 ? current : "Choose picture...", HorizontalAlignment = HorizontalAlignment.Left });
            button.Click += (_, _) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Picture|*.png;*.jpg;*.jpeg" };
                if (dialog.ShowDialog(f) != true) return;
                chosen = dialog.FileName;
                button.Content = Path.GetFileName(chosen);
            };
            return _ => (current, () => chosen);
        }
        var letterhead = Picture("Letterhead picture", p.LetterheadImage)("");
        var height = f.Text("Picture or blank space height (mm)", p.LetterheadHeightMm.ToString());

        f.Note("Logo and header");
        var logo = Picture("Company logo", p.LogoImage)("");
        var showLogo = f.Check("Show the logo", d.ShowLogo);
        var logoPlace = f.Pick("Logo position", Places, d.LogoPlace.ToString());
        var logoHeight = f.Text("Logo height (mm)", d.LogoHeightMm.ToString());
        var headerText = f.Text("Header lines", d.HeaderText, 4);
        f.Note("Leave blank to use your practice's details. Otherwise the first line prints large.");
        var headerAlign = f.Pick("Header alignment", Places, d.HeaderAlign.ToString());
        var headerRule = f.Check("Line under the header", d.HeaderRule);

        f.Note("Footer");
        var footerText = f.Text("Footer lines", d.FooterText, 3);
        var footerAlign = f.Pick("Footer alignment", Places, d.FooterAlign.ToString());
        var footerRule = f.Check("Line above the footer", d.FooterRule);
        var numbers = f.Check("Page numbers", d.PageNumbers);

        f.Note("Watermark");
        var kind = f.Pick("Watermark", Watermarks, Watermarks[(int)d.Watermark]);
        var words = f.Text("Watermark words", d.WatermarkText);
        var mark = Picture("Watermark picture", d.WatermarkImage)("");
        var strength = f.Text("Strength (2 to 40 %)", d.WatermarkStrength.ToString());

        f.Apply = () =>
        {
            var style = (LetterheadStyle)Math.Max(0, Array.IndexOf(HeadStyles, Form.Picked<string>(head)));
            var watermark = (WatermarkKind)Math.Max(0, Array.IndexOf(Watermarks, Form.Picked<string>(kind)));
            if (!int.TryParse(height.Text.Trim(), out var mm) || mm is < 10 or > 120) return "The letterhead height is 10 to 120 mm.";
            if (!int.TryParse(logoHeight.Text.Trim(), out var tall) || tall is < 8 or > 60) return "The logo height is 8 to 60 mm.";
            if (!int.TryParse(strength.Text.Trim(), out var percent) || percent is < 2 or > 40) return "The watermark strength is 2 to 40.";
            if (!LetterDesign.IsColour(colour.Text.Trim())) return "Write the colour like #FF7631.";
            if (style == LetterheadStyle.Image && letterhead.Chosen() is null && letterhead.Current.Length == 0) return "Choose the letterhead picture.";
            if (watermark == WatermarkKind.Picture && mark.Chosen() is null && mark.Current.Length == 0) return "Choose the watermark picture.";
            if (watermark == WatermarkKind.Text && words.Text.Trim().Length == 0) return "Write the watermark words.";
            try
            {
                string Keep((string Current, Func<string?> Chosen) picture, string name)
                {
                    if (picture.Chosen() is not { } file) return picture.Current;
                    var saved = name + Path.GetExtension(file).ToLowerInvariant();
                    Directory.CreateDirectory(_store.Folder);
                    File.Copy(file, Path.Combine(_store.Folder, saved), overwrite: true);
                    return saved;
                }
                p.LetterheadImage = Keep(letterhead, "letterhead");
                p.LogoImage = Keep(logo, "logo");
                d.WatermarkImage = Keep(mark, "watermark");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
            (p.Letterhead, p.LetterheadHeightMm) = (style, mm);
            d.Template = (Template)Math.Max(0, Array.IndexOf(templates, Form.Picked<string>(template)));
            d.Website = website.Text.Trim();
            (d.ShowLogo, d.LogoHeightMm, d.HeaderText, d.HeaderRule, d.Accent) = (showLogo.IsChecked == true, tall, headerText.Text.Trim(), headerRule.IsChecked == true, colour.Text.Trim());
            d.LogoPlace = Enum.Parse<Core.Place>(Form.Picked<string>(logoPlace) ?? "Centre");
            d.HeaderAlign = Enum.Parse<Core.Place>(Form.Picked<string>(headerAlign) ?? "Centre");
            d.FooterAlign = Enum.Parse<Core.Place>(Form.Picked<string>(footerAlign) ?? "Centre");
            (d.FooterText, d.FooterRule, d.PageNumbers) = (footerText.Text.Trim(), footerRule.IsChecked == true, numbers.IsChecked == true);
            (d.Watermark, d.WatermarkText, d.WatermarkStrength) = (watermark, words.Text.Trim(), percent);
            return null;
        };
        return f;
    }
}
