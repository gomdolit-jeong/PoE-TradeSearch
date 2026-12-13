using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>용병 소환장. 아이템 글자는 실제 카카오 복사, 거래소 데이터는 실제 카카오/글로벌 응답에서 줄였다.</summary>
public class MercenaryTests
{
    private const string KoreanWarrant = """
        아이템 종류: 지도 조각
        아이템 희귀도: 일반
        용병 소환장
        --------
        세네카 - 리치 군주의 봉신
        --------
        빌드: 우물의 군목
        용병 레벨: 83
        --------
        심연의 뿌리기
        투사체 속도 증가 (등급: 2)
        상위 시전 속도 증가 (등급: 3)
        물리를 추가 카오스로 전환 (등급: 2)
        관통 (등급: 2)
        상위 명중 시 위축 (등급: 3)
        --------
        심연의 뿌리기 폭파
        상위 카오스 추가 (등급: 3)
        상위 효과 범위 증가 (등급: 3)
        치명타 확률 (등급: 2)
        --------
        지하의 힘
        --------
        징벌
        상위 효과 범위 증가 (등급: 3)
        공격 속도 증가 (등급: 2)
        관대함 (등급: 2)
        공격 시 원소 피해 (등급: 2)
        도금된 추가 대상 (등급: 3)
        --------
        재의 전령
        --------
        화염 질주
        재사용 대기시간 회복 (등급: 2)
        상위 지속시간 증폭 (등급: 3)
        --------
        이 아이템을 우클릭하여 용병 정보를 확인할 수 있습니다.
        전용 지도 장치에서 해당 아이템을 사용해 시험장으로 가는 포탈을 열 수 있습니다. 전에 싸운 적이 있는 이 용병이 해당 지역에 다시 나타나 재대결할 수 있습니다. 아틀라스를 보는 동안 이 아이템을 우클릭하면 위치를 찾을 수 있습니다.
        """;

    private static readonly StatMatcher Matcher = new(
    [
        new("mercenary.skill_50122", "심연의 뿌리기", "mercenary"),
        new("mercenary.skill_41822", "심연의 뿌리기 폭파", "mercenary"),
        new("mercenary.skill_30431", "관통상", "mercenary"),
        new("mercenary.support_56267", "관통 (2등급)", "mercenary"),
        new("mercenary.support_8607", "상위 시전 속도 증가 (3등급)", "mercenary"),
        new("mercenary.support_58471", "도금된 추가 대상 (3등급)", "mercenary"),
        new("mercenary.support_37259", "도금된 추가 대상 (3등급)", "mercenary"),
        new("mercenary.support_57644", "Projectile Speed (Tier 2)", "mercenary"),
    ]);

    [Fact]
    public void Reads_build_level_and_skills_with_supports()
    {
        var item = ItemTextParser.Parse(KoreanWarrant);

        Assert.Equal("우물의 군목", item.MercenaryBuild);
        Assert.Equal(83, item.MercenaryLevel);
        Assert.Equal(["심연의 뿌리기", "심연의 뿌리기 폭파", "지하의 힘", "징벌", "재의 전령", "화염 질주"],
            item.MercenarySkills.Select(s => s.Name));
        var first = item.MercenarySkills[0];
        Assert.Equal(5, first.Supports.Count);
        Assert.Equal(new MercenarySupport("관통", 2, "관통 (등급: 2)"), first.Supports[3]);
        Assert.Empty(item.MercenarySkills[2].Supports);
        Assert.Empty(item.Mods);
    }

