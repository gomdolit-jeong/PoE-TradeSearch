using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.ViewModels;

/// <summary>룬형태 조합 창 상단의 룬 선택 버튼 하나.</summary>
public sealed partial class RuneChipViewModel : ObservableObject
{
    private readonly Action _onChanged;

    public RuneChipViewModel(RuneshapeRune rune, Action onChanged)
    {
        Rune = rune;
        _onChanged = onChanged;
        IconUri = RuneshapeViewModel.RuneIconUri(rune.Id);
    }

    public RuneshapeRune Rune { get; }
    public string Id => Rune.Id;
    public string Name => Rune.Name;
    public string ShortName => Rune.ShortName;
    public bool IsRare => Rune.Rare;
    public string IconUri { get; }

    [ObservableProperty] private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _onChanged();
}

/// <summary>분류 필터 버튼 하나(전체, 화폐, 합금, 룬·핵, 고유, 젬, 기타).</summary>
public sealed partial class RuneshapeCategoryTab : ObservableObject
{
    private readonly Action<string> _select;

    public RuneshapeCategoryTab(string name, bool isSelected, Action<string> select)
    {
        Name = name;
        _isSelected = isSelected;
        _select = select;
    }

    public string Name { get; }
    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Select() => _select(Name);
}

/// <summary>'새겨진 룬' 목록의 항목 하나. 첫 항목은 룬을 고르지 않은 상태(<see cref="Id"/>가 null)다.</summary>
public sealed record InscribedRuneOption(string? Id, string Name, string? IconUri);

/// <summary>조합식 줄 안에 들어가는 룬 아이콘 하나.</summary>
public sealed record RecipeRuneBadge(string Id, string Name, string IconUri, bool IsRare, bool IsMatched, bool IsDimmed);

/// <summary>조합식 결과 한 줄.</summary>
public sealed class RuneshapeRecipeRow
{
    public required RuneshapeRecipe Recipe { get; init; }
    public required IReadOnlyList<RecipeRuneBadge> RuneBadges { get; init; }
    public string Reward => Recipe.Reward;
    public string Level => Recipe.Level;
    public string Category => Recipe.Category;
    public bool HasLevel => Recipe.Level.Length > 0;
    public string PriceText { get; init; } = "";
    public bool HasPrice => PriceText.Length > 0;
    public double PriceSortValue { get; init; }
    public int MissingCount { get; init; } = -1;
    public string MatchBadgeText => MissingCount == 0 ? "바로 가능" : MissingCount > 0 ? $"{MissingCount}개 부족" : "";
    public bool HasMatchBadge => MatchBadgeText.Length > 0;
    public Brush MatchBadgeBrush => MissingCount == 0 ? Palette.Online : Palette.Gold;
    public Brush CategoryBrush => Recipe.Category switch
    {
        "고유" => Palette.Rarity(Core.Parsing.ItemRarity.Unique),
        "화폐" => Palette.Rarity(Core.Parsing.ItemRarity.Currency),
        "젬" => Palette.Rarity(Core.Parsing.ItemRarity.Gem),
        "합금" => Palette.Gold,
        "룬·핵" => Palette.ModCrafted,
        _ => Palette.TextFaint,
    };
}

/// <summary>
/// PoE2 룬형태 조합 검색 오버레이 창의 상태와 명령.
/// PoE2 화면 왼쪽 '룬형태 조합' 패널에서 조합을 인식하면 그 조합만 시세 순으로 보여주고,
/// '화면 조합만'을 끄거나 룬을 고르면 전체 목록에서 찾는다.
/// </summary>
public sealed partial class RuneshapeViewModel : ObservableObject
{
    private const int MinSlots = 2, MaxSlots = 10;

    private readonly RuneshapeCatalog _catalog;
    private readonly CurrencyCatalog _currencies;
    private readonly Func<RuneshapeScanResult>? _rescan;
    private ExchangePrices? _prices;
    private string _selectedCategory = "전체";
    private bool _suppressRefresh;
    private HashSet<RuneshapeRecipe> _onScreen = [];

