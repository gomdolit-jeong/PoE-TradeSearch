using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>지도 상세 복사(카카오). "몬스터 레벨" 줄은 옵션이 아니다.</summary>
public class MapTests
{
    private const string RareMap = """
        아이템 종류: 지도
        아이템 희귀도: 희귀
        천공 여정
        지도 (16등급)
        --------
        아틀라스 획득물: +58% (augmented)
        아이템 희귀도: +35% (augmented)
        몬스터 무리 규모: +22% (augmented)
        --------
        아이템 레벨: 83
        --------
        몬스터 레벨: 83
        --------
        { 고정 속성 부여 }
        지도에 드록스의 시타델(...) 등장 — 변경이 불가능한 값
        --------
        { 접두어 속성 부여 "야만적인" (등급: 1) — 피해 }
        몬스터 피해 23(22-25)% 증가
        { 접미어 속성 부여 "- 가뭄" (등급: 1) }
        플레이어의 플라스크 충전량 50% 감소
        { 희귀만 (등급: 1) }
        지역에 묻힌 추적자 파수꾼 등장 — 변경이 불가능한 값
        { 희귀만 (등급: 1) }
        지역에 허상 등장
        --------
        전용 지도 장치에서 이 아이템을 사용해 이 등급 이하의 지도 안으로 이동할 수 있습니다. 한 번만 사용할 수 있습니다.
        """;

    [Fact]
    public void Monster_level_is_a_property_not_a_mod()
    {
        var item = ItemTextParser.Parse(RareMap);
        Assert.Equal("83", item.Properties["몬스터 레벨"]);
        Assert.DoesNotContain(item.Mods, m => m.Template.StartsWith("몬스터 레벨"));
        Assert.Contains(item.Mods, m => m.Template == "지역에 허상 등장");
        Assert.Contains(item.Mods, m => m.Template == "몬스터 피해 #% 증가");
        // "— 변경이 불가능한 값" 꼬리는 거래소 옵션 글자에 없어서 뗀다.
        Assert.Contains(item.Mods, m => m.Template == "지역에 묻힌 추적자 파수꾼 등장");
        // 지도 사용 안내 문구는 옵션이 아니다.
        Assert.DoesNotContain(item.Mods, m => m.Text.StartsWith("전용 지도 장치에서"));
    }

    [Theory]
    [InlineData("드록스", "4")]
    [InlineData("알-헤즈민", "3")]
    [InlineData("베리타니아", "2")]
    [InlineData("바란", "1")]
    public void Citadel_implicit_matches_its_trade_option(string conqueror, string option)
    {
        var item = ItemTextParser.Parse(RareMap.Replace("드록스", conqueror));
        var mod = Assert.Single(item.Mods, m => m.Type == ModType.Implicit);
        Assert.Equal($"지도에 {conqueror}의 시타델 등장", mod.Text);

        var matcher = new StatMatcher([new($"implicit.stat_2563183002|{option}", $"지도에 {conqueror}의 시타델 등장", "implicit")]);
        var matched = Assert.Single(matcher.Match(item), m => m.IsMatched);
        Assert.Equal($"implicit.stat_2563183002|{option}", matched.Stat!.Id);
    }

    [Theory]
    [InlineData("지도가 조종자의 손에 넘어감", "implicit.stat_3624393862|1")]
    [InlineData("지도가 박멸자의 손에 넘어감", "implicit.stat_3624393862|2")]
    [InlineData("지도가 위압자의 손에 넘어감", "implicit.stat_3624393862|3")]
    [InlineData("지도가 정화자의 손에 넘어감", "implicit.stat_3624393862|4")]
    [InlineData("지역이 쉐이퍼의 영향을 받음", "implicit.stat_1792283443|1")]
    [InlineData("지역이 엘더의 영향을 받음", "implicit.stat_1792283443|2")]
    public void Influenced_map_implicits_match_their_trade_option(string text, string id)
    {
        // 상세 복사는 이 줄들 뒤에 "— 변경이 불가능한 값"을 붙인다.
        var item = ItemTextParser.Parse($$"""
            아이템 종류: 지도
            아이템 희귀도: 희귀
            적의 궤적
            지도 (16등급)
            --------
            아이템 레벨: 83
            --------
            몬스터 레벨: 83
            --------
            { 고정 속성 부여 }
            {{text}} — 변경이 불가능한 값
            --------
            { 접두어 속성 부여 "변함없는" (등급: 1) — 생명력 }
            몬스터 기절 면역 — 변경이 불가능한 값
            """);
        var matcher = new StatMatcher([new(id, text, "implicit"), new("explicit.stat_1041951480", "몬스터 기절 면역", "explicit")]);
        var matched = matcher.Match(item).Where(m => m.IsMatched).Select(m => m.Stat!.Id);
        Assert.Equal([id, "explicit.stat_1041951480"], matched);
    }

    [Fact]
    public void Shaper_guardian_map_is_searched_by_its_base()
    {
        var item = ItemTextParser.Parse(RareMap.Replace("지도 (16등급)", "쉐이퍼 수호자 지도"));
        var options = TradeQueryOptions.DefaultsFor(item);
        Assert.True(options.UseBaseType);
        var query = TradeQueryBuilder.Build(options)["query"]!;
        Assert.Equal("쉐이퍼 수호자 지도", (string?)query["type"]);
    }

