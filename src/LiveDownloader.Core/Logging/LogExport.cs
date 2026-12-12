using System.Text;

namespace LiveDownloader.Core.Logging;

public static class LogExport
{
    // SaveFileDialog owns the overwrite decision. Keep the previous file intact if writing fails.
    public static void Save(string path, IEnumerable<string> lines, bool replace = false)
    {
        string folder = Path.GetDirectoryName(path) ?? "";
        string extension = Path.GetExtension(path);
        if (!Preferences.IsLocalDirectory(folder) || path.AsSpan(2).Contains(':') ||
            !(extension.Equals(".log", StringComparison.OrdinalIgnoreCase) ||
              extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("请在本地文件夹中保存为 .log 或 .txt。");

        string staging = Path.Combine(folder, $".LiveDownloader-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var output = new StreamWriter(file, new UTF8Encoding(true)) { NewLine = "\r\n" };
                foreach (string line in lines) output.WriteLine(line);
                output.Flush();
                file.Flush(flushToDisk: true);
            }
            File.Move(staging, path, replace);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(staging); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
