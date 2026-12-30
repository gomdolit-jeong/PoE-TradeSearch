using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Maps;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.ViewModels;

/// <summary>콤보 상자 한 칸: 값과 보여줄 글자.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>지도 머리 줄 최소값 입력 칸 하나("아틀라스 획득물 ≥ 80").</summary>
/// <summary>판매자 찾기의 영향 선택지 하나(쉐이퍼, 엘더, 정복자, 태초자).</summary>
public sealed partial class MapImplicitChoiceRow : ObservableObject
{
    private readonly GameData.MapImplicitChoice _choice;

    public MapImplicitChoiceRow(GameData.MapImplicitChoice choice)
    {
        _choice = choice;
        // 세부 종류 목록: 맨 앞 "전체"(null)는 그 영향 전체.
        VariantOptions = choice.Variants.Count == 0 ? []
            : new[] { new Choice<GameData.MapImplicitChoice?>(null, "전체") }
                .Concat(choice.Variants.Select(v => new Choice<GameData.MapImplicitChoice?>(v, v.Label))).ToList();
        _selectedVariant = VariantOptions.FirstOrDefault();
    }

    public string Label => _choice.Label;

    /// <summary>검색할 고정 옵션 id: 세부 종류를 골랐으면 그것, 아니면 그 영향 전체.</summary>
    public IReadOnlyList<string> Stats => SelectedVariant?.Value?.Stats ?? _choice.Stats;

    /// <summary>세부 종류(엘더 점령자, 정복자). 없으면 빈 목록.</summary>
    public IReadOnlyList<Choice<GameData.MapImplicitChoice?>> VariantOptions { get; }
    public bool HasVariants => VariantOptions.Count > 0;

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private Choice<GameData.MapImplicitChoice?>? _selectedVariant;

    // 세부 종류를 고르면 그 영향도 켠다.
    partial void OnSelectedVariantChanged(Choice<GameData.MapImplicitChoice?>? value)
    {
        if (value?.Value is not null)
            IsChecked = true;
    }
}

public sealed partial class MapHeaderRow(GameData.MapHeaderDefinition definition, Action changed) : ObservableObject
{
    public GameData.MapHeaderDefinition Definition { get; } = definition;
    public string Label => Definition.Label;
    /// <summary>이 수치가 무엇인지 설명(마우스를 올리면 보임). 없으면 null.</summary>
    public string? Hint => Definition.Hint;
    /// <summary>입력 칸 뒤 단위("%" 또는 빈 글자).</summary>
    public string Unit => Definition.Unit;
    [ObservableProperty] private string _minText = "";
    partial void OnMinTextChanged(string value) => changed();
    public int? Min => int.TryParse(MinText.Trim(), out var v) && v > 0 ? v : null;
}

/// <summary>지도 옵션 한 줄. 피할 목록과 원하는 목록에 같은 줄이 나오고, 한쪽을 켜면 다른 쪽은 꺼진다.</summary>
public sealed partial class MapModRow(MapModEntry entry, Action changed) : ObservableObject
{
    public MapModEntry Entry { get; } = entry;
    /// <summary>목록에는 늘 한글(없으면 영문)로 보여준다. 정규식 언어와 상관없다.</summary>
    public string Text => Entry.DisplayText;

    /// <summary>한글 아래에 작게 붙이는 영문 문구(TFT 같은 영문 판매자와 맞춰 볼 때). 한글이 없으면 비운다.</summary>
    public string EnglishText => Entry.Korean is null ? "" : Entry.English;
    [ObservableProperty] private bool _isAvoid;
    [ObservableProperty] private bool _isWant;

    partial void OnIsAvoidChanged(bool value)
    {
        if (value) IsWant = false;
        changed();
    }

    partial void OnIsWantChanged(bool value)
    {
        if (value) IsAvoid = false;
        changed();
    }
}

/// <summary>판매자 한 명의 줄: 몇 개를 얼마에 파는지.</summary>
public sealed class MapSellerView
{
    public required MapSeller Seller { get; init; }
    public required string TotalText { get; init; }
    public required string CheapestText { get; init; }
    public string Name => Seller.Character is { } c ? $"{c}  ({Seller.Account})" : Seller.Account;
    public string CountText => $"{Seller.Count}개";
    public Brush OnlineColor => Seller.Online ? Palette.Online : Palette.TextFaint;
}

/// <summary>지도 탐색기가 다루는 아이템: PoE1 지도, PoE2 경로석, PoE2 서판.</summary>
public enum MapKind { Map, Waystone, Tablet }

/// <summary>지도 탐색기에서 서버를 바꿨을 때 쓸 것: 그 서버의 거래소, 리그 목록, 고른 리그, 화폐 이름.</summary>
public sealed record MapExplorerTarget(ITradeSearchApi Api, IReadOnlyList<League> Leagues, League League, CurrencyCatalog Currencies);

/// <summary>
/// 지도 탐색기 창. 두 가지 일을 한다.
/// 1) 판매자 찾기: 옵션 6개/8개인 희귀 지도를 거래소에서 찾아 판매자별로 묶는다(많이 파는 판매자 먼저).
/// 2) 정규식 만들기: 피할 옵션과 머리 줄 최소값으로 게임 검색창에 붙일 정규식을 만든다.
/// PoE2 서버에서는 지도 대신 경로석과 서판을 다룬다(game-data.json의 waystoneExplorer, tabletExplorer).
/// </summary>
public sealed partial class MapExplorerViewModel : ObservableObject
{
    private const int BatchesPerLoad = 5; // 한 번에 매물 50개(가져오기 요청 5번)

