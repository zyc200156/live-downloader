namespace LiveDownloader.App.Views;

public partial class WebLoginWindow
{
    // Read login only from the site's header, never from chat, room titles, storage or
    // profile fields. Absence of a sign-in link alone is not evidence of a signed-in user.
    private const string ChannelState = """
        (() => {
          const hy = location.origin === 'https://www.huya.com';
          if ((!hy && location.origin !== 'https://www.douyu.com') || location.search || location.hash ||
              document.contentType !== 'text/html' || !/^\/(?:[1-9]\d{0,11})?$/.test(location.pathname))
              return {status:403};
          const visible = e => !!e && e.getClientRects().length > 0 &&
              getComputedStyle(e).visibility === 'visible' && getComputedStyle(e).display !== 'none';
          const header = document.querySelector(hy ? '[class*="HeaderDynamic--"]' : '.Header-login-wrap');
          if (!visible(header)) return {status:0};
          const guest = header.querySelector(hy ? '[class*="LoginHd--"]' : '.UnLogin');
          if (visible(guest)) return {status:401};
          const profile = header.querySelector(hy ?
              '[class*="UserHd--"] img, [class*="UserInfo--"] img, a[href^="https://i.huya.com/"] img' :
              '.User img, .UserInfo img, .Header-user img, a[href^="https://www.douyu.com/member/"] img');
          const logout = Array.from(header.querySelectorAll('a,button,span,li')).some(e =>
              visible(e) && ['退出登录','退出登陆','安全退出'].includes(e.textContent.trim()));
          if (!visible(profile) && !logout) return {status:0};
          if (location.pathname === '/') return {status:200};
          const target = location.pathname.slice(1);
          const limited = document.querySelector('[data-is-private="true"],[data-is-paid="true"],[data-drm="true"],' +
              '[class*="paywall"],[class*="PayRoom"],[class*="PasswordRoom"]');
          const videos = Array.from(document.querySelectorAll('video'));
          const protectedMedia = videos.some(v => v.mediaKeys != null);
          const video = videos.filter(v => visible(v) && v.readyState >= 2 && !v.ended && !v.paused &&
              v.videoWidth > 0 && v.videoHeight > 0);
          const item = video.length === 1 ? video[0] : null;
          const text = e => e?.textContent?.trim().slice(0,200);
          const denied = r => !!(r?.is_private || r?.is_paid || r?.need_pay || r?.isPayRoom || r?.isReplay ||
              r?.is_record || r?.is_replay || r?.encrypted || r?.drm || r?.has_drm || r?.password || r?.is_locked);
          let room;
          if (hy) {
              const r = window.TT_ROOM_DATA;
              if (!r) return {status:200};
              if (String(r.profileRoom) !== target) return {status:422};
              room = {room:target, id:String(r.liveId), start:r.startTime,
                  live:r.isOn === true && r.isOff === false,
                  blocked:denied(r) || r.isPayRoom !== 0 || r.isReplay !== false || !!r.isRedirectHuya,
                  title:text(document.querySelector('#J_roomTitle')), channel:text(document.querySelector('.host-info .host-name')),
                  cover:typeof r.screenshot === 'string' ? r.screenshot.slice(0,2048) : ''};
          } else {
              let r;
              for (const node of document.scripts) {
                  if (node.src || !node.textContent.includes('roomInfo') || node.textContent.length > 1048576) continue;
                  let s = node.textContent.trim();
                  if (!s.startsWith('self.__next_f.push(')) continue;
                  try {
                      const data = JSON.parse(s.slice(s.indexOf('(')+1, s.lastIndexOf(')')));
                      const part = data[1], key = '"roomInfo":{"room":';
                      if (data[0] !== 1 || typeof part !== 'string' || !part.includes(key)) continue;
                      const pos = part.indexOf(key) + key.length;
                      if (part[pos] !== '{') continue;
                      let quoted = false, depth = 0;
                      for (let i=pos; i<part.length && i-pos<=131072; i++) {
                          if (quoted && part[i] === '\\') { i++; continue; }
                          if (part[i] === '"') quoted = !quoted;
                          if (quoted) continue;
                          if (part[i] === '{') depth++;
                          if (part[i] === '}' && --depth === 0) {r = JSON.parse(part.slice(pos,i+1)); break;}
                      }
                  } catch {}
                  if (r) break;
              }
              if (!r) return {status:200};
              if (String(r.room_id) !== target) return {status:422};
              room = {room:target, id:String(r.show_time), start:Number(r.show_time), live:Number(r.show_status) === 1,
                  blocked:denied(r) || r.ban_display !== 0 || r.vipId !== 0 || r.isVip !== 0,
                  title:text(document.querySelector('h1[class*="roomName__"]')),
                  channel:text(document.querySelector('h3[class*="anchorName__"]')),
                  cover:typeof r.coverSrc === 'string' ? r.coverSrc.slice(0,2048) : ''};
          }
          room.blocked = room.blocked || visible(limited) || protectedMedia;
          if (item) { room.width = item.videoWidth; room.height = item.videoHeight; }
          return {status:200,room,ready:!!item && !!room.title && !!room.channel};
        })()
        """;
}
