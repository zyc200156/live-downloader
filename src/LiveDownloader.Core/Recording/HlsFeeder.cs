using System.Diagnostics;

namespace LiveDownloader.Core.Recording;

internal sealed class HlsFeeder(MediaSource source, MediaTrack track, HlsPlaylist initial, int first)
{
    public async Task CopyAsync(Stream destination, CancellationToken token)
    {
        var playlist = initial;
        long next = initial.Segments[first].Number;
        var wait = Stopwatch.StartNew();
        MediaPart? initialization = null;
        bool hasData = false;

        while (true)
        {
            if (next < playlist.Segments[0].Number)
                throw new RecordingException("回看窗口已移动，部分直播分片缺失。请重新选择起点。");
            int index = (int)Math.Clamp(next - playlist.Segments[0].Number, 0, playlist.Segments.Count);
            for (; index < playlist.Segments.Count; index++)
            {
                var segment = playlist.Segments[index];
                if (segment.Number != next || segment.Gap)
                    throw new RecordingException("直播分片不连续，已保留之前的片段。");
                if (hasData && (segment.Discontinuity || initialization?.Identity != segment.Init?.Identity))
                    throw new RecordingException("直播流发生切换，已保留切换之前的片段。");

                if (!hasData && segment.Init is { } init)
                {
                    initialization = init;
                    await source.CopyAsync(track, init, destination, token).ConfigureAwait(false);
                }
                await source.CopyAsync(track, segment.Data, destination, token).ConfigureAwait(false);
                if (destination is HlsOpening opening)
                    await opening.SegmentAsync(segment.Duration, playlist.Ended && index == playlist.Segments.Count - 1,
                        token).ConfigureAwait(false);
                next++;
                hasData = true;
                wait.Restart();
            }
            if (playlist.Ended) return;
            if (wait.Elapsed.TotalSeconds > Math.Clamp(playlist.TargetSeconds * 4, 30, 180))
                throw new RecordingException("长时间没有新的直播分片，已停止等待。");

            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(playlist.TargetSeconds / 2, 0.4, 5)), token)
                .ConfigureAwait(false);
            playlist = await source.PlaylistAsync(track, token).ConfigureAwait(false);
        }
    }
}