    private readonly AppSettings _settings;
    private readonly Func<GameVersion, Task<(IReadOnlyList<StatDefinition> Global, IReadOnlyList<StatDefinition> Kakao)>> _loadStats;
    private ITradeSearchApi _api;
    private string _league;
    private CurrencyCatalog _currencies;
    private GameData.MapExplorerData _data = new();
    private MapKind _kind;
    private int _catalogVersion;
    private MapModCatalog _catalog = MapModCatalog.Empty;
    private readonly List<TradeListing> _listings = [];
    private TradeSearchResult? _lastSearch;
    private CancellationTokenSource? _cts;
    private bool _loading = true;

    public MapExplorerViewModel(AppSettings settings, ITradeSearchApi api, string league, string leagueText,
                                CurrencyCatalog currencies,
                                Func<GameVersion, Task<(IReadOnlyList<StatDefinition> Global, IReadOnlyList<StatDefinition> Kakao)>> loadStats)
    {
        _settings = settings;
        _api = api;
        _league = league;
        _currencies = currencies;
        ShowLeague(league, leagueText);
        _loadStats = loadStats;
        // 기본은 즉시 구매만: 거래소 웹의 "은신처 방문"으로 바로 갈 수 있는 매물이다.
        _selectedMode = ModeOptions.First(o => o.Value == TradeMode.InstantOnly);
        _selectedCorrupted = CorruptedOptions[0];
        _kind = KindFor(api.Server);
        LoadProfile();
        _loading = false;
    }

    // ---------------- 무엇을 찾는지 (지도 / 경로석 / 서판) ----------------

    /// <summary>지금 화면의 설정 저장 칸(지도, 경로석, 서판이 따로).</summary>
    private AppSettings.MapExplorerSettings Saved => _kind switch
    {
        MapKind.Waystone => _settings.WaystoneExplorer,
        MapKind.Tablet => _settings.TabletExplorer,
        _ => _settings.MapExplorer,
    };

    /// <summary>서버의 게임에 맞는 아이템: PoE1은 지도, PoE2는 마지막에 본 경로석/서판.</summary>
    private MapKind KindFor(TradeServer server) =>
        server.Game != GameVersion.Poe2 ? MapKind.Map
        : _settings.Poe2MapKind == "tablet" ? MapKind.Tablet : MapKind.Waystone;

    public MapKind Kind => _kind;
    public bool IsPoe2 => _api.Server.Game == GameVersion.Poe2;

    /// <summary>PoE2에서 경로석(false)과 서판(true) 중 무엇을 보는지. 바꾸면 화면을 다시 만든다.</summary>
    public bool TabletMode
    {
        get => _kind == MapKind.Tablet;
        set
        {
            if (!IsPoe2 || value == (_kind == MapKind.Tablet))
                return;
            _ = SwitchKindAsync(value ? MapKind.Tablet : MapKind.Waystone);
        }
    }

    /// <summary>화면과 귓속말에 쓰는 아이템 이름("지도", "경로석", "서판").</summary>
    public string ItemWord => _data.ItemWord;
    public bool HasModCount => _data.ModCounts.Count > 0;
    public bool HasTier => _data.HasTier;

    /// <summary>등급 칸을 보일지. 베이스(악몽 지도 등)를 고르면 등급이 하나로 정해지므로 숨긴다.</summary>
    public bool ShowTier => HasTier && SelectedBaseType?.Value is null;
    public bool HasFoilFilter => _data.FoilFilter;

    /// <summary>발도 지도 제외를 보일지. 악몽 지도에는 반짝이 변형이 없어 숨긴다.</summary>
    public bool ShowFoilFilter => HasFoilFilter && SelectedBaseType?.Value is null;
    public bool HasBaseTypes => _data.BaseTypes.Count > 0;

    /// <summary>
    /// PoE1 지도는 베이스가 악몽 지도 하나뿐이라 콤보 상자 대신 체크박스("악몽 지도만")로 고른다.
    /// 서판처럼 종류가 여럿이면 콤보 상자로 고른다.
    /// </summary>
    public bool HasBaseTypeCheck => _kind == MapKind.Map && _data.BaseTypes.Count == 1;
    public bool ShowBaseTypeCombo => HasBaseTypes && !HasBaseTypeCheck;
    public string BaseTypeCheckText => HasBaseTypeCheck ? $"{_data.BaseTypes[0].Ko}만" : "";

    /// <summary>"악몽 지도만" 체크박스: 켜면 그 베이스만, 끄면 일반 지도(베이스 전체).</summary>
    public bool BaseTypeChecked
    {
        get => SelectedBaseType?.Value is not null;
        set => SelectedBaseType = value ? BaseTypeOptions.ElementAtOrDefault(1) : BaseTypeOptions.FirstOrDefault();
    }

    /// <summary>판매자 찾기 탭. 탭 라디오 버튼이 쓴다.</summary>
    public bool SellerTab
    {
        get => !RegexTab;
        set
        {
            if (value) RegexTab = false;
        }
    }

