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

    private static SearchViewModel Create(string text) =>
        new(ItemTextParser.Parse(text), [], new NoApi(), KoreanStatic, null, "Covens", "마녀단");

    [Fact]
    public void Currency_and_fragments_are_looked_up_by_their_Korean_name()
    {
        Assert.Equal("divine", Create("""
            아이템 종류: 스택 가능 화폐
            아이템 희귀도: 화폐
            신성한 오브
            --------
            중첩 개수: 3/20
            """).ExchangeItemId);
        Assert.Equal("simulacrum", Create("""
            아이템 종류: 지도 조각
            아이템 희귀도: 일반
            시뮬라크럼
            --------
            중첩 개수: 1/300
            """).ExchangeItemId);
    }

    [Fact]
    public void Equipment_is_never_looked_up()
    {
        // A rare whose name happens to match an exchange item still isn't one.
        Assert.Null(Create("""
            아이템 종류: 반지
            아이템 희귀도: 희귀
            신성한 오브
            자수정 반지
            --------
            아이템 레벨: 80
            """).ExchangeItemId);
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
