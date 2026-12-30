using PoETradeSearch.App.ViewModels;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>마법 아이템 이름에서 베이스 찾기, 매물 희귀도 읽기.</summary>
public class MagicBaseTests
{
    [Fact]
    public void Unidentified_expedition_tablet_searches_by_base_without_catalog()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 서판
            아이템 희귀도: 마법
            탐험 서판
            --------
            아이템 레벨: 81
            --------
            { 고정 속성 부여 }
            지도에 칼구르 탐험 1개 추가
            잔여 사용 횟수 10회
            --------
            미확인
            --------
            전용 지도 장치에서 지도에 속성을 부여할 수 있습니다.
            """);
        Assert.Equal(GameVersion.Poe2, item.Game);
        var vm = new SearchViewModel(item, [], new NoApi(), CurrencyCatalog.Empty, null, "Standard", "스탠다드");
        var query = TradeQueryBuilder.Build(vm.BuildOptions())["query"]!;
        Assert.Equal("탐험 서판", (string?)query["type"]);
        Assert.Null(query["filters"]?["type_filters"]?["filters"]?["category"]);
    }

    [Fact]
    public void Rare_expedition_tablet_searches_by_base()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 서판
            아이템 희귀도: 희귀
            신을 저버린 명령
            탐험 서판
            --------
            아이템 레벨: 81
            --------
            { 고정 속성 부여 }
            지도에 칼구르 탐험 1개 추가
            잔여 사용 횟수 10회
            --------
            { 접두어 속성 부여 "번식하는" (등급: 1) }
            지도 내 무리 규모 5(5-7)% 증가
            --------
            전용 지도 장치에서 지도에 속성을 부여할 수 있습니다.
            """);
        Assert.Equal(GameVersion.Poe2, item.Game);
        var vm = new SearchViewModel(item, [], new NoApi(), CurrencyCatalog.Empty, null, "Standard", "스탠다드");
        Assert.True(vm.UseBaseType);
        var query = TradeQueryBuilder.Build(vm.BuildOptions())["query"]!;
        Assert.Equal("탐험 서판", (string?)query["type"]);
        Assert.Null(query["filters"]?["type_filters"]?["filters"]?["category"]);

        // 베이스 일치를 끄면 대신 분류(map.tablet)로 검색한다.
        vm.UseBaseType = false;
        var byCategory = TradeQueryBuilder.Build(vm.BuildOptions())["query"]!;
        Assert.Null(byCategory["type"]);
        Assert.Equal("map.tablet", (string?)byCategory["filters"]!["type_filters"]!["filters"]!["category"]!["option"]);
    }

    private static readonly GemCatalog Items = GemCatalog.Parse("""
        {"result":[
          {"id":"accessory","label":"장신구","entries":[
            {"type":"자수정 반지"},{"type":"반지"},{"type":"Amethyst Ring"},
            {"type":"자수정 반지","text":"어떤 고유 자수정 반지","name":"어떤 고유","flags":{"unique":true}}]},
          {"id":"flask","label":"플라스크","entries":[{"type":"신성한 생명력 플라스크"},{"type":"Divine Life Flask"}]},
          {"id":"currency","label":"화폐","entries":[{"type":"카오스 오브"}]},
          {"id":"gem","label":"젬","entries":[{"type":"연쇄 번개","text":"뇌동의 연쇄 번개","disc":"alt_y"}]}
        ]}
        """);

    [Theory]
    [InlineData("기민한 자수정 반지 - 학자", "자수정 반지")]
    [InlineData("자수정 반지 - 학자", "자수정 반지")]
    [InlineData("Seething Divine Life Flask of Staunching", "Divine Life Flask")]
    [InlineData("치유의 신성한 생명력 플라스크", "신성한 생명력 플라스크")]
    public void Finds_the_longest_base_inside_a_magic_name(string name, string expected) =>
        Assert.Equal(expected, Items.FindBaseIn(name));

    [Theory]
    [InlineData("카오스 오브 반지아님")] // 화폐 이름은 베이스로 보지 않는다
    [InlineData("자수정반지")]          // 낱말 단위가 아니면 맞추지 않는다
    [InlineData("")]
    public void Returns_null_when_no_base_fits(string name) =>
        Assert.Null(Items.FindBaseIn(name));

    [Fact]
    public void Transfigured_gems_still_work() =>
        Assert.Equal(new GemCatalog.GemType("연쇄 번개", "alt_y"), Items.FindTransfigured("뇌동의 연쇄 번개"));

    private const string MagicRing = """
        아이템 종류: 반지
        아이템 희귀도: 마법
        기민한 자수정 반지 - 학자
        --------
        아이템 레벨: 80
        --------
        카오스 저항 +17%
        --------
        민첩 +30
        지능 +40
        """;

    [Fact]
    public void Magic_item_can_be_searched_by_the_base_found_in_its_name()
    {
        var vm = new SearchViewModel(ItemTextParser.Parse(MagicRing), [], new NoApi(), CurrencyCatalog.Empty, Items, "Covens", "마녀단");
        Assert.True(vm.CanChangeBaseType);
        Assert.Equal("베이스 일치: 자수정 반지", vm.BaseTypeLabel);
        Assert.False(vm.UseBaseType); // 희귀처럼 기본은 분류로만 찾는다

        vm.UseBaseType = true;
        var query = TradeQueryBuilder.Build(vm.BuildOptions())["query"]!;
        Assert.Equal("자수정 반지", (string?)query["type"]);
    }

    [Fact]
    public void Without_item_data_the_magic_base_chip_is_disabled()
    {
        var vm = new SearchViewModel(ItemTextParser.Parse(MagicRing), [], new NoApi(), CurrencyCatalog.Empty, null, "Covens", "마녀단");
        Assert.False(vm.CanChangeBaseType);
        Assert.Null(TradeQueryBuilder.Build(vm.BuildOptions())["query"]!["type"]);
    }

    [Theory]
    [InlineData(1, ItemRarity.Magic)]
    [InlineData(2, ItemRarity.Rare)]
    [InlineData(3, ItemRarity.Unique)]
    [InlineData(9, ItemRarity.Unique)]
    [InlineData(4, ItemRarity.Gem)]
    [InlineData(0, ItemRarity.Normal)]
    public void Listing_rarity_comes_from_frame_type(int frameType, ItemRarity expected)
    {
        var json = """{"result":[{"id":"a","listing":{"price":{"amount":1,"currency":"chaos"}},"item":{"name":"","typeLine":"자수정 반지","frameType":FRAME}}]}"""
            .Replace("FRAME", frameType.ToString());
        var listing = Assert.Single(TradeListing.ParseFetchResponse(json));
        Assert.Equal(expected, listing.Rarity);
        Assert.Equal(Palette.Rarity(expected).ToString(), new ListingView { Listing = listing, Rank = 1, Currencies = CurrencyCatalog.Empty }.TitleColor.ToString());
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
