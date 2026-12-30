using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>
/// PoE2(카카오 한글 클라이언트) 아이템. 아이템 글자는 게임에서 복사했고, stat id는
/// poe.kakaogames.com/api/trade2/data/stats에서 가져왔다.
/// </summary>
public class Poe2Tests
{
    private const string Armour = """
        아이템 종류: 갑옷
        아이템 희귀도: 희귀
        혼란스러운 외투
        철 흉갑
        --------
        방어도: 131 (augmented)
        --------
        요구 사항: 레벨 11, 21 힘
        --------
        아이템 레벨: 15
        --------
        { 접두어 속성 부여 "정정한" (등급: 13) — 생명력 }
        생명력 최대치 +15(10-19)
        { 접두어 속성 부여 "옻칠한" (등급: 11) — 방어도 }
        방어도 +16(16-27)
        { 접미어 속성 부여 "- 새끼용" (등급: 8) — 원소, 화염, 저항 }
        화염 저항 +8(6-10)%
        { 접미어 속성 부여 "- 돌풍" (등급: 7) — 원소, 번개, 저항 }
        번개 저항 +13(11-15)%
        """;

    private const string Spear = """
        아이템 종류: 창
        아이템 희귀도: 고유
        사슬침
        사냥 창
        --------
        물리 피해: 27-40 (augmented)
        냉기 피해: 12-20 (cold)
        치명타 명중 확률: 5.00%
        초당 공격 횟수: 1.71 (augmented)
        --------
        요구 사항: 레벨 15, 9 힘, 17 민첩
        --------
        홈: S S 
        --------
        아이템 레벨: 79
        --------
        냉기 피해 12~20 추가 (rune)
        --------
        { 고정 속성 부여 — 공격 }
        명중 시 19(15-25)%의 확률로 힘줄 절단
        --------
        스킬 부여: 창 투척
        --------
        { 고유 속성 부여 — 피해, 물리, 공격 }
        물리 피해 17(13-17)~23(22-28) 추가
        { 고유 속성 부여 — 공격, 속도 }
        공격 속도 10% 증가
        { 고유 속성 부여 }
        이 무기의 투사체 속도 24(20-30)% 증가
        { 고유 속성 부여 — 공격 }
        정확도 +134(100-150)
        { 고유 속성 부여 }
        이 무기로 명중한 모든 피해가 고정 축적에 반영 — 변경이 불가능한 값
        --------
        성스러운 사냥은 자비로 끝이 난다.
        """;

    private const string Waystone = """
        아이템 종류: 경로석
        아이템 희귀도: 희귀
        외딴 궤적
        경로석 (15등급)
        --------
        부활 횟수: 2 (augmented)
        아이템 희귀도: +11% (augmented)
        무리 규모: +16% (augmented)
        몬스터 희귀도: +19% (augmented)
        경로석 출현 확률: +65% (augmented)
        --------
        아이템 레벨: 82
        --------
        { 접두어 속성 부여 "쾌속" (등급: 1) }
        몬스터의 공격, 시전 및 이동 속도 11(10-15)% 증가
        { 접두어 속성 부여 "산산조각의" (등급: 1) }
        몬스터가 준 물리 피해의 28(25-30)%와 동일한 방어구 파괴
        { 접미어 속성 부여 "- 압도" (등급: 1) }
        몬스터의 원소 상태 이상 적용 116(100-119)% 증가
        { 접미어 속성 부여 "감전의" (등급: 1) }
        지역에 감전 지대 존재 — 변경이 불가능한 값
        --------
        지도 장치에서 사용하면 지도 안으로 이동할 수 있습니다. 경로석은 한 번만 사용할 수 있습니다.
        """;

