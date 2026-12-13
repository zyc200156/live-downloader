using System.Text.Json;

namespace LiveDownloader.Core.Douyin;

/// <summary>Decode the JSON state for this room only. Never search recommended rooms for a playable URL.</summary>
internal static class DouyinPage
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 64, AllowDuplicateProperties = false };
    private static readonly StreamInfo Unknown = new(ProbeState.Unknown,
        "抖音网页未提供可确认的直播状态，请核对直播间地址或稍后重试。");
    private static readonly StreamInfo Upcoming = new(ProbeState.Upcoming, "该抖音直播间尚未开播，开播后可重新解析。");

    internal static JsonElement Child(this JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var field) ? field : default;

    internal static string? Scalar(this JsonElement value, string key)
    {
        var field = value.Child(key);
        return field.ValueKind == JsonValueKind.Number ? field.GetRawText() : value.Text(key);
    }

    internal static bool Set(this JsonElement value, string key) => value.IsTrue(key) ||
        value.Scalar(key) is "true" or "1" || value.Number(key) > 0;

    internal static bool Protected(JsonElement value) =>
        value.Set("is_paid_live") || value.Set("is_paid") || value.Set("is_private") || value.Set("has_drm") ||
        value.Set("is_drm") || value.Set("is_encrypted") || value.Set("mosaic_status") ||
        value.Child("paid_live_info").Set("paid_live_type") || value.Child("paid_live_data").Set("paid_type") ||
        value.Set("is_ticket_room") || value.Set("need_pay") ||
        value.Child("drm_info").ValueKind is JsonValueKind.Object;

    public static StreamInfo Read(string html, string expected, bool authorized, CancellationToken token = default)
    {
        var text = html.AsSpan().TrimStart('\uFEFF').TrimStart();
        if (text.IsEmpty) return Unknown;
        if (text[0] is '{' or '[')
            return TryRead(text.ToString(), expected, authorized, false) ?? Unknown;

        const string marker = "self.__pace_f.push(";
        const string end = "</script>";
        int checkedCount = 0;
        while (!text.IsEmpty && checkedCount < 32)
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
            var attrs = script[..tag];
            var body = script[(tag + 1)..].Trim();
            if (body.IsEmpty || body.Length > 4 * 1024 * 1024 ||
                !body.Contains("roomStore", StringComparison.Ordinal)) continue;
            checkedCount++;
            StreamInfo? result = null;
            int at = body.IndexOf(marker, StringComparison.Ordinal);
            if (at >= 0)
            {
                var args = body[(at + marker.Length)..].TrimEnd(';').Trim();
                if (args.EndsWith(")", StringComparison.Ordinal))
                    result = TryRead(args[..^1].ToString(), expected, authorized, true);
            }
            else if (attrs.Contains("RENDER_DATA", StringComparison.Ordinal))
            {
                string json = body[0] is '{' or '[' ? body.ToString() : Uri.UnescapeDataString(body.ToString());
                result = TryRead(json, expected, authorized, false);
            }
            else if (attrs.Contains("application/json", StringComparison.OrdinalIgnoreCase))
                result = TryRead(body.ToString(), expected, authorized, false);

            if (result != null) return result;
        }

        if (html.Contains("请先登录后观看", StringComparison.Ordinal) ||
            html.Contains("登录后才能观看", StringComparison.Ordinal)) return DouyinProbe.Login(authorized);
        if (html.Contains("安全验证", StringComparison.Ordinal) || html.Contains("验证后继续", StringComparison.Ordinal) ||
            html.Contains("访问受限", StringComparison.Ordinal) || html.Contains("captcha", StringComparison.OrdinalIgnoreCase))
            return DouyinProbe.Restricted;
        return Unknown;
    }

    private static StreamInfo? TryRead(string json, string expected, bool authorized, bool wrapped)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, Options);
            var root = doc.RootElement;
            if (wrapped)
            {
                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != 2 ||
                    root[0].ValueKind != JsonValueKind.Number || root[1].ValueKind != JsonValueKind.String) return null;
                string inner = root[1].GetString()!;
                int colon = inner.IndexOf(':');
                if (colon is < 1 or > 24 || inner[..colon].Any(c => !char.IsAsciiLetterOrDigit(c))) return null;
                return TryRead(inner[(colon + 1)..], expected, authorized, false);
            }
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() > 256) return null;
                foreach (var part in root.EnumerateArray())
                    if (Room(part, expected, authorized) is { } found) return found;
                return null;
            }
            return Room(root, expected, authorized);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static StreamInfo? Room(JsonElement root, string expected, bool authorized)
    {
        var state = root.Child("state");
        if (state.ValueKind == JsonValueKind.Undefined) state = root;
        var info = state.Child("roomStore").Child("roomInfo");
        if (info.ValueKind != JsonValueKind.Object) return null;
        var room = info.Child("room");
        string? webId = info.Scalar("web_rid");
        if (webId is { Length: > 0 } && webId != expected) return DouyinProbe.InvalidRoom;
        if (info.Set("login_required") || room.Set("login_required") || room.Set("need_login"))
            return DouyinProbe.Login(authorized);
        if (Protected(info) || Protected(room)) return DouyinProbe.Restricted;
        if (room.ValueKind == JsonValueKind.Null && info.Child("anchor").ValueKind == JsonValueKind.Object)
            return Upcoming;
        switch (room.Scalar("status"))
        {
            case "0" or "1": return Upcoming;
            case "3" or "4": return new(ProbeState.Ended, "抖音直播已结束，请在重新开播后解析。");
            case "2": break;
            default: return null;
        }
        var streams = room.Child("stream_url");
        // Use the same room's alternate web field only for missing data. Never replace
        // a populated map whose addresses or restrictions failed validation.
        if (streams.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
            streams.ValueKind == JsonValueKind.Object && webId == expected && !streams.EnumerateObject().Any())
            streams = info.Child("web_stream_url");
        if (streams.Set("login_required") || streams.Set("need_login")) return DouyinProbe.Login(authorized);
        if (Protected(streams)) return DouyinProbe.Restricted;
        string? session = room.Scalar("id_str") ?? info.Scalar("roomId");
        var formats = DouyinFormats.Read(streams, expected, session, out string noFormats);
        if (formats.Count == 0) return new(ProbeState.NoFormats, noFormats);
        string? title = Metadata.Display(room.Text("title"), 160);
        string? name = Metadata.Display(room.Child("owner").Text("nickname"), 60) ??
            Metadata.Display(info.Child("anchor").Text("nickname"), 60);
        return new(ProbeState.Live, "", authorized ? null : title ?? "抖音直播", authorized ? null : name,
            Formats: formats) { Preview = new(title, name, CoverAddresses(room)) };
    }

    private static IReadOnlyList<Uri> CoverAddresses(JsonElement room)
    {
        var urls = room.Child("cover").Child("url_list");
        if (urls.ValueKind != JsonValueKind.Array) return [];
        var result = new List<Uri>(2);
        foreach (var item in urls.EnumerateArray().Take(8))
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 and <= LinkInput.MaxLength } raw ||
                !LinkInput.TryCreate(raw, out var link) || !DouyinLink.CoverHost(link.Address) ||
                result.Contains(link.Address)) continue;
            result.Add(link.Address);
            if (result.Count == 2) break;
        }
        return result.AsReadOnly();
    }
}
