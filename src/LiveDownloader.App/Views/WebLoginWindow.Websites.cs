using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Accounts;
using Microsoft.Web.WebView2.Core;

namespace LiveDownloader.App.Views;

public partial class WebLoginWindow
{
    private async Task<WebRoomPage> ReadWebsiteAsync(CoreWebView2 web, Uri room, bool verifying, CancellationToken token)
    {
        if (!_locked || _closed || web.Settings.IsScriptEnabled || web.Source != _expected ||
            (verifying ? room.AbsoluteUri != _home : !IsRoom(Site, room))) return new(403);
        string expression = Site == AccountSite.KuaishouWeb ? KuaishouState : TwitCastingState;
        var json = await web.ExecuteScriptAsync(expression).WaitAsync(token);
        if (_closed || web.Source != _expected || json.Length > 2 * 1024 * 1024) return new(403);
        using var doc = JsonDocument.Parse(json, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
        var result = doc.RootElement;
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("status", out var value) ||
            !value.TryGetInt32(out int status)) return new(503);
        _signIn = status switch
        {
            200 => WebSignIn.Confirmed,
            401 => WebSignIn.SignedOut,
            _ => WebSignIn.Unconfirmed
        };
        if (verifying || status != 200) return new(status);
        if (!result.TryGetProperty("room", out var details) || details.ValueKind != JsonValueKind.Object) return new(502);
        string state = details.GetRawText();
        if (Site == AccountSite.KuaishouWeb || !result.TryGetProperty("play", out var play) ||
            play.ValueKind != JsonValueKind.True) return new(200, Encoding.UTF8.GetBytes(state));

        // TwitCasting's live player uses this same-origin URL. The host, path and parameter
        // names are constant. The channel is the validated address, never a page-provided URL.
        var address = new Uri("https://twitcasting.tv/streamserver.php?target=" +
            Uri.EscapeDataString(room.AbsolutePath[1..]) + "&mode=client&player=pc_web");
        var player = await SiteJsonAsync(web, address, false, token);
        if (player.Status == 401) _signIn = WebSignIn.SignedOut;
        return player is { Status: 200, Json: { Length: > 0 and <= 65536 } body }
            ? new(200, Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(body))
            : new(player.Status is 401 or 403 or 429 ? player.Status : 502);
    }

    // Only the sign-in flag and the current broadcaster's public card and player fields
    // cross the browser boundary. The user's profile, page markup and forms stay in the site.
    private const string TwitCastingState = """
        (() => {
          if (location.origin !== 'https://twitcasting.tv' || location.search || location.hash ||
              document.contentType !== 'text/html') return {status:503};
          const login = document.querySelector('nav[data-is-login]')?.dataset.isLogin;
          if (login !== 'true') return {status:login === 'false' ? 401 : 503};
          if (location.pathname === '/') return {status:200};
          const room = document.querySelector('[data-broadcaster-screen-name][data-movie-id]')?.dataset;
          const owner = room?.broadcasterScreenName;
          if (!owner || owner.toLowerCase() !== location.pathname.slice(1).toLowerCase()) return {status:200};
          const og = key => document.querySelector('meta[property="og:'+key+'"]')?.content;
          const live = document.body.dataset.isOnlive === 'true';
          const blocked = !!document.querySelector('[data-is-private="true"],[data-is-premium="true"],' +
              '[data-is-password-required="true"],[data-members-only="true"],[data-is-paid="true"]');
          const id = room.movieId;
          return {status:200,play:live && !blocked && /^[1-9][0-9]{0,19}$/.test(id),
              room:{owner,id,live,blocked,title:og('title'),channel:room.broadcasterName,cover:og('image')}};
        })()
        """;

    private const string KuaishouState = """
        (() => {
          if (location.origin !== 'https://live.kuaishou.com' || location.search || location.hash ||
              document.contentType !== 'text/html') return {status:503};
          const marker = /^\s*window\.__INITIAL_STATE__\s*=\s*/;
          const script = Array.from(document.scripts).find(s => !s.src && marker.test(s.textContent));
          if (!script || script.textContent.length > 4194304) return {status:503};
          // The site appends a short bootstrap after the JSON. Never evaluate script text.
          const raw = script.textContent.replace(marker,'');
          let data;
          for (let i = 0, end = raw.lastIndexOf('}'); i < 12 && end >= 0; i++, end = raw.lastIndexOf('}',end-1)) {
            try { data = JSON.parse(raw.slice(0,end+1)); break; } catch {}
          }
          const user = data?.user;
          if (!user || typeof user !== 'object') return {status:503};
          const active = user.isLogin === true || (user.isLogin == null && !!(user.id || user.userId) && !!user.name);
          if (!active) return {status:user.isLogin === false || !user.name ? 401 : 503};
          if (location.pathname === '/') return {status:200};
          const group = data.liveroom;
          const current = group?.playList?.[group.activeIndex ?? 0];
          if (!current) return {status:200};
          const stream = current.liveStream;
          const owner = current.author || stream?.author;
          const denied = o => !!(o?.encrypted || o?.isEncrypted || o?.isPrivate || o?.isPaid || o?.drm ||
              o?.isLocked || o?.needPay || o?.requireLogin || o?.hidden || o?.passwordRequired || o?.membersOnly);
          const limited = current.errorType?.type === 2 && /请求过快|频繁/.test(current.errorType?.title || '');
          const blocked = !!current.errorType?.type || denied(current) || denied(stream) || !!owner?.privacy ||
              (stream?.type != null && stream.type !== 'live');
          const room = {owner:owner?.id,alias:owner?.originUserId,id:stream?.id == null ? null : String(stream.id),
              live:current.isLiving ?? stream?.living,limited,blocked,title:stream?.caption,channel:owner?.name,
              cover:stream?.poster,formats:[]};
          const list = values => Array.isArray(values) ? values : values ? [values] : [];
          if (!blocked && room.live === true) for (const playlist of list(stream?.playUrls).slice(0,8)) {
            for (const set of list(playlist.adaptationSet).slice(0,8)) {
              for (const item of list(set.representation).slice(0,32)) {
                if (room.formats.length >= 64) break;
                if (!item || typeof item.url !== 'string' || item.url.length > 8192) continue;
                room.formats.push({url:item.url, quality:item.qualityType, width:item.width, height:item.height,
                    bitrate:item.bitrate, blocked:denied(playlist) || denied(set) || denied(item)});
              }
            }
          }
          return {status:200,room};
        })()
        """;
}
