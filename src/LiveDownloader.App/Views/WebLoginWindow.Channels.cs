using System.Text;
using System.Text.Json;
using LiveDownloader.Core;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;

namespace LiveDownloader.App.Views;

public partial class WebLoginWindow
{
    // The two interactive players render the signed-in header and the current room with
    // page scripts. Keep this short-lived permission separate from static document reads.
    private Uri? _channelPage;
    private HashSet<string>? _channelRequests;
    private EventHandler<CoreWebView2WebResourceResponseReceivedEventArgs>? _channelResponse;

    private bool ChannelResource(CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_channelPage == null || e.ResourceContext == CoreWebView2WebResourceContext.Document ||
            e.RequestedSourceKind != CoreWebView2WebResourceRequestSourceKinds.Document ||
            !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.HostNameType != UriHostNameType.Dns) return false;
        if (WebRooms.ChannelMedia(Site, uri))
        {
            if (!Accepted || _channelRequests is not { Count: < 12 } requests ||
                _core?.Source != _channelPage.AbsoluteUri || e.Request.Method != "GET" ||
                e.Request.Uri.Length > LinkInput.MaxLength ||
                e.ResourceContext is not (CoreWebView2WebResourceContext.Fetch or
                    CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Media)) return false;
            requests.Add(e.Request.Uri);
            return true;
        }
        if (e.ResourceContext is CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.Websocket ||
            e.Request.Method is not ("GET" or "OPTIONS" or "POST")) return false;
        if (System.IO.Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is
            ".flv" or ".m3u8" or ".ts" or ".mp4" or ".m4s" or ".mpd" or ".webm" or ".mkv" or ".aac" or ".mp3") return false;
        bool Under(string root) => uri.IdnHost == root || uri.IdnHost.EndsWith("." + root, StringComparison.Ordinal);
        bool firstParty = Site == AccountSite.HuyaWeb ? Under("huya.com") : Under("douyu.com");
        if (firstParty) return true;
        if (e.Request.Method != "GET") return false;
        return Site == AccountSite.HuyaWeb ? Under("msstatic.com") || Under("huyaimg.com") || Under("huyastatic.com") :
            Under("douyucdn.cn") || Under("douyucdn2.cn") || Under("douyustatic.com");
    }

    private async Task<WebRoomPage> ReadChannelAsync(CoreWebView2 web, Uri address, bool verifying, CancellationToken token)
    {
        if (!_locked || _channelPage != null || (verifying ? address.AbsoluteUri != _home : !Accepted || !IsRoom(Site, address)))
            return new(403);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(16));
        var ct = deadline.Token;
        var loaded = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        ulong? navigation = null;
        bool current = false, ambiguous = false;
        int refused = 0;
        Uri? playing = null;

        void StartPage(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (e.Uri == address.AbsoluteUri && !e.Cancel && !e.IsRedirected && navigation == null)
                navigation = e.NavigationId;
            else if (e.Uri != "about:blank")
            {
                e.Cancel = true;
                refused = 403;
                loaded.TrySetResult(403);
            }
        }

        void Content(object? sender, CoreWebView2ContentLoadingEventArgs e)
        {
            if (e.NavigationId != navigation || e.IsErrorPage || web.Source != address.AbsoluteUri) return;
            current = true;
            if (!verifying) _channelRequests = new(StringComparer.Ordinal);
        }

        void Ready(object? sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            if (current && e.NavigationId == navigation) loaded.TrySetResult(200);
        }

        void Finish(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.NavigationId != navigation) return;
            if (!e.IsSuccess || e.HttpStatusCode != 200) refused = e.HttpStatusCode is 401 or 403 or 429 ? e.HttpStatusCode : 502;
            loaded.TrySetResult(refused == 0 && current ? 200 : refused);
        }

        // Accept only an already playing FLV from this site's player in the requested room.
        // No request headers, browser credentials, response bodies or other network traffic
        // are copied. Multiple renditions or an explicit refusal invalidate the result.
        void Played(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            if (!current || _closed || web.Source != address.AbsoluteUri || e.Request.Method != "GET" ||
                _channelRequests?.Remove(e.Request.Uri) != true ||
                !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var media) || !WebRooms.ChannelMedia(Site, media)) return;
            int code = e.Response.StatusCode;
            if (code is 401 or 403 or 429) { refused = code; _channelRequests = null; return; }
            if (code is not (200 or 206) || !e.Response.Headers.Contains("Content-Type")) return;
            string type = e.Response.Headers.GetHeader("Content-Type").Split(';')[0].Trim().ToLowerInvariant();
            if (type is not ("video/x-flv" or "video/flv" or "application/octet-stream")) return;
            if (playing != null && playing.AbsolutePath != media.AbsolutePath) ambiguous = true;
            playing = media;
        }

        _expected = address.AbsoluteUri;
        _channelPage = address;
        web.NavigationStarting += StartPage;
        web.ContentLoading += Content;
        web.DOMContentLoaded += Ready;
        web.NavigationCompleted += Finish;
        if (!verifying) _channelResponse = Played;
        try
        {
            web.Settings.IsScriptEnabled = true;
            web.NavigateWithWebResourceRequest(web.Environment.CreateWebResourceRequest(address.AbsoluteUri,
                "GET", null, "Cache-Control: no-cache\r\nAccept: text/html\r\n"));
            int code = await loaded.Task.WaitAsync(ct);
            if (code != 200 || web.Source != address.AbsoluteUri) return new(code == 200 ? 403 : code);
            for (int i = 0, guests = 0; i < 64; i++)
            {
                await Task.Delay(175, ct);
                if (_closed || web.Source != address.AbsoluteUri) return new(403);
                var json = await web.ExecuteScriptAsync(ChannelState).WaitAsync(ct);
                if (_closed || web.Source != address.AbsoluteUri || json.Length > 32768) return new(403);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("status", out var state)) return new(502);
                int status = state.GetInt32();
                if (status == 401)
                {
                    if (++guests < 8) continue; // Initial markup may precede the signed-in header.
                    _signIn = WebSignIn.SignedOut;
                    return new(401);
                }
                guests = 0;
                if (refused != 0) return new(refused);
                if (status == 0) continue;
                if (status != 200) return new(status);
                _signIn = WebSignIn.Confirmed;
                if (verifying) return new(200);
                if (!root.TryGetProperty("room", out var room)) continue;
                if (room.GetProperty("blocked").GetBoolean() || !room.GetProperty("live").GetBoolean())
                    return new(200, Encoding.UTF8.GetBytes(room.GetRawText()));
                if (ambiguous) return new(422);
                if (playing != null && root.GetProperty("ready").GetBoolean())
                    return new(200, Encoding.UTF8.GetBytes(room.GetRawText()),
                        Encoding.UTF8.GetBytes(playing.AbsoluteUri), web.Settings.UserAgent);
            }
            return new(!verifying && _signIn == WebSignIn.Confirmed ? 422 : 503);
        }
        finally
        {
            _expected = null;
            _channelPage = null;
            _channelRequests = null;
            _channelResponse = null;
            if (!_closed)
            {
                web.NavigationStarting -= StartPage;
                web.ContentLoading -= Content;
                web.DOMContentLoaded -= Ready;
                web.NavigationCompleted -= Finish;
                web.Settings.IsScriptEnabled = false;
                web.Stop();
                if (!verifying) web.Navigate("about:blank");
            }
        }
    }
}
