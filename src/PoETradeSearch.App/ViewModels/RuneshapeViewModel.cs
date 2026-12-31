using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
public sealed record RecipeRuneBadge(string Id, string Name, string IconUri, bool IsRare, bool IsMatched);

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
/// 내장 runeshapes.json(324개 조합)을 즉시 거르고, PoE2 파우스트 시세가 있으면 보상 시세도 함께 보여준다.
/// </summary>
public sealed partial class RuneshapeViewModel : ObservableObject
{
    private readonly RuneshapeCatalog _catalog;
    private readonly CurrencyCatalog _currencies;
    private ExchangePrices? _prices;
    private string _selectedCategory = "전체";
    private bool _suppressRefresh;

    public RuneshapeViewModel(RuneshapeCatalog? catalog = null, CurrencyCatalog? currencies = null,
                              Task<ExchangePrices>? rates = null, string hotkeyHint = "")
    {
        _catalog = catalog ?? RuneshapeCatalog.BuiltIn;
        _currencies = currencies ?? CurrencyCatalog.Empty;
        HotkeyHint = hotkeyHint;

        Runes = _catalog.Runes.Select(r => new RuneChipViewModel(r, Refresh)).ToList();
        Categories = RuneshapeCatalog.Categories
            .Select(c => new RuneshapeCategoryTab(c, c == _selectedCategory, SelectCategory))
            .ToList();

        Refresh();

        if (rates is not null)
            _ = AttachPricesAsync(rates);
    }

    public static string RuneIconUri(string runeId) =>
        $"pack://application:,,,/PoETradeSearch;component/Assets/Runes/{runeId}.png";

    public string HotkeyHint { get; }
    public IReadOnlyList<RuneChipViewModel> Runes { get; }
    public IReadOnlyList<RuneshapeCategoryTab> Categories { get; }
    public ObservableCollection<RuneshapeRecipeRow> Recipes { get; } = [];

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _onlyCraftable;
    [ObservableProperty] private bool _sortByPrice = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PinLabel))] private bool _isPinned;
    [ObservableProperty] private string _summaryText = "";

    public string PinLabel => IsPinned ? "고정 ON" : "고정";

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnOnlyCraftableChanged(bool value) => Refresh();
    partial void OnSortByPriceChanged(bool value) => Refresh();

    [RelayCommand]
    private void TogglePin() => IsPinned = !IsPinned;

    [RelayCommand]
    private void ClearFilters()
    {
        _suppressRefresh = true;
        SearchText = "";
        OnlyCraftable = false;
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
        var filtered = _catalog.Filter(SearchText, _selectedCategory, selected, OnlyCraftable);

        var rows = filtered.Select(rec => BuildRow(rec, selected)).ToList();
        if (SortByPrice)
            rows = rows.OrderByDescending(r => r.PriceSortValue).ToList();

        Recipes.Clear();
        foreach (var row in rows)
            Recipes.Add(row);

        var selectedNote = selected.Count > 0 ? $" · 선택한 룬 {selected.Count}개" : "";
        var priceNote = _prices is not null && SortByPrice ? " · 파우스트 시세순" : "";
        SummaryText = $"조합 {rows.Count}개{selectedNote}{priceNote}";
    }

    private RuneshapeRecipeRow BuildRow(RuneshapeRecipe rec, HashSet<string> selected)
    {
        var badges = rec.Runes.Select(id =>
        {
            var rune = _catalog.RuneById.GetValueOrDefault(id);
            return new RecipeRuneBadge(
                id,
                rune?.Name ?? id,
                RuneIconUri(id),
                rune?.Rare ?? false,
                selected.Contains(id));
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
