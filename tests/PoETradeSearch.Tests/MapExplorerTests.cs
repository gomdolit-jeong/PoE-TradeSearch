using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Maps;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>지도 탐색기: 정규식 만들기와 6모드/8모드 판매자 검색.</summary>
public class MapExplorerTests
{
    private static readonly StatDefinition[] Global =
    [
        new("explicit.stat_3464419871", "Monsters reflect #% of Physical Damage", "explicit"),
        new("explicit.stat_2764017512", "Monsters reflect #% of Elemental Damage", "explicit"),
        new("explicit.stat_1910157106", "Players cannot Regenerate Life, Mana or Energy Shield", "explicit"),
        new("explicit.stat_1341845920", "Monsters Reflect Hexes", "explicit"),
        new("explicit.stat_2326202293", "Players are Cursed with Temporal Chains", "explicit"),
        new("explicit.stat_558910024", "Players are Cursed with Elemental Weakness", "explicit"),
        new("explicit.stat_1890519597", "#% increased Monster Damage", "explicit"),
        // 목록 밖 지도 옵션: 정규식이 여기에 걸리면 안 된다
        new("explicit.stat_1", "Monsters have #% chance to Avoid Elemental Ailments", "explicit"),
    ];

    private static readonly StatDefinition[] Kakao =
    [
        new("explicit.stat_3464419871", "몬스터가 물리 피해의 #%를 반사", "explicit"),
        new("explicit.stat_2764017512", "몬스터가 원소 피해의 #%를 반사", "explicit"),
        new("explicit.stat_1910157106", "플레이어가 생명력, 마나 또는 에너지 보호막 재생 불가", "explicit"),
        new("explicit.stat_1341845920", "몬스터가 사술을 반사", "explicit"),
        new("explicit.stat_2326202293", "플레이어가 시간의 사슬 저주에 걸림", "explicit"),
        new("explicit.stat_558910024", "플레이어가 원소 약화 저주에 걸림", "explicit"),
        new("explicit.stat_1890519597", "몬스터 피해 #% 증가", "explicit"),
        new("explicit.stat_1", "몬스터가 #%의 확률로 원소 상태 이상 긴급회피", "explicit"),
    ];

    private static readonly string[] Chosen =
    [
        "Monsters reflect #% of Physical Damage", "Monsters reflect #% of Elemental Damage",
        "Players cannot Regenerate Life, Mana or Energy Shield", "Monsters Reflect Hexes",
        "Players are Cursed with Temporal Chains", "Players are Cursed with Elemental Weakness",
        "#% increased Monster Damage", "No such mod any more",
    ];

    private static MapModCatalog Catalog() => MapModCatalog.Build(Chosen, Global, Kakao, GameData.BuiltIn().MapExplorer.Headers);

    private static MapModEntry Mod(MapModCatalog catalog, string english) => catalog.Mods.Single(m => m.English == english);

    [Fact]
    public void Catalog_pairs_english_and_korean_by_stat_id_and_skips_unknown_texts()
    {
        var catalog = Catalog();
        Assert.Equal(7, catalog.Mods.Count);
        Assert.Equal("몬스터가 물리 피해의 #%를 반사", Mod(catalog, "Monsters reflect #% of Physical Damage").Korean);
        Assert.Contains("Monsters have #% chance to Avoid Elemental Ailments", catalog.OtherEnglish);
        Assert.Contains("Atlas Drops", catalog.OtherEnglish);
    }

    [Fact]
    public void Catalog_adds_other_map_mods_like_tier_17_ones_automatically()
    {
        StatDefinition[] global = [.. Global,
            new("explicit.stat_t17", "Players are assaulted by Bloodstained Sawblades", "explicit"),
            new("explicit.stat_scarab", "Rare Monsters in your Maps have #% chance to drop an additional Rare Weapon", "explicit"),
            new("explicit.stat_jewel", "#% increased Area Damage", "explicit")];
        var data = GameData.BuiltIn().MapExplorer;
        var catalog = MapModCatalog.Build(Chosen, global, Kakao, data.Headers, data.AutoStarts, data.AutoExclude);

        Assert.Contains(catalog.Mods, m => m.English == "Players are assaulted by Bloodstained Sawblades");
        // 아틀라스/갑충석의 "in your Maps" 옵션과 지도 옵션이 아닌 것은 넣지 않는다
        Assert.DoesNotContain(catalog.Mods, m => m.English.Contains("in your Maps"));
        Assert.DoesNotContain(catalog.Mods, m => m.English == "#% increased Area Damage");
        // 자주 쓰는 옵션이 먼저
        Assert.Equal("Monsters reflect #% of Physical Damage", catalog.Mods[0].English);
    }

    [Theory]
    [InlineData(86, new[] { 86, 99, 100, 250, 999 }, new[] { 0, 5, 85, 9, 10 })]
    [InlineData(100, new[] { 100, 101, 199, 200, 999 }, new[] { 99, 10, 1, 50 })]
    [InlineData(105, new[] { 105, 109, 110, 200 }, new[] { 104, 100, 99, 15 })]
    [InlineData(5, new[] { 5, 9, 10, 55, 300 }, new[] { 0, 4 })]
    [InlineData(90, new[] { 90, 95, 100 }, new[] { 89, 9 })]
    public void AtLeast_matches_exactly_the_numbers_at_or_above(int min, int[] yes, int[] no)
    {
        var regex = new System.Text.RegularExpressions.Regex($"^({MapRegexBuilder.AtLeast(min)})$");
        Assert.All(yes, n => Assert.Matches(regex, n.ToString()));
        Assert.All(no, n => Assert.DoesNotMatch(regex, n.ToString()));
    }

