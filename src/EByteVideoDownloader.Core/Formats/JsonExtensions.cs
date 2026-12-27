using System.Text.Json;

namespace EByteVideoDownloader.Core.Formats;

internal static class JsonExtensions
{
    public static string? GetStringOrNull(this JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
            return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
    }

    public static double? GetDoubleOrNull(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    public static long? GetLongOrNull(this JsonElement e, string name)
    {
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt64(out var l)) return l;
            if (v.TryGetDouble(out var d)) return (long)d;
        }
        return null;
    }

    public static int? GetIntOrNull(this JsonElement e, string name)
    {
        var l = e.GetLongOrNull(name);
        return l is >= int.MinValue and <= int.MaxValue ? (int)l.Value : null;
    }
}
