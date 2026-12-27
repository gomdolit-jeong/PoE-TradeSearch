using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>부여된 젬: 보조 효과 줄을 거래소의 "부여된" 묶음에서 찾는다.</summary>
public class ImbuedGemTests
{
    private const string Korean = """
        아이템 종류: 스킬 젬
        아이템 희귀도: 젬
        번개 차원 이동
        --------
        주문, 효과 범위, 지속시간, 이동, 번개, 이동 전용
        레벨: 1
        소모: 마나 11
        퀄리티: +6% (augmented)
        --------
        요구사항:
        레벨: 10
        지능: 29
        --------
        1~19 번개 피해
        최대 50 사용 횟수 예약 가능
        지속시간 30% 감소

        퀄리티로 인한 추가 효과:
        시전 속도 6(0-20)% 증가
        --------
        경험치: 1/9,569
        --------
        1레벨 번개 피해 추가 보조 효과 적용
        --------
        아이템 홈에 장착하여 스킬을 획득하십시오. 제거하려면 홈을 우클릭하십시오.
        --------
        타락
        --------
        부여된
        """;

    private const string English = """
        Item Class: Skill Gems
        Rarity: Gem
        Lightning Warp
        --------
        Spell, AoE, Duration, Movement, Lightning, Travel
        Level: 1
        --------
        Experience: 1/9,569
        --------
        Supported by Level 1 Added Lightning Damage
        --------
        Corrupted
        --------
        Imbued
        """;

    private static readonly StatMatcher Matcher = new(
    [
        new("imbued.pseudo_built_in_support|3321425861", "1레벨 번개 피해 추가 보조 효과 적용", "imbued"),
        new("imbued.pseudo_built_in_support|3321425861", "Supported by Level 1 Added Lightning Damage", "imbued"),
    ]);

    [Theory]
    [InlineData(Korean)]
    [InlineData(English)]
    public void Imbued_support_is_the_only_mod_and_is_searched_by_default(string text)
    {
        var item = ItemTextParser.Parse(text);
        Assert.Equal(ModType.Imbued, Assert.Single(item.Mods).Type);
        Assert.Contains("imbued", item.Flags);
        Assert.True(item.Corrupted);

        var match = Assert.Single(Matcher.Match(item));
        Assert.Equal("imbued.pseudo_built_in_support|3321425861", match.Stat?.Id);
        Assert.Null(match.SearchValue);
        Assert.True(ModDefaults.EnabledByDefault(item, match));
    }

    [Fact]
    public void Ordinary_gems_have_no_mods()
    {
        var item = ItemTextParser.Parse(Korean.Replace("1레벨 번개 피해 추가 보조 효과 적용\n--------\n", "").Replace("1레벨 번개 피해 추가 보조 효과 적용\r\n--------\r\n", ""));
        Assert.Empty(item.Mods);
    }
}
