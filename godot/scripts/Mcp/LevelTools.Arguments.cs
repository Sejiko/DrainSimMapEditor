using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace DrainSimMapEditor.Mcp;

/// <summary>Reading a call's arguments and writing its numbers.</summary>
public partial class LevelTools
{
    static string Str(JsonObject a, string k) => a[k] is JsonValue v ? v.TryGetValue(out string s) ? s : v.ToJsonString() : null;
    static double? Num(JsonNode a, string k)
    {
        if (a[k] is not JsonNode n) return null;
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out double d)) return Finite(d, k);
            if (v.TryGetValue(out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return Finite(d, k);
        }
        throw new ToolError($"`{k}` must be a number.");
    }
    static double Finite(double d, string k) => double.IsFinite(d) && Math.Abs(d) < 1e6 ? d : throw new ToolError($"`{k}` is out of range.");
    static double Need(JsonNode a, string k) => Num(a, k) ?? throw new ToolError($"`{k}` is missing.");
    static bool? Bool(JsonNode a, string k) => a[k] is JsonValue v ? v.TryGetValue(out bool b) ? b : throw new ToolError($"`{k}` must be true or false.") : null;
    static double[] Nums(JsonNode a, string k, int count)
    {
        if (a[k] is not JsonNode n) return null;
        if (n is not JsonArray l || l.Count != count) throw new ToolError($"`{k}` must be a list of {count} numbers.");
        return l.Select((x, i) => x is JsonValue v && v.TryGetValue(out double d) ? Finite(d, k) : throw new ToolError($"`{k}` must be a list of {count} numbers.")).ToArray();
    }
    static JsonObject[] List(JsonObject a, string k) =>
        a[k] is JsonArray l && l.Count > 0 ? l.Select(x => x as JsonObject ?? throw new ToolError($"`{k}` must be a list of objects.")).ToArray() : throw new ToolError($"`{k}` is empty.");
    static string[] Ids(JsonObject a, string k = "ids") =>
        a[k] is JsonArray l && l.Count > 0 ? l.Select(x => x?.ToString() ?? "").ToArray() : throw new ToolError($"`{k}` is empty: ids like \"o12\" from describe_level.");

    static string M(double uu) => (Math.Round(uu / 100, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);
    static string F(FormattableString s) => FormattableString.Invariant(s);
    public static JsonObject Text(string s) => new() { ["type"] = "text", ["text"] = s };
}
