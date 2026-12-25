using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DrainSimMapEditor;

/// <summary>How JSON is written. The released program runs on .NET 8, which refuses options without a type resolver (newer versions,
/// as used from source, fill one in): exporting a level failed there and only there.</summary>
public static class JsonText
{
    public static readonly JsonSerializerOptions Plain = Make(false, false), Indented = Make(true, false), Relaxed = Make(false, true), RelaxedIndented = Make(true, true);

    /// <summary>`relaxed`: umlauts and quotes stay as they are instead of \u00XX.</summary>
    static JsonSerializerOptions Make(bool indented, bool relaxed) => new()
    {
        WriteIndented = indented, Encoder = relaxed ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : null, TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };
}
