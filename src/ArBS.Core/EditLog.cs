using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArBS.Core;

public record AuditEntry(DateTime At, string Action, string Record, string Id, string Detail);

/// <summary>What was added, changed or deleted between two saves of the file. It cannot be switched off.</summary>
public static class EditLog
{
    private static readonly string[] Skipped = ["Log", "Security", "Backups", "Reminding", "DoneReminders", "Version"];

    private static string Text(JsonNode? node) => node is null ? "" : node.ToJsonString(new JsonSerializerOptions
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Changes(JsonObject before, JsonObject after) =>
        string.Join("; ", before.Select(p => p.Key).Union(after.Select(p => p.Key))
            .Where(k => !JsonNode.DeepEquals(before[k], after[k]))
            .Select(k => $"{k}: {Text(before[k])} → {Text(after[k])}"));

    public static List<AuditEntry> Between(string before, string after, DateTime at)
    {
        var found = new List<AuditEntry>();
        var was = JsonNode.Parse(before)!.AsObject();
        var now = JsonNode.Parse(after)!.AsObject();
        foreach (var (name, value) in now)
        {
            if (Skipped.Contains(name)) continue;
            if (value is JsonObject single)
            {
                if (was[name] is JsonObject old && Changes(old, single) is { Length: > 0 } changed) found.Add(new(at, "Changed", name, "", changed));
                continue;
            }
            if (value is not JsonArray list) continue;
            var old_ = (was[name] as JsonArray ?? []).OfType<JsonObject>().Where(o => o["Id"] != null).DistinctBy(o => (string)o["Id"]!).ToDictionary(o => (string)o["Id"]!);
            foreach (var item in list.OfType<JsonObject>().Where(o => o["Id"] != null))
            {
                var id = (string)item["Id"]!;
                if (old_.Remove(id, out var previous))
                {
                    if (Changes(previous, item) is { Length: > 0 } changed) found.Add(new(at, "Changed", name, id, changed));
                }
                // Imported statement lines are not books entries; only later changes to them are kept.
                else if (name != "BankLines") found.Add(new(at, "Added", name, id, Text(item)));
            }
            found.AddRange(old_.Select(o => new AuditEntry(at, "Deleted", name, o.Key, Text(o.Value))));
        }
        return found;
    }

    public static string Report(Database db, Period period)
    {
        db = Printable.Of(db);
        var sb = new StringBuilder();
        Documents.ReportHead(sb, db.Practice);
        sb.AppendLine("# Edit log");
        sb.AppendLine("^ " + period.Label);
        sb.AppendLine("@grid");
        sb.AppendLine("@cols 3,2,3,12");
        sb.AppendLine("|! When | Action | Record | What |");
        foreach (var e in db.Log.Where(e => period.Has(e.At)))
        {
            var detail = e.Detail.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
            sb.AppendLine($"| {e.At:dd-MM-yyyy HH:mm} | {e.Action} | {e.Record} | {(detail.Length > 300 ? detail[..300] + "…" : detail)} |");
        }
        return sb.ToString();
    }
}
