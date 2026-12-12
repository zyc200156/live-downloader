using LiveDownloader.Core.Logging;

namespace LiveDownloader.Core.Recording;

/// <summary>Retry only the failed read. The budget belongs to one playlist or media request.</summary>
internal sealed class MediaRetry(bool? enabled, LogChannel log)
{
    internal const int MaxAttempts = 3;
    public Action<int>? Changed { get; set; }

    public async Task<T> RunAsync<T>(Func<Action, Task<T>> read, CancellationToken token)
    {
        int attempt = 0;
        void Restored()
        {
            if (attempt == 0) return;
            log.Write(LogLevel.OK, $"第 {attempt} 次重试成功，继续录制");
            Changed?.Invoke(0);
            attempt = 0;
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                T result = await read(Restored).ConfigureAwait(false);
                Restored();
                return result;
            }
            catch (Exception ex) when (!token.IsCancellationRequested && IsTransient(ex))
            {
                string reason = ex switch
                {
                    HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
                    OperationCanceledException or TimeoutException => "读取超时",
                    _ => "网络读取中断"
                };
                if (enabled != true || attempt >= MaxAttempts)
                {
                    string message = enabled switch
                    {
                        true => $"{reason}，已重试 {MaxAttempts} 次仍未恢复。",
                        false => $"{reason}，未启用断线重试。",
                        null => $"{reason}，请稍后重新复核直播。"
                    };
                    log.Write(LogLevel.ERROR, message);
                    throw new RecordingException(message);
                }
                int seconds = 1 << attempt;
                log.Write(LogLevel.WARN, $"{reason}，{seconds} 秒后重试 {attempt + 1}/{MaxAttempts}");
                attempt++;
                Changed?.Invoke(attempt);
                await Task.Delay(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => (int)status is 408 or 429 or 500 or 502 or 503 or 504,
        HttpRequestException e => e.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError
            or HttpRequestError.ResponseEnded or HttpRequestError.HttpProtocolError or HttpRequestError.Unknown,
        IOException or OperationCanceledException or TimeoutException => true,
        _ => false
    };
}
