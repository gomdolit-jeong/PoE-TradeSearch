using System.Net.Http;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.Services;

/// <summary>
/// 거래소 서버 하나에 딸린 것들: API 클라이언트(서버마다 요청 제한이 따로 있음), 옵션 매처,
/// 변형 젬 목록.
/// </summary>
public sealed class ServerContext
{
    private Task<StatMatcher>? _matcherTask;
    private Task<GemCatalog>? _gemsTask;

    public ServerContext(HttpClient http, TradeServer server)
    {
        Server = server;
        Http = http;
        Api = new TradeApiClient(http, new RateLimiter(), server);
    }

    public TradeServer Server { get; }
    public TradeApiClient Api { get; }
    private HttpClient Http { get; }

    /// <summary>불러오기가 끝나면 채워진다. 불러오는 중이거나 실패하면 null.</summary>
    public StatMatcher? Matcher { get; private set; }

    /// <summary>거래소 옵션 원본 목록(지도 탐색기가 영문/한글 문구를 짝지을 때 쓴다). 불러오기 전에는 비어 있다.</summary>
    public IReadOnlyList<StatDefinition> Stats { get; private set; } = [];
    public string StatusText { get; private set; } = "불러오는 중...";

    /// <summary>매처를 (한 번만) 불러와 돌려준다. 이후 호출은 같은 작업을 다시 쓴다.</summary>
    public Task<StatMatcher> GetMatcherAsync() => _matcherTask ??= LoadMatcherAsync();

    /// <summary>변형 젬 이름. 불러오지 못하면 빈 목록(일반 젬은 그대로 검색된다).</summary>
    public Task<GemCatalog> GetGemsAsync() => _gemsTask ??= LoadGemsAsync();

    private async Task<StatMatcher> LoadMatcherAsync()
    {
        try
        {
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.StatsUrl, $"stats-{Server.Id}.json",
                j => TradeDataCache.TryParse(j, TradeStatsLoader.Parse));
            var stats = await Task.Run(() => TradeStatsLoader.Parse(json));
            var matcher = await Task.Run(() => new StatMatcher(stats));
            Stats = stats;
            Matcher = matcher;
            StatusText = $"{matcher.StatCount:N0}개 ({source})";
            Log.Info($"{Server.Id} 옵션 데이터: {StatusText}");
            return matcher;
        }
        catch (Exception ex)
        {
            StatusText = "실패: " + ex.Message;
            Log.Error($"{Server.Id} 옵션 데이터 로드 실패", ex);
            _matcherTask = null; // 다음 아이템에서 다시 시도할 수 있게
            throw;
        }
    }

    private async Task<GemCatalog> LoadGemsAsync()
    {
        try
        {
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.ItemsUrl, $"items-{Server.Id}.json",
                j => TradeDataCache.TryParse(j, GemCatalog.Parse));
            var gems = GemCatalog.Parse(json);
            Log.Info($"{Server.Id} 변형 젬 {gems.Count}개 ({source})");
            return gems;
        }
        catch (Exception ex)
        {
            Log.Warn($"{Server.Id} 젬 데이터 로드 실패, 변형 젬은 이름 그대로 검색: {ex.Message}");
            _gemsTask = null;
            return GemCatalog.Empty;
        }
    }
}
