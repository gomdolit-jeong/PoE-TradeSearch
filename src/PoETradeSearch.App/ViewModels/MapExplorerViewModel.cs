using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Maps;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.ViewModels;

/// <summary>콤보 상자 한 칸: 값과 보여줄 글자.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>지도 머리 줄 최소값 입력 칸 하나("아틀라스 획득물 ≥ 80").</summary>
public sealed partial class MapHeaderRow(GameData.MapHeaderDefinition definition, Action changed) : ObservableObject
{
    public GameData.MapHeaderDefinition Definition { get; } = definition;
    public string Label => Definition.Label;
    /// <summary>이 수치가 무엇인지 설명(마우스를 올리면 보임). 없으면 null.</summary>
    public string? Hint => Definition.Hint;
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

/// <summary>
/// 지도 탐색기 창. 두 가지 일을 한다.
/// 1) 판매자 찾기: 옵션 6개/8개인 희귀 지도를 거래소에서 찾아 판매자별로 묶는다(많이 파는 판매자 먼저).
/// 2) 정규식 만들기: 피할 옵션과 머리 줄 최소값으로 게임 검색창에 붙일 정규식을 만든다.
/// </summary>
public sealed partial class MapExplorerViewModel : ObservableObject
{
    private const int BatchesPerLoad = 5; // 한 번에 매물 50개(가져오기 요청 5번)

    private readonly AppSettings _settings;
    private readonly Func<Task<(IReadOnlyList<StatDefinition> Global, IReadOnlyList<StatDefinition> Kakao)>> _loadStats;
    private readonly ITradeSearchApi _api;
    private readonly string _league;
    private readonly CurrencyCatalog _currencies;
    private readonly GameData.MapExplorerData _data;
    private MapModCatalog _catalog = MapModCatalog.Empty;
    private readonly List<TradeListing> _listings = [];
    private TradeSearchResult? _lastSearch;
    private CancellationTokenSource? _cts;
    private bool _loading = true;

    public MapExplorerViewModel(AppSettings settings, ITradeSearchApi api, string league, string leagueText,
                                CurrencyCatalog currencies,
                                Func<Task<(IReadOnlyList<StatDefinition> Global, IReadOnlyList<StatDefinition> Kakao)>> loadStats)
    {
        _settings = settings;
        _api = api;
        _league = league;
        LeagueText = leagueText;
        _currencies = currencies;
        _loadStats = loadStats;
        // 예전에 복사해 둔 사용자 game-data.json에는 지도 탐색기 항목이 없을 수 있다.
        _data = GameData.Current.MapExplorer.Mods.Count > 0 ? GameData.Current.MapExplorer : GameData.BuiltIn().MapExplorer;

        var saved = settings.MapExplorer;
        _selectedModCount = ModCountOptions.FirstOrDefault(o => o.Value == saved.ModCount) ?? ModCountOptions[0];
        // 기본은 즉시 구매만: 거래소 웹의 "은신처 방문"으로 바로 갈 수 있는 매물이다.
        _wantAll = saved.WantAll;
        _headerAny = saved.HeaderAny;
        _selectedMode = ModeOptions.First(o => o.Value == TradeMode.InstantOnly);
        _selectedCorrupted = CorruptedOptions[0];
        _excludeValdo = saved.ExcludeValdo;
        _tierMinText = saved.TierMin?.ToString(CultureInfo.InvariantCulture) ?? "";
        _tierMaxText = saved.TierMax?.ToString(CultureInfo.InvariantCulture) ?? "";
        foreach (var h in _data.Headers)
        {
            var regexRow = new MapHeaderRow(h, RegexChanged)
            {
                MinText = saved.RegexMins.TryGetValue(h.Id, out var rm) ? rm.ToString(CultureInfo.InvariantCulture) : "",
            };
            RegexHeaders.Add(regexRow);
            if (h.TradeFilter is { Length: > 0 } filter)
                TradeHeaders.Add(new MapHeaderRow(h, () => { })
                {
                    MinText = saved.TradeMins.TryGetValue(filter, out var tm) ? tm.ToString(CultureInfo.InvariantCulture) : "",
                });
        }
        // 기본은 영문: TFT 같은 곳의 판매자는 영문 클라이언트라 영문 정규식을 받는다.
        var language = saved.RegexLanguage ?? "en";
        _selectedLanguage = LanguageOptions.FirstOrDefault(o => o.Value == (language == "ko" ? MapLanguage.Korean : MapLanguage.English))
                            ?? LanguageOptions[0];
        _loading = false;
    }

    public string LeagueText { get; }

    /// <summary>false = 판매자 찾기 화면, true = 정규식 화면.</summary>
    [ObservableProperty] private bool _regexTab;

    /// <summary>클립보드에 글자를 넣는다. 테스트에서는 바꿔 끼운다.</summary>
    public Action<string> SetClipboard { get; set; } = text => System.Windows.Clipboard.SetText(text);