    public RuneshapeViewModel(RuneshapeCatalog? catalog = null, CurrencyCatalog? currencies = null,
                              Task<ExchangePrices>? rates = null, string hotkeyHint = "",
                              RuneshapeScanResult? initialScan = null,
                              Func<RuneshapeScanResult>? rescan = null)
    {
        _catalog = catalog ?? RuneshapeCatalog.BuiltIn;
        _currencies = currencies ?? CurrencyCatalog.Empty;
        _rescan = rescan;
        HotkeyHint = hotkeyHint;

        Runes = _catalog.Runes.Select(r => new RuneChipViewModel(r, OnRuneSelectionChanged)).ToList();
        Categories = RuneshapeCatalog.Categories
            .Select(c => new RuneshapeCategoryTab(c, c == _selectedCategory, SelectCategory))
            .ToList();

        InscribedRunes = [new(null, "선택 안 함", null), .. _catalog.Runes.Select(r => new InscribedRuneOption(r.Id, r.Name, RuneIconUri(r.Id)))];
        UpdatePositions();

        if (initialScan is not null)
            ApplyScanResult(initialScan, refreshNow: false);
        else
            ScanStatusText = "화면에 '룬형태 조합' 창이 열려 있으면 단축키로 자동 인식합니다";

        Refresh();

        if (rates is not null)
            _ = AttachPricesAsync(rates);
    }

    public static string RuneIconUri(string runeId) =>
        $"pack://application:,,,/PoETradeSearch;component/Assets/Runes/{runeId}.png";

    public string HotkeyHint { get; }
    public bool CanRescan => _rescan is not null;
    public IReadOnlyList<RuneChipViewModel> Runes { get; }
    public IReadOnlyList<RuneshapeCategoryTab> Categories { get; }
    public ObservableCollection<RuneshapeRecipeRow> Recipes { get; } = [];

    /// <summary>유적 슬롯 수 목록. 첫 항목은 '전체'이고 그다음이 2칸부터다.</summary>
    public IReadOnlyList<string> SlotCounts { get; } =
        ["전체", .. Enumerable.Range(MinSlots, MaxSlots - MinSlots + 1).Select(n => $"{n}칸")];
    public IReadOnlyList<InscribedRuneOption> InscribedRunes { get; }
    /// <summary>새겨진 룬의 자리 목록. 첫 항목은 '모름'이고, 순번이 곧 자리 번호다. 고른 슬롯 수까지만 나온다.</summary>
    public ObservableCollection<string> InscribedPositions { get; } = ["모름"];

