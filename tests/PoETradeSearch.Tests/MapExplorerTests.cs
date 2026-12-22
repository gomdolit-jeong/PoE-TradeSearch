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
    [InlineData(20, new[] { 20, 29, 30, 99, 120 }, new[] { 19, 2, 9, 0 })]
    public void AtLeast_matches_exactly_the_numbers_at_or_above(int min, int[] yes, int[] no)
    {
        // 게임처럼 머리 줄 한 줄 전체에서 찾는다("."과 "\d"로 줄인 정규식이 작은 수에 걸리지 않는지).
        var regex = new System.Text.RegularExpressions.Regex($"drops:.*({MapRegexBuilder.AtLeast(min)})%");
        string Line(int n) => $"atlas drops: +{n}% (augmented)";
        Assert.All(yes, n => Assert.Matches(regex, Line(n)));
        Assert.All(no, n => Assert.DoesNotMatch(regex, Line(n)));
        Assert.Equal(@"9.|8[6-9]|\d..", MapRegexBuilder.AtLeast(86));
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

    // 정규식 묶음 하나("..." 안)를 게임처럼 한 줄씩 찾는 .NET 정규식으로.
    private static System.Text.RegularExpressions.Regex Group(string group) =>
        new(group.Trim('"'), System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

    [Fact]
    public void Header_minimums_become_separate_and_groups()
    {
        var request = new MapRegexRequest();
        request.HeaderMins["atlas"] = 86;
        request.HeaderMins["rarity"] = 50;
        var headers = GameData.BuiltIn().MapExplorer.Headers;

        foreach (var (language, atlasLine, rarityLine, qualityLine) in new[]
                 {
                     (MapLanguage.English, "Atlas Drops: +{0}% (augmented)", "Item Rarity: +{0}% (augmented)", "Quality (Item Rarity): +{0}% (augmented)"),
                     (MapLanguage.Korean, "아틀라스 획득물: +{0}% (증대됨)", "아이템 희귀도: +{0}% (증대됨)", "품질 (아이템 희귀도): +{0}% (증대됨)"),
                 })
        {
            var regex = MapRegexBuilder.Build(request, language, Catalog(), headers).Regex;
            var groups = regex.Split("\" \"");
            Assert.Equal(2, groups.Length);
            var atlas = Group(groups[0]);
            var rarity = Group(groups[1]);
            Assert.Matches(atlas, string.Format(atlasLine, 86));
            Assert.Matches(atlas, string.Format(atlasLine, 120));
            Assert.DoesNotMatch(atlas, string.Format(atlasLine, 58));
            Assert.Matches(rarity, string.Format(rarityLine, 50));
            Assert.DoesNotMatch(rarity, string.Format(rarityLine, 49));
            // 콜론을 붙이므로 품질 줄에는 걸리지 않는다.
            Assert.DoesNotMatch(rarity, string.Format(qualityLine, 90));
            Assert.DoesNotMatch(atlas, string.Format(rarityLine, 99));
        }
    }

    [Fact]
    public void Header_any_puts_all_header_minimums_in_one_group()
    {
        var request = new MapRegexRequest { HeaderAny = true };
        request.HeaderMins["atlas"] = 86;
        request.HeaderMins["currency"] = 50;
        var regex = MapRegexBuilder.Build(request, MapLanguage.English, Catalog(), GameData.BuiltIn().MapExplorer.Headers).Regex;
        Assert.DoesNotContain("\" \"", regex);
        var group = Group(regex);
        Assert.Matches(group, "Atlas Drops: +90%");
        Assert.Matches(group, "More Currency: +60%");
        Assert.DoesNotMatch(group, "More Maps: +60%");
    }

    [Fact]
    public void Header_without_label_in_that_language_is_reported_as_skipped()
    {
        var headers = new[] { new GameData.MapHeaderDefinition("x", "영문만", En: "Only English") };
        var request = new MapRegexRequest();
        request.HeaderMins["x"] = 20;
        var result = MapRegexBuilder.Build(request, MapLanguage.Korean, Catalog(), headers);
        Assert.Equal("", result.Regex);
        Assert.Equal(["영문만"], result.Skipped);
    }

    [Fact]
    public void More_x_headers_are_told_apart_and_divination_is_english_only()
    {
        var headers = GameData.BuiltIn().MapExplorer.Headers;
        var request = new MapRegexRequest();
        request.HeaderMins["threads"] = 20;
        request.HeaderMins["divination"] = 30;

        var korean = MapRegexBuilder.Build(request, MapLanguage.Korean, Catalog(), headers);
        var threads = Group(korean.Regex);
        Assert.Matches(threads, "실낱 더 많음: +20%");
        Assert.DoesNotMatch(threads, "화폐 더 많음: +90%");
        Assert.DoesNotMatch(threads, "지도 더 많음: +90%");
        Assert.Equal(["점술 카드"], korean.Skipped);

        var english = MapRegexBuilder.Build(request, MapLanguage.English, Catalog(), headers);
        Assert.Empty(english.Skipped);
        var groups = english.Regex.Split("\" \"").Select(Group).ToList();
        Assert.Matches(groups[0], "More Threads: +25%");
        Assert.DoesNotMatch(groups[0], "More Currency: +25%");
        Assert.Matches(groups[1], "More Divination Cards: +30%");
    }

    [Fact]
    public void Line_end_anchor_separates_a_mod_contained_in_another()
    {
        var token = MapRegexBuilder.ShortestUnique("Players cannot Block", ["players cannot block spell damage"], 4);
        Assert.EndsWith("$", token);
        Assert.True(MapRegexBuilder.Matches("players cannot block", token));
        Assert.True(MapRegexBuilder.Matches("area is x\nplayers cannot block\nmonsters y", token));
        Assert.False(MapRegexBuilder.Matches("players cannot block spell damage", token));
        // 게임 정규식으로도 같은지(줄마다 $)
        var regex = Group(token);
        Assert.Matches(regex, "Area is x\nPlayers cannot Block\nMonsters y");
        Assert.DoesNotMatch(regex, "Players cannot Block Spell Damage");
    }

    [Theory]
    [InlineData(MapLanguage.English)]
    [InlineData(MapLanguage.Korean)]
    public void Want_any_is_one_group_and_want_all_is_one_group_per_mod(MapLanguage language)
    {
        var catalog = Catalog();
        var want = new[] { "Players are Cursed with Temporal Chains", "#% increased Monster Damage" }.Select(e => Mod(catalog, e)).ToList();
        string Shown(MapModEntry m) => m.Text(language)!.Replace("#", "20").ToLowerInvariant();

        var any = new MapRegexRequest();
        any.Want.AddRange(want);
        var anyResult = MapRegexBuilder.Build(any, language, catalog, []);
        Assert.DoesNotContain("\" \"", anyResult.Regex);
        Assert.DoesNotContain("!", anyResult.Regex);
        var anyTokens = anyResult.Regex.Trim('"').Split('|');
        foreach (var mod in want)
            Assert.Contains(anyTokens, t => MapRegexBuilder.Matches(Shown(mod), t));

        var all = new MapRegexRequest { WantAll = true };
        all.Want.AddRange(want);
        var groups = MapRegexBuilder.Build(all, language, catalog, []).Regex.Split("\" \"").Select(g => g.Trim('"')).ToList();
        Assert.Equal(2, groups.Count);
        // 묶음마다 옵션 하나에만 맞는다.
        foreach (var group in groups)
            Assert.Single(want, m => MapRegexBuilder.Matches(Shown(m), group));
        foreach (var mod in catalog.Mods.Except(want))
            Assert.DoesNotContain(groups, g => MapRegexBuilder.Matches(Shown(mod), g));
    }

    [Fact]
    public void Avoid_and_want_together_make_avoid_group_first()
    {
        var catalog = Catalog();
        var request = new MapRegexRequest();
        request.Avoid.Add(Mod(catalog, "Monsters Reflect Hexes"));
        request.Want.Add(Mod(catalog, "#% increased Monster Damage"));
        var regex = MapRegexBuilder.Build(request, MapLanguage.English, catalog, []).Regex;
        Assert.StartsWith("\"!", regex);
        Assert.Equal(2, regex.Split("\" \"").Length);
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
    public void Seller_search_excludes_valdo_maps_by_foil_variation_by_default()
    {
        var query = new MapSellerSearch { ModCount = 8 }.BuildQuery()["query"]!;
        Assert.Equal("none", (string?)query["filters"]!["misc_filters"]!["filters"]!["foil_variation"]!["option"]);

        var withValdo = new MapSellerSearch { ModCount = 8, ExcludeValdo = false }.BuildQuery()["query"]!;
        Assert.Null(withValdo["filters"]!["misc_filters"]);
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

    // 거래소 문구와 실제 지도 문구가 다른 옵션(2026-12-23 거래소 매물에서 확인).
    private static readonly StatDefinition[] VariantGlobal =
    [
        new("explicit.stat_1742567045", "Monsters have #% chance to gain a Frenzy Charge on Hit", "explicit"),
        new("explicit.stat_3667574329", "Players have #% more Accuracy Rating", "explicit"),
        new("explicit.stat_286947568", "Players Prevent +#% of Suppressed Spell Damage", "explicit"),
        new("explicit.stat_mine", "Players' Mine Throwing Skills throw up to # fewer Mines", "explicit"),
        new("explicit.stat_798009319", "Monsters' Action Speed cannot be modified to below Base Value\nMonsters' Movement Speed cannot be modified to below Base Value", "explicit"),
        new("explicit.stat_777421120", "Monsters' Movement Speed cannot be modified to below Base Value", "explicit"),
    ];

    private static readonly StatDefinition[] VariantKakao =
    [
        new("explicit.stat_1742567045", "몬스터가 명중 시 #%의 확률로 격분 충전 획득", "explicit"),
        new("explicit.stat_3667574329", "플레이어의 정확도 #% 증폭", "explicit"),
        new("explicit.stat_286947568", "플레이어가 억제된 주문 피해의 +#% 방지", "explicit"),
        new("explicit.stat_mine", "플레이어의 지뢰 투척 스킬이 지뢰를 최대 #개 덜 투척", "explicit"),
        new("explicit.stat_798009319", "몬스터의 동작 속도가 기본 수치 밑으로 내려가지 않음\n몬스터의 이동 속도가 기본 수치 밑으로 내려가지 않음", "explicit"),
        new("explicit.stat_777421120", "몬스터의 이동 속도가 기본 수치 밑으로 내려가지 않음", "explicit"),
    ];

    private static MapModCatalog VariantCatalog()
    {
        var data = GameData.BuiltIn().MapExplorer;
        return MapModCatalog.Build(VariantGlobal.Select(s => s.Text), VariantGlobal, VariantKakao, data.Headers, otherLines: data.OtherLines);
    }

    [Theory]
    [InlineData(MapLanguage.Korean, "explicit.stat_1742567045", "몬스터가 명중 시 격분 충전 획득", "몬스터가 명중 시 50%의 확률로 격분 충전 획득")]
    [InlineData(MapLanguage.Korean, "explicit.stat_286947568", "플레이어가 방지하는 억제된 주문 피해 -20%", "플레이어가 억제된 주문 피해의 +20% 방지")]
    [InlineData(MapLanguage.English, "explicit.stat_1742567045", "Monsters gain a Frenzy Charge on Hit", "Monsters have 50% chance to gain a Frenzy Charge on Hit")]
    [InlineData(MapLanguage.English, "explicit.stat_3667574329", "Players have 25% less Accuracy Rating", "Players have 25% more Accuracy Rating")]
    [InlineData(MapLanguage.English, "explicit.stat_286947568", "Players have -20% to amount of Suppressed Spell Damage Prevented", "Players Prevent +20% of Suppressed Spell Damage")]
    [InlineData(MapLanguage.English, "explicit.stat_798009319", "Monsters' Action Speed cannot be modified to below Base Value\nMonsters' Movement Speed cannot be modified to below Base Value",
                "Monsters' Action Speed cannot be modified to below Base Value\nMonsters' Movement Speed cannot be modified to below Base Value")]
    public void Regex_hits_the_text_shown_on_the_map_not_only_the_trade_text(MapLanguage language, string id, string shown, string tradeForm)
    {
        var catalog = VariantCatalog();
        var mod = catalog.Mods.Single(m => m.StatIds.Contains(id));
        foreach (var wantAll in new[] { false, true })
        {
            var request = new MapRegexRequest { WantAll = wantAll };
            request.Want.Add(mod);
            var regex = Group(MapRegexBuilder.Build(request, language, catalog, []).Regex);
            Assert.Matches(regex, shown);
            Assert.Matches(regex, tradeForm);
        }
    }

    [Theory]
    [InlineData(MapLanguage.Korean)]
    [InlineData(MapLanguage.English)]
    public void Regex_does_not_hit_lines_every_map_has(MapLanguage language)
    {
        var catalog = VariantCatalog();
        var lines = GameData.BuiltIn().MapExplorer.OtherLines;
        Assert.NotEmpty(lines);
        foreach (var mod in catalog.Mods)
        {
            var request = new MapRegexRequest();
            request.Want.Add(mod);
            var regex = Group(MapRegexBuilder.Build(request, language, catalog, []).Regex);
            Assert.All(lines, l => Assert.DoesNotMatch(regex, l.Replace("#", "16")));
        }
    }

    [Fact]
    public void Built_in_list_has_the_nightmare_map_mods_that_were_missing()
    {
        var mods = GameData.BuiltIn().MapExplorer.Mods;
        Assert.Contains("All Monster Damage from Hits always Ignites", mods);
        Assert.Contains("+#% to Monster Critical Strike Multiplier", mods);
        Assert.Contains("#% less effect of Curses on Monsters", mods);
        Assert.Contains(VariantGlobal[4].Text, mods);
    }
}
