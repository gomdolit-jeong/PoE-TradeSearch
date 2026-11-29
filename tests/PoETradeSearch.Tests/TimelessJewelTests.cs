using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>Timeless jewels are searched by leader and seed; the game words the seed line unlike the trade site.</summary>
public class TimelessJewelTests
{
    private static readonly StatMatcher Matcher = new(
    [
        new("explicit.pseudo_timeless_jewel_cadiro", "카디로를 기념하기 위해 제작한 주화 #개", "explicit"),
        new("explicit.pseudo_timeless_jewel_victario", "빅타리오를 기념하기 위해 제작한 주화 #개", "explicit"),
        new("explicit.pseudo_timeless_jewel_caspiro", "카스피로를 기념하기 위해 제작한 주화 #개", "explicit"),
        new("explicit.pseudo_timeless_jewel_xibaqua", "지바쿠아의 이름으로 희생된 #명의 피로 적셔짐", "explicit"),
        new("explicit.pseudo_timeless_jewel_dominus", "고위 템플러 도미누스가 개종시킨 새로운 신도 #명을 찬미하기 위해 조각됨", "explicit"),
        new("explicit.pseudo_timeless_jewel_avarius", "고위 템플러 아배리우스가 개종시킨 새로운 신도 #명을 찬미하기 위해 조각됨", "explicit"),
        new("explicit.pseudo_timeless_jewel_kaom", "카옴 휘하 전사 #명에게 지휘권 행사", "explicit"),
        new("explicit.pseudo_timeless_jewel_akoya", "아코야 휘하 전사 #명에게 지휘권 행사", "explicit"),
        new("explicit.pseudo_timeless_jewel_doryani", "Bathed in the blood of # sacrificed in the name of Doryani", "explicit"),
        new("explicit.pseudo_timeless_jewel_zerphi", "Bathed in the blood of # sacrificed in the name of Zerphi", "explicit"),
    ]);

    private const string ElegantHubris = """
        아이템 종류: 주얼
        아이템 희귀도: 고유
        고상한 오만
        무궁한 주얼
        --------
        중복 사용 제한: 1 역사적인 순간
        적용 반경: 대형
        --------
        아이템 레벨: 84
        --------
        { 고유 속성 부여 }
        카스피로(...)의 기념 주화로 제작한 주화 36360(2000-160000)개
        반경 내 패시브 스킬은 영원한 제국의 지배를 받음
        (점거된 패시브 스킬은 다른 주얼들의 영향을 받지 못함)
        역사적인 순간 — 변경이 불가능한 값
        --------
        그들은 자신들이 과거보다 낫다고 믿었지만 그러한 자신감이 악몽을 불러오고 말았다.
        --------
        패시브 스킬 트리에서 포인트를 할당한 주얼 슬롯에 장착하십시오. 우클릭하면 슬롯에서 제거됩니다.
        """;

    [Fact]
    public void Korean_seed_line_matches_the_leaders_stat_and_is_searched_exactly()
    {
        var item = ItemTextParser.Parse(ElegantHubris);
        var seed = Assert.Single(Matcher.Match(item), m => m.IsMatched);

        Assert.Equal("explicit.pseudo_timeless_jewel_caspiro", seed.Stat!.Id);
        Assert.Equal(36360, seed.SearchValue);
        Assert.True(ModDefaults.UseExactValue(seed));
        Assert.True(ModDefaults.EnabledByDefault(item, seed));
    }

    [Theory]
    [InlineData("고위 템플러 도미누스가 개종시킨 새로운 신도 1234명을 찬미하기 위해 조각됨", "dominus")]
    [InlineData("카옴 휘하 전사 5000명에게 지휘권 행사", "kaom")]
    [InlineData("지바쿠아의 이름으로 희생된 7000명의 피로 적셔짐", "xibaqua")]
    [InlineData("Bathed in the blood of 8000 sacrificed in the name of Zerphi", "zerphi")]
    public void Each_leader_is_told_apart(string line, string leader)
    {
        var item = ItemTextParser.Parse($"""
            아이템 종류: 주얼
            아이템 희귀도: 고유
            어떤 주얼
            무궁한 주얼
            --------
            아이템 레벨: 84
            --------
            {line}
            """);
        var seed = Assert.Single(Matcher.Match(item), m => m.IsMatched);
        Assert.Equal(StatMatcher.TimelessStatPrefix + leader, seed.Stat!.Id);
    }
}
