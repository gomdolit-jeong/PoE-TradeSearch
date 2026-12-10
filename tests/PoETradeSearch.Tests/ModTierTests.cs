using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Tests;

/// <summary>상세 복사 머리 줄의 "(등급: N)"을 옵션마다 읽는다.</summary>
public class ModTierTests
{
    [Fact]
    public void Reads_tier_from_korean_and_english_headers()
    {
        var korean = ItemTextParser.Parse("""
            아이템 종류: 목걸이
            아이템 희귀도: 희귀
            마엘스트롬 갑
            오닉스 목걸이
            --------
            아이템 레벨: 85
            --------
            { 고정 속성 부여 — 능력치 }
            모든 능력치 +10(10-16)
            --------
            { 접두어 속성 부여 "포악한" (등급: 5) — 피해, 물리, 공격 }
            물리 피해의 14(11-15)%를 추가 화염 피해로 획득
            { 대가의 제작 접두어 속성 부여 "개량된" (단계: 4) — 생명력 }
            생명력 최대치 +70(56-70)
            """);
        Assert.Null(korean.Mods[0].Tier);
        Assert.Equal(5, korean.Mods[1].Tier);
        Assert.Null(korean.Mods[2].Tier); // 제작 옵션의 단계는 등급이 아니다

        var english = ItemTextParser.Parse("""
            Item Class: Rings
            Rarity: Rare
            Storm Loop
            Amethyst Ring
            --------
            Item Level: 85
            --------
            { Suffix Modifier "of the Titan" (Tier: 2) — Attribute }
            +50(43-50) to Strength
            """);
        Assert.Equal(2, english.Mods[0].Tier);
    }
}
