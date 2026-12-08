using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>흔적 아이템. 글자는 실제 카카오 매물.</summary>
public class VestigialTests
{
    private const string VestigialAurora = """
        아이템 종류: 방패
        아이템 희귀도: 고유
        비호의 오로라
        흔적 용사의 연모양 방패
        --------
        막기 확률: 32% (augmented)
        방어도: 1107 (augmented)
        에너지 보호막: 223 (augmented)
        --------
        요구사항:
        레벨: 62
        힘: 85
        지능: 85
        --------
        홈: W-W 
        --------
        아이템 레벨: 83
        --------
        { 흔적 고정 속성 — 오라 }
        자신의 비-저주 오라 스킬 효과 10% 증가
        --------
        { 고유 속성 부여 — 방어력, 방어도, 에너지 보호막 }
        방어도 및 에너지 보호막 365(300-400)% 증가
        { 고유 속성 부여 — 원소, 냉기, 저항 }
        냉기 저항 최대치 +5%
        ("저항 최대치"는 90%를 넘어갈 수 없습니다)
        { 고유 속성 부여 — 원소, 저항 }
        모든 원소 저항 +10%
        { 고유 속성 부여 — 피해, 원소, 공격 }
        공격 스킬의 원소 피해 13(10-20)% 증가
        { 고유 속성 부여 }
        막기 확률 +6%
        { 고유 속성 부여 — 방어력, 에너지 보호막 }
        막아낼 시 방어도의 2%와 동일한 에너지 보호막 회복
        --------
        얼음과 하늘의 약조로 태어난 오로라여.
        경외와 권능을 자아내는구나.
        """;

    [Fact]
    public void Prefix_is_removed_from_the_base_and_searched_with_the_filter()
    {
        var item = ItemTextParser.Parse(VestigialAurora);
        Assert.True(item.Vestigial);
        Assert.Equal("용사의 연모양 방패", item.BaseType);
        Assert.Equal("흔적 용사의 연모양 방패", item.DisplayBaseType);

        var query = TradeQueryBuilder.Build(TradeQueryOptions.DefaultsFor(item))["query"]!;
        Assert.Equal("비호의 오로라", query["name"]!.GetValue<string>());
        Assert.Equal("용사의 연모양 방패", query["type"]!.GetValue<string>());
        Assert.Equal("true", query["filters"]!["misc_filters"]!["filters"]!["vestigial"]!["option"]!.GetValue<string>());
    }

    [Fact]
    public void Vestigial_header_is_read_as_implicit()
    {
        var item = ItemTextParser.Parse(VestigialAurora);
        var implicitMod = Assert.Single(item.Mods, m => m.Type == ModType.Implicit);
        Assert.Contains("비-저주 오라", implicitMod.Text);
    }

    [Fact]
    public void Divination_card_named_like_the_prefix_is_untouched()
    {
        var card = ItemTextParser.Parse("""
            아이템 종류: 점술 카드
            아이템 희귀도: 점술 카드
            흔적 없음
            --------
            중첩 개수: 1 / 5
            """);
        Assert.False(card.Vestigial);
        Assert.Equal("흔적 없음", card.BaseType);
    }
}
