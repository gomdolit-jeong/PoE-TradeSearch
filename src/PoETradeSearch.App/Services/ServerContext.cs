using System.IO;
using System.Net.Http;
using System.Text.Json;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.Services;

/// <summary>거래소 리그 목록과, 그 가운데 새로 생긴 리그.</summary>
/// <param name="Leagues">거래소 리그 목록.</param>
/// <param name="NewLeagueIds">지난 실행 때 없던 리그 id(새 시즌). 없으면 빈 목록.</param>
public sealed record LeagueCheck(IReadOnlyList<League> Leagues, IReadOnlyList<string> NewLeagueIds);

/// <summary>
/// 거래소 서버 하나에 딸린 것들: API 클라이언트(서버마다 요청 제한이 따로 있음), 옵션 매처,
/// 변형 젬 목록.
/// </summary>
public sealed class ServerContext
{
    private Task<StatMatcher>? _matcherTask;
    private Task<GemCatalog>? _gemsTask;
    private Task<LeagueCheck>? _leagueTask;
    private bool _newLeagueTaken;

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

    /// <summary>
    /// 리그 목록을 (한 번만) 받아, 지난 실행 때 본 리그(캐시 폴더 leagues-서버.json)와 비교한다.
    /// 실패하면 다음 호출에서 다시 받는다.
    /// </summary>
    public Task<LeagueCheck> GetLeaguesAsync() => _leagueTask ??= LoadLeaguesAsync();

    /// <summary>
    /// 새 시즌 리그로 자동 선택할 리그 id. 이번 실행에서 한 번만 돌려준다(그 뒤 사용자가 바꾼 리그를
    /// 서버를 바꿀 때마다 되돌리지 않도록).
    /// </summary>
    public string? TakeNewLeague(LeagueCheck check)
    {
        if (_newLeagueTaken)
            return null;
        _newLeagueTaken = true;
        return LeagueTracker.PickNewLeague(check.NewLeagueIds);
    }

    private async Task<LeagueCheck> LoadLeaguesAsync()
    {
        try
        {
            var leagues = await Api.GetLeaguesAsync();
            var ids = leagues.Select(l => l.Id).Distinct().ToList();
            var path = Path.Combine(TradeDataCache.CacheDirectory, $"leagues-{Server.Id}.json");
            string[]? known = null;
            try
            {
                if (File.Exists(path))
                    known = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(path));
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                Log.Warn($"{Server.Id} 리그 기록 읽기 실패: {ex.Message}");
            }

            var newIds = LeagueTracker.FindNew(ids, known);
            if (known is null || !ids.SequenceEqual(known))
            {
                try
                {
                    Directory.CreateDirectory(TradeDataCache.CacheDirectory);
                    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(ids));
                }
                catch (IOException ex)
                {
                    Log.Warn($"{Server.Id} 리그 기록 저장 실패: {ex.Message}");
                }
            }
            if (newIds.Count > 0)
                Log.Info($"{Server.Id} 새 리그: {string.Join(", ", newIds)}");
            return new LeagueCheck(leagues, newIds);
        }
        catch
        {
            _leagueTask = null; // 다음에 다시 받을 수 있게
            throw;
        }
    }

    /// <summary>새 리그가 생겼으면(새 시즌) 하루짜리 캐시를 무시하고 데이터를 다시 받는다. 리그를 못 받으면 캐시대로.</summary>
    private async Task<bool> NewSeasonAsync()
    {
        try { return (await GetLeaguesAsync()).NewLeagueIds.Count > 0; }
        catch (Exception ex)
        {
            Log.Warn($"{Server.Id} 리그 목록을 받지 못해 새 시즌 확인을 건너뜀: {ex.Message}");
            return false;
        }
    }

    private async Task<StatMatcher> LoadMatcherAsync()
    {
        try
        {
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.StatsUrl, $"stats-{Server.Id}.json",
                j => TradeDataCache.TryParse(j, TradeStatsLoader.Parse), await NewSeasonAsync());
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
                j => TradeDataCache.TryParse(j, GemCatalog.Parse), await NewSeasonAsync());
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
