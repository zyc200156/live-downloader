using System.Buffers;
using System.Net;
using System.Text.Json;

namespace LiveDownloader.Core.Updates;

internal sealed class GitHubReleases : IReleaseSource
{
    private const string Latest = "https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest";
    private const string Assets = "https://github.com/yt-dlp/yt-dlp/releases/download/";
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient _client;
    internal GitHubReleases(HttpClient? client = null) => _client = client ?? Client;

    public async Task<StableRelease> LatestAsync(CancellationToken cancellation)
    {
        using var data = new MemoryStream();
        await FetchAsync(new(Latest), data, 2 * 1024 * 1024, null, cancellation).ConfigureAwait(false);
        return ParseRelease(data.ToArray());
    }

    internal static StableRelease ParseRelease(byte[] metadata)
    {
        try
        {
            using var doc = JsonDocument.Parse(metadata, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
            var release = doc.RootElement;
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
                throw new UpdateFailure(UpdateError.Metadata);
            string tag = release.GetProperty("tag_name").GetString() ?? "";
            long Size(string name)
            {
                var file = release.GetProperty("assets").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
                if (file.GetProperty("state").GetString() != "uploaded") throw new UpdateFailure(UpdateError.Metadata);
                return file.GetProperty("size").GetInt64();
            }
            if (Size("SHA2-256SUMS") is <= 0 or > ReleaseSignature.MaxSums ||
                Size("SHA2-256SUMS.sig") is <= 0 or > ReleaseSignature.MaxSignature)
                throw new UpdateFailure(UpdateError.Metadata);
            return new(tag, Size("yt-dlp.exe"));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or
            FormatException or ArgumentException)
        {
            throw new UpdateFailure(UpdateError.Metadata);
        }
    }

    public async Task<byte[]> ManifestAsync(StableRelease release, bool signature, CancellationToken cancellation)
    {
        using var data = new MemoryStream();
        string name = signature ? "SHA2-256SUMS.sig" : "SHA2-256SUMS";
        await FetchAsync(new($"{Assets}{release.Version}/{name}"), data,
            signature ? ReleaseSignature.MaxSignature : ReleaseSignature.MaxSums, null, cancellation).ConfigureAwait(false);
        return data.ToArray();
    }

    public async Task DownloadAsync(StableRelease release, Stream output, IProgress<UpdateProgress>? progress,
        CancellationToken cancellation)
    {
        long size = await FetchAsync(new($"{Assets}{release.Version}/yt-dlp.exe"), output, release.Size,
            progress, cancellation).ConfigureAwait(false);
        if (size != release.Size) throw new UpdateFailure(UpdateError.Checksum);
    }

    private static bool Allowed(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.IdnHost is "api.github.com" or "github.com" or "release-assets.githubusercontent.com"
            or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    private async Task<long> FetchAsync(Uri uri, Stream output, long limit, IProgress<UpdateProgress>? progress,
        CancellationToken token)
    {
        for (int hop = 0; hop <= 4 && Allowed(uri); hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("LiveDownloader-Windows/1.0");
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                response.Headers.Location is { } next)
            {
                if (!Uri.TryCreate(uri, next, out var redirect)) throw new UpdateFailure(UpdateError.Network);
                uri = redirect;
                continue;
            }
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateFailure(UpdateError.RateLimit);
            if (response.StatusCode != HttpStatusCode.OK) throw new UpdateFailure(UpdateError.Network);
            if (response.Content.Headers.ContentLength > limit) throw new UpdateFailure(UpdateError.Checksum);
            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long received = 0;
                int last = -1;
                while (true)
                {
                    int count;
                    try { count = await stream.ReadAsync(buffer, token).ConfigureAwait(false); }
                    catch (IOException) { throw new UpdateFailure(UpdateError.Network); }
                    if (count == 0) return received;
                    received += count;
                    if (received > limit) throw new UpdateFailure(UpdateError.Checksum);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    int percent = 5 + (int)(received * 75 / limit);
                    if (percent > last) progress?.Report(new(UpdateStep.Downloading, last = percent));
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        throw new UpdateFailure(UpdateError.Network);
    }
}
