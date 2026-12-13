using System.Net;
using System.Text.Json;

namespace LiveDownloader.Core;

/// <summary>The BiliLive extractor may omit the host's name. Read public display
/// fields only when building the card, never when checking formats or recording.</summary>
internal static class BilibiliRoomPage
{
    private const int Limit = 2 * 1024 * 1024;
    private static readonly HttpClient Public = new(new SocketsHttpHandler
    {
        UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
        ConnectCallback = PublicNetwork.ConnectPublicAsync,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        ConnectTimeout = TimeSpan.FromSeconds(2), PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    });

    public static async Task<StreamInfo> CompleteAsync(LinkInput input, StreamInfo info,
        CancellationToken token, HttpClient? client = null)
    {
        if (info.State != ProbeState.Live || info.Preview is not { } preview ||
            preview is { Title: not null, Channel: not null, Covers.Count: > 0 } ||
            BilibiliLive.Number(input.Address) is not { } id || input.AuthorizationError != null) return info;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            // A fresh GET to the public room page. No query, referrer, session, redirects or script execution.
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://live.bilibili.com/{id}");
            request.Headers.UserAgent.ParseAdd(PublicNetwork.UserAgent);
            using var response = await (client ?? Public).SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > Limit ||
                !string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html",
                    StringComparison.OrdinalIgnoreCase)) return info;
            await response.Content.LoadIntoBufferAsync(Limit, timeout.Token).ConfigureAwait(false);
            var data = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            var details = Read(data, id, preview);
            return details == null ? info : info with { Preview = details };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException or
            JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            // Optional details must never prevent selection or recording.
            return info;
        }
    }

    private static RoomPreview? Read(ReadOnlySpan<byte> html, string id, RoomPreview preview)
    {
        using var doc = Parse(html);
        return doc == null ? null : Describe(doc.RootElement, id, preview);
    }

    internal static JsonDocument? Parse(ReadOnlySpan<byte> html)
    {
        ReadOnlySpan<byte> marker = "window.__NEPTUNE_IS_MY_WAIFU__"u8;
        int offset = html.IndexOf(marker);
        if (offset < 0) return null;
        var script = html[(offset + marker.Length)..].TrimStart(" \r\n\t"u8);
        if (script.IsEmpty || script[0] != '=') return null;
        int end = script.IndexOf("</script>"u8);
        if (end < 0) return null;
        var json = script[1..end].TrimEnd(" \r\n\t;"u8);
        return JsonDocument.Parse(json.ToArray(), new() { MaxDepth = 64, AllowDuplicateProperties = false });
    }

    internal static RoomPreview? Describe(JsonElement root, string id, RoomPreview preview)
    {
        if (!root.TryGetProperty("roomInfoRes", out var res) || res.Number("code") != 0 ||
            !res.TryGetProperty("data", out var data) || !data.TryGetProperty("room_info", out var room) ||
            room.Number("live_status") != 1 || room.Number("lock_status") != 0 || room.Number("hidden_status") != 0 ||
            !SameRoom(room, "room_id", id) && !SameRoom(room, "short_id", id)) return null;
        string? channel = preview.Channel;
        if (channel == null && data.TryGetProperty("anchor_info", out var anchor) &&
            anchor.TryGetProperty("base_info", out var host))
            channel = Metadata.Display(host.Text("uname"), 60);
        var covers = preview.Covers;
        if (covers.Count == 0 && BilibiliLive.Cover(room.Text("cover")) is { } cover) covers = [cover];
        return new(preview.Title ?? Metadata.Display(room.Text("title"), 160), channel, covers);
    }

    internal static bool SameRoom(JsonElement room, string property, string expected) =>
        room.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number &&
        value.ToString() == expected;
}
