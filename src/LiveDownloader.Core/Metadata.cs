using System.Text.Json;

namespace LiveDownloader.Core;

internal static class Metadata
{
    public static string? Text(this JsonElement node, string key)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
           value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static bool IsTrue(this JsonElement node, string key)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
           value.ValueKind == JsonValueKind.True;

    public static double? Number(this JsonElement node, string key)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) &&
           value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) &&
           double.IsFinite(n) ? n : null;

    public static string? Display(string? text, int length)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains("://", StringComparison.Ordinal) ||
            text.Contains("token=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("cookie:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("sessdata=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("sessionid=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("password=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("authorization=", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("authorization:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains(@":\", StringComparison.Ordinal))
            return null;
        var cleaned = new string(text.Where(c => !char.IsControl(c) &&
            c is not (>= '\u202a' and <= '\u202e') and not (>= '\u2066' and <= '\u2069'))
            .Take(length).ToArray()).Trim();
        if (cleaned.Length > 0 && char.IsHighSurrogate(cleaned[^1]))
            cleaned = cleaned[..^1];
        return cleaned.Length > 0 ? cleaned : null;
    }
}
