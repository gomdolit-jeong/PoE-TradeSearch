using System.IO;
using System.Net.Http;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.Services;

/// <summary>
/// 거래소 데이터(옵션, 아이템)를 하루에 한 번 받아 %LOCALAPPDATA%\PoETradeSearch에 복사본을 두어,
/// 거래소 사이트가 멈춰도 앱이 동작하게 한다.
/// </summary>
public static class TradeDataCache
{
    private static readonly TimeSpan MaxCacheAge = TimeSpan.FromDays(1);

    /// <summary>거래소에서 새로 받았을 때의 출처 설명.</summary>
    public const string FreshSource = "새로 받음";

    public static string CacheDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoETradeSearch");

    /// <returns>JSON과, 어디서 가져왔는지 알려주는 짧은 한글 설명.</returns>
    public static async Task<(string Json, string Source)> GetAsync(HttpClient http, string url, string fileName,
                                                                     Func<string, bool> isValid, bool forceRefresh = false,
                                                                     CancellationToken ct = default)
    {
        var path = Path.Combine(CacheDirectory, fileName);
        var info = new FileInfo(path);

        // forceRefresh: 새 시즌이 시작돼 캐시가 하루가 안 됐어도 옛 문구일 수 있다. 받지 못하면 아래에서 캐시를 쓴다.
        if (!forceRefresh && info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < MaxCacheAge)
        {
            var cached = await TryReadAsync(path, isValid, ct);
            if (cached is not null)
                return (cached, $"캐시 {info.LastWriteTime:MM-dd HH:mm}");
        }

        try
        {
            var json = await http.GetStringAsync(url, ct);
            if (!isValid(json))
                throw new FormatException("거래소 응답 형식이 예상과 다릅니다.");
            Directory.CreateDirectory(CacheDirectory);
            await File.WriteAllTextAsync(path, json, ct);
            return (json, FreshSource);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException)
        {
            var cached = await TryReadAsync(path, isValid, ct);
            if (cached is not null)
                return (cached, $"다운로드 실패, 이전 캐시 사용 ({ex.Message})");
            throw new InvalidOperationException($"{url} 를 받지 못했고 캐시도 없습니다: {ex.Message}", ex);
        }
    }

    private static async Task<string?> TryReadAsync(string path, Func<string, bool> isValid, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            var json = await File.ReadAllTextAsync(path, ct);
            return isValid(json) ? json : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool TryParse<T>(string json, Func<string, T> parse)
    {
        try { parse(json); return true; }
        catch { return false; }
    }
}
