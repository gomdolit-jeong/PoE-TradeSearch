using System.Text.Json.Nodes;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>거래소 옵션 목록의 글자와 아이템 글자가 다른 옵션(stat-texts.json).</summary>
public class StatTextTests
{
    private static ParsedItem Item(ModType type, params string[] lines)
    {
        var item = new ParsedItem { RawText = "" };
        foreach (var line in lines)
            item.Mods.Add(ItemTextParser.ParseModLine(line)! with { Type = type });
        return item;
    }

    private static MatchedMod Single(string id, string tradeText, params string[] lines)
    {
        var type = id.Split('.')[0];
        var match = Assert.Single(new StatMatcher([new(id, tradeText, type)]).Match(Item(ModType.Explicit, lines)));
        Assert.Equal(id, match.Stat?.Id);
        return match;
    }

    [Theory]
    // 확률이 100%면 아이템에는 수치가 없다.
    [InlineData("explicit.stat_3814876985", "치명타 명중 시 #%의 확률로 권능 충전 획득", "치명타 명중 시 권능 충전 획득", 100)]
    [InlineData("explicit.stat_2221570601", "명중 시 #%의 일반 확률로 적 실명 유발", "명중 시 적 실명 유발", 100)]
    // 반대말은 거래소에 음수로 있다.
    [InlineData("explicit.stat_762600725", "막아낼 시 생명력 # 획득", "막아낼 시 생명력 5 상실", -5)]
    [InlineData("explicit.stat_3217704906", "주문 피해 #% 증폭", "주문 피해 10% 감폭", -10)]
    // 거래소 글자가 다른 옵션
    [InlineData("explicit.stat_2624927319", "몬스터 수 #% 증가", "지도 내 몬스터 무리 수 12% 증가", 12)]
    [InlineData("explicit.stat_3423006863", "화살이 대상을 추가 관통", "화살이 대상 2개를 추가 관통", 2)]
    public void Item_text_different_from_the_trade_list_is_found(string id, string tradeText, string itemText, double value) =>
        Assert.Equal(value, Single(id, tradeText, itemText).SearchValue);

    [Fact]
    public void Mods_longer_than_two_lines_are_joined()
    {
        const string text = "5초마다 번갈아 적용:\n방어도 #% 증가\n회피 #% 증가";
        var match = Single("explicit.stat_3686924792", text, "5초마다 번갈아 적용:", "방어도 40% 증가", "회피 40% 증가");
        Assert.Equal(3, match.Source.Count);
    }

    [Fact]
    public void Same_text_on_two_stats_requires_the_full_chance_on_the_chance_stat()
    {
        var matcher = new StatMatcher(
        [
            new("explicit.stat_3967845372", "명중 시 적이 취약성 저주에 걸림", "explicit"),
            new("explicit.stat_2213584313", "명중 시 적이 #%의 확률로 취약성 저주에 걸림", "explicit"),
        ]);
        var item = Item(ModType.Explicit, "명중 시 적이 취약성 저주에 걸림");
        var match = Assert.Single(matcher.Match(item));
        Assert.Equal(["explicit.stat_2213584313"], match.AlternativeIds);
        Assert.Equal(100, match.AlternativeMinimums["explicit.stat_2213584313"]);

        var options = new TradeQueryOptions { Item = item };
        options.Stats.Add(new StatFilter
        {
            StatId = match.Stat!.Id, AlternativeIds = match.AlternativeIds,
            AlternativeMinimums = match.AlternativeMinimums, Enabled = true,
        });
        var filters = JsonNode.Parse(TradeQueryBuilder.Build(options).ToJsonString())!["query"]!["stats"]![1]!["filters"]!;
        Assert.Null(filters[0]!["value"]);
        Assert.Equal(100, (double)filters[1]!["value"]!["min"]!);
    }

    [Fact]
    public void Sanctum_items_use_the_sanctum_stats()
    {
        var matcher = new StatMatcher(
        [
            new("explicit.stat_2250533757", "이동 속도 #% 증가", "explicit"),
            new("sanctum.stat_1416455556", "이동 속도 #% 증가", "sanctum"),
            new("sanctum.stat_1583320325", "명예 회복량 #% 증가", "sanctum"),
        ]);
        // 성역에만 있는 옵션이 같이 있으면 이동 속도도 성역 옵션이다.
        Assert.Equal(["sanctum.stat_1416455556", "sanctum.stat_1583320325"],
            matcher.Match(Item(ModType.Explicit, "이동 속도 8% 증가", "명예 회복량 9% 증가")).Select(m => m.Stat?.Id));

        var barya = Item(ModType.Explicit, "이동 속도 8% 증가");
        barya.BaseType = "의지의 시험 바리야";
        Assert.Equal("sanctum.stat_1416455556", Assert.Single(matcher.Match(barya)).Stat?.Id);
        // 보통 장비는 그대로다.
        Assert.Equal("explicit.stat_2250533757", Assert.Single(matcher.Match(Item(ModType.Explicit, "이동 속도 8% 증가"))).Stat?.Id);
    }
}