    [Fact]
    public void Ordinary_rare_map_is_searched_by_category_only()
    {
        // "지도 (16등급)"은 거래소 베이스 이름이 아니다.
        var options = TradeQueryOptions.DefaultsFor(ItemTextParser.Parse(RareMap));
        Assert.False(options.UseBaseType);
        Assert.Null(TradeQueryBuilder.Build(options)["query"]!["type"]);
    }

    [Fact]
    public void Map_implicits_are_checked_by_default()
    {
        // 시타델, 정복자, 쉐이퍼/엘더 같은 지도 고정 옵션은 지도가 무엇인지 정해서 기본으로 켠다.
        var item = ItemTextParser.Parse(RareMap);
        var matcher = new StatMatcher([new("implicit.stat_2563183002|4", "지도에 드록스의 시타델 등장", "implicit")]);
        var citadel = Assert.Single(matcher.Match(item), m => m.IsMatched);
        Assert.True(ModDefaults.EnabledByDefault(item, citadel));
    }

    private const string CorruptedRarityMap = """
        아이템 종류: 지도
        아이템 희귀도: 희귀
        운명의 항해
        지도 (16등급)
        --------
        아이템 레벨: 85
        --------
        몬스터 레벨: 83
        --------
        { 고정 속성 부여 }
        지역이 태초자의 기억의 영향을 받음 — 변경이 불가능한 값
        { 타락 고정 속성 부여 }
        아이템 희귀도 +9(10-20)%
        --------
        타락
        """;

    [Fact]
    public void Same_text_stats_are_searched_as_any_of()
    {
        // 고정 "아이템 희귀도 +#%"는 장비용(3917489142)과 지도용(190932737)이 따로 있다.
        var item = ItemTextParser.Parse(CorruptedRarityMap);
        var matcher = new StatMatcher(
        [
            new("implicit.stat_3917489142", "아이템 희귀도 +#%", "implicit"),
            new("implicit.stat_190932737", "아이템 희귀도 +#%", "implicit"),
        ]);
        var row = PoETradeSearch.App.ViewModels.ModFilterRow.Create(Assert.Single(matcher.Match(item), m => m.IsMatched), item);
        // 수치 9가 티어 범위 10~20보다 낮아도 최솟값은 자기 수치를 넘지 않는다.
        Assert.Equal("9", row.MinText);

        var options = TradeQueryOptions.DefaultsFor(item);
        options.Stats.Add(row.ToFilter()!);
        var stats = TradeQueryBuilder.Build(options)["query"]!["stats"]!.AsArray();
        Assert.Empty(stats[0]!["filters"]!.AsArray());
        var any = stats[1]!;
        Assert.Equal("count", (string?)any["type"]);
        Assert.Equal(1, (int)any["value"]!["min"]!);
        Assert.Equal(["implicit.stat_3917489142", "implicit.stat_190932737"],
            any["filters"]!.AsArray().Select(f => (string?)f!["id"]));
        Assert.All(any["filters"]!.AsArray(), f => Assert.Equal(9, (double)f!["value"]!["min"]!));
    }

    private const string ValdoMap = """
        아이템 종류: 지도
        아이템 희귀도: 희귀
        메마른 비밀
        발도 지도
        --------
        지도 지역: 용암 호수
        보상: 반짝이 거대한 파멸
        아틀라스 획득물: +88% (augmented)
        --------
        아이템 레벨: 100
        --------
        몬스터 레벨: 84
        --------
        { 고유 속성 부여 }
        지역에 방대한 탈주 유배자 3명 등장
        """;

    [Fact]
    public void Valdo_map_is_searched_by_its_base_and_completion_reward()
    {
        var item = ItemTextParser.Parse(ValdoMap);
        Assert.Equal("거대한 파멸", item.MapReward); // "반짝이"는 뗀다

        var options = TradeQueryOptions.DefaultsFor(item);
        Assert.True(options.UseBaseType);
        var query = TradeQueryBuilder.Build(options)["query"]!;
        Assert.Equal("발도 지도", (string?)query["type"]);
        Assert.Equal("거대한 파멸", (string?)query["filters"]!["map_filters"]!["filters"]!["map_completion_reward"]!["option"]);
    }

    [Fact]
    public void English_valdo_reward_drops_the_foil_prefix()
    {
        var item = ItemTextParser.Parse("""
            Item Class: Maps
            Rarity: Rare
            Dry Secret
            Valdo Map
            --------
            Reward: Foil Mageblood
            --------
            Item Level: 100
            """);
        Assert.Equal("Mageblood", item.MapReward);
        Assert.True(TradeQueryOptions.DefaultsFor(item).UseBaseType);
    }

    [Fact]
    public void Ordinary_map_has_no_reward_filter()
    {
        var options = TradeQueryOptions.DefaultsFor(ItemTextParser.Parse(RareMap));
        Assert.Null(TradeQueryBuilder.Build(options)["query"]!["filters"]!["map_filters"]);
    }

    [Fact]
    public void English_monster_level_is_a_property_too()
    {
        var item = ItemTextParser.Parse("""
            Item Class: Maps
            Rarity: Rare
            Thorn Haven
            Map (Tier 16)
            --------
            Item Level: 83
            --------
            Monster Level: 83
            --------
            Monsters deal 23% increased Damage
            """);
        Assert.Equal("83", item.Properties["Monster Level"]);
        Assert.Equal(["Monsters deal #% increased Damage"], item.Mods.Select(m => m.Template));
    }
}
