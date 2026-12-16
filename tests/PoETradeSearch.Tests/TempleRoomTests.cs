using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>앗조아틀의 연대기 방 조건. 한글 글자는 실제 카카오 복사.</summary>
public class TempleRoomTests
{
    private const string KoreanChronicle = """
        아이템 종류: 기타 지도 아이템
        아이템 희귀도: 화폐
        앗조아틀의 연대기
        --------
        지역 레벨: 83
        --------
        열린 방:
        폭풍 제조기 (1등급)
        측량사의 조사 (1등급)
        오토마톤 제조실 (2등급)
        통로
        화염의 용광로 (3등급)
        도리아니의 학회 (3등급)
        앗조아틀의 정점
        --------
        "바알인은 앗조아틀에서 불로 실험을 했다고 한다. 하지만 그 목적은 알려지지 않았다." - 이시우스 페란두스, 유물 모음집, 까맣게 탄 양피지
        --------
        우클릭하면 앗조아틀의 사원을 확인할 수 있습니다.
        전용 지도 장치에서 사용하여 현재 시간대에 있는 앗조아틀의 사원으로 통하는 포탈을 열 수 있습니다.
        """;

    // 영문 닫힌 방 목록은 실제 글자로 확인하지 못했다: 같은 구역과 다음 구역 두 경우를 모두 받는다.
    private const string EnglishChronicle = """
        Item Class: Misc Map Items
        Rarity: Currency
        Chronicle of Atzoatl
        --------
        Area Level: 83
        --------
        Open Rooms:
        Doryani's Institute (Tier 3)
        Apex of Atzoatl
        --------
        Obstructed Rooms:
        Locus of Corruption (Tier 3)
        Tunnels
        --------
        Right-click to view the Temple of Atzoatl.
        """;

    private static readonly StatMatcher Matcher = new(
    [
        new("pseudo.pseudo_temple_storm_room_1", "다음의 방 보유: 폭풍 제조기 (1등급)", "pseudo"),
        new("pseudo.pseudo_temple_cartography_room_1", "다음의 방 보유: 측량사의 서재 (1등급)", "pseudo"),
        new("pseudo.pseudo_temple_boss_minions_2", "다음의 방 보유: 오토마톤 제조실 (2등급)", "pseudo"),
        new("pseudo.pseudo_temple_passageways", "다음의 방 보유: 통로", "pseudo"),
        new("pseudo.pseudo_temple_boss_fire_3", "다음의 방 보유: 화염의 용광로 (3등급)", "pseudo"),
        new("pseudo.pseudo_temple_gem_room_3", "다음의 방 보유: 도리아니의 학회 (3등급)", "pseudo"),
        new("pseudo.pseudo_temple_apex", "다음의 방 보유: 앗조아틀의 정점", "pseudo"),
        new("pseudo.pseudo_temple_armour_room_1", "다음의 방 보유: 방어구 장인의 작업장 ( 1등급)", "pseudo"),
        new("pseudo.pseudo_temple_corruption_room_3", "Has Room: Locus of Corruption (Tier 3)", "pseudo"),
        new("pseudo.pseudo_temple_gem_room_3", "Has Room: Doryani's Institute (Tier 3)", "pseudo"),
        new("pseudo.pseudo_temple_tunnels", "Has Room: Tunnels", "pseudo"),
        new("pseudo.pseudo_temple_gem_room_2", "다음의 방 보유: 마석학부 (2등급)", "pseudo"),
        new("pseudo.pseudo_temple_breach_room_1", "다음의 방 보유: 파편 연구소 (1등급)", "pseudo"),
    ]);

    [Fact]
    public void Korean_room_aliases_differ_from_trade_text()
    {
        // 아이템 글자와 거래소 글자가 다른 방. 카카오 매물의 방 목록으로 확인함.
        // "마법부 (2등급)" = 거래소 "마석학부 (2등급)", "이형 연구소 (1등급)" = 거래소 "파편 연구소 (1등급)".
        var item = ItemTextParser.Parse("""
            아이템 종류: 기타 지도 아이템
            아이템 희귀도: 화폐
            앗조아틀의 연대기
            --------
            지역 레벨: 83
            --------
            열린 방:
            마법부 (2등급)
            이형 연구소 (1등급)
            --------
            우클릭하면 앗조아틀의 사원을 확인할 수 있습니다.
            """);

        Assert.Equal(["pseudo.pseudo_temple_gem_room_2", "pseudo.pseudo_temple_breach_room_1"],
                     Matcher.Match(item).Select(m => m.Stat!.Id));
    }

