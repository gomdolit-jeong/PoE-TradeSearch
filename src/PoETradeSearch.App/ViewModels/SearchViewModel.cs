using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.ViewModels;

/// <summary>여러 칸 버튼으로 보이는 세 가지 선택: 상관없음 / 예 / 아니오.</summary>
public enum TriState { Any, Yes, No }

/// <summary>
/// 검색 창이 보여주고 고치는 모든 것: 아이템 조건(
/// <see cref="TradeQueryOptions.DefaultsFor"/>로 채움), 옵션 줄, 결과. <see cref="BuildOptions"/>가
/// 지금 상태를 거래소 쿼리로 되돌린다. 창은 바인딩만 한다.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly ITradeSearchApi _api;
    private readonly CurrencyCatalog _currencies;
    private string _league;
    private readonly GemCatalog.GemType? _transfiguredGem;
    private readonly string? _uniqueName;
    private readonly GemCatalog.GemType? _mercenaryWarrant;
    private readonly string? _magicBaseType;
    private Task<ExchangePrices>? _rates;
    private readonly string? _exchangeId;
    private TradeSearchResult? _lastSearch;
    private bool _simplified;
    private CancellationTokenSource? _cts;

    public SearchViewModel(ParsedItem item, IReadOnlyList<MatchedMod> matches, ITradeSearchApi api,
                           CurrencyCatalog currencies, GemCatalog? gems, string league, string leagueText,
                           ExchangePrices? exchangePrices = null, Task<ExchangePrices>? rates = null)
    {
        Item = item;
        _api = api;
        _currencies = currencies;
        _league = league;
        _rates = rates;

        if (exchangePrices is not null && ExchangeItemIdFor(item, currencies) is { } exchangeId
            && exchangePrices.DescribeValue(exchangeId) is not null)
        {
            IsExchangeItem = true;
            _exchangeId = exchangeId;
            ShowExchangePrices(exchangePrices);
        }

        var defaults = TradeQueryOptions.DefaultsFor(item, gems);
        _transfiguredGem = defaults.TransfiguredGem;
        _uniqueName = defaults.UniqueName;
        _mercenaryWarrant = defaults.MercenaryWarrant;
        _magicBaseType = defaults.MagicBaseType;

        // 머리 부분
        ItemName = (item.Foulborn ? "삿된 " : "") + (item.Name ?? item.DisplayBaseType ?? "알 수 없는 아이템");
        RarityBrush = Palette.Rarity(item.Rarity);
        RarityText = RarityName(item.Rarity);
        // 리그와 서버는 머리 오른쪽에 따로 보인다. 항목마다 따로 놓아서 두 줄로 접혀도 항목 중간에서 끊기지 않는다.
        ItemInfoParts = BuildItemInfo(item);
        ItemInfo = string.Join(" · ", ItemInfoParts);
        LeagueGameText = $"{(item.Game == GameVersion.Poe2 ? "PoE2" : "PoE1")} {api.Server.ShortName.Replace("PoE2 ", "")}";
        ShowLeague(league, leagueText);
        NameTooltip = item.Rarity == ItemRarity.Unique
            ? "고유 아이템은 이름과 베이스로 검색합니다. 옵션을 체크하면 그 수치 이상으로 굴린 것만 찾습니다."
            : null;

        // 아이템 줄
        // 마법 아이템은 이름 안에서 찾은 베이스로만 칩을 쓸 수 있다.
        BaseTypeLabel = item.MercenaryBuild is { } build
            ? (_mercenaryWarrant is not null ? $"빌드 일치: {build}" : "베이스 일치 (거래소에서 빌드를 찾지 못함)")
            : item.Rarity != ItemRarity.Magic ? $"베이스 일치: {item.BaseType}"
            : _magicBaseType is { } magicBase ? $"베이스 일치: {magicBase}"
            : "베이스 일치 (베이스를 찾지 못함)";
        UseBaseType = defaults.UseBaseType;
        // 고유, 젬, 화폐는 늘 이름/베이스로 검색하므로 칩이 하는 일이 없다.
        CanChangeBaseType = item.Rarity is ItemRarity.Rare or ItemRarity.Normal
                            || (item.Rarity == ItemRarity.Magic && _magicBaseType is not null);
        // 분열 옵션을 거래소 분열 옵션으로 찾을 수 있으면 그 줄의 "분열" 토글이 같은 일을 하므로
        // "분열된 아이템만" 칩은 보이지 않는다. 분열 옵션을 못 맞췄을 때만 칩으로 좁힌다.
        bool fracturedModSearchable = matches.Any(m => m.IsMatched && m.Source[0].Type == ModType.Fractured);
        foreach (var flag in GameData.Current.SearchableFlags.Where(f => item.HasFlag(f.Id)))
        {
            if (flag.Id == FlagIds.Fractured && fracturedModSearchable)
                continue;
            AddChip(new ChipViewModel
            {
                Kind = ChipViewModel.ChipKind.Flag, Id = flag.Id, Label = flag.Label ?? flag.Id, Tooltip = flag.Tooltip,
                // 여기까지 온 분열 칩은 분열 옵션으로 좁힐 수 없는 경우라 켜 둔다.
                IsChecked = defaults.RequiredFlags.Contains(flag.Id) || flag.Id == FlagIds.Fractured,
            });
        }
        foreach (var influence in item.Influences)
            AddChip(new ChipViewModel
            {
                Kind = ChipViewModel.ChipKind.Influence, Id = influence, Label = GameData.Current.InfluenceLabel(influence),
                IsChecked = defaults.Influences.Contains(influence),
            });
        if (defaults.Foulborn is not null)
            // 삿된 버전 → "삿된 아이템만", 일반 고유 → "삿된 아이템 제외"(삿된 버전은 옵션 하나가 없다).
            AddChip(new ChipViewModel
            {
                Kind = ChipViewModel.ChipKind.Foulborn, Id = "foulborn",
                Label = item.Foulborn ? "삿된 아이템만" : "삿된 아이템 제외",
                Tooltip = item.Foulborn
                    ? "끄면 일반 버전도 같이 찾습니다"
                    : "삿된 버전은 옵션 하나가 다른 옵션으로 바뀌어 있어 따로 뺍니다. 끄면 같이 찾습니다",
                IsChecked = true,
            });
        if (defaults.Vestigial is not null)
            AddChip(new ChipViewModel
            {
                Kind = ChipViewModel.ChipKind.Vestigial, Id = "vestigial", Label = "흔적 아이템만",
                Tooltip = "흔적 고정 속성이 붙은 아이템만 찾습니다. 끄면 일반 아이템도 같이 찾습니다",
                IsChecked = true,
            });
        if (defaults.MapReward is { } reward)
            AddChip(new ChipViewModel
            {
                Kind = ChipViewModel.ChipKind.MapReward, Id = "map_reward", Label = $"보상: {reward}",
                Tooltip = "이 고유 아이템을 완료 보상으로 주는 지도만 찾습니다 (반짝이 버전 여부는 구분하지 않음)",
                IsChecked = true,
            });

        // 거래 / 타락
        Mode = defaults.Mode;
        Corrupted = defaults.Corrupted switch { true => TriState.Yes, false => TriState.No, null => TriState.Any };

        // 수치: 아이템 레벨(스킬 군 주얼은 구간 시작값부터), 젬 레벨, 퀄리티
        bool gem = item.Rarity == ItemRarity.Gem;
        ShowItemLevel = item.ItemLevel is not null;
        ItemLevelOn = defaults.ItemLevelMin is not null;
        ItemLevelText = (defaults.ItemLevelMin ?? item.ItemLevel)?.ToString() ?? "";
        ShowGemLevel = gem;
        GemLevelOn = defaults.GemLevelMin is not null;
        GemLevelMinText = item.GemLevel?.ToString() ?? "";
        ShowQuality = gem || item.Quality is not null;
        QualityOn = defaults.QualityMin is not null;
        QualityMinText = item.Quality?.ToString() ?? "";
        // 기억 가닥: 거래소 필터는 PoE1에만 있다. 기본은 꺼 두고 값만 채운다.
        ShowMemoryStrands = item.MemoryStrands is not null && item.Game == GameVersion.Poe1;
        MemoryStrandsMinText = item.MemoryStrands?.ToString() ?? "";
        // 옵션 개수(6모드/8모드): 경로석·지도·서판에서 보인다. 기본은 꺼 두고 값만 채운다.
        var category = ItemCategories.For(item);
        ShowModCount = item.Rarity is ItemRarity.Rare or ItemRarity.Magic or ItemRarity.Normal
                       && category is "map.waystone" or "map" or "map.tablet";
        ModCountMinText = item.AffixCount?.ToString() ?? "";
        ModCountMaxText = item.AffixCount?.ToString() ?? "";

        // 홈
        // PoE2 홈은 룬 홈이라 색과 연결이 없다. 개수만 검색한다.
        IsPoe1 = item.Game == GameVersion.Poe1;
        SocketLabel = IsPoe1 ? "홈" : "룬 홈";
        ShowSockets = item.SocketCount > 0;
        SocketsOn = defaults.SocketsMin is not null || defaults.SocketColours.Any;
        SocketCountText = defaults.SocketsMin?.ToString() ?? "";
        SocketRedText = defaults.SocketColours.Red?.ToString() ?? "";
        SocketGreenText = defaults.SocketColours.Green?.ToString() ?? "";
        SocketBlueText = defaults.SocketColours.Blue?.ToString() ?? "";
        SocketWhiteText = defaults.SocketColours.White?.ToString() ?? "";
        ShowLinks = IsPoe1 && item.MaxLinks > 0;
        LinksOn = defaults.LinksMin is not null;
        LinksText = item.MaxLinks > 0 ? item.MaxLinks.ToString() : "";

        // 옵션
        foreach (var m in matches)
        {
            bool sharesStat = m.Stat is { } stat && matches.Any(o => !ReferenceEquals(o, m) && o.Stat is { } other &&
                TradeQueryBuilder.AsExplicit(other.Id) == TradeQueryBuilder.AsExplicit(stat.Id));
            var row = ModFilterRow.Create(m, item, sharesStat);
            row.StartsNewGroup = Mods.Count > 0 && Mods[^1].IsFixedMod && !row.IsFixedMod;
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ModFilterRow.Enabled))
                {
                    OnPropertyChanged(nameof(AllModsEnabled));
                    OnPropertyChanged(nameof(FixedModsEnabled));
                    OnPropertyChanged(nameof(PrefixModsEnabled));
                    OnPropertyChanged(nameof(SuffixModsEnabled));
                    OnPropertyChanged(nameof(OtherModsEnabled));
                }
            };
            Mods.Add(row);
        }
    }

    public ParsedItem Item { get; }

    // ---------------- 머리 부분 ----------------

    public string ItemName { get; }
    public string RarityText { get; }
    public Brush RarityBrush { get; }
    public string ItemInfo { get; }
    public IReadOnlyList<string> ItemInfoParts { get; }

    /// <summary>머리 오른쪽에 보이는 게임·서버("PoE2 카카오")와 리그("금단의 의식").</summary>
    public string LeagueGameText { get; }
    [ObservableProperty] private string _leagueText = "";

    /// <summary>"하드코어", "무자비", "하드코어 · 무자비". 일반 리그는 빈 글자.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLeagueMode))] private string _leagueModeText = "";
    public bool HasLeagueMode => LeagueModeText.Length > 0;
    [ObservableProperty] private Brush _leagueBadgeBrush = Palette.Gold;
    [ObservableProperty] private string _leagueBadgeTooltip = "";
    [ObservableProperty] private bool _isHardcore;

    /// <summary>지금 검색하는 리그 id.</summary>
    public string LeagueId => _league;

    /// <summary>리그 표시를 눌렀을 때 고를 수 있는 리그(이 서버의 리그 목록). 비면 바꿀 수 없다.</summary>
    public IReadOnlyList<League> Leagues { get; set; } = [];

    /// <summary>
    /// 사용자가 이 창에서 리그를 바꿨다. 메인 창의 리그 선택도 같이 바꾸고, 그 리그의 파우스트 시세를 돌려준다.
    /// </summary>
    public Func<League, Task<ExchangePrices>?>? LeagueChanged { get; set; }

    public bool CanChangeLeague => Leagues.Count > 1;

    private void ShowLeague(string league, string leagueText)
    {
        // 어느 게임, 어느 리그에서 찾는지 머리 오른쪽에 보인다. 하드코어는 빨간색으로 눈에 띄게,
        // 색만으로는 알아보기 어려워 "하드코어", "무자비" 글자도 함께 보인다.
        IsHardcore = IsHardcoreLeague(league);
        LeagueText = leagueText;
        LeagueModeText = string.Join(" · ", new[] { IsHardcore ? "하드코어" : null, IsRuthlessLeague(league) ? "무자비" : null }.OfType<string>());
        LeagueBadgeBrush = IsHardcore ? Palette.Danger : Palette.Gold;
        LeagueBadgeTooltip = $"{leagueText} 리그에서 찾습니다. 눌러서 리그를 바꿀 수 있습니다.";
    }

    /// <summary>리그를 바꾸고 그 리그에서 다시 찾는다(파우스트 아이템은 그 리그 시세를 다시 보여준다).</summary>
    public async Task ChangeLeagueAsync(League league)
    {
        if (league.Id == _league)
            return;
        _league = league.Id;
        ShowLeague(league.Id, league.Text);
        _rates = LeagueChanged?.Invoke(league);

        if (!IsExchangeItem)
        {
            await SearchAsync();
            return;
        }
        ExchangePriceText = "시세 불러오는 중...";
        ExchangeChangeText = "";
        ExchangeDivineText = "";
        try
        {
            if (_rates is not null)
                ShowExchangePrices(await _rates);
        }
        catch (Exception ex)
        {
            ExchangePriceText = "시세를 받지 못했습니다: " + ex.Message;
        }
    }

    private void ShowExchangePrices(ExchangePrices prices)
    {
        if (_exchangeId is not { } id)
            return;
        ExchangePriceText = prices.DescribeValue(id) ?? "이 리그의 시세가 없습니다";
        ExchangeChangeText = prices.Change7DaysText(id) is { } change ? $"7일 변화 {change}" : "";
        // 디바인과 기준 화폐(PoE1 카오스, PoE2 엑잘티드)는 자기 가격이 이미 그 값이다
        ExchangeDivineText = prices.DivineChaos is { } div && id != "divine" && id != prices.BaseCurrency
            ? $"기준: 1 디바인 = 약 {div:0} {prices.BaseName}"
            : "";
    }

    /// <summary>리그 id로 하드코어인지 본다("Hardcore Covens", "HC Ruthless Covens", PoE2 "HC Runes of Aldur").</summary>
    public static bool IsRuthlessLeague(string leagueId) =>
        leagueId.Contains("Ruthless", StringComparison.OrdinalIgnoreCase);

    public static bool IsHardcoreLeague(string leagueId) =>
        leagueId.Contains("Hardcore", StringComparison.OrdinalIgnoreCase)
        || leagueId.StartsWith("HC ", StringComparison.OrdinalIgnoreCase);
    public string? NameTooltip { get; }

    // ---------------- 파우스트(화폐 거래소) ----------------

    /// <summary>
    /// 파우스트에서 교환되고 poe.ninja에 시세가 있는 아이템이면 true. 그러면 창은 거래소를 검색하지 않고
    /// 그 시세를 보여준다. 이런 아이템의 거래소 매물은 적고 대부분 가격이 엉뚱하다.
    /// </summary>
    public bool IsExchangeItem { get; }
    public bool ShowTradeSearch => !IsExchangeItem;
    [ObservableProperty] private string _exchangePriceText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasExchangeChange))] private string _exchangeChangeText = "";
    public bool HasExchangeChange => ExchangeChangeText.Length > 0;
    [ObservableProperty] private string _exchangeDivineText = "";

    /// <summary>
    /// 파우스트에서 교환될 수 있는 아이템(화폐, 조각, 에센스, 카드...)이면 거래소 static id.
    /// 장비, 젬, 고유 아이템은 찾아보지 않는다.
    /// </summary>
    public static string? ExchangeItemIdFor(ParsedItem item, CurrencyCatalog currencies) =>
        item.Rarity is ItemRarity.Rare or ItemRarity.Magic or ItemRarity.Unique or ItemRarity.Gem
            ? null
            : (currencies.FindByName(item.BaseType) ?? currencies.FindByName(item.Name))?.Id;

    // ---------------- 조건 ----------------

    public string BaseTypeLabel { get; }
    public bool CanChangeBaseType { get; }
    [ObservableProperty] private bool _useBaseType;

    /// <summary>이 아이템에 해당하는 표시, 영향력, 삿된 아이템 칩.</summary>
    public ObservableCollection<ChipViewModel> Chips { get; } = [];

    [ObservableProperty] private TradeMode _mode;
    [ObservableProperty] private TriState _corrupted;

    public bool ShowItemLevel { get; }
    public bool ShowGemLevel { get; }
    public bool ShowQuality { get; }
    public bool ShowMemoryStrands { get; }
    public bool ShowModCount { get; }
    public bool ShowNumbers => ShowItemLevel || ShowGemLevel || ShowQuality || ShowMemoryStrands || ShowModCount;
    [ObservableProperty] private bool _itemLevelOn;
    [ObservableProperty] private string _itemLevelText = "";
    [ObservableProperty] private bool _gemLevelOn;
    [ObservableProperty] private string _gemLevelMinText = "";
    [ObservableProperty] private string _gemLevelMaxText = "";
    [ObservableProperty] private bool _qualityOn;
    [ObservableProperty] private string _qualityMinText = "";
    [ObservableProperty] private string _qualityMaxText = "";
    [ObservableProperty] private bool _memoryStrandsOn;
    [ObservableProperty] private string _memoryStrandsMinText = "";
    [ObservableProperty] private string _memoryStrandsMaxText = "";
    [ObservableProperty] private bool _modCountOn;
    [ObservableProperty] private string _modCountMinText = "";
    [ObservableProperty] private string _modCountMaxText = "";

    public bool ShowSockets { get; }

    /// <summary>PoE1 아이템. 홈 색 칸과 연결은 PoE1에만 있다.</summary>
    public bool IsPoe1 { get; }

    /// <summary>홈 줄 이름("홈" / PoE2 "룬 홈").</summary>
    public string SocketLabel { get; }
    public bool ShowLinks { get; }
    public bool ShowSocketRow => ShowSockets || ShowLinks;
    [ObservableProperty] private bool _socketsOn;
    [ObservableProperty] private string _socketCountText = "";
    [ObservableProperty] private string _socketRedText = "";
    [ObservableProperty] private string _socketGreenText = "";
    [ObservableProperty] private string _socketBlueText = "";
    [ObservableProperty] private string _socketWhiteText = "";
    [ObservableProperty] private bool _linksOn;
    [ObservableProperty] private string _linksText = "";

    public ObservableCollection<ModFilterRow> Mods { get; } = [];
    public bool HasMods => Mods.Count > 0 && !IsExchangeItem;
    public bool HasSearchableMods => Mods.Any(r => r.IsMatched);

    public bool HasSearchableFixedMods => Mods.Any(r => r.IsMatched && IsFixed(r));
    public bool HasSearchablePrefixMods => Mods.Any(r => r.IsMatched && IsPrefix(r));
    public bool HasSearchableSuffixMods => Mods.Any(r => r.IsMatched && IsSuffix(r));
    public bool HasSearchableOtherMods => Mods.Any(r => r.IsMatched && IsOther(r));

    /// <summary>
    /// 접두/접미를 알 수 없는 옵션 묶음의 이름. 희귀/마법을 일반 복사(Ctrl+C)하면 자리를 알 수 없어
    /// 한 묶음("접두·접미")으로, 그 밖(고유 옵션, 스컬지 등)은 "기타"로 보인다.
    /// </summary>
    public string OtherModsLabel => Item.Rarity is ItemRarity.Rare or ItemRarity.Magic ? "접두·접미" : "기타";

    private static bool IsFixed(ModFilterRow r) => r.IsFixedMod;
    private static bool IsPrefix(ModFilterRow r) => !r.IsFixedMod && r.Affix == ModAffix.Prefix;
    private static bool IsSuffix(ModFilterRow r) => !r.IsFixedMod && r.Affix == ModAffix.Suffix;
    private static bool IsOther(ModFilterRow r) => !r.IsFixedMod && r.Affix == ModAffix.Unknown;

    /// <summary>
    /// 옵션 머리의 "전체" 체크박스: 검색할 수 있는(거래소 옵션과 맞춰진) 옵션이 모두 켜져 있으면 true,
    /// 모두 꺼져 있으면 false, 일부만 켜져 있으면 null. 값을 넣으면 그 옵션들을 한꺼번에 켜거나 끈다.
    /// </summary>
    public bool? AllModsEnabled
    {
        get => GroupState(_ => true);
        set => SetGroup(_ => true, value);
    }

    /// <summary>"고정" 체크박스: 고정 옵션(내재, 인챈트)만 한꺼번에 켜고 끈다.</summary>
    public bool? FixedModsEnabled
    {
        get => GroupState(IsFixed);
        set => SetGroup(IsFixed, value);
    }

    /// <summary>"접두" 체크박스: 접두어 옵션(분열, 제작 포함)만 켜고 끈다.</summary>
    public bool? PrefixModsEnabled
    {
        get => GroupState(IsPrefix);
        set => SetGroup(IsPrefix, value);
    }

    /// <summary>"접미" 체크박스: 접미어 옵션(분열, 제작 포함)만 켜고 끈다.</summary>
    public bool? SuffixModsEnabled
    {
        get => GroupState(IsSuffix);
        set => SetGroup(IsSuffix, value);
    }

    /// <summary>접두/접미를 알 수 없는 나머지 옵션 묶음(<see cref="OtherModsLabel"/>).</summary>
    public bool? OtherModsEnabled
    {
        get => GroupState(IsOther);
        set => SetGroup(IsOther, value);
    }

    private bool? GroupState(Func<ModFilterRow, bool> inGroup)
    {
        var rows = Mods.Where(r => r.IsMatched && inGroup(r)).ToList();
        int on = rows.Count(r => r.Enabled);
        return on == 0 ? false : on == rows.Count ? true : null;
    }

    private void SetGroup(Func<ModFilterRow, bool> inGroup, bool? value)
    {
        // 일부만 켜진 상태에서 누르면 WPF가 true를 준다: 모두 켠다.
        bool enable = value ?? true;
        foreach (var row in Mods.Where(r => r.IsMatched && inGroup(r)))
            row.Enabled = enable;
    }

    // ---------------- 결과 ----------------

    public ObservableCollection<ListingView> Results { get; } = [];

    /// <summary>false = 가격 낮은 순, true = 최신순. 바꾸면 다시 검색한다.</summary>
    [ObservableProperty] private bool _newestFirst;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand), nameof(LoadMoreCommand))]
    private bool _isBusy;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))] private bool _hasMore;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(OpenWebCommand))] private bool _hasSearch;

    /// <summary>브라우저로 주소를 연다. 테스트에서는 바꿔 끼운다.</summary>
    public Action<string> OpenUrl { get; set; } = url =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    // "분열된 아이템만" 칩과 분열 옵션 줄의 "분열" 토글은 서로 건드리지 않는다:
    // 분열 옵션은 줄마다 따로 분열 옵션으로 검색한다.
    private void AddChip(ChipViewModel chip) => Chips.Add(chip);

    async partial void OnNewestFirstChanged(bool value)
    {
        if (_lastSearch is not null)
            await SearchAsync();
    }

    // ---------------- 쿼리 ----------------

    /// <summary>창의 지금 상태에 해당하는 거래소 쿼리.</summary>
    public TradeQueryOptions BuildOptions()
    {
        var options = new TradeQueryOptions
        {
            Item = Item,
            UseBaseType = UseBaseType,
            MagicBaseType = _magicBaseType,
            Mode = Mode,
            Corrupted = Corrupted switch { TriState.Yes => true, TriState.No => false, _ => null },
            ItemLevelMin = ShowItemLevel && ItemLevelOn ? ParseInt(ItemLevelText) : null,
            GemLevelMin = ShowGemLevel && GemLevelOn ? ParseInt(GemLevelMinText) : null,
            GemLevelMax = ShowGemLevel && GemLevelOn ? ParseInt(GemLevelMaxText) : null,
            QualityMin = ShowQuality && QualityOn ? ParseInt(QualityMinText) : null,
            QualityMax = ShowQuality && QualityOn ? ParseInt(QualityMaxText) : null,
            MemoryStrandsMin = ShowMemoryStrands && MemoryStrandsOn ? ParseInt(MemoryStrandsMinText) : null,
            MemoryStrandsMax = ShowMemoryStrands && MemoryStrandsOn ? ParseInt(MemoryStrandsMaxText) : null,
            AffixCountMin = ShowModCount && ModCountOn ? ParseInt(ModCountMinText) : null,
            AffixCountMax = ShowModCount && ModCountOn ? ParseInt(ModCountMaxText) : null,
            LinksMin = ShowLinks && LinksOn ? ParseInt(LinksText) : null,
            SocketsMin = ShowSockets && SocketsOn ? ParseInt(SocketCountText) : null,
            SocketColours = IsPoe1 && ShowSockets && SocketsOn
                ? new SocketColours(ParseInt(SocketRedText), ParseInt(SocketGreenText), ParseInt(SocketBlueText), ParseInt(SocketWhiteText))
                : default,
            TransfiguredGem = _transfiguredGem,
            UniqueName = _uniqueName,
            MercenaryWarrant = _mercenaryWarrant,
            NewestFirst = NewestFirst,
        };
        foreach (var chip in Chips.Where(c => c.IsChecked))
        {
            switch (chip.Kind)
            {
                case ChipViewModel.ChipKind.Flag: options.RequiredFlags.Add(chip.Id); break;
                case ChipViewModel.ChipKind.Influence: options.Influences.Add(chip.Id); break;
                case ChipViewModel.ChipKind.Foulborn: options.Foulborn = Item.Foulborn; break;
                case ChipViewModel.ChipKind.Vestigial: options.Vestigial = true; break;
                case ChipViewModel.ChipKind.MapReward: options.MapReward = Item.MapReward; break;
            }
        }
        foreach (var row in Mods)
            if (row.ToFilter() is { } f)
                options.Stats.Add(f);
        return options;
    }

    // ---------------- 명령 ----------------

    private bool CanSearch() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSearch))]
    public async Task SearchAsync()
    {
        if (IsExchangeItem)
            return; // 파우스트 아이템: 거래소 매물 대신 시세를 보여준다
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        IsBusy = true;
        Status = "검색 중...";
        Results.Clear();
        HasMore = false;
        HasSearch = false;
        _lastSearch = null;
        _simplified = false;

        try
        {
            var options = BuildOptions();
            var body = TradeQueryBuilder.Build(options);
            Services.Log.Info($"검색 요청 ({_api.Server.Id}/{_league}): {body.ToJsonString()}");
            try
            {
                _lastSearch = await _api.SearchAsync(_league, body, ct);
            }
            catch (TradeApiException ex) when (ex.StatusCode == 400
                && options.Stats.Any(s => s.Enabled && s.AlternativeIds.Count > 0))
            {
                // 비로그인 상태에서는 같은 문구 중복 옵션(count 묶음)이 많으면 거래소가 400(복잡도 초과)을 돌려준다.
                // 대표 옵션 ID 하나로 단순화해 다시 검색한다.
                Services.Log.Warn($"400 응답({ex.ApiMessage}) — 중복 옵션 묶음을 대표 ID로 단순화해 재검색");
                var simpleBody = TradeQueryBuilder.Build(options, collapseAlternatives: true);
                Services.Log.Info($"재검색 요청 ({_api.Server.Id}/{_league}): {simpleBody.ToJsonString()}");
                _lastSearch = await _api.SearchAsync(_league, simpleBody, ct);
                _simplified = true;
            }
            HasSearch = true;

            if (_lastSearch.ResultIds.Count == 0)
            {
                Status = "검색 결과가 없습니다. " + EmptyResultHint() + MissingNameNote() + SimplifiedNote();
                return;
            }
            await FetchNextAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Status = ErrorText(ex);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsBusy = false;
        }
    }

    private bool CanLoadMore() => !IsBusy && HasMore;

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private async Task LoadMoreAsync()
    {
        if (_cts is null)
            return;
        IsBusy = true;
        try
        {
            await FetchNextAsync(_cts.Token);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Status = ErrorText(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FetchNextAsync(CancellationToken ct)
    {
        if (_lastSearch is null)
            return;
        Status = "결과 불러오는 중...";
        var next = _lastSearch.ResultIds.Skip(Results.Count).Take(TradeApiClient.FetchBatchSize).ToList();
        var listings = await _api.FetchAsync(next, _lastSearch.QueryId, ct);
        var rates = await RatesAsync();

        // 싼 순서: 지금까지 불러온 결과를 모두 파우스트 비율로 환산해 다시 정렬하고(디바인 비율보다 비싼
        // 카오스 가격은 더 싼 디바인 매물 뒤로 간다), 번호를 다시 매긴다.
        IReadOnlyList<TradeListing> all = Results.Select(r => r.Listing).Concat(listings).ToList();
        if (rates is not null && !NewestFirst)
            all = ExchangePrices.SortByValue(all, l => rates.ChaosValueOf(l.PriceAmount, l.PriceCurrency));
        Results.Clear();
        foreach (var l in all)
            Results.Add(new ListingView { Listing = l, Rank = Results.Count + 1, Currencies = _currencies, Rates = rates });
        HasMore = Results.Count < _lastSearch.ResultIds.Count;
        Status = $"{_lastSearch.Total:N0}개 중 {Results.Count}개" + MissingNameNote() + SimplifiedNote();
    }

    private string SimplifiedNote() => _simplified ? " · 단순화됨" : "";

    // 한글 아이템을 글로벌에서 검색했는데 영문 이름을 몰라 뺀 조건이 있으면 알린다.
    // 카카오가 안 돼 글로벌로 바꿔 검색했으면 그것도 알린다.
    private string MissingNameNote()
    {
        var active = _api is FallbackSearchApi f ? f.Active : _api;
        if (active is not TranslatingSearchApi t)
            return "";
        var note = t.Reason is { } reason ? " · " + reason : "";
        if (t.LastMissing.Count > 0)
            note += $" (글로벌 이름을 몰라 뺀 조건: {string.Join(", ", t.LastMissing)})";
        return note;
    }

    /// <summary>몇 초 안에 오면 파우스트 비율(거래소를 검색하는 동안 같이 받는다).</summary>
    private async Task<ExchangePrices?> RatesAsync()
    {
        if (_rates is null)
            return null;
        try
        {
            if (await Task.WhenAny(_rates, Task.Delay(TimeSpan.FromSeconds(3))) != _rates)
                return null;
            var rates = await _rates;
            return rates.Count > 0 ? rates : null;
        }
        catch
        {
            return null;
        }
    }

    private bool CanOpenWeb() => HasSearch;

    [RelayCommand(CanExecute = nameof(CanOpenWeb))]
    private void OpenWeb()
    {
        if (_lastSearch is not null)
            OpenUrl(_api.WebSearchUrl(_league, _lastSearch.QueryId));
    }

    public void Cancel() => _cts?.Cancel();

    // ---------------- 도우미 ----------------

    /// <summary>결과가 없을 때 흔한 원인이 되는 조건을 짚어 줘서 무엇을 풀지 알게 한다.</summary>
    public string EmptyResultHint()
    {
        var strict = new List<string>();
        if (Corrupted == TriState.No) strict.Add("타락 제외");
        if (Corrupted == TriState.Yes) strict.Add("타락만");
        strict.AddRange(Chips.Where(c => c.IsChecked && c.Kind != ChipViewModel.ChipKind.Influence).Select(c => c.Label));
        if (Chips.Any(c => c.IsChecked && c.Kind == ChipViewModel.ChipKind.Influence)) strict.Add("영향력");
        if (ShowLinks && LinksOn) strict.Add("링크");
        if (ShowSockets && SocketsOn) strict.Add(SocketLabel);
        if (ShowGemLevel && GemLevelOn) strict.Add("젬 레벨");
        if (ShowQuality && QualityOn) strict.Add("퀄리티");
        if (ShowModCount && ModCountOn) strict.Add("옵션 개수");
        if (Mode == TradeMode.InstantOnly) strict.Add("즉시 구매만");
        if (Mode == TradeMode.InPersonOnly) strict.Add("직접 거래만");
        int mods = Mods.Count(r => r.Enabled);
        if (mods > 0) strict.Add($"옵션 {mods}개");
        return strict.Count > 0
            ? $"켜져 있는 조건({string.Join(", ", strict)}) 중 일부를 끄거나 최소값을 낮춰 보세요."
            : "거래 방식을 '오프라인 포함'으로 바꿔 보세요.";
    }

    private static int? ParseInt(string? text) => int.TryParse(text?.Trim(), out var v) ? v : null;

    private static string RarityName(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Unique => "고유",
        ItemRarity.Rare => "희귀",
        ItemRarity.Magic => "마법",
        ItemRarity.Normal => "일반",
        ItemRarity.Gem => "젬",
        ItemRarity.Currency => "화폐",
        ItemRarity.DivinationCard => "점술 카드",
        _ => "알 수 없음",
    };

    private static List<string> BuildItemInfo(ParsedItem item)
    {
        var info = new List<string>();
        if (item.Name is not null && item.BaseType is not null) info.Add(item.BaseType);
        if (item.AffixCount is { } affixes && ItemCategories.For(item) is "map.waystone" or "map") info.Add($"{affixes}모드");
        if (item.GemLevel is { } gemLevel && item.Rarity == ItemRarity.Gem) info.Add($"젬 레벨 {gemLevel}");
        if (item.Quality is { } q) info.Add($"퀄리티 {q}%");
        if (item.ItemLevel is { } ilvl) info.Add($"아이템 레벨 {ilvl}");
        if (item.MemoryStrands is { } strands) info.Add($"기억 가닥 {strands}");
        if (item.MercenaryBuild is { } build) info.Add($"빌드 {build}");
        if (item.MercenaryLevel is { } mercLevel) info.Add($"용병 레벨 {mercLevel}");
        if (item.Sockets is not null) info.Add($"소켓 {item.Sockets}");
        if (item.Corrupted) info.Add("타락");
        return info;
    }

    private static string ErrorText(Exception ex)
    {
        Services.Log.Error("거래소 검색 오류", ex);
        return ex switch
        {
            RateLimitedException r => $"요청 제한에 걸리지 않도록 {Math.Ceiling(r.Wait.TotalSeconds)}초 쉬는 중입니다. 잠시 후 다시 검색하세요.",
            TradeApiException { StatusCode: 429 } => "거래소 요청 제한에 걸렸습니다. 잠시 후 다시 시도하세요.",
            TradeApiException { StatusCode: 400 } api when IsComplexityError(api.ApiMessage) =>
                $"거래소 오류 (400): {api.ApiMessage}\n옵션을 몇 개 끄거나 설정 창에서 거래소에 로그인해 보세요.",
            TradeApiException api => $"거래소 오류 ({api.StatusCode}): {api.ApiMessage}",
            System.Net.Http.HttpRequestException or TaskCanceledException => "거래소에 연결하지 못했습니다: " + ex.Message,
            _ => "오류: " + ex.Message,
        };
    }

    internal static bool IsComplexityError(string message) =>
        message.Contains("complex", StringComparison.OrdinalIgnoreCase)
        || message.Contains("복잡", StringComparison.Ordinal)
        || message.Contains("Log in", StringComparison.OrdinalIgnoreCase)
        || message.Contains("로그인", StringComparison.Ordinal);
}