    /// <summary>브라우저로 주소를 연다. 테스트에서는 바꿔 끼운다.</summary>
    public Action<string> OpenUrl { get; set; } = url =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>옵션 목록(두 서버의 거래소 옵션 데이터)을 불러온다.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            var (global, kakao) = await _loadStats();
            _catalog = MapModCatalog.Build(_data.Mods, global, kakao, _data.Headers, _data.AutoStarts, _data.AutoExclude);
        }
        catch (Exception ex)
        {
            Log.Error("지도 옵션 목록 로드 실패", ex);
            RegexNote = "거래소 옵션 데이터를 받지 못해 옵션 목록을 만들 수 없습니다: " + ex.Message;
            return;
        }
        var avoid = _settings.MapExplorer.Avoid.ToHashSet();
        var want = _settings.MapExplorer.Want.ToHashSet();
        _loading = true;
        _allMods.Clear();
        foreach (var mod in _catalog.Mods)
            _allMods.Add(new MapModRow(mod, RegexChanged) { IsAvoid = avoid.Contains(mod.English), IsWant = want.Contains(mod.English) });
        _loading = false;
        ApplyLanguage();
        RebuildRegex();
    }

    // ---------------- 판매자 찾기 ----------------

    public IReadOnlyList<Choice<int>> ModCountOptions { get; } =
        [new(8, "8개 (8모드)"), new(6, "6개 (6모드)"), new(0, "상관없음")];

    public IReadOnlyList<Choice<TradeMode>> ModeOptions { get; } =
    [
        new(TradeMode.InstantAndInPerson, "즉시 구매 + 직접 거래"),
        new(TradeMode.InstantOnly, "즉시 구매만"),
        new(TradeMode.InPersonOnly, "직접 거래만(접속 중)"),
        new(TradeMode.Any, "오프라인 포함"),
    ];

    public IReadOnlyList<Choice<bool?>> CorruptedOptions { get; } = [new(null, "타락 상관없음"), new(true, "타락만"), new(false, "타락 제외")];

    [ObservableProperty] private Choice<int> _selectedModCount;
    [ObservableProperty] private Choice<TradeMode>? _selectedMode;
    [ObservableProperty] private Choice<bool?>? _selectedCorrupted;
    /// <summary>발도 지도(반짝이) 제외. 6모드·8모드를 사는 사람은 발도 지도를 사지 않는다.</summary>
    [ObservableProperty] private bool _excludeValdo;
    [ObservableProperty] private string _tierMinText;
    [ObservableProperty] private string _tierMaxText;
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
        var search = new MapSellerSearch
        {
            ModCount = SelectedModCount.Value > 0 ? SelectedModCount.Value : null,
            TierMin = ParseInt(TierMinText),
            TierMax = ParseInt(TierMaxText),
            Corrupted = SelectedCorrupted?.Value,
            ExcludeValdo = ExcludeValdo,
            Mode = SelectedMode?.Value ?? TradeMode.InstantAndInPerson,
        };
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
                SellerStatus = "조건에 맞는 지도가 없습니다. 등급이나 최소값을 낮추거나 거래 방식을 '오프라인 포함'으로 바꿔 보세요.";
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

        bool korean = _api.Server.Id == "kakao";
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
        SellerStatus = $"지도 {_lastSearch.Total:N0}개 중 {_listings.Count}개를 판매자 {Sellers.Count}명으로 묶었습니다"
                       + (korean ? "" : " (글로벌 서버)");
    }

    /// <summary>그 판매자의 지도를 모두 사겠다는 귓속말을 복사한다. 게임 채팅에 붙여 넣으면 된다.</summary>
    [RelayCommand]
    private void CopyWhisper(MapSellerView? seller)
    {
        if (seller is null)
            return;
        bool korean = _api.Server.Id == "kakao";
        var text = seller.Seller.BulkWhisper(korean, LeagueText, c => CurrencyName(c, korean));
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
            var body = BuildSellerSearch().BuildQuery();
            var filters = body["query"]!["filters"]!.AsObject();
            filters["trade_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject { ["account"] = new JsonObject { ["input"] = seller.Seller.Account } },
            };
            var result = await _api.SearchAsync(_league, body);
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

    private void SaveSellerSettings()
    {
        var s = _settings.MapExplorer;
        s.ModCount = SelectedModCount.Value;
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

    [ObservableProperty] private Choice<MapLanguage> _selectedLanguage;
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
        _settings.MapExplorer.RegexLanguage = value.Value == MapLanguage.Korean ? "ko" : "en";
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
        var s = _settings.MapExplorer;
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
    }

    [RelayCommand]
    private void CopyRegex()
    {
        if (RegexText.Length == 0)
            return;
        try
        {
            SetClipboard(RegexText);
            RegexNote = "복사했습니다. 게임에서 창고나 상점 검색창에 붙여 넣으세요. 조건에 맞는 지도가 밝게 표시됩니다.";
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
            TradeApiException api => $"거래소 오류 ({api.StatusCode}): {api.ApiMessage}",
            System.Net.Http.HttpRequestException or TaskCanceledException => "거래소에 연결하지 못했습니다: " + ex.Message,
            _ => "오류: " + ex.Message,
        };
    }
}
