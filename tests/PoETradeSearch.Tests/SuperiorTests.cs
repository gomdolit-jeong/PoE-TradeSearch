using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Tests;

/// <summary>품질이 붙은 일반 아이템("상급 매복자")은 "상급"을 뗀 베이스로 검색한다.</summary>
public class SuperiorTests
{
    private const string SuperiorDagger = """
        아이템 종류: 단검
        아이템 희귀도: 일반
        상급 매복자
        --------
        단검
        퀄리티: +26% (augmented)
        물리 피해: 24-93 (augmented)
        --------
        아이템 레벨: 83
        --------
        { 고정 속성 부여 — 치명타 }
        일반 치명타 확률 43(40-45)% 증가
        """;

    [Fact]
    public void Korean_superior_prefix_is_removed_from_the_base()
    {
        var item = ItemTextParser.Parse(SuperiorDagger);
        Assert.Equal("매복자", item.BaseType);
        Assert.Equal(26, item.Quality);
    }

    [Fact]
    public void English_superior_prefix_is_removed_from_the_base()
    {
        var item = ItemTextParser.Parse("""
            Item Class: Daggers
            Rarity: Normal
            Superior Ambusher
            --------
            Quality: +20% (augmented)
            --------
            Item Level: 83
            """);
        Assert.Equal("Ambusher", item.BaseType);
    }

    [Fact]
    public void Magic_items_keep_their_name()
    {
        // 마법 아이템에는 "상급"이 붙지 않는다. 이름에 같은 말이 있어도 건드리지 않는다.
        var item = ItemTextParser.Parse(SuperiorDagger.Replace("희귀도: 일반", "희귀도: 마법"));
        Assert.NotEqual("매복자", item.BaseType);
    }
}
