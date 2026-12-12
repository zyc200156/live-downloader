using System.Text;

namespace LiveDownloader.Core.Logging;

/// <summary>Drain stderr even after the limit. Never retain arbitrary lines in the session.</summary>
internal static class DiagnosticReader
{
    public static async Task<string> ReadAsync(StreamReader reader, LogChannel log, Tool tool, int keep = 0,
        Action<string>? inspect = null)
    {
        var retained = new StringBuilder();
        var line = new StringBuilder();
        char[] buffer = new char[4096];
        void Flush()
        {
            if (line.Length == 0) return;
            string value = line.ToString();
            line.Clear();
            log.ErrorLine(tool, value);
            inspect?.Invoke(value);
        }
        int count;
        while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            retained.Append(buffer, 0, Math.Min(count, keep - retained.Length));
            for (int i = 0; i < count; i++)
            {
                char c = buffer[i];
                if (c is '\n' or '\r') Flush();
                else if (line.Length < 4096) line.Append(c);
            }
        }
        Flush();
        return retained.ToString();
    }
}
