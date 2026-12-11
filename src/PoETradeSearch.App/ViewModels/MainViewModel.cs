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
        if (_loading)
            return;
        Settings.Server = value.Id;
        Settings.Save();
        _ = LoadLeaguesAsync();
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
    [ObservableProperty] private string _statusText = "준비 중...";
    [ObservableProperty] private string _statsText = "거래소 데이터 불러오는 중...";
    [ObservableProperty] private Brush _statsBrush = Palette.TextFaint;
    [ObservableProperty] private bool _showElevationWarning;

    /// <summary>사용자 game-data.json에 대한 안내(어디서 읽었는지, 또는 왜 못 읽었는지).</summary>
    public string DataNote { get; }
    public bool HasDataNote => DataNote.Length > 0;

    /// <summary>화면 위 작은 "실행 중" 표시의 글자.</summary>
    public string OverlayText => $"PoE 검색기 실행 중 · {HotkeyText}";

    // ---------------- 데이터 ----------------

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // GGG는 도구가 자신을 밝히길 요구한다. User-Agent가 없는 요청은 거부된다.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoETradeSearch/" + Updater.CurrentVersion);
        return http;
    }

    private ServerContext Current => _servers[SelectedServer.Id];

    /// <summary>옵션 데이터(두 서버), 리그, 화폐 데이터를 불러오고 새 버전을 확인한다.</summary>
    public Task InitializeAsync() =>
        Task.WhenAll(LoadAllStatsAsync(), LoadLeaguesAsync(), LoadCurrenciesAsync(), CheckForUpdateAsync());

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
                _currencies[server.Id] = CurrencyCatalog.Parse(await Http.GetStringAsync(server.StaticDataUrl));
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
            LeagueStatus = "리그 목록을 받지 못했습니다: " + ex.Message;
        }
    }

    private async Task LoadAllStatsAsync()
    {
        await Task.WhenAll(_servers.Values.Select(async ctx =>
        {
            try { await ctx.GetMatcherAsync(); } catch { /* shown below */ }
            await ctx.GetGemsAsync();
        }));

        bool allOk = _servers.Values.All(s => s.Matcher is not null);
        StatsText = allOk
            ? "거래소 데이터 준비 완료"
            : "거래소 데이터 일부를 받지 못했습니다: " + string.Join(" · ",
                _servers.Values.Where(s => s.Matcher is null).Select(s => $"{s.Server.DisplayName} {s.StatusText}"));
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
            var wanted = TradeServer.For(item.Language, item.Game);
            if (wanted != SelectedServer)
            {
                _loading = true;
                SelectedServer = wanted;
                _loading = false;
                Settings.Server = wanted.Id;
                Settings.Save();
                await LoadLeaguesAsync();
            }
            var ctx = Current;

            IReadOnlyList<MatchedMod> matches;
            try
            {
                matches = (await ctx.GetMatcherAsync()).Match(item);
                // 못 찾은 옵션이 있고 데이터가 1시간 넘었으면 거래소에서 새로 받아 다시 맞춰 본다(시즌 시작 직후 대비).
                if (matches.Any(m => !m.IsMatched) && ctx.IsStatsStale)
                {
                    StatusText = "못 찾은 옵션이 있어 거래소 옵션 데이터를 새로 받는 중...";
                    if (await ctx.RefreshIfStaleAsync() is { } fresh)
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
            var currencies = CurrenciesFor(ctx.Server);
            var exchange = SearchViewModel.ExchangeItemIdFor(item, currencies) is null ? null : await GetExchangePricesAsync(item.Game, league.Id);
            // 모든 검색에 파우스트 비율도 넘겨 결과를 환산·재정렬하게 한다(그 사이 받아진다).
            var search = new SearchViewModel(item, matches, ctx.Api, currencies, await ctx.GetGemsAsync(),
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
