using System.Text.Json;

namespace LiveDownloader.Core;

/// <summary>Convert tool output into a small, display-safe model. Never return raw errors.</summary>
public static class ProbeReader
{
    private static readonly StreamInfo Upcoming = new(ProbeState.Upcoming, "尚未开播，开播后可重新解析。");
    private static readonly StreamInfo Login = new(ProbeState.LoginRequired, "站点要求登录或会员权限，请在修改链接时选择有权访问的账号。");

    private static readonly StreamInfo Denied = new(ProbeState.LoginRequired, "未获访问权限，请检查账号有效期和会员权限。");

    public static StreamInfo Read(string json, string diagnostics, int code, bool authorized = false) =>
        ReadCore(json, diagnostics, code, authorized, null);

    internal static StreamInfo Read(string json, string diagnostics, int code, LinkInput input) =>
        input.AuthorizationError != null ? Denied :
            ReadCore(json, diagnostics, code, input.Account != null, input.Address);

    private static StreamInfo ReadCore(string json, string diagnostics, int code, bool authorized, Uri? address)
    {
        StreamInfo Problem()
        {
            var reason = FromError(diagnostics);
            return authorized && reason.State == ProbeState.LoginRequired ? Denied : reason;
        }
        if (code != 0 || string.IsNullOrWhiteSpace(json))
            return Problem();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Problem();
            if (root.Text("_type") is "playlist" or "multi_video" or "url" or "url_transparent")
                return new(ProbeState.Invalid, "这是列表或频道，请改用单个直播间的链接。");

            string? title = authorized ? null : Metadata.Display(root.Text("title"), 160);
            // Direct HLS inputs often use the signed file name instead of a display title.
            if (root.Text("extractor_key") == "Generic" && root.Text("id") is { Length: > 0 } id &&
                title?.StartsWith(id, StringComparison.Ordinal) == true)
                title = null;
            string? channel = authorized ? null : Metadata.Display(root.Text("channel") ?? root.Text("uploader"), 60);
            var room = BilibiliLive.Page(address, root);
            var image = authorized ? null : room == null ? Thumbnail(root) : BilibiliLive.Cover(root.Text("thumbnail"));
            var live = root.Text("live_status");
            bool restricted = root.Text("availability") is "needs_auth" or "subscriber_only" or "premium_only" or "private";
            var broadcast = room == null && root.Text("availability") is null or "public"
                ? WebsiteRoom.Identity(root, address) : null;
            StreamInfo info;
            if (live == "is_upcoming")
                info = Upcoming;
            else if (live is "post_live" or "was_live" || root.IsTrue("was_live"))
                info = new(ProbeState.Ended, "直播已结束，请换一个正在直播的链接。");
            else if (restricted && (!authorized || root.Text("availability") == "needs_auth"))
                info = Login;
            else if (live == "not_live" || (!root.IsTrue("is_live") && live != "is_live" && root.Number("duration") > 0))
                info = new(ProbeState.NotLive, "这是点播内容，请添加直播间链接。");
            else
            {
                var formats = FormatReader.Read(root, authorized, room, broadcast);
                if (formats.Count == 0)
                {
                    var known = restricted ? Login : FromError(diagnostics);
                    info = known.State is ProbeState.LoginRequired or ProbeState.Upcoming ? known :
                        new(ProbeState.NoFormats, "站点没有返回可用的音视频格式，请稍后重试。");
                }
                else if (live == "is_live" || root.IsTrue("is_live"))
                    info = new(ProbeState.Live, "", Formats: formats);
                else
                    info = new(ProbeState.Unknown, "站点未说明是否正在直播，以下仅列出可用格式。", Formats: formats);
            }
            if (room != null && info.State == ProbeState.Live && !restricted)
                info = info with { Preview = BilibiliLive.Preview(root) };
            else if (broadcast != null && info.State == ProbeState.Live)
                info = info with { Preview = WebsiteRoom.Preview(root) };
            // The card preview is separate from metadata used for history and file names.
            if (authorized) return info.State == ProbeState.LoginRequired ? Denied : info;
            return info with { Title = title, Channel = channel, Thumbnail = image };
        }
        catch (JsonException)
        {
            return new(ProbeState.Failed, "解析组件返回的数据不完整，请重试。");
        }
    }

    private static Uri? Thumbnail(JsonElement root)
    {
        if (root.Text("thumbnail") is { } main && LinkInput.TryCreate(main, out var input))
            return input.Address;
        if (root.TryGetProperty("thumbnails", out var pictures) && pictures.ValueKind == JsonValueKind.Array)
            foreach (var picture in pictures.EnumerateArray().Reverse())
                if (picture.Text("url") is { } url && LinkInput.TryCreate(url, out var entry))
                    return entry.Address;
        return null;
    }

    private static StreamInfo FromError(string message)
    {
        bool Mentions(params string[] words) => words.Any(w => message.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Mentions("is offline", "not currently live", "not live right now", "is not live", "has not started",
            "will begin", "premieres in", "upcoming", "scheduled for", "not currently streaming",
            "is not currently broadcasting", "未开播", "未在直播")) return Upcoming;
        if (Mentions("has ended", "no longer live", "stream ended", "已下播"))
            return new(ProbeState.Ended, "该直播已结束。");
        if (Mentions("sign in", "log in", "login required", "requires login", "members-only", "members only",
            "subscriber-only", "subscribers only", "private video", "http error 401", "请登录")) return Login;
        if (Mentions("timed out", "timeout")) return StreamInfo.Timeout;
        if (Mentions("certificate_verify_failed", "certificate verify failed"))
            return new(ProbeState.Failed, "无法验证站点证书，请检查系统时间或网络。");
        if (Mentions("http error 429", "too many requests"))
            return new(ProbeState.Failed, "站点限制了请求频率，请稍后重试。");
        if (Mentions("http error 403", "forbidden", "geo-restricted", "not available in your country"))
            return new(ProbeState.Failed, "站点限制了当前访问，请检查授权范围和链接有效期。");
        if (Mentions("unsupported url", "http error 404", "not found", "does not exist"))
            return new(ProbeState.Failed, "链接不存在或暂不支持该站点，请检查直播间地址。");
        if (Mentions("no video formats", "no formats", "drm protected", "only images"))
            return new(ProbeState.NoFormats, "未找到可用的音视频格式。");
        return StreamInfo.Failed;
    }
}
