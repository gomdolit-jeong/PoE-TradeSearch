using System.Diagnostics;

namespace PoETradeSearch.App.Services;

/// <summary>
/// 개발용 기록만 남긴다: 메시지는 디버거 출력(Visual Studio "출력" 창)으로 간다.
/// 디스크에는 아무것도 쓰지 않는다.
/// </summary>
public static class Log
{
    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message) =>
        Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {level} {message}");
}