    [ObservableProperty] private int _slotCountIndex;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasInscribedRune))] private int _inscribedRuneIndex;
    [ObservableProperty] private int _inscribedPosition;

    public bool HasInscribedRune => InscribedRuneIndex > 0;
    private int SlotCount => SlotCountIndex > 0 ? SlotCountIndex + MinSlots - 1 : 0;

    [ObservableProperty] private string _searchText = "";
    /// <summary>true면 선택한 룬으로 바로 가능(0개 부족) + 1개 부족 조합을 우선 표시한다.</summary>
    [ObservableProperty] private bool _allowOneMissing;
    [ObservableProperty] private bool _onlyCraftable;
    [ObservableProperty] private bool _sortByPrice = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PinLabel))] private bool _isPinned;
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _scanStatusText = "";
    [ObservableProperty] private bool _hasScannedRunes;
    /// <summary>화면의 '룬형태 조합' 패널에서 인식한 조합만 보여준다.</summary>
    [ObservableProperty] private bool _onlyOnScreen;

    public string PinLabel => IsPinned ? "고정 ON" : "고정";

    partial void OnSlotCountIndexChanged(int value)
    {
        UpdatePositions();
        OnRuneSelectionChanged();
    }
    partial void OnInscribedRuneIndexChanged(int value) => OnRuneSelectionChanged();
    partial void OnInscribedPositionChanged(int value) => OnRuneSelectionChanged();
    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnAllowOneMissingChanged(bool value)
    {
        if (value) OnlyCraftable = false;
        Refresh();
    }
    partial void OnOnlyCraftableChanged(bool value)
    {
        if (value) AllowOneMissing = false;
        Refresh();
    }
    partial void OnSortByPriceChanged(bool value) => Refresh();
    partial void OnOnlyOnScreenChanged(bool value) => Refresh();

    [RelayCommand]
    private void Rescan()
    {
        if (_rescan is null)
            return;
        ApplyScanResult(_rescan(), refreshNow: true);
    }

    public void ApplyScanResult(RuneshapeScanResult scan, bool refreshNow = true)
    {
        _suppressRefresh = true;
        foreach (var rune in Runes)
            rune.IsSelected = false;
        ClearRemnant();
        AllowOneMissing = false;
        OnlyCraftable = false;

        _onScreen = scan.Rows.SelectMany(r => r.Recipes).ToHashSet();
        HasScannedRunes = _onScreen.Count > 0;
        OnlyOnScreen = HasScannedRunes;

        int unknown = scan.Rows.Count(r => r.Recipes.Count == 0);
        ScanStatusText = HasScannedRunes
            ? $"화면에서 조합 {scan.Rows.Count - unknown}개 인식" + (unknown > 0 ? $" (목록에 없는 조합 {unknown}개)" : "")
            : unknown > 0
                ? $"화면의 조합 {unknown}개가 내장 목록에 없습니다 (직접 선택 가능)"
                : "화면 왼쪽 '룬형태 조합' 창을 찾지 못했습니다 (직접 선택 가능)";

        _suppressRefresh = false;
        if (refreshNow)
            Refresh();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _suppressRefresh = true;
        SearchText = "";
        OnlyCraftable = false;
        AllowOneMissing = false;
        OnlyOnScreen = false;
        HasScannedRunes = false;
        _onScreen = [];
        ScanStatusText = "필터를 초기화했습니다";
        _selectedCategory = "전체";
        foreach (var tab in Categories)
            tab.IsSelected = tab.Name == _selectedCategory;
        foreach (var rune in Runes)
            rune.IsSelected = false;
        ClearRemnant();
        _suppressRefresh = false;
        Refresh();
    }

    private void ClearRemnant()
    {
        InscribedPosition = 0;
        InscribedRuneIndex = 0;
        SlotCountIndex = 0;
    }

    /// <summary>자리 목록을 슬롯 수에 맞춘다. 목록을 통째로 바꾸면 고른 자리가 풀리므로 끝에서만 늘리고 줄인다.</summary>
    private void UpdatePositions()
    {
        int count = SlotCount > 0 ? SlotCount : MaxSlots;
        if (InscribedPosition > count)
            InscribedPosition = 0;
        while (InscribedPositions.Count > count + 1)
            InscribedPositions.RemoveAt(InscribedPositions.Count - 1);
        while (InscribedPositions.Count < count + 1)
            InscribedPositions.Add($"{InscribedPositions.Count}번째");
    }

    private void SelectCategory(string category)
    {
        if (_selectedCategory == category)
            return;
        _selectedCategory = category;
        foreach (var tab in Categories)
            tab.IsSelected = tab.Name == category;
        Refresh();
    }

    public async Task AttachPricesAsync(Task<ExchangePrices> ratesTask)
    {
        try
        {
            var prices = await ratesTask;
            if (prices.Count == 0)
                return;
            _prices = prices;
            Refresh();
        }
        catch
        {
            // 시세를 못 받아도 조합 검색은 그대로 동작한다.
        }
    }

    /// <summary>룬이나 유적 조건을 직접 고르면 전체 목록에서 찾는다.</summary>
    private void OnRuneSelectionChanged()
    {
        if (!_suppressRefresh && OnlyOnScreen)
            OnlyOnScreen = false; // 바뀌면서 새로 고친다
        else
            Refresh();
    }

    public void Refresh()
    {
        if (_suppressRefresh)
            return;

        var selected = Runes.Where(r => r.IsSelected).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<RuneshapeRecipe> filtered;
        bool showMissingBadge = selected.Count > 0 && (OnlyCraftable || AllowOneMissing);

        if (selected.Count > 0 && AllowOneMissing)
        {
            // 선택한 룬들로 바로 가능(0개 부족)하거나 1개만 더 있으면 되는 조합(단, 선택한 룬이 최소 1개 포함)
            filtered = _catalog.Filter(SearchText, _selectedCategory, new HashSet<string>(), onlyCraftable: false)
                .Where(rec =>
                {
                    int missing = CountMissing(rec, selected);
                    int matched = rec.Runes.Count - missing;
                    return matched > 0 && missing <= 1;
                })
                .ToList();
        }
        else
        {
            filtered = _catalog.Filter(SearchText, _selectedCategory, selected, OnlyCraftable);
        }

        var inscribed = HasInscribedRune ? InscribedRunes[InscribedRuneIndex] : null;
        if (SlotCount > 0 || inscribed is not null)
            filtered = filtered.Where(r => r.FitsRemnant(SlotCount, inscribed?.Id, InscribedPosition)).ToList();

        if (OnlyOnScreen)
            filtered = filtered.Where(_onScreen.Contains).ToList();

        var rows = filtered.Select(rec => BuildRow(rec, selected, inscribed?.Id, showMissingBadge)).ToList();
        if (showMissingBadge)
        {
            rows = SortByPrice
                ? rows.OrderBy(r => r.MissingCount).ThenByDescending(r => r.PriceSortValue).ToList()
                : rows.OrderBy(r => r.MissingCount).ToList();
        }
        else if (SortByPrice)
        {
            rows = rows.OrderByDescending(r => r.PriceSortValue).ToList();
        }

        Recipes.Clear();
        foreach (var row in rows)
            Recipes.Add(row);

        var screenNote = OnlyOnScreen ? " · 화면" : "";
        var selectedNote = selected.Count > 0 ? $" · 선택 룬 {selected.Count}개" : "";
        var remnantNote = (SlotCount > 0 ? $" · {SlotCount}칸 유적" : "")
            + (inscribed is null ? "" : $" · {inscribed.Name}" + (InscribedPosition > 0 ? $" {InscribedPosition}번째" : ""));
        var priceNote = _prices is not null && SortByPrice ? " · 시세순" : "";
        SummaryText = $"조합 {rows.Count}개{screenNote}{remnantNote}{selectedNote}{priceNote}";
    }

    private static int CountMissing(RuneshapeRecipe rec, HashSet<string> selected) =>
        rec.Runes.Count(id => !selected.Contains(id));

    private RuneshapeRecipeRow BuildRow(RuneshapeRecipe rec, HashSet<string> selected, string? inscribed, bool showMissingBadge)
    {
        bool dimUnmatched = selected.Count > 0 && showMissingBadge;
        var badges = rec.Runes.Select((id, i) =>
        {
            var rune = _catalog.RuneById.GetValueOrDefault(id);
            bool hit = selected.Contains(id)
                || (id == inscribed && (InscribedPosition == 0 || InscribedPosition == i + 1));
            return new RecipeRuneBadge(
                id,
                rune?.Name ?? id,
                RuneIconUri(id),
                rune?.Rare ?? false,
                hit,
                dimUnmatched && !hit);
        }).ToList();

        string priceText = "";
        double priceVal = 0;
        if (_prices is not null && _currencies.FindByName(rec.LookupName) is { } currency
            && _prices.Find(currency.Id) is { } found)
        {
            priceVal = found.ChaosValue * rec.Quantity;
            priceText = FormatPrice(priceVal, _prices);
        }

        return new RuneshapeRecipeRow
        {
            Recipe = rec,
            RuneBadges = badges,
            PriceText = priceText,
            PriceSortValue = priceVal,
            MissingCount = showMissingBadge ? CountMissing(rec, selected) : -1,
        };
    }

    private static string FormatPrice(double baseValue, ExchangePrices prices)
    {
        if (prices.DivineChaos is { } div && div > 0 && baseValue >= div)
            return $"≈ {baseValue / div:0.#} 디바인";
        if (baseValue >= 10)
            return $"≈ {Math.Round(baseValue):N0} {prices.BaseName}";
        if (baseValue >= 1)
            return $"≈ {baseValue:0.#} {prices.BaseName}";
        return $"≈ {baseValue:0.##} {prices.BaseName}";
    }
}