    private static readonly StatMatcher Poe2Matcher = new(
    [
        new("explicit.stat_1037193709", "냉기 피해 #~# 추가", "explicit"),
        new("rune.stat_1037193709", "냉기 피해 #~# 추가", "augment"),
        new("explicit.stat_681332047", "공격 속도 #% 증가", "explicit"),
        new("explicit.stat_3299347043", "생명력 최대치 +#", "explicit"),
        new("explicit.stat_3372524247", "화염 저항 +#%", "explicit"),
    ]);

    [Theory]
    [InlineData("Path of Exile 2", GameVersion.Poe2)]
    [InlineData("Path of Exile", GameVersion.Poe1)]
    [InlineData("메모장", null)]
    public void Detects_game_from_window_title(string title, GameVersion? expected) =>
        Assert.Equal(expected, GameDetector.FromWindowTitle(title));

    [Theory]
    [InlineData("HC Runes of Aldur", true)]
    [InlineData("Hardcore", true)]
    [InlineData("Hardcore Covens", true)]
    [InlineData("HC Ruthless Covens", true)]
    [InlineData("Runes of Aldur", false)]
    [InlineData("Ruthless Covens", false)]
    [InlineData("Standard", false)]
    public void Detects_hardcore_leagues(string leagueId, bool expected) =>
        Assert.Equal(expected, PoETradeSearch.App.ViewModels.SearchViewModel.IsHardcoreLeague(leagueId));

    [Theory]
    [InlineData("HC Ruthless Covens", true)]
    [InlineData("Ruthless", true)]
    [InlineData("Hardcore Covens", false)]
    public void Detects_ruthless_leagues(string leagueId, bool expected) =>
        Assert.Equal(expected, PoETradeSearch.App.ViewModels.SearchViewModel.IsRuthlessLeague(leagueId));

    [Fact]
    public void Detects_poe2_from_item_text_and_keeps_poe1_default()
    {
        Assert.Equal(GameVersion.Poe2, ItemTextParser.Parse(Armour).Game);
        Assert.Equal(GameVersion.Poe2, ItemTextParser.Parse(Waystone).Game);
        // PoE1 한글 글자는 "요구사항:"이 머리 줄이다.
        Assert.Equal(GameVersion.Poe1, ItemTextParser.Parse("""
            아이템 종류: 반지
            아이템 희귀도: 희귀
            파멸 고리
            자수정 반지
            --------
            요구사항:
            레벨: 30
            --------
            아이템 레벨: 70
            --------
            생명력 최대치 +52
            """).Game);
    }

    [Fact]
    public void Parses_poe2_rare_armour()
    {
        var item = ItemTextParser.Parse(Armour);
        Assert.Equal(ItemRarity.Rare, item.Rarity);
        Assert.Equal("갑옷", item.ItemClass);
        Assert.Equal("철 흉갑", item.BaseType);
        Assert.Equal(15, item.ItemLevel);
        Assert.Equal(4, item.Mods.Count);
        Assert.All(item.Mods, m => Assert.Equal(ModType.Explicit, m.Type));
        Assert.Equal("armour.chest", ItemCategories.For(item));
    }