    /// <summary>영향 선택지(쉐이퍼, 엘더, 정복자, 태초자). 고른 영향의 고정 옵션이 있는 지도만 찾는다. 안 고르면 조건 없음.</summary>
    public ObservableCollection<MapImplicitChoiceRow> ImplicitChoices { get; } = [];

    /// <summary>true면 고른 영향이 모두 있는 지도(태초자 + 엘더), false면 하나라도 있는 지도.</summary>
    [ObservableProperty] private bool _influenceAll;

    /// <summary>영향 선택 칸을 보일지(PoE1 지도).</summary>
    public bool HasInfluence => _kind == MapKind.Map && ImplicitChoices.Count > 0;

    public bool HasHeaders => _data.Headers.Count > 0;
    public bool SellerUsesWantMods => _data.SellerUsesWantMods;
    public string TierLabel => $"{_data.ItemWord} 등급";
    public string SellerFooterText =>
        $"'귓속말 복사'는 그 판매자의 {_data.ItemWord} 매물을 모두 사겠다는 귓속말을 복사합니다. '거래소에서 보기'는 그 판매자 매물만 거래소 웹에 엽니다. "
        + "즉시 구매 매물은 웹에서 로그인한 뒤 '은신처 방문'을 누르면 게임에서 판매자 은신처로 이동합니다.";
    public string SellerTabText => _kind switch
    {
        MapKind.Map => "지도 판매자 찾기",
        _ => $"{_data.ItemWord} 판매자 찾기",
    };
    public string SellerWantNote => $"'정규식 만들기'에서 '원하는 옵션'으로 고른 옵션이 붙은 {_data.ItemWord}만 찾습니다"
                                    + (WantCount > 0 ? $" (지금 {WantCount}개, {(WantAll ? "모두" : "하나라도")})" : " (지금은 고른 옵션 없음)");

    /// <summary>
    /// 지금 아이템(<see cref="_kind"/>)의 데이터와 저장해 둔 설정으로 판매자 찾기·정규식 칸을 다시 만든다.
    /// 옵션 목록은 <see cref="InitializeAsync"/>가 거래소 데이터로 따로 채운다.
    /// </summary>
    private void LoadProfile()
    {
        _loading = true;
        var current = GameData.Current;
        GameData.MapExplorerData Pick(Func<GameData, GameData.MapExplorerData> get)
        {
            // 예전에 복사해 둔 사용자 game-data.json에는 이 항목이 없을 수 있다.
            var d = get(current);
            return d.Mods.Count > 0 || d.AutoStarts.Count > 0 || d.AutoContains.Count > 0 ? d : get(GameData.BuiltIn());
        }
        _data = _kind switch
        {
            MapKind.Waystone => Pick(g => g.WaystoneExplorer),
            MapKind.Tablet => Pick(g => g.TabletExplorer),
            _ => Pick(g => g.MapExplorer),
        };

        var saved = Saved;
        ModCountOptions = _data.ModCounts.Select(n => new Choice<int>(n, $"{n}개 ({n}모드)"))
            .Append(new Choice<int>(0, "상관없음")).ToList();
        SelectedModCount = ModCountOptions.FirstOrDefault(o => o.Value == saved.ModCount) ?? ModCountOptions[0];
        BaseTypeOptions = new[] { new Choice<string?>(null, $"{_data.ItemWord} 종류 전체") }
            .Concat(_data.BaseTypes.Select(b => new Choice<string?>(b.En, b.Ko))).ToList();
        // PoE1 지도는 열 때마다 일반 지도(악몽 지도만 꺼짐)에서 시작한다. 서판 종류는 저장한 것을 쓴다.
        SelectedBaseType = (_kind == MapKind.Map && _data.BaseTypes.Count == 1 ? null : BaseTypeOptions.FirstOrDefault(o => o.Value == saved.BaseType))
                           ?? BaseTypeOptions[0];
        WantAll = saved.WantAll;
        HeaderAny = saved.HeaderAny;
        ExcludeValdo = saved.ExcludeValdo;
        TierMinText = saved.TierMin?.ToString(CultureInfo.InvariantCulture) ?? "";
        TierMaxText = saved.TierMax?.ToString(CultureInfo.InvariantCulture) ?? "";
        ImplicitChoices.Clear();
        InfluenceAll = false;
        if (_data.ImplicitTab is { } implicitTab)
        {
            // 예전 형식(선택지 없이 옵션 하나)은 그 옵션 하나짜리 선택지로 만든다.
            var choices = implicitTab.Choices.Count > 0 ? implicitTab.Choices
                : implicitTab.Stat is { Length: > 0 } stat ? [new GameData.MapImplicitChoice(implicitTab.Label, [stat])] : [];
            foreach (var choice in choices)
                ImplicitChoices.Add(new MapImplicitChoiceRow(choice));
        }
        RegexHeaders.Clear();
        TradeHeaders.Clear();
        foreach (var h in _data.Headers)
        {
            RegexHeaders.Add(new MapHeaderRow(h, RegexChanged)
            {
                MinText = saved.RegexMins.TryGetValue(h.Id, out var rm) ? rm.ToString(CultureInfo.InvariantCulture) : "",
            });
            if (h.TradeFilter is { Length: > 0 } filter)
                TradeHeaders.Add(new MapHeaderRow(h, () => { })
                {
                    MinText = saved.TradeMins.TryGetValue(filter, out var tm) ? tm.ToString(CultureInfo.InvariantCulture) : "",
                });
        }
        // 기본은 영문: TFT 같은 곳의 판매자는 영문 클라이언트라 영문 정규식을 받는다.
        var language = saved.RegexLanguage ?? "en";
        SelectedLanguage = LanguageOptions.FirstOrDefault(o => o.Value == (language == "ko" ? MapLanguage.Korean : MapLanguage.English))
                           ?? LanguageOptions[0];
        _allMods.Clear();
        VisibleMods.Clear();
        _catalog = MapModCatalog.Empty;
        RegexText = "";
        RegexInfo = "";
        _loading = false;

        foreach (var name in new[]
                 {
                     nameof(Kind), nameof(IsPoe2), nameof(TabletMode), nameof(ItemWord), nameof(HasModCount), nameof(HasTier), nameof(ShowTier), nameof(ShowFoilFilter),
                     nameof(HasBaseTypeCheck), nameof(ShowBaseTypeCombo), nameof(BaseTypeCheckText), nameof(SellerTab), nameof(BaseTypeChecked),
                     nameof(HasInfluence),
                     nameof(HasFoilFilter), nameof(HasBaseTypes), nameof(HasHeaders), nameof(SellerUsesWantMods), nameof(TierLabel), nameof(SellerTabText), nameof(SellerFooterText),
                     nameof(SellerWantNote), nameof(AvoidCount), nameof(WantCount),
                 })
            OnPropertyChanged(name);
    }

