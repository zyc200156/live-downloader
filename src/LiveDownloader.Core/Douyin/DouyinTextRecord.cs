using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LiveDownloader.Core.Douyin;

/// <summary>Resolve one explicit SDK text reference from the current page. Do not evaluate scripts,
/// follow URLs, resolve nested references or search unrelated rooms for stream data.</summary>
internal static class DouyinTextRecord
{
    internal static JsonElement Find(string html, string? reference, CancellationToken token)
    {
        if (reference is not { Length: >= 2 and <= 9 } || reference[0] != '$' ||
            !reference.AsSpan(1).ContainsOnlyHex()) return default;
        string label = reference[1..] + ":T";
        const string push = "self.__pace_f.push(";
        const string end = "</script>";
        ReadOnlySpan<char> text = html;
        int size = 0;
        string? found = null;
        int count = 0;
        while (!text.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            int start = text.IndexOf("<script", StringComparison.OrdinalIgnoreCase);
            if (start < 0) break;
            text = text[(start + 7)..];
            int close = text.IndexOf(end, StringComparison.OrdinalIgnoreCase);
            if (close < 0) break;
            var script = text[..close];
            text = text[(close + end.Length)..];
            int tag = script.IndexOf('>');
            if (tag < 0) continue;
            var body = script[(tag + 1)..].Trim().TrimEnd(';').TrimEnd();
            if (!body.StartsWith(push, StringComparison.Ordinal)) continue;
            if (++count > 96 || body.Length > 4 * 1024 * 1024 || body[^1] != ')') return default;
            if (ReadPush(body[push.Length..^1]) is not { } row) return default;
            if (size != 0)
            {
                // The site supplies a byte count, not a UTF-16 character count.
                if (Encoding.UTF8.GetByteCount(row) != size || !row.StartsWith('{')) return default;
                found = row;
                size = 0;
                continue;
            }

            // The header can share its push with the end of the preceding JSON row.
            var header = row.AsSpan(row.LastIndexOf('\n') + 1);
            if (!header.StartsWith(label, StringComparison.Ordinal)) continue;
            if (found != null || header[^1] != ',' || !int.TryParse(header[label.Length..^1],
                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out size) || size is <= 0 or > 1048576)
                return default;
        }

        if (found == null || size != 0) return default;
        try { return JsonElement.Parse(found, new() { MaxDepth = 24, AllowDuplicateProperties = false }); }
        catch (JsonException) { return default; }
    }

    private static string? ReadPush(ReadOnlySpan<char> arguments)
    {
        try
        {
            using var document = JsonDocument.Parse(arguments.ToString(), new JsonDocumentOptions { MaxDepth = 4 });
            var array = document.RootElement;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() < 1 ||
                array[0].ValueKind != JsonValueKind.Number || !array[0].TryGetInt32(out int kind)) return null;
            if (kind == 0 && array.GetArrayLength() == 1) return "";
            return kind == 1 && array.GetArrayLength() == 2 && array[1].ValueKind == JsonValueKind.String ?
                array[1].GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    private static bool ContainsOnlyHex(this ReadOnlySpan<char> value)
    {
        foreach (char c in value)
            if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }
}
