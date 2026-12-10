using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>
/// 거래소에 값 1일 때 글자로만 있는 예전 인챈트. 글자는 실제 카카오 거래소 stat과 스탠다드 매물.
/// 카카오 스탠다드에서 enchant.stat_186513618 값 3으로 찾으면 매물이 나온다(2026-12-10 확인).
/// </summary>
public class LegacyEnchantTests
{
    private static readonly StatMatcher Matcher = new([
        new StatDefinition("enchant.stat_186513618", "전기불꽃이 투사체 1개 추가 발사", "enchant"),
        new StatDefinition("enchant.stat_1208019382", "전기불꽃 피해 #% 증가", "enchant"),
        new StatDefinition("explicit.stat_1", "1초마다 생명력 # 재생", "explicit"),
    ]);

    private static IReadOnlyList<MatchedMod> Match(params string[] lines) => Matcher.Match(ItemTextParser.Parse($"""
        아이템 종류: 투구
        아이템 희귀도: 희귀
        상형 문자의 문양
        예언자 왕관
        --------
        아이템 레벨: 87
        --------
        {string.Join("\n", lines)}
        """));

    [Fact]
    public void Old_value_matches_the_stat_written_with_one()
    {
        var m = Assert.Single(Match("전기불꽃이 투사체 3개 추가 발사 (enchant)"));
        Assert.Equal("enchant.stat_186513618", m.Stat?.Id);
        Assert.Equal([3.0], m.Values);
        Assert.Equal(3.0, m.SearchValue);
    }

    [Fact]
    public void Current_value_still_matches_without_a_value()
    {
        var m = Assert.Single(Match("전기불꽃이 투사체 1개 추가 발사 (enchant)"));
        Assert.Equal("enchant.stat_186513618", m.Stat?.Id);
        Assert.Empty(m.Values);
    }

    [Fact]
    public void Stats_with_a_placeholder_keep_their_fixed_numbers()
    {
        // "#"가 있는 stat의 글자 안 "1"(1초마다)은 그대로 정확히 맞아야 한다.
        Assert.False(Assert.Single(Match("2초마다 생명력 25 재생")).IsMatched);
        Assert.True(Assert.Single(Match("1초마다 생명력 25 재생")).IsMatched);
    }
}