    /// <summary>PoE2에서 경로석과 서판을 바꾼다.</summary>
    private async Task SwitchKindAsync(MapKind kind)
    {
        _kind = kind;
        _settings.Poe2MapKind = kind == MapKind.Tablet ? "tablet" : "waystone";
        _settings.Save();
        LoadProfile();
        ResetResults();
        await InitializeAsync();
    }

    // ---------------- 서버와 리그 (오른쪽 위 표시) ----------------

    /// <summary>PoE1 서버에서는 지도, PoE2 서버에서는 경로석과 서판을 찾는다.</summary>
    public IReadOnlyList<TradeServer> Servers { get; } = TradeServer.All;

    /// <summary>지금 서버의 리그 목록(오른쪽 위 메뉴).</summary>
    public IReadOnlyList<League> Leagues { get; set; } = [];

    /// <summary>서버를 바꿀 때 그 서버의 거래소와 리그를 준다(메인 창의 서버도 같이 바뀐다).</summary>
    public Func<TradeServer, Task<MapExplorerTarget>>? ServerChanged { get; set; }

    /// <summary>리그를 바꿨다고 메인 창에 알린다.</summary>
    public Action<TradeServer, League>? LeagueChanged { get; set; }

    public TradeServer Server => _api.Server;
    public string LeagueId => _league;

