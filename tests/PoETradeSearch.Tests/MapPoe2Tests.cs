using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Maps;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>PoE2 경로석·서판 옵션 목록과 판매자 찾기 조건. 문구는 실제 trade2 데이터.</summary>
public class MapPoe2Tests
{
    // 같은 id에 "Area ..."와 "Map ..." 두 문구가 있다(한글도 같은 순서).
    private static readonly StatDefinition[] Global =
    [
        new("explicit.stat_689816330", "Area has #% increased chance to contain Shrines", "explicit"),
        new("explicit.stat_689816330", "Map has #% increased chance to contain Shrines", "explicit"),
        new("explicit.stat_2306002879", "#% increased Rarity of Items found in Map", "explicit"),
        new("explicit.stat_95249895", "#% more Monster Life", "explicit"),
        new("explicit.stat_349586058", "Area has patches of Chilled Ground", "explicit"),
        new("explicit.stat_159726667", "Monsters Sacrificed at Ritual Altars in Map grant #% increased Tribute", "explicit"),
    ];

    private static readonly StatDefinition[] Kakao =
    [
        new("explicit.stat_689816330", "지역에 성소가 등장할 확률 #% 증가", "explicit"),
        new("explicit.stat_689816330", "지도에 성소가 등장할 확률 #% 증가", "explicit"),
        new("explicit.stat_2306002879", "지도에서 발견되는 아이템 희귀도 #% 증가", "explicit"),
        new("explicit.stat_95249895", "몬스터 생명력 #% 증폭", "explicit"),
        new("explicit.stat_349586058", "지역에 냉각 지대 존재", "explicit"),
        new("explicit.stat_159726667", "지도의 의식 제단에 바친 몬스터가 주는 공물 #% 증가", "explicit"),
    ];

    [Fact]
    public void Tablet_mods_pair_korean_text_by_order()
    {
        var data = GameData.BuiltIn().TabletExplorer;
        var catalog = MapModCatalog.Build(data.Mods, Global, Kakao, data.Headers, data.AutoStarts, data.AutoExclude, data.AutoContains);

        var shrine = Assert.Single(catalog.Mods, m => m.English.StartsWith("Map has", StringComparison.Ordinal));
        Assert.Equal("지도에 성소가 등장할 확률 #% 증가", shrine.Korean);
        Assert.Contains(catalog.Mods, m => m.English == "#% increased Rarity of Items found in Map");
        Assert.DoesNotContain(catalog.Mods, m => m.English == "#% more Monster Life");
    }

    [Fact]
    public void Waystone_mods_skip_tablet_and_league_mechanic_lines()
    {
        var data = GameData.BuiltIn().WaystoneExplorer;
        var catalog = MapModCatalog.Build(data.Mods, Global, Kakao, data.Headers, data.AutoStarts, data.AutoExclude, data.AutoContains);

        Assert.Contains(catalog.Mods, m => m.English == "#% more Monster Life");
        Assert.Contains(catalog.Mods, m => m.English == "Area has patches of Chilled Ground");
        Assert.DoesNotContain(catalog.Mods, m => m.English.Contains("Shrines", StringComparison.Ordinal));
        Assert.DoesNotContain(catalog.Mods, m => m.English.Contains("Ritual", StringComparison.Ordinal));
    }

    [Fact]
    public void Tablet_seller_search_needs_each_wanted_mod()
    {
        var search = new MapSellerSearch
        {
            Category = "map.tablet", Rarity = "nonunique", BaseType = "Breach Tablet", ExcludeValdo = false, WantAll = true,
        };
        search.WantMods.Add(["explicit.stat_689816330"]);
        search.WantMods.Add(["explicit.stat_2306002879"]);

        var query = search.BuildQuery()["query"]!;
        Assert.Equal("Breach Tablet", query["type"]!.GetValue<string>());
        var stats = query["stats"]!.AsArray();
        Assert.Equal(3, stats.Count); // 옵션 개수 묶음 + 옵션마다 하나
        Assert.Equal("count", stats[1]!["type"]!.GetValue<string>());
        Assert.Null(query["filters"]!["misc_filters"]);
    }

    [Fact]
    public void Unitless_header_ends_at_line_end()
    {
        var headers = GameData.BuiltIn().WaystoneExplorer.Headers;
        var request = new MapRegexRequest();
        request.HeaderMins["revives"] = 2;
        var result = MapRegexBuilder.Build(request, MapLanguage.Korean, MapModCatalog.Empty, headers);
        Assert.EndsWith("$\"", result.Regex, StringComparison.Ordinal);
        Assert.DoesNotContain("%", result.Regex, StringComparison.Ordinal);
    }
}
