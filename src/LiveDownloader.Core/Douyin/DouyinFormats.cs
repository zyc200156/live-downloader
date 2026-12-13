using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiveDownloader.Core.Recording;

namespace LiveDownloader.Core.Douyin;

/// <summary>Keep the chosen tier and broadcast stable across URL refreshes. Do not guess video dimensions.</summary>
internal static class DouyinFormats
{
    private const int MaxVariants = 32;
    private sealed record Specs(int? Width, int? Height, double? Fps, string Video, string Audio, double Bitrate);
    private static readonly Specs Unknown = new(null, null, null, "", "", 0);

    internal static bool Missing(StreamInfo result) =>
        result.State == ProbeState.NoFormats && result.Message == NoSources;

    internal const string NoSources = "DY-01 · 已开播，网页未列出可用的 HLS 或 FLV，请稍后重试。";
    private const string Unsupported = "DY-02 · 已开播，播放地址或节点暂不支持。反馈时请只提供编号。";
    private const string Unavailable = "DY-03 · 当前画质受限或已禁用，暂不能录制。";

    internal static IReadOnlyList<StreamFormat> Read(JsonElement streams, string number, string? session,
        out string noFormats, JsonElement linkedData = default)
    {
        noFormats = NoSources;
        bool unsupported = false;
        var formats = new List<StreamFormat>();
        if (streams.ValueKind != JsonValueKind.Object) return formats;
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        var choices = new Dictionary<string, Specs>(StringComparer.Ordinal);
        string broadcast = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(number + "/" + session)))[..16];

        void Add(string tier, string? raw, bool hls, Specs specs)
        {
            string key = tier.ToLowerInvariant();
            if (formats.Count >= MaxVariants || blocked.Contains(key) || string.IsNullOrWhiteSpace(raw)) return;
            if (!ValidKey(key) || !TrySource(raw, out var url))
            {
                unsupported = true;
                return;
            }
            // An older map can alias multiple labels to the same URL. Use an explicit SDK
            // tier suffix only when it also appears in this room's declared options.
            string namePart = Path.GetFileNameWithoutExtension(url!.AbsolutePath);
            string suffix = namePart[(namePart.LastIndexOf('_') + 1)..].ToLowerInvariant();
            if (blocked.Contains(suffix)) return;
            if (choices.ContainsKey(suffix)) key = suffix;
            if (specs == Unknown && choices.TryGetValue(key, out var option)) specs = option;
            var (name, rank) = Label(key);
            string container = hls ? "HLS" : "FLV";
            string id = $"dy-{broadcast}-{key}-{container}";
            if (formats.Any(f => f.VideoId == id || f.Sources!.Video.Address == url)) return;
            formats.Add(new(id, null, specs.Width, specs.Height, specs.Fps, name,
                specs.Video, container, rank, specs.Bitrate)
            {
                Sources = new(new MediaTrack(url!, hls, PublicNetwork.UserAgent, DouyinLink.Origin + "/", DouyinLink.Origin), null),
                HasBroadcastId = !string.IsNullOrWhiteSpace(session), AudioCodec = specs.Audio
            });
        }

        var pull = streams.Child("live_core_sdk_data").Child("pull_data");
        if (DouyinPage.Protected(pull) || DouyinPage.Protected(pull.Child("options")))
        {
            noFormats = Unavailable;
            return formats;
        }
        var qualities = pull.Child("options").Child("qualities");
        if (qualities.ValueKind == JsonValueKind.Array)
        {
            foreach (var option in qualities.EnumerateArray().Take(MaxVariants))
            {
                if (option.Text("sdk_key")?.ToLowerInvariant() is not { } key || !ValidKey(key)) continue;
                if (option.Set("disable") || option.Set("need_login") || option.Set("login_required") ||
                    DouyinPage.Protected(option)) blocked.Add(key);
                else choices[key] = ReadSpecs(option);
            }
        }
        bool linked = linkedData.ValueKind == JsonValueKind.Object;
        var sdk = linked ? linkedData : Object(pull, "stream_data");
        if (DouyinPage.Protected(sdk) || sdk.Set("need_login") || sdk.Set("login_required"))
        {
            noFormats = Unavailable;
            return formats;
        }
        var variants = sdk.Child("data");
        if (variants.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in variants.EnumerateObject().Take(MaxVariants))
            {
                // A linked text record is only a fallback for explicitly offered SDK tiers.
                if (linked && !choices.ContainsKey(item.Name.ToLowerInvariant())) continue;
                var main = item.Value.Child("main");
                var parameters = Object(main, "sdk_params");
                if (DouyinPage.Protected(item.Value) || DouyinPage.Protected(main) || DouyinPage.Protected(parameters) ||
                    item.Value.Set("disable") || item.Value.Set("need_login") || item.Value.Set("login_required") ||
                    main.Set("disable") || main.Set("need_login") || main.Set("login_required"))
                {
                    blocked.Add(item.Name.ToLowerInvariant());
                    continue;
                }
                var specs = linked ? choices[item.Name.ToLowerInvariant()] : ReadSpecs(parameters);
                Add(item.Name, main.Text("hls"), true, specs);
                Add(item.Name, main.Text("flv"), false, specs);
            }
        }

        foreach (string field in new[] { "hls_pull_url_map", "flv_pull_url" })
        {
            var map = streams.Child(field);
            if (map.ValueKind != JsonValueKind.Object) continue;
            foreach (var pair in map.EnumerateObject().Take(MaxVariants))
                if (pair.Value.ValueKind == JsonValueKind.String)
                    Add(pair.Name, pair.Value.GetString(), field == "hls_pull_url_map", Unknown);
        }
        if (blocked.Count == 0 && formats.All(f => f.Container != "HLS"))
            Add("default", streams.Text("hls_pull_url"), true, Unknown);

        if (formats.Count == 0)
            noFormats = unsupported ? Unsupported : blocked.Count > 0 ? Unavailable : NoSources;
        var sorted = formats.OrderByDescending(f => f.Height ?? 0).ThenByDescending(f => f.Rank)
            .ThenByDescending(f => f.Fps ?? 0).ThenByDescending(f => f.Bitrate)
            .ThenByDescending(f => f.Container == "HLS").ToList();
        // Add() has already eliminated aliases. Identical display text need not mean
        // identical renditions, especially with multiple bitrates at the same resolution.
        static string Rate(StreamFormat format) => format.Bitrate.ToString("0", CultureInfo.InvariantCulture) + " kbps";
        foreach (var group in sorted.Index().GroupBy(pair => pair.Item.Label).Where(g => g.Count() > 1))
        {
            bool rates = group.All(p => p.Item.Bitrate > 0) &&
                group.Select(p => Rate(p.Item)).Distinct().Count() == group.Count();
            int ordinal = 0;
            foreach (var (index, format) in group)
            {
                string hint = rates ? Rate(format) : $"档位 {++ordinal}";
                sorted[index] = format with { VariantHint = hint };
            }
        }
        return sorted;
    }

    private static bool ValidKey(string value) => value.Length is > 0 and <= 32 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static bool TrySource(string? raw, out Uri? url)
    {
        url = null;
        if (string.IsNullOrEmpty(raw) || !LinkInput.TryCreate(raw, out var link)) return false;
        var address = link.Address;
        // Some public maps use a plain HTTP spelling. Only access the same host over HTTPS.
        if (address.Scheme == "http" && address.IsDefaultPort)
            address = new UriBuilder(address) { Scheme = "https", Port = -1 }.Uri;
        if (!DouyinLink.MediaHost(address)) return false;
        url = address;
        return true;
    }

    private static (string Label, int Rank) Label(string tier) => tier switch
    {
        "origin" or "original" or "or4" => ("原画", 10),
        "uhd" or "uhd1" => ("超高清", 9),
        "full_hd1" or "full_hd" => ("全高清", 8),
        "hd1" or "hd" => ("高清", 7),
        "sd2" => ("标清 2", 6),
        "sd1" or "sd" => ("标清", 5),
        "ld" or "ld1" => ("流畅", 4),
        _ => ("默认画质", 1)
    };

    private static JsonElement Object(JsonElement node, string key)
    {
        var value = node.Child(key);
        if (value.ValueKind == JsonValueKind.Object) return value;
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 and <= 1048576 } text)
            return default;
        try { return JsonElement.Parse(text, new() { MaxDepth = 24, AllowDuplicateProperties = false }); }
        catch (JsonException) { return default; }
    }

    private static Specs ReadSpecs(JsonElement data)
    {
        static int? Pixels(string? value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size is > 0 and <= 16384
                ? size : null;
        var resolution = data.Text("resolution")?.Split(['x', 'X', '×'], 2);
        int? width = Pixels(data.Scalar("width") ?? resolution?.FirstOrDefault());
        int? height = Pixels(data.Scalar("height") ?? resolution?.ElementAtOrDefault(1));
        double? fps = double.TryParse(data.Scalar("fps"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
            out double rate) && rate is > 0 and <= 240 ? rate : null;
        string video = (data.Text("vcodec") ?? data.Text("VCodec") ?? data.Scalar("v_codec"))?.ToLowerInvariant() switch
        {
            "h264" or "avc" or "avc1" or "264" => "H.264", "h265" or "hevc" or "hvc1" or "265" => "H.265",
            "av1" => "AV1", _ => ""
        };
        string audio = (data.Text("acodec") ?? data.Text("ACodec"))?.ToLowerInvariant() switch
        {
            "aac" or "mp4a" => "AAC", "mp3" => "MP3", _ => ""
        };
        double bitrate = data.Number("vbitrate") ?? data.Number("v_bit_rate") ?? 0;
        return new(width, height, fps, video, audio, bitrate is >= 10000 and < 1e9 ? bitrate / 1000 : 0);
    }
}
