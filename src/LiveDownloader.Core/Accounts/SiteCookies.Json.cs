using System.Text.Json;

namespace LiveDownloader.Core.Accounts;

internal sealed partial class SiteCookies
{
    // Only structured, domain-scoped records. A bare Cookie header has no reliable site or path.
    private static List<Row> JsonRows(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, new() { AllowDuplicateProperties = false, MaxDepth = 8 });
            var entries = doc.RootElement;
            if (entries.ValueKind == JsonValueKind.Object && entries.TryGetProperty("cookies", out var nested))
                entries = nested;
            if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() is 0 or > 256) throw Invalid();
            List<Row> rows = [];
            string? firstStore = null;
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) throw Invalid();
                // A Netscape transfer cannot preserve first-party partitions or separate
                // Firefox containers. Never silently widen their scope or combine identities.
                if (entry.TryGetProperty("partitionKey", out var key) && key.ValueKind != JsonValueKind.Null ||
                    Flag(entry, "partitioned") == true ||
                    entry.TryGetProperty("firstPartyDomain", out var first) && first.ValueKind != JsonValueKind.Null &&
                    (first.ValueKind != JsonValueKind.String || first.GetString() != ""))
                    throw new InvalidDataException("JSON-01 · 不支持分区授权。请选择本人授权的单站点、非分区文件。");
                string store = entry.TryGetProperty("storeId", out var container) && container.ValueKind != JsonValueKind.Null
                    ? Required(entry, "storeId") : "";
                firstStore ??= store;
                if (store != firstStore)
                    throw new InvalidDataException("JSON-02 · 文件包含多个浏览器容器，请只使用同一容器的单站点授权。");
                string domain = Required(entry, "domain");
                bool children = Flag(entry, "hostOnly") is { } hostOnly ? !hostOnly : domain.StartsWith('.');
                rows.Add(new(domain, children, Required(entry, "path"), Expiry(entry),
                    Required(entry, "name"), Required(entry, "value")));
            }
            return rows;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // Do not forward parser errors, which can include content from the input.
            throw Invalid();
        }
    }

    private static string Required(JsonElement row, string field) =>
        row.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw Invalid();

    private static bool? Flag(JsonElement row, string field) =>
        row.TryGetProperty(field, out var v) ? v.GetBoolean() : null;

    private static long Expiry(JsonElement row)
    {
        bool? session = Flag(row, "session");
        bool hasDate = row.TryGetProperty("expirationDate", out var date);
        if (row.TryGetProperty("expires", out var expires))
        {
            if (hasDate) throw Invalid();
            date = expires;
        }
        if (date.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return session == false ? throw Invalid() : 0;
        if (!date.TryGetDecimal(out var seconds)) throw Invalid();
        if (seconds == -1 && !hasDate && session != false) return 0;
        // A Unix timestamp at the epoch is expired. Never turn it into a session credential.
        if (seconds is < 0 or > 253402300799 || session == true) throw Invalid();
        return Math.Max(1L, (long)seconds);
    }
}