    [Fact]
    public void Rune_line_is_its_own_type_and_skill_and_flavour_are_skipped()
    {
        var item = ItemTextParser.Parse(Spear);
        Assert.Equal(ItemRarity.Unique, item.Rarity);
        Assert.Equal("사슬침", item.Name);
        Assert.Equal("사냥 창", item.BaseType);
        Assert.Equal(2, item.SocketCount);

        var rune = Assert.Single(item.Mods, m => m.Type == ModType.Rune);
        Assert.StartsWith("냉기 피해 12~20 추가", rune.Text);
        Assert.Single(item.Mods, m => m.Type == ModType.Implicit);
        Assert.Equal(5, item.Mods.Count(m => m.Type == ModType.Explicit));
        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("창 투척"));
        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("자비"));

        var runeMatch = Poe2Matcher.Match(item).Single(m => m.Source[0].Type == ModType.Rune);
        Assert.Equal("rune.stat_1037193709", runeMatch.Stat!.Id);
        Assert.False(ModDefaults.EnabledByDefault(item, runeMatch)); // 룬은 바꿔 박을 수 있다
    }

    [Fact]
    public void Waystone_usage_text_is_not_a_mod_and_rare_is_searched_by_tier()
    {
        var item = ItemTextParser.Parse(Waystone);
        Assert.Equal(ItemRarity.Rare, item.Rarity);
        Assert.Equal("경로석 (15등급)", item.BaseType);
        Assert.Equal(4, item.Mods.Count);
        Assert.DoesNotContain(item.Mods, m => m.Text.StartsWith("지도 장치에서"));

        var options = TradeQueryOptions.DefaultsFor(item);
        Assert.True(options.UseBaseType);
        var query = TradeQueryBuilder.Build(options)["query"]!;
        Assert.Equal("경로석 (15등급)", (string?)query["type"]);
        // 베이스(type)가 있으면 PoE2 복잡도 제한을 피하기 위해 중복 category 필터를 보내지 않는다.
        Assert.Null(query["filters"]?["type_filters"]?["filters"]?["category"]);
    }

    [Fact]
    public void Poe2_query_uses_type_filters_and_rune_sockets()
    {
        var item = ItemTextParser.Parse(Armour);
        var options = TradeQueryOptions.DefaultsFor(item);
        options.ItemLevelMin = 15;
        options.QualityMin = 10;
        options.SocketsMin = 2;
        var filters = TradeQueryBuilder.Build(options)["query"]!["filters"]!;

        var type = filters["type_filters"]!["filters"]!;
        Assert.Equal("armour.chest", (string?)type["category"]!["option"]);
        Assert.Equal(15, (int?)type["ilvl"]!["min"]);
        Assert.Equal(10, (int?)type["quality"]!["min"]);
        Assert.Equal(2, (int?)filters["equipment_filters"]!["filters"]!["rune_sockets"]!["min"]);
        Assert.Null(filters["socket_filters"]);
        Assert.Null(filters["misc_filters"]?["filters"]?["ilvl"]);
    }

    [Fact]
    public void Poe2_servers_use_trade2_urls()
    {
        var kakao = TradeServer.For(ClientLanguage.Korean, GameVersion.Poe2);
        Assert.Equal(TradeServer.Kakao2, kakao);
        Assert.Equal("https://poe.kakaogames.com/api/trade2/data/stats", kakao.StatsUrl);
        Assert.Equal("https://poe.kakaogames.com/api/trade2/search/poe2/Runes%20of%20Aldur", kakao.SearchUrl("Runes of Aldur"));
        Assert.Equal("poe2", kakao.LeagueRealm);
        Assert.Equal(TradeServer.Kakao, TradeServer.For(ClientLanguage.Korean, GameVersion.Poe1));
        Assert.Equal(TradeServer.Global2, TradeServer.For(ClientLanguage.English, GameVersion.Poe2));
    }

    [Fact]
    public void Poe2_exchange_prices_are_in_exalted()
    {
        // poe.ninja/poe2 응답 모양(줄임): 기준이 디바인이고 rates에 디바인 1개 = 엑잘티드 개수.
        const string overview = """
            {"core":{"items":[],"rates":{"exalted":548.4,"chaos":7.42},"primary":"divine","secondary":"exalted"},
             "lines":[{"id":"divine","primaryValue":1},{"id":"exalted","primaryValue":0.001823},
                      {"id":"chaos","primaryValue":0.1348}],"items":[]}
            """;
        var prices = ExchangePrices.Parse([overview], GameVersion.Poe2);
        Assert.Equal("exalted", prices.BaseCurrency);
        Assert.Equal(548.4, prices.DivineChaos!.Value, 1);
        Assert.Equal(1.0, prices.Find("exalted")!.ChaosValue, 2);
        Assert.Equal(73.9, prices.Find("chaos")!.ChaosValue, 1);
    }
}
