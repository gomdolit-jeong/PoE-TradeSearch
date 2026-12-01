using PoETradeSearch.App.ViewModels;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>Faustus (Currency Exchange) prices from poe.ninja: parsing, wording and which items get one.</summary>
public class ExchangePriceTests
{
    // Shape of https://poe.ninja/poe1/api/economy/exchange/current/overview (trimmed).
    private const string CurrencyOverview = """
        {"core":{"items":[],"rates":{"divine":0.005839},"primary":"chaos","secondary":"divine"},
         "lines":[
          {"id":"chaos","primaryValue":1,"volumePrimaryValue":12558343,"sparkline":{"totalChange":2.81,"data":[]}},
          {"id":"divine","primaryValue":171.3,"sparkline":{"totalChange":-2.76,"data":[]}},
          {"id":"mirror","primaryValue":187085,"sparkline":{"totalChange":54.29,"data":[]}},
          {"id":"alt","primaryValue":0.125,"sparkline":{"totalChange":0.1,"data":[]}},
          {"id":"exalted","primaryValue":1.11}
         ],"items":[]}
        """;

    private const string FragmentOverview = """
        {"core":{"items":[],"rates":{"divine":0.005839}},
         "lines":[{"id":"simulacrum","primaryValue":39.2,"sparkline":{"totalChange":-24.21,"data":[]}}],"items":[]}
        """;

    private static readonly ExchangePrices Prices = ExchangePrices.Parse([CurrencyOverview, FragmentOverview, """{"lines":[]}"""]);

    [Fact]
    public void Parses_all_categories_and_the_divine_rate()
    {
        Assert.Equal(6, Prices.Count);
        Assert.Equal(171.3, Prices.DivineChaos!.Value, 1);
        Assert.Equal(39.2, Prices.Find("simulacrum")!.ChaosValue);
        Assert.Null(Prices.Find("exalted")!.Change7Days);
    }

    [Theory]
    [InlineData("divine", "약 171 카오스 · 7일 -3%")]
    [InlineData("mirror", "약 1,092 디바인 (187,085 카오스) · 7일 +54%")]
    [InlineData("simulacrum", "약 39.2 카오스 · 7일 -24%")]
    [InlineData("alt", "1 카오스에 약 8개")]
    [InlineData("exalted", "약 1.11 카오스")]
    public void Describes_in_the_unit_that_reads_best(string id, string expected) =>
        Assert.Equal(expected, Prices.Describe(id));

    [Fact]
    public void Nothing_for_chaos_itself_or_unknown_items()
    {
        Assert.Null(Prices.Describe("chaos"));
        Assert.Null(Prices.Describe("no-such-item"));
        Assert.Null(ExchangePrices.Empty.Describe("divine"));
    }

    private static readonly CurrencyCatalog KoreanStatic = CurrencyCatalog.Parse("""
        {"result":[
          {"id":"Currency","label":"화폐","entries":[{"id":"divine","text":"신성한 오브"},{"id":"chaos","text":"카오스 오브"}]},
          {"id":"Fragments","label":"조각","entries":[{"id":"simulacrum","text":"시뮬라크럼"}]}
        ]}
        """);

    private static SearchViewModel Create(string text, ExchangePrices? prices = null) =>
        new(ItemTextParser.Parse(text), [], new NoApi(), KoreanStatic, null, "Covens", "마녀단", prices);

    private static string? IdOf(string text) => SearchViewModel.ExchangeItemIdFor(ItemTextParser.Parse(text), KoreanStatic);

    private const string DivineOrb = """
        아이템 종류: 스택 가능 화폐
        아이템 희귀도: 화폐
        신성한 오브
        --------
        중첩 개수: 3/20
        """;

    [Fact]
    public void Faustus_item_shows_its_price_instead_of_searching_the_trade_site()
    {
        var vm = Create(DivineOrb, Prices);
        Assert.True(vm.IsExchangeItem);
        Assert.False(vm.ShowTradeSearch);
        Assert.Equal("약 171 카오스", vm.ExchangePriceText);
        Assert.Equal("7일 변화 -3%", vm.ExchangeChangeText);
        Assert.Equal("", vm.ExchangeDivineText); // would only repeat the price
        vm.SearchAsync().GetAwaiter().GetResult(); // NoApi would throw if it searched
        Assert.Empty(vm.Results);
    }

    [Fact]
    public void Without_a_Faustus_price_the_trade_site_is_searched_as_before()
    {
        Assert.False(Create(DivineOrb).IsExchangeItem);              // prices didn't load
        Assert.False(Create(DivineOrb, ExchangePrices.Empty).IsExchangeItem); // poe.ninja doesn't know it
    }

