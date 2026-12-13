using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;

namespace LiveDownloader.App.Views;

public partial class WebLoginWindow
{
    private readonly SemaphoreSlim _navigation = new(1, 1);
    private string? _expected;

    private void OnlyRoom(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        // After handoff, deny subresources, frames, redirects and downloads. The browser
        // alone decides which first-party session data belongs on this document GET.
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document && e.Request.Method == "GET" &&
            e.Request.Uri == _expected) return;
        if (_core != null) e.Response = _core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
    }

    internal static bool IsRoom(AccountSite site, Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath.Length is < 2 or > 21 ||
            uri.AbsolutePath[1] == '0' || uri.AbsolutePath.AsSpan(1).ContainsAnyExceptInRange('0', '9')) return false;
        return site switch
        {
            AccountSite.Bilibili => uri.IdnHost == "live.bilibili.com",
            AccountSite.Douyin => uri.IdnHost == "live.douyin.com",
            _ => false
        };
    }

    async Task<WebRoomPage> IWebRoomSession.OpenAsync(Uri address, CancellationToken token)
    {
        if (!Accepted || _closed || !IsRoom(Site, address)) return new(403);
        using var active = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        await _navigation.WaitAsync(active.Token).ConfigureAwait(false);
        try
        {
            return await Dispatcher.InvokeAsync(() => ReadRoomAsync(address.AbsoluteUri, active.Token),
                System.Windows.Threading.DispatcherPriority.Normal, active.Token).Task.Unwrap().ConfigureAwait(false);
        }
        catch (Exception ex) when (Expected(ex)) { return new(0); }
        finally { _navigation.Release(); }
    }

    private const string RoomState = """
        (() => {
          if (document.contentType !== 'text/html' || location.protocol !== 'https:' || location.search ||
              location.hash || !/^\/[1-9][0-9]{0,19}$/.test(location.pathname)) return null;
          const bili = location.host === 'live.bilibili.com';
          if (!bili && location.host !== 'live.douyin.com') return null;
          const limit = (bili ? 2 : 8) * 1024 * 1024;
          const parts = [];
          let size = 0;
          for (const node of document.scripts) {
            if (node.src) continue;
            const text = node.textContent;
            if (!text) continue;
            if (bili) {
              if (!text.includes('window.__NEPTUNE_IS_MY_WAIFU__')) continue;
            } else if (!text.includes('self.__pace_f.push(') &&
                       !(text.includes('roomStore') && (node.id === 'RENDER_DATA' || node.type === 'application/json'))) {
              continue;
            }
            size += text.length + 50;
            if (size > limit || parts.length >= 256) return null;
            const tag = node.id === 'RENDER_DATA' ? ' id="RENDER_DATA"' :
                node.type === 'application/json' ? ' type="application/json"' : '';
            parts.push('<script' + tag + '>' + text + '</script>');
            if (bili) break;
          }
          return parts.join('');
        })()
        """;

    private async Task<WebRoomPage> ReadRoomAsync(string address, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_core is not { } web || _closed) return new(403);
        var navigation = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        ulong? first = null;
        void Started(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (e.IsRedirected) { e.Cancel = true; navigation.TrySetResult(302); return; }
            if (e.Uri == address && e.Cancel) navigation.TrySetResult(403);
            if (e.Uri == address && !e.Cancel) first ??= e.NavigationId;
        }
        void Finished(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.NavigationId == first)
                navigation.TrySetResult(e.IsSuccess || e.HttpStatusCode >= 300 ? e.HttpStatusCode : 0);
        }
        _expected = address;
        web.NavigationStarting += Started;
        web.NavigationCompleted += Finished;
        try
        {
            var request = web.Environment.CreateWebResourceRequest(address, "GET", null,
                "Cache-Control: no-cache\r\nAccept: text/html\r\n");
            web.NavigateWithWebResourceRequest(request);
            int code = await navigation.Task.WaitAsync(token);
            if (code != 200 || web.Source != address) return new(code == 200 ? 403 : code);
            // This fixed expression is only run on the verified, script-disabled room document.
            // It returns inert player data, never page inputs, browser storage or request headers.
            string json = await web.ExecuteScriptAsync(RoomState).WaitAsync(token);
            if (web.Source != address || json.Length > 32 * 1024 * 1024) return new(403);
            var state = JsonSerializer.Deserialize<string>(json);
            int limit = (Site == AccountSite.Bilibili ? 2 : 8) * 1024 * 1024;
            if (string.IsNullOrWhiteSpace(state) || Encoding.UTF8.GetByteCount(state) > limit) return new(422);
            return new(200, Encoding.UTF8.GetBytes(state));
        }
        finally
        {
            _expected = null;
            if (!_closed)
            {
                web.NavigationStarting -= Started;
                web.NavigationCompleted -= Finished;
                web.Stop();
                web.Navigate("about:blank");
            }
        }
    }
}