    [ObservableProperty] private string _leagueGameText = "";
    [ObservableProperty] private string _leagueText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLeagueMode))] private string _leagueModeText = "";
    public bool HasLeagueMode => LeagueModeText.Length > 0;
    [ObservableProperty] private Brush _leagueBadgeBrush = Palette.Gold;
    [ObservableProperty] private string _leagueBadgeTooltip = "";

    private void ShowLeague(string league, string leagueText)
    {
        // 검색 창과 같은 모양: 하드코어는 빨간색, "하드코어", "무자비" 글자도 같이 보인다.
        bool hardcore = SearchViewModel.IsHardcoreLeague(league);
        LeagueGameText = $"{(_api.Server.Game == GameVersion.Poe2 ? "PoE2" : "PoE1")} {_api.Server.ShortName.Replace("PoE2 ", "")}";
        LeagueText = leagueText;
        LeagueModeText = string.Join(" · ", new[] { hardcore ? "하드코어" : null, SearchViewModel.IsRuthlessLeague(league) ? "무자비" : null }.OfType<string>());
        LeagueBadgeBrush = hardcore ? Palette.Danger : Palette.Gold;
        LeagueBadgeTooltip = $"{_api.Server.DisplayName} · {leagueText} 리그에서 찾습니다. 눌러서 서버나 리그를 바꿀 수 있습니다.";
    }

    /// <summary>서버(카카오/글로벌)를 바꾼다. 그 서버에서 저장해 둔 리그로 맞추고 찾은 결과는 비운다.</summary>
    public async Task ChangeServerAsync(TradeServer server)
    {
        if (server == _api.Server || ServerChanged is null)
            return;
        try
        {
            var target = await ServerChanged(server);
            _api = target.Api;
            _currencies = target.Currencies;
            Leagues = target.Leagues;
            _league = target.League.Id;
            ShowLeague(target.League.Id, target.League.Text);
            OnPropertyChanged(nameof(Server));
            // 다른 게임으로 넘어가면 지도 ↔ 경로석/서판 화면과 옵션 목록을 다시 만든다.
            var kind = KindFor(server);
            bool rebuild = kind != _kind || (server.Game == GameVersion.Poe2) != (_data.Category != "map");
            if (rebuild)
            {
                _kind = kind;
                LoadProfile();
            }
            ResetResults();
            if (rebuild)
                await InitializeAsync();
        }
        catch (Exception ex)
        {
            Log.Error("지도 탐색기 서버 바꾸기 실패", ex);
            SellerStatus = $"{server.DisplayName} 리그 목록을 받지 못했습니다: {ex.Message}";
        }
    }

    /// <summary>리그를 바꾼다. 메인 창 리그도 같이 바뀌고, 찾은 결과는 비운다.</summary>
    public void ChangeLeague(League league)
    {
        if (league.Id == _league)
            return;
        _league = league.Id;
        ShowLeague(league.Id, league.Text);
        LeagueChanged?.Invoke(_api.Server, league);
        ResetResults();
    }

    /// <summary>다른 서버·리그의 결과가 남지 않게 비운다.</summary>
    private void ResetResults()
    {
        _cts?.Cancel();
        Sellers.Clear();
        _listings.Clear();
        _lastSearch = null;
        HasMore = false;
        SellerStatus = $"{LeagueGameText} · {LeagueText} 리그로 바꿨습니다. 다시 찾아 주세요.";
    }

    /// <summary>false = 판매자 찾기 화면, true = 정규식 화면.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SellerTab))] private bool _regexTab;

    /// <summary>클립보드에 글자를 넣는다. 테스트에서는 바꿔 끼운다.</summary>
    public Action<string> SetClipboard { get; set; } = text => System.Windows.Clipboard.SetText(text);

    /// <summary>브라우저로 주소를 연다. 테스트에서는 바꿔 끼운다.</summary>
    public Action<string> OpenUrl { get; set; } = url =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>옵션 목록(두 서버의 거래소 옵션 데이터)을 불러온다.</summary>
    public async Task InitializeAsync()
    {
        int version = ++_catalogVersion;
        var data = _data;
        MapModCatalog catalog;
        try
        {
            var (global, kakao) = await _loadStats(_api.Server.Game);
            catalog = MapModCatalog.Build(data.Mods, global, kakao, data.Headers, data.AutoStarts, data.AutoExclude, data.AutoContains, data.OtherLines);
        }
        catch (Exception ex)
        {
            Log.Error("지도 옵션 목록 로드 실패", ex);
            RegexNote = "거래소 옵션 데이터를 받지 못해 옵션 목록을 만들 수 없습니다: " + ex.Message;
            return;
        }
        // 그 사이 서버나 경로석/서판을 바꿨으면 이 목록은 버린다.
        if (version != _catalogVersion)
            return;
        _catalog = catalog;
        var avoid = Saved.Avoid.ToHashSet();
        var want = Saved.Want.ToHashSet();
        _loading = true;
        _allMods.Clear();
        foreach (var mod in _catalog.Mods)
            _allMods.Add(new MapModRow(mod, RegexChanged) { IsAvoid = avoid.Contains(mod.English), IsWant = want.Contains(mod.English) });
        _loading = false;
        ApplyLanguage();
        RebuildRegex();
    }

    // ---------------- 판매자 찾기 ----------------

    [ObservableProperty] private IReadOnlyList<Choice<int>> _modCountOptions = [];

    /// <summary>판매자 찾기의 베이스(서판 종류, PoE1 악몽 지도). 값은 영문 이름, null이면 전체.</summary>
    [ObservableProperty] private IReadOnlyList<Choice<string?>> _baseTypeOptions = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowTier), nameof(ShowFoilFilter), nameof(BaseTypeChecked))]
    private Choice<string?>? _selectedBaseType;

    public IReadOnlyList<Choice<TradeMode>> ModeOptions { get; } =
    [
        new(TradeMode.InstantAndInPerson, "즉시 구매 + 직접 거래"),
        new(TradeMode.InstantOnly, "즉시 구매만"),
        new(TradeMode.InPersonOnly, "직접 거래만(접속 중)"),
        new(TradeMode.Any, "오프라인 포함"),
    ];

    public IReadOnlyList<Choice<bool?>> CorruptedOptions { get; } = [new(null, "타락 상관없음"), new(true, "타락만"), new(false, "타락 제외")];

    [ObservableProperty] private Choice<int>? _selectedModCount;
    [ObservableProperty] private Choice<TradeMode>? _selectedMode;
    [ObservableProperty] private Choice<bool?>? _selectedCorrupted;
    /// <summary>발도 지도(반짝이) 제외. 6모드·8모드를 사는 사람은 발도 지도를 사지 않는다.</summary>
    [ObservableProperty] private bool _excludeValdo;
    [ObservableProperty] private string _tierMinText = "";
    [ObservableProperty] private string _tierMaxText = "";
    public ObservableCollection<MapHeaderRow> TradeHeaders { get; } = [];

    public ObservableCollection<MapSellerView> Sellers { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindSellersCommand), nameof(LoadMoreSellersCommand))]
    private bool _isBusy;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(LoadMoreSellersCommand))] private bool _hasMore;
    [ObservableProperty] private string _sellerStatus = "조건을 고르고 '판매자 찾기'를 누르세요. 많이 파는 판매자가 위에 옵니다.";

    /// <summary>지금 화면 조건의 거래소 검색.</summary>
    public MapSellerSearch BuildSellerSearch()
    {
        var baseType = _data.BaseTypes.FirstOrDefault(b => b.En == SelectedBaseType?.Value);
        var search = new MapSellerSearch
        {
            Category = _data.Category,
            // 영향 지도(태초자 등)는 마법·일반 지도로도 많이 팔려서 희귀도 조건을 뺀다.
            Rarity = ImplicitChoices.Any(c => c.IsChecked) ? null : _data.Rarity,
            // 카카오 거래소는 한글 이름, 글로벌은 영문 이름으로 찾는다.
            BaseType = baseType is null ? null : _api.Server.Language == ClientLanguage.Korean ? baseType.Ko : baseType.En,
            ModCount = HasModCount && SelectedModCount?.Value > 0 ? SelectedModCount.Value : null,
            // 악몽 지도는 거래소에서 모두 16티어라, 17티어 등을 적어 두면 0건이 된다. 베이스를 고르면 등급 조건을 뺀다.
            TierMin = ShowTier ? ParseInt(TierMinText) : null,
            TierMax = ShowTier ? ParseInt(TierMaxText) : null,
            Corrupted = SelectedCorrupted?.Value,
            ExcludeValdo = ShowFoilFilter && ExcludeValdo,
            Mode = SelectedMode?.Value ?? TradeMode.InstantAndInPerson,
            WantAll = WantAll,
        };
        // 고른 영향 중 하나라도(또는 모두). 안 골랐으면 영향 조건 없음(일반 지도).
        var picked = ImplicitChoices.Where(c => c.IsChecked).ToList();
        foreach (var choice in picked)
            search.InfluenceGroups.Add(choice.Stats);
        search.InfluenceAll = picked.Count > 1 && InfluenceAll;
        if (_data.SellerUsesWantMods)
            foreach (var row in _allMods.Where(m => m.IsWant))
                search.WantMods.Add(row.Entry.StatIds);
        foreach (var row in TradeHeaders)
            if (row.Min is { } min && row.Definition.TradeFilter is { } filter)
                search.HeaderMins[filter] = min;
        return search;
    }

    private bool CanSearch() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSearch))]
    public async Task FindSellersAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SaveSellerSettings();

        IsBusy = true;
        HasMore = false;
        Sellers.Clear();
        _listings.Clear();
        _lastSearch = null;
        SellerStatus = "검색 중...";
        try
        {
            var body = BuildSellerSearch().BuildQuery();
            Log.Info($"지도 판매자 검색 ({_api.Server.Id}/{_league}): {body.ToJsonString()}");
            _lastSearch = await _api.SearchAsync(_league, body, ct);
            if (_lastSearch.ResultIds.Count == 0)
            {
                SellerStatus = $"조건에 맞는 {ItemWord} 매물이 없습니다. 조건을 줄이거나 거래 방식을 '오프라인 포함'으로 바꿔 보세요.";
                return;
            }
            await FetchMoreAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SellerStatus = ErrorText(ex);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsBusy = false;
        }
    }

    private bool CanLoadMore() => !IsBusy && HasMore;

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private async Task LoadMoreSellersAsync()
    {
        if (_cts is null)
            return;
        IsBusy = true;
        try
        {
            await FetchMoreAsync(_cts.Token);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            SellerStatus = ErrorText(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>매물을 50개 더 가져와 판매자별로 다시 묶는다. 요청 제한에 걸리면 기다렸다가 이어서 받는다.</summary>
    private async Task FetchMoreAsync(CancellationToken ct)
    {
        if (_lastSearch is null)
            return;
        for (int batch = 0; batch < BatchesPerLoad && _listings.Count < _lastSearch.ResultIds.Count; batch++)
        {
            SellerStatus = $"매물 불러오는 중... {_listings.Count}/{_lastSearch.ResultIds.Count}";
            var next = _lastSearch.ResultIds.Skip(_listings.Count).Take(TradeApiClient.FetchBatchSize).ToList();
            try
            {
                var fetched = await _api.FetchAsync(next, _lastSearch.QueryId, ct);
                if (fetched.Count == 0)
                    break;
                _listings.AddRange(fetched);
            }
            catch (RateLimitedException r)
            {
                SellerStatus = $"거래소 요청 제한: {Math.Ceiling(r.Wait.TotalSeconds)}초 기다렸다가 이어서 받습니다...";
                await Task.Delay(r.Wait, ct);
                batch--;
            }
        }

        bool korean = _api.Server.Language == ClientLanguage.Korean;
        Sellers.Clear();
        foreach (var seller in MapSeller.Group(_listings))
        {
            var cheapest = seller.Listings.Where(l => l.PriceAmount is not null).MinBy(l => l.PriceAmount);
            Sellers.Add(new MapSellerView
            {
                Seller = seller,
                TotalText = string.Join(" + ", seller.Totals.Select(t => $"{Format(t.Amount)} {CurrencyName(t.Currency, true)}")),
                CheapestText = cheapest is null ? "" : $"최저 {Format(cheapest.PriceAmount!.Value)} {CurrencyName(cheapest.PriceCurrency!, true)}",
            });
        }
        HasMore = _listings.Count < _lastSearch.ResultIds.Count;
        SellerStatus = $"{ItemWord} {_lastSearch.Total:N0}개 중 {_listings.Count}개를 판매자 {Sellers.Count}명으로 묶었습니다"
                       + (korean ? "" : " (글로벌 서버)");
    }

    /// <summary>그 판매자의 지도를 모두 사겠다는 귓속말을 복사한다. 게임 채팅에 붙여 넣으면 된다.</summary>
    [RelayCommand]
    private void CopyWhisper(MapSellerView? seller)
    {
        if (seller is null)
            return;
        bool korean = _api.Server.Language == ClientLanguage.Korean;
        var text = seller.Seller.BulkWhisper(korean, LeagueText, c => CurrencyName(c, korean), _data.ItemWord, _data.EnglishWord);
        try
        {
            SetClipboard(text);
            SellerStatus = $"귓속말을 복사했습니다: {seller.Seller.Character ?? seller.Seller.Account}";
        }
        catch (Exception ex)
        {
            SellerStatus = "클립보드에 복사하지 못했습니다: " + ex.Message;
        }
    }

    /// <summary>
    /// 거래소 웹에서 그 판매자의 매물만 연다. 즉시 구매 매물은 거기서 로그인한 상태로 "은신처 방문"을 누르면
    /// 게임 안에서 판매자 은신처로 이동한다.
    /// </summary>
    [RelayCommand]
    private async Task OpenSellerAsync(MapSellerView? seller)
    {
        if (seller is null || IsBusy)
            return;
        IsBusy = true;
        try
        {
            var search = BuildSellerSearch();
            var body = search.BuildQuery();
            AddAccountFilter(body, seller.Seller.Account);
            TradeSearchResult result;
            try
            {
                result = await _api.SearchAsync(_league, body);
            }
            catch (TradeApiException ex) when (ex.StatusCode == 400 && SearchViewModel.IsComplexityError(ex.ApiMessage))
            {
                // PoE2 비로그인 상태에서는 판매자(account) 필터까지 더하면 복잡도 제한(400)에 걸릴 수 있다.
                // 판매자 + 기본 분류/베이스/등급만으로 단순화해 웹을 연다.
                Log.Warn($"판매자 웹 열기 400({ex.ApiMessage}) — 조건을 단순화해 재시도");
                result = await _api.SearchAsync(_league, BuildSimpleSellerWebQuery(search, seller.Seller.Account));
                SellerStatus = $"{seller.Seller.Character ?? seller.Seller.Account} 판매자의 {ItemWord} 매물을 열었습니다 (비로그인 조건 제한으로 일부 조건 제외)";
            }
            OpenUrl(_api.WebSearchUrl(_league, result.QueryId));
        }
        catch (Exception ex)
        {
            SellerStatus = ErrorText(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void AddAccountFilter(JsonObject body, string account)
    {
        var filters = (body["query"]!["filters"] ??= new JsonObject()).AsObject();
        filters["trade_filters"] = new JsonObject
        {
            ["filters"] = new JsonObject { ["account"] = new JsonObject { ["input"] = account } },
        };
    }

    private static JsonObject BuildSimpleSellerWebQuery(MapSellerSearch search, string account)
    {
        var simple = new MapSellerSearch
        {
            Category = search.Category,
            Rarity = null,
            BaseType = search.BaseType,
            TierMin = search.TierMin,
            TierMax = search.TierMax,
            ExcludeValdo = false,
            Mode = search.Mode,
        };
        var body = simple.BuildQuery();
        AddAccountFilter(body, account);
        return body;
    }

    private void SaveSellerSettings()
    {
        var s = Saved;
        s.ModCount = SelectedModCount?.Value ?? 0;
        s.BaseType = SelectedBaseType?.Value;
        s.TierMin = ParseInt(TierMinText);
        s.TierMax = ParseInt(TierMaxText);
        s.ExcludeValdo = ExcludeValdo;
        s.TradeMins = TradeHeaders.Where(r => r.Min is not null && r.Definition.TradeFilter is not null)
            .ToDictionary(r => r.Definition.TradeFilter!, r => r.Min!.Value);
        _settings.Save();
    }

    // ---------------- 정규식 ----------------

    public IReadOnlyList<Choice<MapLanguage>> LanguageOptions { get; } =
        [new(MapLanguage.English, "영문 클라이언트"), new(MapLanguage.Korean, "한글 클라이언트")];

    [ObservableProperty] private Choice<MapLanguage> _selectedLanguage = null!; // LoadProfile이 생성자에서 채운다
    [ObservableProperty] private string _modFilter = "";
    [ObservableProperty] private string _regexText = "";
    [ObservableProperty] private string _regexInfo = "";
    [ObservableProperty] private bool _regexTooLong;
    [ObservableProperty] private string _regexNote = "";

    private readonly List<MapModRow> _allMods = [];

    /// <summary>검색어에 맞는 옵션(체크한 옵션은 위로).</summary>
    public ObservableCollection<MapModRow> VisibleMods { get; } = [];
    public ObservableCollection<MapHeaderRow> RegexHeaders { get; } = [];

    public int AvoidCount => _allMods.Count(m => m.IsAvoid);
    public int WantCount => _allMods.Count(m => m.IsWant);

    /// <summary>원하는 옵션: false = 하나라도 있으면, true = 모두 있어야.</summary>
    [ObservableProperty] private bool _wantAll;

    partial void OnWantAllChanged(bool value) => RegexChanged();

    /// <summary>최소 수치: false = 모두 맞아야, true = 하나라도 맞으면.</summary>
    [ObservableProperty] private bool _headerAny;

    partial void OnHeaderAnyChanged(bool value) => RegexChanged();

    partial void OnSelectedLanguageChanged(Choice<MapLanguage> value)
    {
        if (_loading)
            return;
        Saved.RegexLanguage = value.Value == MapLanguage.Korean ? "ko" : "en";
        _settings.Save();
        ApplyLanguage();
        RebuildRegex();
    }

    partial void OnModFilterChanged(string value) => RefreshVisibleMods();

    private void ApplyLanguage()
    {
        RefreshVisibleMods();
    }

    private void RefreshVisibleMods()
    {
        var words = ModFilter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        VisibleMods.Clear();
        foreach (var row in _allMods.Where(r => words.All(w =>
                     r.Text.Contains(w, StringComparison.OrdinalIgnoreCase) || r.Entry.English.Contains(w, StringComparison.OrdinalIgnoreCase))))
            VisibleMods.Add(row);
    }

    private void RegexChanged()
    {
        if (_loading)
            return;
        var s = Saved;
        s.Avoid = _allMods.Where(m => m.IsAvoid).Select(m => m.Entry.English).ToList();
        s.Want = _allMods.Where(m => m.IsWant).Select(m => m.Entry.English).ToList();
        s.WantAll = WantAll;
        s.HeaderAny = HeaderAny;
        s.RegexMins = RegexHeaders.Where(r => r.Min is not null).ToDictionary(r => r.Definition.Id, r => r.Min!.Value);
        _settings.Save();
        RebuildRegex();
    }

    private void RebuildRegex()
    {
        var request = new MapRegexRequest();
        request.Avoid.AddRange(_allMods.Where(m => m.IsAvoid).Select(m => m.Entry));
        request.Want.AddRange(_allMods.Where(m => m.IsWant).Select(m => m.Entry));
        request.WantAll = WantAll;
        request.HeaderAny = HeaderAny;
        foreach (var row in RegexHeaders)
            if (row.Min is { } min)
                request.HeaderMins[row.Definition.Id] = min;

        var result = MapRegexBuilder.Build(request, SelectedLanguage.Value, _catalog, _data.Headers);
        RegexText = result.Regex;
        RegexTooLong = result.TooLong;
        var info = $"{result.Length}/{MapRegexResult.GameLimit}자 · 피할 옵션 {request.Avoid.Count}개 · 원하는 옵션 {request.Want.Count}개";
        if (result.TooLong) info += " · 게임 검색창 글자 수를 넘었습니다. 옵션을 줄이세요";
        if (result.Skipped.Count > 0) info += " · 이 언어 글자를 몰라 뺀 조건: " + string.Join(", ", result.Skipped);
        RegexInfo = info;
        OnPropertyChanged(nameof(AvoidCount));
        OnPropertyChanged(nameof(WantCount));
        OnPropertyChanged(nameof(SellerWantNote));
    }

    [RelayCommand]
    private void CopyRegex()
    {
        if (RegexText.Length == 0)
            return;
        try
        {
            SetClipboard(RegexText);
            RegexNote = $"복사했습니다. 게임에서 창고나 상점 검색창에 붙여 넣으세요. 조건에 맞는 {ItemWord}만 밝게 표시됩니다.";
        }
        catch (Exception ex)
        {
            RegexNote = "클립보드에 복사하지 못했습니다: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ClearMods()
    {
        _loading = true;
        foreach (var row in _allMods)
        {
            row.IsAvoid = false;
            row.IsWant = false;
        }
        _loading = false;
        RegexChanged();
    }

    public void Cancel() => _cts?.Cancel();

    // ---------------- 도우미 ----------------

    private string CurrencyName(string currency, bool korean)
    {
        if (!korean)
            return currency;
        return GameData.Current.CurrencyNames.FirstOrDefault(n => string.Equals(n.Key, currency, StringComparison.OrdinalIgnoreCase)).Value
               ?? _currencies.Find(currency)?.Name ?? currency;
    }

    private static string Format(double v) => v.ToString(v == Math.Floor(v) ? "0" : "0.##", CultureInfo.InvariantCulture);

    private static int? ParseInt(string? text) => int.TryParse(text?.Trim(), out var v) ? v : null;

    private static string ErrorText(Exception ex)
    {
        Log.Error("지도 판매자 검색 오류", ex);
        return ex switch
        {
            RateLimitedException r => $"요청 제한에 걸리지 않도록 {Math.Ceiling(r.Wait.TotalSeconds)}초 쉬는 중입니다. 잠시 후 다시 하세요.",
            TradeApiException { StatusCode: 429 } => "거래소 요청 제한에 걸렸습니다. 잠시 후 다시 시도하세요.",
            TradeApiException { StatusCode: 400 } api when SearchViewModel.IsComplexityError(api.ApiMessage) =>
                $"거래소 오류 (400): {api.ApiMessage}\n비로그인 검색은 조건 개수 제한이 있습니다. 타락이나 최소 수치 조건을 줄여 보세요.",
            TradeApiException api => $"거래소 오류 ({api.StatusCode}): {api.ApiMessage}",
            System.Net.Http.HttpRequestException or TaskCanceledException => "거래소에 연결하지 못했습니다: " + ex.Message,
            _ => "오류: " + ex.Message,
        };
    }
}
