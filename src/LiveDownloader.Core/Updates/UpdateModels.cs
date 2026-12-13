using System.Globalization;

namespace LiveDownloader.Core.Updates;

public enum UpdateError { Network, RateLimit, Metadata, Signature, Checksum, Version, Storage, Busy, Timeout }

public sealed class UpdateFailure(UpdateError error) : Exception(error switch
{
    UpdateError.Network => "无法连接 GitHub，请检查网络后重试。",
    UpdateError.RateLimit => "GitHub 暂时限制了请求次数，请稍后再试。",
    UpdateError.Metadata => "无法识别官方稳定版的发布信息。",
    UpdateError.Signature => "发布清单签名不可信，已停止更新。",
    UpdateError.Checksum => "程序大小或 SHA-256 与发布清单不符，已停止更新。",
    UpdateError.Version => "新版启动或版本自检未通过。",
    UpdateError.Storage => "无法读写组件目录，请检查文件、权限和可用空间。",
    UpdateError.Busy => "组件正在使用，请稍后重试。",
    _ => "请求超时，请检查网络后重试。"
})
{
    public UpdateError Error { get; } = error;
}

public enum UpdateStep { Verifying, Downloading, CheckingFile, Testing, Activating }
public readonly record struct UpdateProgress(UpdateStep Step, int Percent);

public sealed class StableRelease
{
    public string Version { get; }
    public long Size { get; }

    internal StableRelease(string version, long size)
    {
        if (!Valid(version) || size is <= 0 or > 96 * 1024 * 1024) throw new UpdateFailure(UpdateError.Metadata);
        Version = version;
        Size = size;
    }

    internal static bool Valid(string? version) =>
        version is { Length: 10 } && DateOnly.TryParseExact(version, "yyyy.MM.dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public bool IsNewerThan(string installed) => string.CompareOrdinal(Version, installed) > 0;
}

internal interface IReleaseSource
{
    Task<StableRelease> LatestAsync(CancellationToken cancellation);
    Task<byte[]> ManifestAsync(StableRelease release, bool signature, CancellationToken cancellation);
    Task DownloadAsync(StableRelease release, Stream output, IProgress<UpdateProgress>? progress, CancellationToken cancellation);
}
