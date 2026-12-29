using System.Windows;
using System.Windows.Media;

namespace ArBS;

/// <summary>The company's accent colour, and the shades of it the app and documents use.</summary>
public static class Theme
{
    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static Color Mix(Color from, Color to, double much) => Color.FromRgb(
        (byte)(from.R + (to.R - from.R) * much), (byte)(from.G + (to.G - from.G) * much), (byte)(from.B + (to.B - from.B) * much));

    private static double Luminance(Color c)
    {
        static double Part(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
    }

    private static double Contrast(Color a, Color b) =>
        (Math.Max(Luminance(a), Luminance(b)) + 0.05) / (Math.Min(Luminance(a), Luminance(b)) + 0.05);

    /// <summary>The colour, darkened as far as needed to be read on white.</summary>
    public static Color Readable(Color c)
    {
        while (Contrast(c, Colors.White) < 4.5) c = Mix(c, Colors.Black, 0.1);
        return c;
    }

    /// <summary>Text that reads on the colour: dark or white.</summary>
    public static Color On(Color c) => Contrast(c, Parse("#161616")) >= Contrast(c, Colors.White) ? Parse("#161616") : Colors.White;

    /// <summary>Colours the running app. Text on the accent is dark or white, whichever reads better.</summary>
    public static void Apply(string hex)
    {
        var accent = Parse(Core.LetterDesign.IsColour(hex) ? hex : "#FF7631");
        var resources = Application.Current.Resources;
        var dark = Parse("#161616");
        void Set(object key, Color colour) => resources[key] = new SolidColorBrush(colour);
        Set("Action", accent);
        Set("OnAction", Contrast(accent, dark) >= Contrast(accent, Colors.White) ? dark : Colors.White);
        Set("Focus", Readable(accent));
        var pale = Mix(accent, Colors.White, 0.8);
        Set("Highlight", pale);
        Set(SystemColors.HighlightBrushKey, pale);
        Set(SystemColors.InactiveSelectionHighlightBrushKey, pale);
    }
}
