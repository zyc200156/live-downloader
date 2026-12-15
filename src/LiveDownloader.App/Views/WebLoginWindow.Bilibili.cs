using System.Text.Json;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;

namespace LiveDownloader.App.Views;

public partial class WebLoginWindow
{
    private static readonly Uri BiliStatus = new("https://api.bilibili.com/x/web-interface/nav");

    private async Task<int> CheckBilibiliAsync(CoreWebView2 web, CancellationToken token)
    {
        if (Accepted && SignIn == WebSignIn.SignedOut) return 401;
        var response = await SiteJsonAsync(web, BiliStatus, true, token);
        if (response.Status is 200 or 401)
        {
            _signIn = response.Status == 200 ? WebSignIn.Confirmed : WebSignIn.SignedOut;
            return response.Status;
        }
        if (response.Status == 429) return 429;
        _signIn = WebSignIn.Unconfirmed;
        return 503;
    }

    // This code runs exclusively in a fresh, script-disabled HTTPS live page. Use a normal
    // browser fetch there. Only a status leaves the browser for the sign-in check, never
    // the navigation bar's profile, credentials, browser storage or request headers.
    private const string SiteRequest = """
        ((address,check) => {
          if (location.search || location.hash || document.contentType !== 'text/html') return false;
          const tc = location.origin === 'https://twitcasting.tv';
          if (tc) {
            if (check || !address.startsWith('https://twitcasting.tv/streamserver.php?target=')) return false;
          } else if (location.origin !== 'https://live.bilibili.com' ||
                     (location.pathname !== '/' && !/^\/[1-9][0-9]{0,19}$/.test(location.pathname))) return false;
          window.__liveResult = null;
          fetch(address, {credentials:'include', cache:'no-store', redirect:'error', referrerPolicy:'origin'})
            .then(async response => {
              if (response.status !== 200) return {status:response.status};
              if (response.url !== address || !/^application\/json(?:\s*;|$)/i.test(response.headers.get('Content-Type') || '') ||
                  Number(response.headers.get('Content-Length')) > 1048576) return {status:502};
              const text = await response.text();
              if (!text || text.length > 1048576) return {status:502};
              const result = JSON.parse(text);
              if (tc) {
                const movie = result?.movie;
                const options = result?.['tc-hls'];
                if (!movie || !options?.streams || typeof movie.live !== 'boolean') return {status:502};
                const restricted = item => !!(item?.private || item?.is_private || item?.encrypted ||
                    item?.drm || item?.paid || item?.premium || item?.members_only || item?.password_required);
                const {high, medium, low} = options.streams;
                return {status:200, json:JSON.stringify({id:movie.id, live:movie.live, streams:{high,medium,low},
                    blocked:restricted(result) || restricted(movie) || restricted(options)})};
              }
              if (check) {
                if (result?.code === 0 && result.data?.isLogin === true) return {status:200};
                if (result?.code === -101 || result?.data?.isLogin === false) return {status:401};
                return {status:503};
              }
              if (result?.code !== 0 || !result.data)
                return {status:result?.code === -101 ? 401 : result?.code === -412 ? 429 : 502};
              return {status:200,json:text};
            })
            .then(value => { window.__liveResult = value; })
            .catch(() => { window.__liveResult = {status:503}; });
          return true;
        })
        """;

    private async Task<(int Status, string? Json)> SiteJsonAsync(CoreWebView2 web, Uri target, bool check,
        CancellationToken token)
    {
        if (!_locked || web.Source != _expected || web.Settings.IsScriptEnabled ||
            Site is not (AccountSite.Bilibili or AccountSite.TwitCastingWeb) || _fetch != null) return (403, null);
        _fetch = target.AbsoluteUri;
        try
        {
            string request = $"{SiteRequest}({JsonSerializer.Serialize(_fetch)},{(check ? "true" : "false")})";
            if (await web.ExecuteScriptAsync(request).WaitAsync(token) != "true") return (503, null);
            for (int i = 0; i < 120; i++)
            {
                await Task.Delay(80, token);
                if (_closed || web.Source != _expected) return (403, null);
                string result = await web.ExecuteScriptAsync("window.__liveResult").WaitAsync(token);
                if (result == "null") continue;
                if (web.Source != _expected || result.Length > 8 * 1024 * 1024) return (502, null);
                using var doc = JsonDocument.Parse(result);
                var value = doc.RootElement;
                if (!value.TryGetProperty("status", out var code) || !code.TryGetInt32(out int status)) return (502, null);
                return (status, !check && status == 200 && value.TryGetProperty("json", out var data)
                    ? data.GetString() : null);
            }
            return (503, null);
        }
        finally { _fetch = null; }
    }
}
