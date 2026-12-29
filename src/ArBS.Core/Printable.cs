using System.Collections;
using System.Text.Json;

namespace ArBS.Core;

/// <summary>
/// Documents are written as lines, some of which are layout commands. A copy of the records whose text
/// cannot pass for a command is what gets printed, whatever was typed or imported.
/// </summary>
internal static class Printable
{
    public static T Of<T>(T record) where T : class
    {
        var copy = JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(record))!;
        Clean(copy);
        return copy;
    }

    /// <summary>A leading space is enough: every command must start its line.</summary>
    private static string Text(string s) => string.Join("\n", s.Replace("\r", "").Split('\n').Select(line =>
        line.StartsWith('@') || line.StartsWith('|') || line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal)
        || line.StartsWith("^ ", StringComparison.Ordinal) || line.StartsWith("> ", StringComparison.Ordinal) || line == "---" ? " " + line : line));

    private static void Clean(object record)
    {
        if (record is IList list)
        {
            for (var i = 0; i < list.Count; i++)
                if (list[i] is string s) list[i] = Text(s);
                else if (list[i] is { } item) Clean(item);
            return;
        }
        var type = record.GetType();
        if (type.Namespace != typeof(Printable).Namespace) return;
        foreach (var property in type.GetProperties())
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanWrite) continue;
            var value = property.GetValue(record);
            if (value is string s) property.SetValue(record, Text(s));
            else if (value != null) Clean(value);
        }
    }
}
