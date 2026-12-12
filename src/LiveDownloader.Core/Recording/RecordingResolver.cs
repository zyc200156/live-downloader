namespace LiveDownloader.Core.Recording;

internal sealed class RecordingResolver(IStreamProbe probe)
{
    public async Task<ResolvedStream> ResolveAsync(LinkInput link, StreamFormat selected, MediaSource source,
        CancellationToken token)
    {
        var info = await probe.InspectAsync(link, token, source.Log).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (info.State != ProbeState.Live)
            throw new RecordingException(info.State == ProbeState.Unknown ? "未能确认直播状态，请重新解析。" :
                info.Message.Length == 0 ? "该直播已不可用。" : info.Message);

        var current = info.Formats?.FirstOrDefault(selected.Matches);
        if (current?.Sources is not { } pair)
            throw new RecordingException("所选画质或音轨已变化，请重新解析后选择。");

        if (!pair.Video.IsHls)
        {
            if (current.Container != "FLV" || pair.Audio != null)
                throw new RecordingException("本版支持未加密的 HLS 与 HTTP-FLV 直播，请尝试其他格式。");
            return new(current, pair, null, null);
        }

        if (pair.Audio is { IsHls: false })
            throw new RecordingException("该格式的独立音轨暂不支持，请尝试其他画质。");

        var videoTask = source.PlaylistAsync(pair.Video, token);
        var audioTask = pair.Audio == null ? null : source.PlaylistAsync(pair.Audio, token);
        if (audioTask != null) await Task.WhenAll(videoTask, audioTask).ConfigureAwait(false);
        var video = await videoTask.ConfigureAwait(false);
        var audio = audioTask == null ? null : await audioTask.ConfigureAwait(false);
        if (video.Ended || audio?.Ended == true)
            throw new RecordingException("直播已经结束，请重新解析。");
        return new(current, pair, video, audio);
    }

    public static RecordingOptions Options(ResolvedStream stream)
    {
        bool mp4 = stream.Format.Codec is "H.264" or "H.265" or "AV1" or "MPEG-4" &&
            stream.Format.AudioCodec is "AAC" or "MP3" or "AC3";
        string? opening = stream.Video?.BeginningId;
        if (opening != null && stream.Audio != null)
            opening = stream.Audio.BeginningId is { } audio ? opening + audio : null;
        string explanation = opening is not null
            ? "直播清单保留了开播时的分片，可从头录制。"
            : stream.Video == null ? "该直播流只提供当前画面，不能从头录制。"
            : "无法确认完整开头，从最近可用的完整分片开始。";
        return new(true, opening, mp4, explanation);
    }

    public static (int Video, int Audio, double Offset) Positions(ResolvedStream stream, StartPoint point)
    {
        if (stream.Video == null) return (0, 0, 0);
        var video = stream.Video.Segments;
        var audio = stream.Audio?.Segments;
        int v = point == StartPoint.Beginning ? 0 : video.Count - 1;
        if (audio == null) return (v, 0, 0);
        int a = point == StartPoint.Beginning ? 0 : audio.Count - 1;

        if (video[v].Time is { } vt && audio[a].Time is { } at)
        {
            if (point == StartPoint.Current)
            {
                // Use a common segment boundary when one rendition has already advanced.
                if (vt > at) v = Nearest(video, at);
                else if (at > vt) a = Nearest(audio, vt);
            }
            double delta = (audio[a].Time!.Value - video[v].Time!.Value).TotalSeconds;
            if (Math.Abs(delta) > Math.Min(2, Math.Max(audio[a].Duration, video[v].Duration)))
                throw new RecordingException("音频与视频的直播时间不一致，请重新解析或更换格式。");
            return (v, a, delta);
        }
        // Without wall-clock tags, use the matching sequence only when segment durations agree.
        if (point == StartPoint.Current && Math.Abs(video[v].Duration - audio[a].Duration) < 0.1)
        {
            var common = Math.Min(video[v].Number, audio[a].Number);
            if (common >= video[0].Number && common >= audio[0].Number)
            {
                v = (int)(common - video[0].Number);
                a = (int)(common - audio[0].Number);
            }
        }
        return (v, a, 0);
    }

    private static int Nearest(IReadOnlyList<HlsSegment> parts, DateTimeOffset time)
        => Enumerable.Range(0, parts.Count).Where(i => parts[i].Time.HasValue)
            .MinBy(i => Math.Abs((parts[i].Time!.Value - time).TotalSeconds));
}