    [Fact]
    public void Korean_chronicle_rooms_become_room_filters_with_tier3_open_rooms_on()
    {
        var item = ItemTextParser.Parse(KoreanChronicle);

        Assert.Equal(7, item.TempleRooms.Count);
        Assert.All(item.TempleRooms, r => Assert.True(r.Open));
        Assert.Empty(item.Mods);

        var matches = Matcher.Match(item);
        Assert.All(matches, m => Assert.True(m.IsMatched));
        // 아이템 글자 "측량사의 조사"는 거래소 글자 "측량사의 서재"와 다르다(game-data.json aliases).
        Assert.Equal("pseudo.pseudo_temple_cartography_room_1", matches[1].Stat!.Id);

        var options = TradeQueryOptions.DefaultsFor(item);
        foreach (var m in matches)
            options.Stats.Add(new StatFilter { StatId = m.Stat!.Id, Option = m.Option, Enabled = ModDefaults.EnabledByDefault(item, m) });
        var filters = TradeQueryBuilder.Build(options)["query"]!["stats"]![0]!["filters"]!.AsArray();

        Assert.Equal(["pseudo.pseudo_temple_boss_fire_3", "pseudo.pseudo_temple_gem_room_3"],
                     filters.Select(f => f!["id"]!.GetValue<string>()));
        Assert.All(filters, f => Assert.Equal(1, f!["value"]!["option"]!.GetValue<int>()));
    }

    [Fact]
    public void Obstructed_rooms_are_searched_as_closed()
    {
        var item = ItemTextParser.Parse(EnglishChronicle);

        Assert.Equal(
            [new TempleRoom("Doryani's Institute (Tier 3)", true), new TempleRoom("Apex of Atzoatl", true),
             new TempleRoom("Locus of Corruption (Tier 3)", false), new TempleRoom("Tunnels", false)],
            item.TempleRooms);

        var locus = Matcher.Match(item).Single(m => m.Source[0].Text.StartsWith("Locus"));
        Assert.Equal(2, locus.Option);
        Assert.False(ModDefaults.EnabledByDefault(item, locus));
    }

    [Fact]
    public void Room_names_ignore_extra_spaces_in_trade_text()
    {
        var item = new ParsedItem();
        item.TempleRooms.Add(new TempleRoom("방어구 장인의 작업장 (1등급)", true));

        Assert.Equal("pseudo.pseudo_temple_armour_room_1", Matcher.Match(item).Single().Stat!.Id);
    }

    [Fact]
    public void Listing_rooms_are_read_from_additional_properties()
    {
        // 카카오 실제 fetch 응답 모양(줄였음).
        var json = """
            {"result":[{"id":"x","listing":{"price":{"amount":40,"currency":"chaos"}},"item":{"typeLine":"앗조아틀의 연대기",
              "properties":[{"name":"지역 레벨","values":[["79",0]],"displayMode":0,"type":34}],
              "additionalProperties":[{"name":"열린 방:","values":[],"displayMode":0},
                {"name":"","values":[["무덤",0]],"displayMode":0,"type":49},
                {"name":"","values":[["도리아니의 학회 (3등급)",0]],"displayMode":0,"type":49},
                {"name":"닫힌 방:","values":[],"displayMode":0},
                {"name":"","values":[["타락의 현장 (3등급)",0]],"displayMode":0,"type":49}]}}]}
            """;

        var listing = Assert.Single(TradeListing.ParseFetchResponse(json));
        Assert.Equal(
            [new TempleRoom("무덤", true), new TempleRoom("도리아니의 학회 (3등급)", true), new TempleRoom("타락의 현장 (3등급)", false)],
            listing.TempleRooms);
    }

    [Fact]
    public void Korean_blocked_rooms_follow_in_same_section()
    {
        // 실제 카카오 복사: 닫힌 방 머리 줄은 "막힌 방:"이고 열린 방과 같은 구역에 온다.
        var item = ItemTextParser.Parse("""
            아이템 종류: 기타 지도 아이템
            아이템 희귀도: 화폐
            앗조아틀의 연대기
            --------
            지역 레벨: 83
            --------
            열린 방:
            금고의 방 (1등급)
            아틀라스의 세계 (3등급)
            앗조아틀의 정점
            막힌 방:
            회랑
            --------
            "앗조아틀에서 만들어진 방어구는 온 세상의 시샘을 샀다." - 이시우스 페란두스, 유물 모음집, 고대 금속
            --------
            우클릭하면 앗조아틀의 사원을 확인할 수 있습니다.
            """);

        Assert.Equal(
            [new TempleRoom("금고의 방 (1등급)", true), new TempleRoom("아틀라스의 세계 (3등급)", true),
             new TempleRoom("앗조아틀의 정점", true), new TempleRoom("회랑", false)],
            item.TempleRooms);
    }
}
