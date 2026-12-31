using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoETradeSearch.App.Native;
using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;
using PoETradeSearch.Core.Update;

namespace PoETradeSearch.App.ViewModels;

public sealed record ScaleOption(double Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// 설정 창과 앱의 백그라운드 작업: 거래소 데이터, 단축키 → 복사 → 검색 흐름,
/// 게임 프로세스 감시. 창은 뷰가 <see cref="SearchRequested"/>를 받아서 연다.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly Dictionary<string, ServerContext> _servers =
        TradeServer.All.ToDictionary(s => s.Id, s => new ServerContext(Http, s));
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CurrencyCatalog> _currencies = new();
    private readonly ExchangePriceService _exchangePrices = new(Http);
    private readonly DispatcherTimer _gameWatcher = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _loading = true;

    // 한글 아이템을 검색할 지역. 사용자가 서버 목록에서 직접 고른 지역을 따른다(아이템 때문에 자동으로 바뀐 것은 아님).
    // 글로벌이면 카카오가 안 될 때처럼 한글 아이템도 이름을 영문으로 바꿔 글로벌에서 검색한다.
    private ClientLanguage _koreanItemRegion;

    // 카카오 거래소가 안 된다고 본 때까지(UTC). 그동안 한글 아이템은 처음부터 글로벌에서 검색한다.
    private DateTime _kakaoDownUntilUtc = DateTime.MinValue;
    private static readonly TimeSpan KakaoDownDuration = TimeSpan.FromMinutes(10);

    private const string KakaoDownReason = "카카오가 응답하지 않아 글로벌에서 검색";

    private bool KakaoDown => DateTime.UtcNow < _kakaoDownUntilUtc;

    private void MarkKakaoDown()
    {
        if (!KakaoDown)
            Log.Warn($"카카오 거래소에 연결하지 못해 {KakaoDownDuration.TotalMinutes:0}분 동안 한글 아이템을 글로벌에서 검색");
        _kakaoDownUntilUtc = DateTime.UtcNow + KakaoDownDuration;
    }

    // 게임별 한글→영문 이름 변환표와, 만들 때 쓴 두 서버 아이템 데이터(바뀌면 다시 만든다).
    private readonly Dictionary<GameVersion, (string Kakao, string Global, ItemNameTranslator Translator)> _translators = new();
    private bool _busy;
    private bool _gameSeen;

    public MainViewModel(AppSettings settings)
    {
        Settings = settings;

        // 시즌마다 바뀌는 용어와 필터: 사용자의 game-data.json이 있으면 그것, 없으면 내장 파일.
        DataNote = GameData.Load(TradeDataCache.CacheDirectory)
                   ?? (GameData.Source == "내장" ? "" : $"게임 데이터: {GameData.Source}");

        Servers = TradeServer.All;
        _selectedServer = TradeServer.FromId(settings.Server);
        _koreanItemRegion = _selectedServer.Language;
        ScaleOptions = AppSettings.UiScales.Select(s => new ScaleOption(s, $"{s * 100:0}%")).ToList();
        _selectedScale = ScaleOptions.FirstOrDefault(o => o.Value == settings.UiScale) ?? ScaleOptions[0];
        _onlyInGame = settings.OnlyInGame;
        _exitWithGame = settings.ExitWithGame;
        _showOverlay = settings.ShowOverlay;
        _loading = false;

        _gameWatcher.Tick += (_, _) => WatchGame();
        _gameWatcher.Start();
    }

    public AppSettings Settings { get; }

    /// <summary>이 아이템으로 검색 창을 열어야 한다.</summary>
    public event Action<SearchViewModel>? SearchRequested;

    /// <summary>지도 탐색기 창을 열어야 한다.</summary>
    public event Action<MapExplorerViewModel>? MapExplorerRequested;

    /// <summary>PoE2 룬형태 조합 오버레이 창을 열어야 한다.</summary>
    public event Action<RuneshapeViewModel>? RuneshapeRequested;

    /// <summary>거래소 로그인 창을 열어야 한다.</summary>
    public event Action<ClientLanguage>? LoginRequested;

    /// <summary>게임이 종료됐고 "게임을 종료하면 같이 종료"가 켜져 있다.</summary>
    public event Action? ExitRequested;

    // ---------------- 설정 ----------------

    public IReadOnlyList<TradeServer> Servers { get; }
    [ObservableProperty] private TradeServer _selectedServer;

    public ObservableCollection<League> Leagues { get; } = [];
    [ObservableProperty] private League? _selectedLeague;
    [ObservableProperty] private string _leagueStatus = "";

    public IReadOnlyList<ScaleOption> ScaleOptions { get; }
    [ObservableProperty] private ScaleOption _selectedScale;

    [ObservableProperty] private bool _onlyInGame;
    [ObservableProperty] private bool _exitWithGame;
    [ObservableProperty] private bool _showOverlay;

    partial void OnSelectedServerChanged(TradeServer value)
    {
        RefreshLoginStatus();
        OnPropertyChanged(nameof(IsPoe2Server));
        OnPropertyChanged(nameof(IsRuneshapeOverlayVisible));
        OnPropertyChanged(nameof(OverlayText));
        if (_loading)
            return;
        bool languageChanged = _koreanItemRegion != value.Language;
        _koreanItemRegion = value.Language;
        Settings.Server = value.Id;
        Settings.Save();
        _ = LoadLeaguesAsync();
        // 다른 언어 서버로 바꿨으면 그 언어의 옵션 데이터를 미리 불러 둔다.
        if (languageChanged)
            _ = LoadStatsAsync(value.Language);
    }

    partial void OnSelectedLeagueChanged(League? value)
    {
        if (_loading || value is null || value.Id == LeagueSettingFor(SelectedServer))
            return;
        if (SelectedServer.Game == GameVersion.Poe2)
            Settings.Poe2League = value.Id;
        else
            Settings.League = value.Id;
        Settings.Save();
    }

    partial void OnSelectedScaleChanged(ScaleOption value) => Save(() => Settings.UiScale = value.Value);
    partial void OnOnlyInGameChanged(bool value) => Save(() => Settings.OnlyInGame = value);
    partial void OnExitWithGameChanged(bool value) => Save(() => Settings.ExitWithGame = value);
    partial void OnShowOverlayChanged(bool value) => Save(() => Settings.ShowOverlay = value);

    private void Save(Action change)
    {
        if (_loading)
            return;
        change();
        Settings.Save();
    }

    // ---------------- 상태 ----------------

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OverlayText))] private string _hotkeyText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OverlayText))] private string _runeshapeHotkeyText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsRuneshapeOverlayVisible), nameof(OverlayText))] private GameVersion? _foregroundGame;
    [ObservableProperty] private string _statusText = "준비 중...";
    [ObservableProperty] private string _statsText = "거래소 데이터 불러오는 중...";
    [ObservableProperty] private Brush _statsBrush = Palette.TextFaint;
    [ObservableProperty] private bool _showElevationWarning;

    /// <summary>사용자 game-data.json에 대한 안내(어디서 읽었는지, 또는 왜 못 읽었는지).</summary>
    public string DataNote { get; }
    public bool HasDataNote => DataNote.Length > 0;

    /// <summary>지금 설정 창에서 고른 서버가 PoE2인지(룬형태 조합은 PoE2 전용).</summary>
    public bool IsPoe2Server => SelectedServer.Game == GameVersion.Poe2;

    /// <summary>게임 위 상태 표시에 룬 단축키를 같이 보여줄지(앞에 있는 게임 우선, 아니면 선택한 서버 기준).</summary>
    public bool IsRuneshapeOverlayVisible => (ForegroundGame ?? SelectedServer.Game) == GameVersion.Poe2;

    /// <summary>화면 위 작은 "실행 중" 표시의 글자(PoE2일 때만 룬 조합 단축키를 함께 보여준다).</summary>
    public string OverlayText => !IsRuneshapeOverlayVisible || string.IsNullOrEmpty(RuneshapeHotkeyText)
        ? $"PoE 검색기 실행 중 · {HotkeyText}"
        : $"PoE 검색기 실행 중 · 검색 {HotkeyText} · 룬 {RuneshapeHotkeyText}";

    // ---------------- 거래소 로그인 ----------------

    private string RegionName => SelectedServer.Language == ClientLanguage.Korean ? "카카오" : "글로벌";

    public bool IsCurrentRegionLoggedIn => TradeSessionStore.IsLoggedIn(SelectedServer.Language);
    public string LoginStatusText => IsCurrentRegionLoggedIn ? $"{RegionName} 로그인됨" : $"{RegionName} 비로그인";
    public Brush LoginStatusBrush => IsCurrentRegionLoggedIn ? Palette.Online : Palette.TextFaint;
    public string LoginButtonText => IsCurrentRegionLoggedIn ? "다시 로그인" : $"{RegionName} 로그인";

    [RelayCommand]
    private void LoginTrade() => LoginRequested?.Invoke(SelectedServer.Language);

    [RelayCommand]
    private void LogoutTrade()
    {
        TradeSessionStore.Clear(SelectedServer.Language);
        RefreshLoginStatus();
        StatusText = $"{RegionName} 거래소에서 로그아웃했습니다";
    }

    public void CompleteLogin(ClientLanguage language, string sessionId)
    {
        TradeSessionStore.Set(language, sessionId);
        RefreshLoginStatus();
        var region = language == ClientLanguage.Korean ? "카카오" : "글로벌";
        StatusText = $"{region} 거래소에 로그인했습니다";
    }

    private void RefreshLoginStatus()
    {
        OnPropertyChanged(nameof(IsCurrentRegionLoggedIn));
        OnPropertyChanged(nameof(LoginStatusText));
        OnPropertyChanged(nameof(LoginStatusBrush));
        OnPropertyChanged(nameof(LoginButtonText));
    }

    // ---------------- 데이터 ----------------

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient(new TradeSessionHandler()) { Timeout = TimeSpan.FromSeconds(20) };
        // GGG는 도구가 자신을 밝히길 요구한다. User-Agent가 없는 요청은 거부된다.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoETradeSearch/" + Updater.CurrentVersion);
        return http;
    }

    private ServerContext Current => _servers[SelectedServer.Id];

    /// <summary>옵션 데이터(두 서버), 리그, 화폐 데이터를 불러오고 새 버전을 확인한다.</summary>
    public Task InitializeAsync() =>
        Task.WhenAll(LoadStatsAsync(SelectedServer.Language), LoadLeaguesAsync(), LoadCurrenciesAsync(), CheckForUpdateAsync());

    // ---------------- 업데이트 ----------------

    public string VersionText { get; } = "v" + Updater.CurrentVersion;

    /// <summary>GitHub에 새 릴리스가 있으면 채워지고 업데이트 줄이 보인다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateText))]
    [NotifyCanExecuteChangedFor(nameof(InstallUpdateCommand))]
    private ReleaseInfo? _availableUpdate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallUpdateCommand))]
    [NotifyPropertyChangedFor(nameof(UpdateButtonText))]
    private bool _isUpdating;

    [ObservableProperty] private string _updateStatus = "";

    public bool HasUpdate => AvailableUpdate is not null;
    public string UpdateText => AvailableUpdate is { } r ? $"새 버전이 나왔습니다: {r.Tag} (지금 {VersionText})" : "";
    public string UpdateButtonText => IsUpdating ? "받는 중..." : "업데이트";

    /// <summary>브라우저로 주소를 연다(뷰가 바꿀 수 있고, 테스트는 그대로 둔다).</summary>
    public Action<string> OpenUrl { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private async Task CheckForUpdateAsync()
    {
        if (System.Windows.Application.Current is App && App.JustUpdated)
            UpdateStatus = $"{VersionText} 업데이트 완료";
        AvailableUpdate = await Updater.CheckAsync();
    }

    private bool CanInstallUpdate() => AvailableUpdate is not null && !IsUpdating;

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        if (AvailableUpdate is not { } release)
            return;
        if (!Updater.CanReplaceExe())
        {
            UpdateStatus = "이 폴더에는 파일을 바꿀 권한이 없어 릴리스 페이지를 열었습니다. 직접 받아 주세요.";
            OpenUrl(release.PageUrl);
            return;
        }

        IsUpdating = true;
        UpdateStatus = "새 버전을 받는 중... 0%";
        try
        {
            // 확인은 시작할 때 했다. 그 뒤에 나온 릴리스가 있으면 중간 버전 말고 그걸 받는다.
            if (await Updater.CheckAsync() is { } latest && latest.Version > release.Version)
                AvailableUpdate = release = latest;

            var progress = new Progress<double>(p => UpdateStatus = $"새 버전을 받는 중... {p * 100:0}%");
            await Updater.InstallAsync(release, progress);
            UpdateStatus = "새 버전으로 다시 시작합니다";
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Log.Error("업데이트 실패", ex);
            UpdateStatus = "업데이트하지 못했습니다: " + ex.Message;
            IsUpdating = false;
        }
    }

    [RelayCommand]
    private void OpenRepository() => OpenUrl($"https://github.com/{ReleaseInfo.Repository}");

    private async Task LoadCurrenciesAsync()
    {
        await Task.WhenAll(TradeServer.All.Select(async server =>
        {
            try
            {
                // 늘 새로 받되 캐시에도 남겨, 그 서버가 안 될 때는 캐시를 쓴다(한글 아이템을 글로벌에서 검색할 때 이름 짝짓기).
                var (json, _) = await TradeDataCache.GetAsync(Http, server.StaticDataUrl, $"static-{server.Id}.json",
                    j => TradeDataCache.TryParse(j, CurrencyCatalog.Parse), forceRefresh: true);
                _currencies[server.Id] = CurrencyCatalog.Parse(json);
            }
            catch (Exception ex)
            {
                Log.Warn($"{server.Id} 화폐 데이터 로드 실패: " + ex.Message);
            }
        }));
    }

    private CurrencyCatalog CurrenciesFor(TradeServer server) =>
        _currencies.GetValueOrDefault(server.Id) ?? CurrencyCatalog.Empty;

    /// <summary>게임별로 저장한 리그 id(PoE1과 PoE2는 리그가 다르다).</summary>
    private string? LeagueSettingFor(TradeServer server) =>
        server.Game == GameVersion.Poe2 ? Settings.Poe2League : Settings.League;

    private async Task LoadLeaguesAsync()
    {
        var server = SelectedServer;
        try
        {
            var ctx = _servers[server.Id];
            var check = await ctx.GetLeaguesAsync();
            var leagues = check.Leagues;
            if (server != SelectedServer)
                return; // 그 사이 사용자가 서버를 바꿨다
            // 새 시즌 리그가 생겼으면 한 번 그 리그로 바꾼다(지난 시즌이나 스탠다드에 머물지 않게).
            var newLeague = ctx.TakeNewLeague(check);
            if (newLeague is not null && newLeague != LeagueSettingFor(server))
            {
                if (server.Game == GameVersion.Poe2)
                    Settings.Poe2League = newLeague;
                else
                    Settings.League = newLeague;
                Settings.Save();
                Log.Info($"새 리그로 바꿈: {newLeague}");
            }
            _loading = true;
            Leagues.Clear();
            foreach (var l in leagues)
                Leagues.Add(l);
            // API는 지금 도전 리그를 먼저, 그다음 스탠다드 등을 준다. 리그 id는 두 서버가 같다.
            SelectedLeague = leagues.FirstOrDefault(l => l.Id == LeagueSettingFor(server)) ?? leagues.FirstOrDefault();
            _loading = false;
            LeagueStatus = newLeague is not null && SelectedLeague?.Id == newLeague
                ? $"새 리그 '{SelectedLeague.Text}'(으)로 바꿨습니다"
                : "";
        }
        catch (Exception ex)
        {
            _loading = false;
            Log.Error("리그 목록 로드 실패", ex);
            if (server.Language == ClientLanguage.Korean && FallbackSearchApi.IsServerDown(ex))
            {
                // 카카오가 안 된다: 다음 한글 아이템부터 글로벌에서 검색한다(그때 글로벌 리그 목록을 받는다).
                MarkKakaoDown();
                LeagueStatus = "카카오 거래소에 연결하지 못했습니다. 한글 아이템은 잠시 글로벌에서 검색합니다";
            }
            else
                LeagueStatus = "리그 목록을 받지 못했습니다: " + ex.Message;
        }
    }

    /// <summary>
    /// 고른 서버와 같은 언어의 서버(PoE1·PoE2) 옵션 데이터를 미리 불러온다. 다른 언어 서버의 데이터는
    /// 처음 필요할 때 불러온다(카카오가 안 돼서 글로벌로 검색할 때, 지도 탐색기를 열 때). 두 지역의 매물은
    /// 같고 한글 아이템은 카카오 데이터만으로 옵션을 맞추므로, 평소에는 한쪽만 메모리에 둔다.
    /// </summary>
    private async Task LoadStatsAsync(ClientLanguage language)
    {
        var servers = _servers.Values.Where(s => s.Server.Language == language).ToList();
        await Task.WhenAll(servers.Select(async ctx =>
        {
            try { await ctx.GetMatcherAsync(); } catch { /* shown below */ }
            await ctx.GetGemsAsync();
        }));

        bool allOk = servers.All(s => s.Matcher is not null);
        StatsText = allOk
            ? "거래소 데이터 준비 완료"
            : "거래소 데이터 일부를 받지 못했습니다: " + string.Join(" · ",
                servers.Where(s => s.Matcher is null).Select(s => $"{s.Server.DisplayName} {s.StatusText}"));
        StatsBrush = allOk ? Palette.Online : Palette.Danger;
    }

    // ---------------- 검색 ----------------

    /// <summary>단축키를 눌렀다: 커서 아래 아이템을 복사해 검색을 연다.</summary>
    public async Task OnHotkeyAsync()
    {
        var fg = ForegroundInfo.Current();
        if (_busy)
            return;
        if (OnlyInGame && !fg.IsGame)
            return;

        bool elevationMismatch = fg.Elevated == true && !ItemClipboardReader.SelfElevated;
        ShowElevationWarning = elevationMismatch;

        _busy = true;
        try
        {
            var text = await ItemClipboardReader.CopyItemUnderCursorAsync((ushort)Settings.HotkeyKey, TimeSpan.FromMilliseconds(700));
            if (text is null)
            {
                StatusText = elevationMismatch
                    ? "아이템을 복사하지 못했습니다. 게임이 관리자 권한으로 실행 중이라 이 프로그램도 관리자 권한으로 실행해야 합니다."
                    : "아이템을 복사하지 못했습니다. 마우스가 아이템 위에 있었나요?";
                return;
            }
            await ShowItemAsync(text, fg.Game);
        }
        catch (Exception ex)
        {
            Log.Error("단축키 처리 중 오류", ex);
            StatusText = "오류: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// 아이템 글자를 읽고, 게임과 언어에 맞는 서버를 고른 뒤 뷰에 검색 창을 열라고 알린다.
    /// 게임은 앞 창 제목(<paramref name="game"/>)을 먼저 믿고, 모르면 아이템 글자 모양으로 정한다.
    /// </summary>
    public async Task ShowItemAsync(string text, GameVersion? game = null)
    {
        try
        {
            var item = ItemTextParser.Parse(text);
            if (game is { } g)
                item.Game = g;
            // 한글 아이템이라도 사용자가 글로벌을 골라 두었으면 글로벌에서 검색한다(이름은 영문으로 바꾼다).
            // 카카오가 안 된다고 본 지 10분이 안 됐으면 자동으로 글로벌에서 검색한다.
            bool translate = item.Language == ClientLanguage.Korean
                             && (_koreanItemRegion == ClientLanguage.English || KakaoDown);
            var wanted = TradeServer.For(translate ? ClientLanguage.English : item.Language, item.Game);
            if (wanted != SelectedServer)
            {
                _loading = true;
                SelectedServer = wanted;
                _loading = false;
                // 카카오 장애로 잠깐 글로벌로 간 것은 저장하지 않는다(다시 켰을 때 글로벌에 머물지 않게).
                if (!(translate && _koreanItemRegion == ClientLanguage.Korean))
                {
                    Settings.Server = wanted.Id;
                    Settings.Save();
                }
                await LoadLeaguesAsync();
            }
            var ctx = Current;
            // 옵션 글자는 아이템 언어의 데이터로 맞춘다. stat ID는 두 서버가 같아서 글로벌 검색에 그대로 쓴다.
            var textCtx = translate ? _servers[TradeServer.For(ClientLanguage.Korean, item.Game).Id] : ctx;

            IReadOnlyList<MatchedMod> matches;
            try
            {
                matches = (await textCtx.GetMatcherAsync()).Match(item);
                // 못 찾은 옵션이 있고 데이터가 1시간 넘었으면 거래소에서 새로 받아 다시 맞춰 본다(시즌 시작 직후 대비).
                if (matches.Any(m => !m.IsMatched) && textCtx.IsStatsStale)
                {
                    StatusText = "못 찾은 옵션이 있어 거래소 옵션 데이터를 새로 받는 중...";
                    if (await textCtx.RefreshIfStaleAsync() is { } fresh)
                        matches = fresh.Match(item);
                }
            }
            catch (Exception ex)
            {
                StatusText = "거래소 옵션 데이터가 없어 검색할 수 없습니다: " + ex.Message;
                return;
            }

            if (SelectedLeague is not { } league)
            {
                StatusText = "리그를 선택해야 검색할 수 있습니다";
                return;
            }

            StatusText = $"검색: {item.Name ?? item.BaseType}";
            ITradeSearchApi api = ctx.Api;
            var currencies = CurrenciesFor(ctx.Server);
            if (item.Language == ClientLanguage.Korean && !translate)
            {
                // 카카오에서 검색하다 카카오가 안 되면 그 자리에서 글로벌로 바꿔 다시 검색한다.
                var global = _servers[TradeServer.For(ClientLanguage.English, item.Game).Id];
                var itemGame = item.Game;
                api = new FallbackSearchApi(ctx.Api,
                    async () => new TranslatingSearchApi(global.Api, await GetTranslatorAsync(itemGame)) { Reason = KakaoDownReason },
                    MarkKakaoDown);
            }
            if (translate)
            {
                api = new TranslatingSearchApi(ctx.Api, await GetTranslatorAsync(item.Game))
                {
                    Reason = _koreanItemRegion == ClientLanguage.Korean ? KakaoDownReason : null,
                };
                // 화폐 id는 두 서버가 같다. 한글 이름으로 id를 찾을 수 있게 카카오 화폐 목록을 쓴다(못 받았으면 글로벌).
                if (CurrenciesFor(textCtx.Server).All.Any())
                    currencies = CurrenciesFor(textCtx.Server);
            }
            var exchange = SearchViewModel.ExchangeItemIdFor(item, currencies) is null ? null : await GetExchangePricesAsync(item.Game, league.Id);
            // 모든 검색에 파우스트 비율도 넘겨 결과를 환산·재정렬하게 한다(그 사이 받아진다).
            var search = new SearchViewModel(item, matches, api, currencies, await textCtx.GetGemsAsync(),
                                             league.Id, league.Text, exchange, _exchangePrices.GetAsync(item.Game, league.Id))
            {
                Leagues = Leagues.ToList(),
                LeagueChanged = picked => OnSearchLeagueChanged(ctx.Server, picked),
            };
            SearchRequested?.Invoke(search);
        }
        catch (Exception ex)
        {
            Log.Error("아이템 처리 실패. 원본:\n" + text, ex);
            StatusText = "아이템을 읽지 못했습니다: " + ex.Message;
        }
    }

    /// <summary>
    /// 한글 아이템을 글로벌에서 검색할 때 쓸 한글→영문 이름 변환표. 두 서버의 아이템 데이터(카카오가 안 되면 캐시)로
    /// 만들고, 데이터가 다시 받아지면 새로 만든다. 데이터가 없으면 빈 표(이름 없이 옵션으로만 검색된다).
    /// </summary>
    private async Task<ItemNameTranslator> GetTranslatorAsync(GameVersion game)
    {
        var kakao = _servers[TradeServer.For(ClientLanguage.Korean, game).Id];
        var global = _servers[TradeServer.For(ClientLanguage.English, game).Id];
        await Task.WhenAll(kakao.GetGemsAsync(), global.GetGemsAsync());
        if (kakao.ItemsJson is not { } kakaoJson || global.ItemsJson is not { } globalJson)
            return ItemNameTranslator.Empty;
        if (_translators.TryGetValue(game, out var cached)
            && ReferenceEquals(cached.Kakao, kakaoJson) && ReferenceEquals(cached.Global, globalJson))
            return cached.Translator;

        // 화폐 이름은 두 서버의 같은 id로 확실히 짝지어지므로 정렬의 기준점으로 준다.
        var globalCurrencies = CurrenciesFor(global.Server);
        var anchors = CurrenciesFor(kakao.Server).All
            .Select(c => (Korean: c.Name, English: globalCurrencies.Find(c.Id)?.Name))
            .Where(p => p.English is not null && p.English != p.Korean)
            .Select(p => KeyValuePair.Create(p.Korean, p.English!))
            .ToList();
        // 스킬 부여 옵션의 스킬 이름도 기준점이 된다(고유 아이템이 없는 젬 묶음용). 옵션 데이터가 없으면 건너뛴다.
        try
        {
            await Task.WhenAll(kakao.GetMatcherAsync(), global.GetMatcherAsync());
            anchors.AddRange(ItemNameTranslator.GrantedSkillAnchors(kakao.Stats, global.Stats));
        }
        catch (Exception ex)
        {
            Log.Warn($"{game} 스킬 이름 기준점 없이 이름표를 만듦: {ex.Message}");
        }
        try
        {
            var translator = await Task.Run(() => ItemNameTranslator.Build(kakaoJson, globalJson, anchors));
            Log.Info($"{game} 한글→영문 이름 {translator.Count:N0}개");
            _translators[game] = (kakaoJson, globalJson, translator);
            return translator;
        }
        catch (Exception ex)
        {
            Log.Warn($"{game} 한글→영문 이름표를 만들지 못함: {ex.Message}");
            return ItemNameTranslator.Empty;
        }
    }

    /// <summary>
    /// 검색 창에서 리그를 바꿨다: 메인 창의 리그도 같은 리그로 바꿔(게임별로 저장된다) 다음 검색도
    /// 그 리그에서 하고, 그 리그의 파우스트 시세를 돌려준다.
    /// </summary>
    private Task<ExchangePrices>? OnSearchLeagueChanged(TradeServer server, League picked)
    {
        if (server == SelectedServer && Leagues.FirstOrDefault(l => l.Id == picked.Id) is { } same)
            SelectedLeague = same;
        return _exchangePrices.GetAsync(server.Game, picked.Id);
    }

    /// <summary>
    /// 화폐류 아이템의 파우스트 시세. 최대 몇 초만 기다린다(리그별 첫 로드만 그만큼 걸린다).
    /// 받지 못하면 예전처럼 거래소에서 검색한다.
    /// </summary>
    private async Task<ExchangePrices?> GetExchangePricesAsync(GameVersion game, string league)
    {
        try
        {
            var task = _exchangePrices.GetAsync(game, league);
            if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(6))) != task)
            {
                Log.Warn("파우스트 시세가 늦어 거래소 검색으로 진행");
                return null;
            }
            return await task;
        }
        catch (Exception ex)
        {
            Log.Warn("파우스트 시세 실패: " + ex.Message);
            return null;
        }
    }

    // ---------------- 지도 탐색기 ----------------

    /// <summary>
    /// 지도 탐색기를 연다. 판매자는 지금 고른 서버와 리그에서 찾고, 정규식용 옵션 문구는 두 서버(영문, 한글)의
    /// 거래소 옵션 데이터에서 가져온다.
    /// </summary>
    [RelayCommand]
    private void OpenMapExplorer()
    {
        if (SelectedLeague is not { } league)
        {
            StatusText = "리그를 선택해야 지도 탐색기를 열 수 있습니다";
            return;
        }
        var ctx = Current;
        var vm = new MapExplorerViewModel(Settings, ctx.Api, league.Id, league.Text, CurrenciesFor(ctx.Server), LoadMapStatsAsync)
        {
            Leagues = Leagues.ToList(),
            ServerChanged = OnMapServerChangedAsync,
            LeagueChanged = OnMapLeagueChanged,
        };
        MapExplorerRequested?.Invoke(vm);
    }

    // ---------------- 룬형태 조합 (PoE2 전용) ----------------

    /// <summary>
    /// 룬 조합 전역 단축키는 PoE2가 앞에 있을 때(또는 룬 창이 열려 있을 때)만 활성화한다.
    /// PoE1이나 브라우저(Ctrl+R 새로고침)의 키 입력을 가로채지 않도록 한다.
    /// </summary>
    public bool ShouldActivateRuneshapeHotkey(GameVersion? foregroundGame, bool isRuneshapeWindowOpen) =>
        isRuneshapeWindowOpen
        || foregroundGame == GameVersion.Poe2
        || (!OnlyInGame && foregroundGame != GameVersion.Poe1 && SelectedServer.Game == GameVersion.Poe2);

    public bool ShouldHandleRuneshapeHotkey() =>
        ShouldActivateRuneshapeHotkey(ForegroundInfo.Current().Game, isRuneshapeWindowOpen: false);

    [RelayCommand]
    public void OpenRuneshape() => OpenRuneshapeWithScan(null, null);

    public void OpenRuneshapeFromGame(IntPtr gameHwnd)
    {
        RuneshapeScanResult? scan = null;
        if (gameHwnd != IntPtr.Zero)
        {
            try { scan = RuneshapeScreenScanner.ScanWindow(gameHwnd); }
            catch (Exception ex) { Log.Warn("룬형태 화면 인식 실패: " + ex.Message); }
        }
        Func<RuneshapeScanResult>? rescan = gameHwnd != IntPtr.Zero
            ? () => RuneshapeScreenScanner.ScanWindow(gameHwnd)
            : null;
        OpenRuneshapeWithScan(scan, rescan);
    }

    private void OpenRuneshapeWithScan(RuneshapeScanResult? scan, Func<RuneshapeScanResult>? rescan)
    {
        var poe2League = SelectedServer.Game == GameVersion.Poe2 && SelectedLeague is not null
            ? SelectedLeague.Id
            : Settings.Poe2League;
        Task<ExchangePrices>? rates = !string.IsNullOrWhiteSpace(poe2League)
            ? _exchangePrices.GetAsync(GameVersion.Poe2, poe2League)
            : null;
        var currencies = CurrenciesFor(TradeServer.Kakao2);
        var hint = string.IsNullOrEmpty(RuneshapeHotkeyText)
            ? "Esc 닫기 · 고정 ON 시 바깥 클릭 유지"
            : $"{RuneshapeHotkeyText} 토글 · Esc 닫기 · 고정 ON 시 유지";
        RuneshapeRequested?.Invoke(new RuneshapeViewModel(RuneshapeCatalog.BuiltIn, currencies, rates, hint, scan, rescan));
    }

    /// <summary>지도 탐색기에서 서버를 바꿨다: 메인 창 서버도 바꾸고, 그 서버에서 저장해 둔 리그를 고른다.</summary>
    private async Task<MapExplorerTarget> OnMapServerChangedAsync(TradeServer server)
    {
        var ctx = _servers[server.Id];
        var leagues = await ctx.Api.GetLeaguesAsync();
        if (leagues.Count == 0)
            throw new InvalidOperationException("리그 목록이 비어 있습니다");
        // 메인 창도 같은 서버로(리그는 LoadLeaguesAsync가 같은 규칙으로 고른다).
        SelectedServer = server;
        var league = leagues.FirstOrDefault(l => l.Id == LeagueSettingFor(server)) ?? leagues[0];
        return new MapExplorerTarget(ctx.Api, leagues, league, CurrenciesFor(server));
    }

    /// <summary>지도 탐색기에서 리그를 바꿨다: 같은 서버면 메인 창 리그도 바꾼다(설정에 저장됨).</summary>
    private void OnMapLeagueChanged(TradeServer server, League picked)
    {
        if (server == SelectedServer && Leagues.FirstOrDefault(l => l.Id == picked.Id) is { } same)
        {
            SelectedLeague = same;
            return;
        }
        // 메인 창 리그 목록이 아직 바뀌는 중이면 설정에만 저장한다(목록을 다 받으면 이 리그를 고른다).
        if (server.Game == GameVersion.Poe2)
            Settings.Poe2League = picked.Id;
        else
            Settings.League = picked.Id;
        Settings.Save();
    }

    /// <summary>지도 탐색기 옵션 목록에 쓸 두 서버(영문, 한글)의 거래소 옵션 데이터. PoE2는 trade2 데이터.</summary>
    private async Task<(IReadOnlyList<StatDefinition> Global, IReadOnlyList<StatDefinition> Kakao)> LoadMapStatsAsync(GameVersion game)
    {
        var global = _servers[TradeServer.For(ClientLanguage.English, game).Id];
        var kakao = _servers[TradeServer.For(ClientLanguage.Korean, game).Id];
        await global.GetMatcherAsync(); // 영문 문구가 기준이라 없으면 실패
        try { await kakao.GetMatcherAsync(); }
        catch { /* 한글 문구 없이 영문만 쓴다 */ }
        return (global.Stats, kakao.Stats);
    }

    // ---------------- 게임 프로세스 ----------------

    private static bool IsGameProcess(Process p) =>
        p.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);

    /// <summary>실행 중인 걸 본 게임이 끝나면 앱을 닫으라고 알린다(옵션이 켜져 있을 때).</summary>
    private void WatchGame()
    {
        bool running;
        try
        {
            var processes = Process.GetProcesses();
            running = processes.Any(IsGameProcess);
            foreach (var p in processes) p.Dispose();
        }
        catch
        {
            return;
        }

        if (running)
        {
            _gameSeen = true;
            return;
        }
        if (_gameSeen && ExitWithGame)
        {
            Log.Info("게임이 종료되어 함께 종료");
            _gameWatcher.Stop();
            ExitRequested?.Invoke();
        }
    }

    /// <summary>이 앱은 아닌데 PoE가 이미 관리자 권한으로 실행 중이면 미리 경고한다.</summary>
    public void CheckRunningGameElevation()
    {
        if (ItemClipboardReader.SelfElevated)
        {
            ShowElevationWarning = false;
            return;
        }
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (!IsGameProcess(p))
                        continue;
                    ShowElevationWarning = NativeMethods.IsProcessElevated((uint)p.Id) == true;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("게임 프로세스 확인 실패: " + ex.Message);
        }
    }

    [RelayCommand]
    private static void RunAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            // 사용자가 UAC 창에서 "아니요"를 눌렀거나 실행에 실패했다.
            Log.Warn("관리자 권한 실행 취소 또는 실패: " + ex.Message);
        }
    }

    public void Stop() => _gameWatcher.Stop();
}
