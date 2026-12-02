using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Tests;

/// <summary>한글 상세 복사의 분열/제작 옵션: 옵션 줄에 "(fractured)", "(crafted)"가 없고 머리 줄에만 표시가 있다.</summary>
public class FracturedHeaderTests
{
    private const string Boots = """
        아이템 종류: 장화
        아이템 희귀도: 희귀
        고통 발
        히드라 비늘 장화
        --------
        아이템 레벨: 85
        --------
        { 작열의 총주교 고정 속성 (하급) }
        동작 속도 4% 증가
        --------
        { 접두어 속성 부여 "해적의" (등급: 1) — 출현 }
        아이템 희귀도 +16(13-18)%
        { 대가의 제작 접두어 속성 부여 "개량된" (단계: 4) — 생명력 }
        생명력 최대치 +70(56-70)
        { 분열된 접미어 속성 부여 "- 바메스" (등급: 1) — 카오스, 저항 }
        카오스 저항 +35(31-35)%
        { 접미어 속성 부여 "- 무효화" (등급: 1) }
        주문 피해 억제 확률 +14(13-14)%
        --------
        분열된 아이템
        """;

    [Fact]
    public void Mod_under_a_fractured_header_is_fractured()
    {
        var item = ItemTextParser.Parse(Boots);
        Assert.Equal(ModType.Fractured, Assert.Single(item.Mods, m => m.Template == "카오스 저항 +#%").Type);
        // 머리 줄이 바뀌면 다시 일반 옵션이다.
        Assert.Equal(ModType.Explicit, Assert.Single(item.Mods, m => m.Template == "주문 피해 억제 확률 +#%").Type);
        Assert.Equal(ModType.Explicit, Assert.Single(item.Mods, m => m.Template == "아이템 희귀도 +#%").Type);
        Assert.True(item.FracturedItem);
    }

    [Fact]
    public void Mod_under_a_master_crafted_header_is_crafted()
    {
        var item = ItemTextParser.Parse(Boots);
        Assert.Equal(ModType.Crafted, Assert.Single(item.Mods, m => m.Template == "생명력 최대치 +#").Type);
        // 다음 머리 줄(분열)에서는 제작 표시가 이어지지 않는다.
        Assert.Equal(ModType.Fractured, Assert.Single(item.Mods, m => m.Template == "카오스 저항 +#%").Type);
    }
}
