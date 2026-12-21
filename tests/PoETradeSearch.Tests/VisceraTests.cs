using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>살덩이(마녀단 리그에 추가). 글자는 실제 카카오 상세 복사.</summary>
public class VisceraTests
{
    private const string GreaterCharredLeg = """
        아이템 종류: 살덩이
        상위 그을린 다리
        --------
        하지
        --------
        아이템 레벨: 83
        --------
        { 고정 속성 부여 }
        장착 중인 장화로 받는 보너스 12(8-12)% 증가
        --------
        마을이나 은신처에 있는 버들가지 제웅으로 가져가서 부착하십시오.
        """;

    [Fact]
    public void Tier_prefix_is_removed_and_usage_text_is_not_a_mod()
    {
        var item = ItemTextParser.Parse(GreaterCharredLeg);

        Assert.Equal("그을린 다리", item.BaseType); // 거래소의 베이스. "상위"는 그 등급이다
        Assert.Equal(ItemRarity.Normal, item.Rarity); // 복사 글자에 희귀도 줄이 없음
        var mod = Assert.Single(item.Mods);
        Assert.Equal(ModType.Implicit, mod.Type);
        Assert.Equal(new ValueRange(8, 12), mod.Ranges![0]);
    }

    [Fact]
    public void Query_uses_the_base_and_the_ticked_implicit()
    {
        var item = ItemTextParser.Parse(GreaterCharredLeg);
        var matcher = new StatMatcher([new("implicit.stat_1590183647", "장착 중인 장화로 받는 보너스 #% 증가", "implicit")]);
        var match = Assert.Single(matcher.Match(item));
        Assert.True(ModDefaults.EnabledByDefault(item, match));
        Assert.Equal("viscera", ItemCategories.For(item));

        var options = TradeQueryOptions.DefaultsFor(item);
        options.Stats.Add(new StatFilter { StatId = match.Stat!.Id, Enabled = true, Min = 8, Max = 12 });
        var query = TradeQueryBuilder.Build(options)["query"]!;
        Assert.Equal("그을린 다리", query["type"]!.GetValue<string>());
        Assert.Null(query["name"]);
    }

    [Fact]
    public void Normal_copy_mods_are_implicits_and_flavour_text_is_skipped()
    {
        // "마녀단 여왕의 왕관"의 실제 매물 글자: "(implicit)" 표시가 없고 옵션 뒤에 설명 문구가 있다.
        var item = ItemTextParser.Parse("""
            아이템 종류: 살덩이
            마녀단 여왕의 왕관
            --------
            머리
            --------
            아이템 레벨: 85
            --------
            투사체가 대상 3개를 추가 관통
            장착한 투구, 갑옷, 장갑, 장화로 얻는 회피 49% 증가
            --------
            뼈에서 힘줄이 떨어져 나온 채, 왕관이 그녀의 머리 위에 놓이고
            두 눈은 그림자를 띠고 번뜩였다. 어둠 속에서, 그 자리에 모인 마녀들은
            움브라 최초이자 최후의 여왕에게 숭배의 말을 속삭였다.
            --------
            마을이나 은신처에 있는 버들가지 제웅으로 가져가서 부착하십시오.
            """);

        Assert.Equal("마녀단 여왕의 왕관", item.BaseType);
        Assert.Equal(2, item.Mods.Count);
        Assert.All(item.Mods, m => Assert.Equal(ModType.Implicit, m.Type));
    }

    [Fact]
    public void English_greater_prefix_too()
    {
        var item = ItemTextParser.Parse("""
            Item Class: Viscera
            Greater Charred Leg
            --------
            Lower Limb
            --------
            Item Level: 83
            --------
            12% increased Bonuses gained from Equipped Boots (implicit)
            """);
        Assert.Equal("Charred Leg", item.BaseType);
        Assert.Equal(ModType.Implicit, Assert.Single(item.Mods).Type);
    }

    [Fact]
    public void Chaos_damage_blocked_by_energy_shield_matches_the_stat_without_a_number()
    {
        // 거래소 목록에는 수치 없는 글자(100%일 때)만 있지만, 이 stat의 수치로 걸러진다.
        var item = ItemTextParser.Parse("""
            아이템 종류: 살덩이
            마녀단 여왕의 왕관
            --------
            머리
            --------
            아이템 레벨: 85
            --------
            { 고정 속성 부여 }
            장착 중인 장갑으로 받는 보너스 8(8-10)% 증가
            { 고정 속성 부여 }
            받는 카오스 피해의 20(15-20)%가 에너지 보호막에 막힘
            --------
            마을이나 은신처에 있는 버들가지 제웅으로 가져가서 부착하십시오.
            """);
        var matcher = new StatMatcher(
        [
            new("explicit.stat_1865744989", "받는 카오스 피해가 에너지 보호막에 막힘", "explicit"),
            new("implicit.stat_1865744989", "받는 카오스 피해가 에너지 보호막에 막힘", "implicit"),
            new("implicit.stat_3971521684", "장착 중인 장갑으로 받는 보너스 #% 증가", "implicit"),
        ]);

        var matches = matcher.Match(item);
        Assert.Equal(["implicit.stat_3971521684", "implicit.stat_1865744989"], matches.Select(m => m.Stat?.Id));
        Assert.Equal(20, matches[1].SearchValue);
        Assert.Equal(new ValueRange(15, 20), matches[1].SearchRange);
        Assert.Equal(3, matcher.StatCount); // 별칭은 옵션 개수에 넣지 않는다
    }

    [Theory]
    [InlineData("근접 치명타 시 적 중독", "implicit.stat_2635385320", "근접 치명타 시 #%의 확률로 적 중독 유발")]
    [InlineData("Melee Critical Strikes Poison the Enemy", "implicit.stat_2635385320", "Melee Critical Strikes have #% chance to Poison the Enemy")]
    [InlineData("처치 시 1레벨 하위 거미 소환 소환 발동", "implicit.stat_32458272", "처치 시 20레벨 하위 거미 소환 발동")]
    [InlineData("Trigger Level 1 Lesser Raise Spiders on Kill", "implicit.stat_32458272", "Trigger Level 20 Lesser Raise Spiders on Kill")]
    public void Aliased_text_without_a_value_searches_by_presence(string itemText, string id, string tradeText)
    {
        var item = new ParsedItem { RawText = "" };
        item.Mods.Add(new ItemMod(itemText, itemText, [], ModType.Implicit));
        var match = Assert.Single(new StatMatcher([new(id, tradeText, "implicit")]).Match(item));
        Assert.Equal(id, match.Stat?.Id);
        Assert.Null(match.SearchValue);
    }
}