    [Theory]
    [InlineData(MapLanguage.English)]
    [InlineData(MapLanguage.Korean)]
    public void Avoid_tokens_hit_the_chosen_mods_and_nothing_else(MapLanguage language)
    {
        var catalog = Catalog();
        var avoid = new[] { "Monsters reflect #% of Physical Damage", "Monsters reflect #% of Elemental Damage",
                            "Players are Cursed with Temporal Chains" }.Select(e => Mod(catalog, e)).ToList();
        var request = new MapRegexRequest();
        request.Avoid.AddRange(avoid);

        var result = MapRegexBuilder.Build(request, language, catalog, GameData.BuiltIn().MapExplorer.Headers);
        Assert.StartsWith("\"!", result.Regex);
        Assert.Empty(result.Skipped);

        var tokens = result.Regex.Trim('"').TrimStart('!').Split('|');
        // 게임 화면 글자(# 자리에 숫자)로 확인한다.
        string Shown(MapModEntry m) => m.Text(language)!.Replace("#", "20").ToLowerInvariant();
        foreach (var mod in avoid)
            Assert.Contains(tokens, t => MapRegexBuilder.Matches(Shown(mod), t));
        foreach (var mod in catalog.Mods.Except(avoid))
            Assert.DoesNotContain(tokens, t => MapRegexBuilder.Matches(Shown(mod), t));
        foreach (var other in catalog.Others(language))
            Assert.DoesNotContain(tokens, t => MapRegexBuilder.Matches(other.ToLowerInvariant(), t));
    }

    [Fact]
    public void Header_minimums_become_separate_and_groups()
    {
        var request = new MapRegexRequest();
        request.HeaderMins["atlas"] = 86;
        request.HeaderMins["pack"] = 20;
        var headers = GameData.BuiltIn().MapExplorer.Headers;

        var korean = MapRegexBuilder.Build(request, MapLanguage.Korean, Catalog(), headers);
        Assert.Equal("\"획득물: .([1-9][0-9][0-9]|8[6-9]|9[0-9])%\" \"규모: .([1-9][0-9][0-9]|2[0-9]|[3-9][0-9])%\"", korean.Regex);

        var english = MapRegexBuilder.Build(request, MapLanguage.English, Catalog(), headers);
        Assert.StartsWith("\"drops: .(", english.Regex);
        // 실제 3.30 머리 줄 글자에 맞는지
        var atlas = new System.Text.RegularExpressions.Regex(english.Regex[1..english.Regex.IndexOf("%\"", StringComparison.Ordinal)] + "%", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.Matches(atlas, "Atlas Drops: +86% (augmented)");
        Assert.DoesNotMatch(atlas, "Atlas Drops: +58% (augmented)");
    }

    [Fact]
    public void Header_without_korean_label_is_reported_as_skipped()
    {
        var request = new MapRegexRequest();
        request.HeaderMins["threads"] = 20;
        var result = MapRegexBuilder.Build(request, MapLanguage.Korean, Catalog(), GameData.BuiltIn().MapExplorer.Headers);
        Assert.Equal("", result.Regex);
        Assert.Single(result.Skipped);
    }

    [Fact]
    public void Builtin_map_mods_exist()
    {
        var data = GameData.BuiltIn().MapExplorer;
        Assert.True(data.Mods.Count > 50);
        Assert.Contains(data.Headers, h => h.Id == "atlas" && h.TradeFilter == "map_bonus");
    }

    [Fact]
    public void Seller_search_asks_for_exact_mod_count_and_map_filters()
    {
        var search = new MapSellerSearch { ModCount = 8, TierMin = 16, Corrupted = true };
        search.HeaderMins["map_bonus"] = 80;
        var query = search.BuildQuery()["query"]!;

        Assert.Equal("map", (string?)query["filters"]!["type_filters"]!["filters"]!["category"]!["option"]);
        Assert.Equal("rare", (string?)query["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]);
        Assert.Equal(16, (int)query["filters"]!["map_filters"]!["filters"]!["map_tier"]!["min"]!);
        Assert.Equal(80, (int)query["filters"]!["map_filters"]!["filters"]!["map_bonus"]!["min"]!);
        Assert.Equal("true", (string?)query["filters"]!["misc_filters"]!["filters"]!["corrupted"]!["option"]);
        var stat = query["stats"]![0]!["filters"]![0]!;
        Assert.Equal(MapSellerSearch.AffixCountStat, (string?)stat["id"]);
        Assert.Equal(8, (int)stat["value"]!["min"]!);
        Assert.Equal(8, (int)stat["value"]!["max"]!);
    }

    [Fact]
    public void Listings_are_grouped_by_seller_with_bulk_whisper()
    {
        TradeListing L(string account, double price, string currency, bool online = true) => new()
        {
            AccountName = account, CharacterName = account + "_char", PriceAmount = price, PriceCurrency = currency,
            SellerOnline = online, Whisper = $"@{account}_char hi",
        };
        var sellers = MapSeller.Group([L("a", 5, "chaos"), L("b", 3, "chaos"), L("a", 7, "chaos"), L("a", 1, "divine")]);

        Assert.Equal(["a", "b"], sellers.Select(s => s.Account));
        Assert.Equal(3, sellers[0].Count);
        Assert.Equal([("chaos", 12.0), ("divine", 1.0)], sellers[0].Totals);
        Assert.Equal("@a_char 안녕하세요, Covens 리그에 올리신 지도 3개를 모두 사고 싶습니다. 합계 12 카오스 + 1 디바인 맞나요?",
            sellers[0].BulkWhisper(true, "Covens", c => c == "chaos" ? "카오스" : "디바인"));
        // 매물 하나는 거래소 귓속말 그대로
        Assert.Equal("@b_char hi", sellers[1].BulkWhisper(true, "Covens", c => c));
    }
}
