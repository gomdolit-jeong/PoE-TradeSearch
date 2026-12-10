using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>카카오 거래소에 끝 공백이 붙어 적힌 고유 이름. 글자는 실제 카카오 아이템 목록과 매물.</summary>
public class UniqueNameTests
{
    private static readonly GemCatalog Items = GemCatalog.Parse("""
        {"result":[{"id":"tincture","label":"팅크","entries":[
          {"type":"재껍질 팅크"},
          {"type":"재껍질 팅크","text":"들불 체관  재껍질 팅크","name":"들불 체관 ","flags":{"unique":true}}
        ]}]}
        """);

    private const string Wildfire = """
        아이템 종류: 팅크
        아이템 희귀도: 고유
        들불 체관
        재껍질 팅크
        --------
        0.60초마다 마나 연소 유발
        비활성화 시 재사용 대기시간 7초
        --------
        요구사항:
        레벨: 32
        --------
        아이템 레벨: 83
        --------
        { 고정 속성 부여 — 피해, 원소, 화염, 공격, 상태 이상 }
        근접 무기 사용 시 25%의 확률로 점화 유발
        --------
        { 고유 속성 부여 — 원소, 화염 }
        마나 연소 하나당 피격 시 받는 화염 피해 -1
        """;

    [Fact]
    public void Unique_name_is_searched_as_written_on_the_trade_site()
    {
        var item = ItemTextParser.Parse(Wildfire);
        var query = TradeQueryBuilder.Build(TradeQueryOptions.DefaultsFor(item, Items))["query"]!;
        Assert.Equal("들불 체관 ", query["name"]!.GetValue<string>());
        Assert.Equal("재껍질 팅크", query["type"]!.GetValue<string>());
    }

    [Fact]
    public void Other_unique_names_are_unchanged()
    {
        Assert.Null(Items.FindUniqueName("헤드헌터"));
        Assert.Equal("들불 체관 ", Items.FindUniqueName("들불 체관"));
    }
}