    [Fact]
    public void Skills_and_supports_match_mercenary_stats_and_start_unchecked()
    {
        var item = ItemTextParser.Parse(KoreanWarrant);
        var matches = Matcher.Match(item);

        var skill = matches.First(m => m.DisplayText == "심연의 뿌리기");
        Assert.Equal("mercenary.skill_50122", skill.Stat!.Id);
        Assert.Equal(MercenaryPart.Skill, skill.Mercenary);
        // "관통"은 스킬 "관통상"이 아니라 2등급 보조 젬에 맞아야 한다.
        var pierce = matches.Single(m => m.DisplayText == "관통 (등급: 2)");
        Assert.Equal("mercenary.support_56267", pierce.Stat!.Id);
        Assert.Equal(MercenaryPart.Support, pierce.Mercenary);
        Assert.Equal("mercenary.skill_41822", matches.First(m => m.DisplayText == "심연의 뿌리기 폭파").Stat!.Id);
        // 같은 글자의 stat이 둘이면 둘 중 하나로 찾는다.
        var gilded = matches.Single(m => m.DisplayText == "도금된 추가 대상 (등급: 3)");
        Assert.Equal(["mercenary.support_37259"], gilded.AlternativeIds);
        Assert.All(matches, m => Assert.False(ModDefaults.EnabledByDefault(item, m)));
    }

    [Fact]
    public void English_support_tier_text_is_matched()
    {
        var item = new ParsedItem();
        item.MercenarySkills.Add(new MercenarySkill("Rain of Arrows", [new MercenarySupport("Projectile Speed", 2, "Projectile Speed (Tier: 2)")]));

        Assert.Equal("mercenary.support_57644", Matcher.Match(item).Single(m => m.Mercenary == MercenaryPart.Support).Stat!.Id);
    }

    [Fact]
    public void Searches_by_build_with_mercenary_warrant_discriminator()
    {
        var gems = GemCatalog.Parse("""
            {"result":[{"id":"map","label":"지도","entries":[
              {"type":"용병 소환장"},
              {"type":"AbyssalTemplar","text":"용병 소환장 (우물의 군목)","disc":"mercenary_warrant"},
              {"type":"AurasMinionsTemplarSmiteNoble","text":"용병 소환장 (악명 높은 전쟁사제)","disc":"mercenary_warrant"}]}]}
            """);
        var item = ItemTextParser.Parse(KoreanWarrant);
        var options = TradeQueryOptions.DefaultsFor(item, gems);

        Assert.True(options.UseBaseType);
        var type = TradeQueryBuilder.Build(options)["query"]!["type"]!;
        Assert.Equal("AbyssalTemplar", (string?)type["option"]);
        Assert.Equal("mercenary_warrant", (string?)type["discriminator"]);

        // 베이스 일치를 끄면 빌드와 상관없이 찾는다.
        options.UseBaseType = false;
        Assert.Null(TradeQueryBuilder.Build(options)["query"]!["type"]);
    }

    [Fact]
    public void Listing_skills_and_build_are_read()
    {
        // 카카오 실제 fetch 응답 모양(줄였음).
        var json = """
            {"result":[{"id":"x","listing":{"price":{"amount":1,"currency":"alch"}},"item":{"typeLine":"용병 소환장","baseType":"용병 소환장",
              "properties":[{"name":"","values":[["조브 - 아자디의 울음꾼",0]],"displayMode":0},
                {"name":"빌드","values":[["악명 높은 칼날 매복자",0]],"displayMode":0},
                {"name":"용병 레벨","values":[["83",0]],"displayMode":0,"type":78}],
              "mercenarySkills":[
                {"hash":11054,"name":"칼날 덫","supports":[{"hash":61471,"name":"치명타 확률","tier":2},{"hash":2555,"name":"다중 덫","tier":3}]},
                {"hash":2792,"name":"은총"}]}}]}
            """;

        var listing = Assert.Single(TradeListing.ParseFetchResponse(json));
        Assert.Equal("악명 높은 칼날 매복자", listing.MercenaryBuild);
        Assert.Equal(["칼날 덫", "은총"], listing.MercenarySkills.Select(s => s.Name));
        Assert.Equal(["치명타 확률 (2등급)", "다중 덫 (3등급)"], listing.MercenarySkills[0].Supports.Select(s => s.Text));
    }
}
