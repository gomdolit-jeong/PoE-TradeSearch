using System.Net.Http;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.Services;

/// <summary>
/// Faustus (Currency Exchange) prices from poe.ninja, loaded the first time a stackable item is searched and
/// kept for a while per league (poe.ninja itself updates about every 15 minutes).
/// </summary>
public sealed class ExchangePriceService(HttpClient http)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);
    private readonly Dictionary<string, (DateTime Loaded, Task<ExchangePrices> Task)> _byLeague = [];
    private readonly Lock _lock = new();

    public Task<ExchangePrices> GetAsync(string league)
    {
        lock (_lock)
        {
            if (_byLeague.TryGetValue(league, out var e) && DateTime.UtcNow - e.Loaded < MaxAge
                && !e.Task.IsFaulted && !(e.Task.IsCompletedSuccessfully && e.Task.Result.Count == 0))
                return e.Task;
            var task = LoadAsync(league);
            _byLeague[league] = (DateTime.UtcNow, task);
            return task;
        }
    }

    private async Task<ExchangePrices> LoadAsync(string league)
    {
        var jsons = await Task.WhenAll(ExchangePrices.Types.Select(async type =>
        {
            try { return await http.GetStringAsync(ExchangePrices.OverviewUrl(league, type)); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn($"파우스트 시세({type}) 로드 실패: {ex.Message}");
                return null;
            }
        }));
        try
        {
            var prices = ExchangePrices.Parse(jsons.OfType<string>());
            Log.Info($"파우스트 시세 {league}: {prices.Count}개");
            return prices;
        }
        catch (Exception ex)
        {
            Log.Warn("파우스트 시세 읽기 실패: " + ex.Message);
            return ExchangePrices.Empty;
        }
    }
}
