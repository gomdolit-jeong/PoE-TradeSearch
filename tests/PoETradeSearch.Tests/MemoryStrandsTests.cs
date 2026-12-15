using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>기억 가닥. 아이템 글자는 실제 카카오 복사.</summary>
public class MemoryStrandsTests
{
    private const string KoreanRing = """
        아이템 종류: 반지
        아이템 희귀도: 희귀
        시신의 띠
        유기적 반지
        --------
        기억 가닥: 71
        --------
        요구사항:
        레벨: 59
        --------
        아이템 레벨: 85
        --------
        { 고정 속성 부여 — 물리 }
        받는 물리 피해 3% 추가 감소
        비-물리 피해 유형의 속성 부여 불가 — 변경이 불가능한 값
        (피해 유형 - 물리, 화염, 냉기, 번개, 카오스)
        --------
        { 접두어 속성 부여 "퉁퉁한" (등급: 2) — 생명력 }
        생명력 최대치 +99(85-99)
        { 접미어 속성 부여 "- 유령" (등급: 2) — 능력치 }
        민첩 +47(43-50)
        { 접미어 속성 부여 "- 히드라" (등급: 3) — 생명력 }
        1초마다 생명력 30.9(24.1-32) 재생
        { 접미어 속성 부여 "- 학자" (등급: 3) — 능력치 }
        지능 +38(38-42)
        --------
        우리의 육신은 하나로서 움직이기를 갈망한다.
        """;

    [Fact]
    public void Memory_strands_are_parsed()
    {
        var item = ItemTextParser.Parse(KoreanRing);

        Assert.Equal(71, item.MemoryStrands);
        Assert.Equal(85, item.ItemLevel);
        Assert.Equal("유기적 반지", item.BaseType);
    }

    [Fact]
    public void Memory_strands_go_to_misc_filters()
    {
        var item = ItemTextParser.Parse(KoreanRing);
        var options = TradeQueryOptions.DefaultsFor(item);
        Assert.Null(TradeQueryBuilder.Build(options)["query"]!["filters"]?["misc_filters"]?["filters"]?["memory_level"]);

        options.MemoryStrandsMin = 71;
        var filter = TradeQueryBuilder.Build(options)["query"]!["filters"]!["misc_filters"]!["filters"]!["memory_level"]!;
        Assert.Equal(71, (int)filter["min"]!);
        Assert.Null(filter["max"]);
    }

    [Fact]
    public void Listing_memory_strands_are_read()
    {
        // 카카오 실제 fetch 응답 모양(줄였음).
        var json = """
            {"result":[{"id":"x","listing":{"price":{"amount":1,"currency":"chaos"}},"item":{"typeLine":"유기적 반지","baseType":"유기적 반지",
             "frameType":2,"ilvl":84,"identified":true,"properties":[{"name":"기억 가닥","values":[["73",0]],"displayMode":0,"type":99}]}}]}
            """;
        var listing = Assert.Single(TradeListing.ParseFetchResponse(json));
        Assert.Equal(73, listing.MemoryStrands);
    }
}
