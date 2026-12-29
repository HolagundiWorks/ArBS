using System.Globalization;
using System.Text;

namespace ArBS.Core;

/// <summary>A minimal PDF writer: one picture on each A4 page.</summary>
public static class Pdf
{
    /// <summary>Each image is 8-bit RGB, zlib compressed.</summary>
    public static byte[] FromImages(IReadOnlyList<(int Width, int Height, byte[] Data)> pages)
    {
        var file = new MemoryStream();
        var offsets = new List<long>();
        void Write(string s) => file.Write(Encoding.ASCII.GetBytes(s));
        void Open() { offsets.Add(file.Position); Write($"{offsets.Count} 0 obj\n"); }
        void Stream(string dictionary, byte[] data)
        {
            Write($"<< {dictionary} /Length {data.Length} >>\nstream\n");
            file.Write(data);
            Write("\nendstream\nendobj\n");
        }

        Write("%PDF-1.5\n");
        Open(); Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Open(); Write($"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ", pages.Select((_, i) => $"{3 + i * 3} 0 R"))}] >>\nendobj\n");
        for (var i = 0; i < pages.Count; i++)
        {
            var (width, height, data) = pages[i];
            var id = 3 + i * 3;
            Open(); Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.28 841.89] /Resources << /XObject << /I {id + 2} 0 R >> >> /Contents {id + 1} 0 R >>\nendobj\n");
            Open(); Stream("", Encoding.ASCII.GetBytes("q 595.28 0 0 841.89 0 0 cm /I Do Q"));
            Open(); Stream(string.Create(CultureInfo.InvariantCulture,
                $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode"), data);
        }
        var table = file.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var at in offsets) Write($"{at:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return file.ToArray();
    }
}
