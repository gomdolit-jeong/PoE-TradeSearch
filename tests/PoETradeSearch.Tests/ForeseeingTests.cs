using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>히네코라의 머리카락(예견) 아이템. 글자는 실제 카카오 상세 복사.</summary>
public class ForeseeingTests
{
    private const string HinekoraArmour = """
        아이템 종류: 갑옷
        아이템 희귀도: 희귀
        명예의 가죽모
        점령자의 사슬 갑옷
        --------
        방어도: 750 (augmented)
        에너지 보호막: 169 (augmented)
        --------
        요구사항:
        레벨: 64
        힘: 96
        지능: 96
        --------
        홈: W-W 
        --------
        아이템 레벨: 85
        --------
        { 접두어 속성 부여 "화감청" (등급: 1) — 마나 }
        마나 최대치 +69(69-73)
        { 접미어 속성 부여 "- 바다코끼리" (등급: 4) — 원소, 냉기, 저항 }
        냉기 저항 +34(30-35)%
        --------
        전쟁군주 아이템
        --------
        히네코라의 머리카락
        """;

    [Fact]
    public void Hinekoras_lock_is_a_flag_searched_with_the_foreseeing_filter()
    {
        var item = ItemTextParser.Parse(HinekoraArmour);

        Assert.True(item.HasFlag("foreseeing"));
        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("히네코라"));
        var query = TradeQueryBuilder.Build(TradeQueryOptions.DefaultsFor(item))["query"]!;
        Assert.Equal("true", query["filters"]!["misc_filters"]!["filters"]!["foreseeing"]!["option"]!.GetValue<string>());
    }
}
