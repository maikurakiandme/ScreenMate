using System.Text;

namespace ScreenMate.App.Diagnostics;

/// <summary>文件日志（%APPDATA%\ScreenMate\screenmate.log，按天分文件，保留最近 7 天）。</summary>
public sealed class FileAppLog : Core.Diagnostics.IAppLog
{
    private readonly string _directory;
    private readonly object _gate = new();

    public FileAppLog(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
        CleanupOldFiles();
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
        => Write("ERROR", exception is null ? message : $"{message} :: {exception}");

    private void Write(string level, string message)
    {
        try
        {
            lock (_gate)
            {
                var path = Path.Combine(_directory, $"screenmate-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {level} {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (IOException)
        {
            // 日志失败不影响主流程。
        }
    }

    private void CleanupOldFiles()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-7);
            foreach (var file in Directory.EnumerateFiles(_directory, "screenmate-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
        }
        catch (IOException)
        {
        }
    }
}
