using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Tests;

/// <summary>설명 문구가 붙은 희귀 아이템. 글자는 실제 카카오 클라이언트 상세 복사.</summary>
public class RareFlavourTextTests
{
    [Fact]
    public void Quoted_flavour_text_on_a_rare_is_not_read_as_mods()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 목걸이
            아이템 희귀도: 희귀
            솔 목걸이 사슬
            코브라 부적
            --------
            요구사항:
            레벨: 60
            --------
            아이템 레벨: 85
            --------
            격분 충전 최대치 +1 (enchant)
            --------
            { 접두어 속성 부여 "선동가의" (등급: 1) — 카오스, 젬 }
            모든 카오스 스킬 젬 레벨 +1
            { 접미어 속성 부여 "- 정밀함" (등급: 4) — 공격 }
            정확도 +120(100-165)
            --------
            "새로운 계곡, 새로운 숲마다 새로운 위험이
            도사리고 있었다. 많은 기사들이 대가를 치렀다.
            라이산다는 미모로 명성을 떨친 적은 없었지만, 계절마다 새로운
            흉터를 얻었고 그것을 기꺼이 받아들였다."
            """);

        Assert.Equal(3, item.Mods.Count);
        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("계곡") || m.Text.Contains("흉터"));
    }
    [Fact]
    public void Unique_flavour_text_without_quotes_is_not_read_as_mods()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 갑옷
            아이템 희귀도: 고유
            배교자
            비법가 예복
            --------
            퀄리티: +20% (augmented)
            --------
            요구사항:
            레벨: 78
            --------
            홈: R-W-B-B-W-B 
            --------
            아이템 레벨: 87
            --------
            퀄리티가 방어력을 증가시키지 않음 (enchant)
            (방어는 일반적으로 방어도, 회피, 에너지 보호막으로 구성됩니다) (enchant)
            퀄리티 2%당 최대 생명력 +1 (enchant)
            --------
            { 타락 고정 속성 부여 — 젬 }
            장착된 젬 레벨 +1
            --------
            { 고유 속성 부여 — 능력치 }
            힘 +31(30-50)
            { 고유 속성 부여 — 원소, 저항 }
            모든 원소 저항 +30(20-30)%
            { 고유 속성 부여 — 생명력 }
            장착한 방어구 아이템으로부터 에너지 보호막 최대치 대신 생명력 최대치를 얻음
            --------
            내가 신념을 완전히 저버리자, 내 고인 신념이 끈적한 하얀색 피가 되어
            자양분을 주는 것만큼이나 내 숨통을 조였다.
            --------
            타락
            """);

        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("신념") || m.Text.Contains("숨통"));
        Assert.Contains(item.Mods, m => m.Text.Contains("생명력 최대치를 얻음"));
    }
    [Fact]
    public void One_line_unique_flavour_text_is_not_read_as_a_mod()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 허리띠
            아이템 희귀도: 고유
            마법사의 피
            무거운 허리띠
            --------
            요구사항:
            레벨: 44
            --------
            아이템 레벨: 86
            --------
            { 고정 속성 부여 — 능력치 }
            힘 +33(25-35)
            --------
            { 고유 속성 부여 — 능력치 }
            민첩 +48(30-50)
            { 고유 속성 부여 }
            마법 특수 플라스크 사용 불가
            { 고유 속성 부여 }
            가장 왼쪽에 있는 마법 특수 플라스크 4(2-4)개가 지속적으로 플라스크 효과를 자신에게 적용함
            { 고유 속성 부여 }
            마법 특수 플라스크 효과 제거 불가
            --------
            힘의 강이 당신의 핏줄에 흐릅니다.
            """);

        Assert.DoesNotContain(item.Mods, m => m.Text.Contains("핏줄"));
        Assert.Contains(item.Mods, m => m.Text == "마법 특수 플라스크 효과 제거 불가");
    }
}
