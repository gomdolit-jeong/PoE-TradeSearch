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

    /// <summary>지금 쓰는 옵션 데이터를 거래소에서 받은 때(캐시 파일 시각). 다시 받기 판단에 쓴다.</summary>
    private DateTime _statsTimeUtc = DateTime.UtcNow;

    /// <summary>못 찾은 옵션이 있을 때 데이터를 다시 받는 최소 간격.</summary>
    private static readonly TimeSpan StaleRefreshInterval = TimeSpan.FromHours(1);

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

    /// <summary>거래소 아이템 데이터 원본(/data/items). 한글 이름을 영문으로 바꿀 때 쓴다. 불러오기 전이나 실패하면 null.</summary>
    public string? ItemsJson { get; private set; }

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
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.StatsUrl, StatsFileName,
                j => TradeDataCache.TryParse(j, TradeStatsLoader.Parse), await NewSeasonAsync());
            var stats = await Task.Run(() => TradeStatsLoader.Parse(json));
            var matcher = await Task.Run(() => new StatMatcher(stats));
            Stats = stats;
            Matcher = matcher;
            _statsTimeUtc = StatsFileTimeUtc();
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

    private string StatsFileName => $"stats-{Server.Id}.json";

    private DateTime StatsFileTimeUtc()
    {
        var info = new FileInfo(Path.Combine(TradeDataCache.CacheDirectory, StatsFileName));
        return info.Exists ? info.LastWriteTimeUtc : DateTime.UtcNow;
    }

    /// <summary>못 찾은 옵션이 있을 때 다시 받을 만큼 데이터가 오래됐는지(1시간).</summary>
    public bool IsStatsStale => Matcher is not null && DateTime.UtcNow - _statsTimeUtc >= StaleRefreshInterval;

    /// <summary>
    /// 못 찾은 옵션이 있는 아이템이 오면 부른다. 시즌 시작 직후에는 거래소 옵션·아이템 이름이 계속 늘어나서,
    /// 앱을 켜 둔 채로는 하루짜리 캐시 때문에 새 옵션을 모른다. 데이터가 1시간 넘었으면 거래소에서 한 번
    /// 다시 받아 새 매처를 돌려준다. 받지 못했거나 아직 새 데이터면 null. 성공·실패와 상관없이 1시간은 다시 받지 않는다.
    /// </summary>
    public async Task<StatMatcher?> RefreshIfStaleAsync()
    {
        if (!IsStatsStale)
            return null;
        _statsTimeUtc = DateTime.UtcNow;
        try
        {
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.StatsUrl, StatsFileName,
                j => TradeDataCache.TryParse(j, TradeStatsLoader.Parse), forceRefresh: true);
            if (source != TradeDataCache.FreshSource)
            {
                Log.Warn($"{Server.Id} 옵션 데이터를 다시 받지 못함: {source}");
                return null;
            }
            var stats = await Task.Run(() => TradeStatsLoader.Parse(json));
            var matcher = await Task.Run(() => new StatMatcher(stats));
            Stats = stats;
            Matcher = matcher;
            _matcherTask = Task.FromResult(matcher);
            StatusText = $"{matcher.StatCount:N0}개 ({source})";
            Log.Info($"{Server.Id} 못 찾은 옵션이 있어 옵션 데이터를 다시 받음: {StatusText}");

            // 고유 아이템·베이스 이름도 같이 늘어나므로 아이템 데이터도 다시 받는다.
            try
            {
                var (items, _) = await TradeDataCache.GetAsync(Http, Server.ItemsUrl, $"items-{Server.Id}.json",
                    j => TradeDataCache.TryParse(j, GemCatalog.Parse), forceRefresh: true);
                _gemsTask = Task.FromResult(GemCatalog.Parse(items));
                ItemsJson = items;
            }
            catch (Exception ex)
            {
                Log.Warn($"{Server.Id} 아이템 데이터를 다시 받지 못함: {ex.Message}");
            }
            return matcher;
        }
        catch (Exception ex)
        {
            Log.Warn($"{Server.Id} 옵션 데이터 다시 받기 실패: {ex.Message}");
            return null;
        }
    }

    private async Task<GemCatalog> LoadGemsAsync()
    {
        try
        {
            var (json, source) = await TradeDataCache.GetAsync(Http, Server.ItemsUrl, $"items-{Server.Id}.json",
                j => TradeDataCache.TryParse(j, GemCatalog.Parse), await NewSeasonAsync());
            var gems = GemCatalog.Parse(json);
            ItemsJson = json;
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
