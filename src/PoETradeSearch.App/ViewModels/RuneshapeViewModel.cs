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
/// PoE2 화면 왼쪽 '룬형태 조합' 패널에서 인식한 룬이 있으면 자동으로 선택해
/// 바로 만들 수 있는 조합(0개 부족)과 1개 부족 조합을 먼저 보여준다.
/// </summary>
public sealed partial class RuneshapeViewModel : ObservableObject
{
    private readonly RuneshapeCatalog _catalog;
    private readonly CurrencyCatalog _currencies;
    private readonly Func<RuneshapeScanResult>? _rescan;
    private ExchangePrices? _prices;
    private string _selectedCategory = "전체";
    private bool _suppressRefresh;

    public RuneshapeViewModel(RuneshapeCatalog? catalog = null, CurrencyCatalog? currencies = null,
                              Task<ExchangePrices>? rates = null, string hotkeyHint = "",
                              RuneshapeScanResult? initialScan = null,
                              Func<RuneshapeScanResult>? rescan = null)
    {
        _catalog = catalog ?? RuneshapeCatalog.BuiltIn;
        _currencies = currencies ?? CurrencyCatalog.Empty;
        _rescan = rescan;
        HotkeyHint = hotkeyHint;

        Runes = _catalog.Runes.Select(r => new RuneChipViewModel(r, Refresh)).ToList();
        Categories = RuneshapeCatalog.Categories
            .Select(c => new RuneshapeCategoryTab(c, c == _selectedCategory, SelectCategory))
            .ToList();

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

    [ObservableProperty] private string _searchText = "";
    /// <summary>true면 선택한 룬으로 바로 가능(0개 부족) + 1개 부족 조합을 우선 표시한다(화면 인식 시 자동 켜짐).</summary>
    [ObservableProperty] private bool _allowOneMissing;
    [ObservableProperty] private bool _onlyCraftable;
    [ObservableProperty] private bool _sortByPrice = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PinLabel))] private bool _isPinned;
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _scanStatusText = "";
    [ObservableProperty] private bool _hasScannedRunes;

    public string PinLabel => IsPinned ? "고정 ON" : "고정";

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

    [RelayCommand]
    private void TogglePin() => IsPinned = !IsPinned;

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

        if (scan.ActiveRunes.Count > 0)
        {
            var activeSet = scan.ActiveRunes.ToHashSet(StringComparer.Ordinal);
            foreach (var rune in Runes)
                if (activeSet.Contains(rune.Id))
                    rune.IsSelected = true;

            AllowOneMissing = true;
            OnlyCraftable = false;
            HasScannedRunes = true;

            var names = scan.ActiveRunes
                .Select(id => _catalog.RuneById.TryGetValue(id, out var r) ? r.ShortName : id);
            ScanStatusText = $"화면에서 보유 룬 {scan.ActiveRunes.Count}개 인식: {string.Join(" · ", names)}";
        }
        else if (scan.InactiveRunes.Count > 0)
        {
            var set = scan.InactiveRunes.ToHashSet(StringComparer.Ordinal);
            foreach (var rune in Runes)
                if (set.Contains(rune.Id))
                    rune.IsSelected = true;

            AllowOneMissing = false;
            OnlyCraftable = false;
            HasScannedRunes = true;
            var names = scan.InactiveRunes
                .Select(id => _catalog.RuneById.TryGetValue(id, out var r) ? r.ShortName : id);
            ScanStatusText = $"화면에서 룬 {scan.InactiveRunes.Count}개 인식: {string.Join(" · ", names)}";
        }
        else
        {
            AllowOneMissing = false;
            OnlyCraftable = false;
            HasScannedRunes = false;
            ScanStatusText = "화면 왼쪽 '룬형태 조합' 창에서 룬을 찾지 못했습니다 (직접 선택 가능)";
        }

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
        HasScannedRunes = false;
        ScanStatusText = "필터를 초기화했습니다";
        _selectedCategory = "전체";
        foreach (var tab in Categories)
            tab.IsSelected = tab.Name == _selectedCategory;
        foreach (var rune in Runes)
            rune.IsSelected = false;
        _suppressRefresh = false;
        Refresh();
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

        var rows = filtered.Select(rec => BuildRow(rec, selected, showMissingBadge)).ToList();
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

        var selectedNote = selected.Count > 0 ? $" · 선택 룬 {selected.Count}개" : "";
        var priceNote = _prices is not null && SortByPrice ? " · 시세순" : "";
        SummaryText = $"조합 {rows.Count}개{selectedNote}{priceNote}";
    }

    private static int CountMissing(RuneshapeRecipe rec, HashSet<string> selected) =>
        rec.Runes.Count(id => !selected.Contains(id));

    private RuneshapeRecipeRow BuildRow(RuneshapeRecipe rec, HashSet<string> selected, bool showMissingBadge)
    {
        bool dimUnmatched = selected.Count > 0 && showMissingBadge;
        var badges = rec.Runes.Select(id =>
        {
            var rune = _catalog.RuneById.GetValueOrDefault(id);
            bool hit = selected.Contains(id);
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
