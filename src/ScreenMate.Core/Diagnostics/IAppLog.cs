namespace ScreenMate.Core.Diagnostics;

/// <summary>最小日志抽象（避免为此引入 Microsoft.Extensions.Logging 依赖）。</summary>
public interface IAppLog
{
    void Info(string message);

    void Warn(string message);

    void Error(string message, Exception? exception = null);
}

/// <summary>默认实现：写到 stdout（托盘程序无控制台时输出不可见，但保留结构便于替换）。</summary>
public sealed class ConsoleAppLog : IAppLog
{
    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
        => Write("ERROR", exception is null ? message : $"{message} :: {exception}");

    private static void Write(string level, string message)
        => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {level} {message}");
}