    [Fact]
    public void Currency_and_fragments_are_looked_up_by_their_Korean_name()
    {
        Assert.Equal("divine", IdOf("""
            아이템 종류: 스택 가능 화폐
            아이템 희귀도: 화폐
            신성한 오브
            --------
            중첩 개수: 3/20
            """));
        Assert.Equal("simulacrum", IdOf("""
            아이템 종류: 지도 조각
            아이템 희귀도: 일반
            시뮬라크럼
            --------
            중첩 개수: 1/300
            """));
    }

    [Fact]
    public void Equipment_is_never_looked_up()
    {
        // A rare whose name happens to match an exchange item still isn't one.
        Assert.Null(IdOf("""
            아이템 종류: 반지
            아이템 희귀도: 희귀
            신성한 오브
            자수정 반지
            --------
            아이템 레벨: 80
            """));
    }

    [Fact]
    public void Trade_prices_convert_to_chaos_at_Faustus_rates()
    {
        Assert.Equal(199, Prices.ChaosValueOf(199, "chaos"));
        Assert.Equal(171.3 * 1.5, Prices.ChaosValueOf(1.5, "divine")!.Value, 3);
        Assert.Equal(970 * 0.125, Prices.ChaosValueOf(970, "alt")!.Value, 3);
        Assert.Null(Prices.ChaosValueOf(5, "no-such-currency"));
        Assert.Null(Prices.ChaosValueOf(null, "chaos"));
    }

    [Fact]
    public void Sort_by_value_keeps_unknown_prices_in_place()
    {
        // (label, value): "x" has an unknown currency and stays third.
        var items = new (string, double?)[] { ("199c", 199), ("1div", 171.3), ("x", null), ("150c", 150), ("1div-b", 171.3) };
        var sorted = ExchangePrices.SortByValue(items, i => i.Item2).Select(i => i.Item1);
        Assert.Equal(["150c", "1div", "x", "1div-b", "199c"], sorted);
    }

    private sealed class ListingApi(params (double Amount, string Currency)[] prices) : ITradeSearchApi
    {
        public TradeServer Server => TradeServer.Kakao;
        public Task<TradeSearchResult> SearchAsync(string league, System.Text.Json.Nodes.JsonObject body, CancellationToken ct = default) =>
            Task.FromResult(new TradeSearchResult("q", prices.Select((_, i) => i.ToString()).ToList(), prices.Length));
        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TradeListing>>(resultIds.Select(id => new TradeListing
            {
                Id = id, PriceAmount = prices[int.Parse(id)].Amount, PriceCurrency = prices[int.Parse(id)].Currency,
            }).ToList());
        public string WebSearchUrl(string league, string queryId) => "";
    }

    private const string Gem = """
        아이템 종류: 보조 젬
        아이템 희귀도: 젬
        각성한 강화 보조
        --------
        레벨: 5
        """;

    [Fact]
    public async Task Results_are_resorted_by_Faustus_value_and_show_the_divine_equivalent()
    {
        // Trade site order (its own rate): 199 chaos first, then a divine.
        var api = new ListingApi((199, "chaos"), (1, "divine"), (150, "chaos"));
        var vm = new SearchViewModel(ItemTextParser.Parse(Gem), [], api, KoreanStatic, null, "Covens", "마녀단",
                                     rates: Task.FromResult(Prices));
        await vm.SearchAsync();

        Assert.Equal(["150 chaos", "1 divine", "199 chaos"], vm.Results.Select(r => $"{r.Listing.PriceAmount} {r.Listing.PriceCurrency}"));
        Assert.Equal([1, 2, 3], vm.Results.Select(r => r.Rank));
        Assert.Equal("", vm.Results[0].DivineHint);
        Assert.Equal("", vm.Results[1].DivineHint);               // already in divines
        Assert.Equal(" (≈1.16 디바인)", vm.Results[2].DivineHint); // 199 / 171.3
    }

    [Fact]
    public async Task Newest_first_keeps_the_trade_site_order()
    {
        var api = new ListingApi((199, "chaos"), (1, "divine"), (150, "chaos"));
        var vm = new SearchViewModel(ItemTextParser.Parse(Gem), [], api, KoreanStatic, null, "Covens", "마녀단",
                                     rates: Task.FromResult(Prices));
        vm.NewestFirst = true;
        await vm.SearchAsync();
        Assert.Equal([199d, 1d, 150d], vm.Results.Select(r => r.Listing.PriceAmount!.Value));
    }

    private sealed class NoApi : ITradeSearchApi
    {
        public TradeServer Server => TradeServer.Kakao;
        public Task<TradeSearchResult> SearchAsync(string league, System.Text.Json.Nodes.JsonObject body, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public string WebSearchUrl(string league, string queryId) => "";
    }
}
