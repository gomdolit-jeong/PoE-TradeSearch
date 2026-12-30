using System.Globalization;
using System.Text.Json.Nodes;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Core.Maps;

/// <summary>
/// 옵션이 N개(6모드, 8모드)인 희귀 지도를 파는 판매자를 찾는 거래소 조건.
/// 옵션 개수는 거래소의 "# Modifiers"(접두어 + 접미어 수) 의사 옵션으로 찾는다.
/// PoE2 경로석(map.waystone)과 서판(map.tablet)도 같은 모양으로 찾는다.
/// </summary>
public sealed class MapSellerSearch
{
    public const string AffixCountStat = TradeQueryBuilder.AffixCountStat;

    /// <summary>정확히 이 개수인 지도만. null이면 개수 상관없음.</summary>
    public int? ModCount { get; set; }
    public int? TierMin { get; set; }
    public int? TierMax { get; set; }

    /// <summary>거래소 지도 필터 id(map_bonus, map_iir, map_packsize) → 최소값.</summary>
    public Dictionary<string, int> HeaderMins { get; } = [];

    /// <summary>null = 상관없음, true = 타락만, false = 타락 제외.</summary>
    public bool? Corrupted { get; set; }

    /// <summary>
    /// 발도 지도(반짝이, 거래소 "Valdo Map")를 뺀다. 거래소의 반짝이 변형 필터를 "없음"으로 건다.
    /// </summary>
    public bool ExcludeValdo { get; set; } = true;

    public TradeMode Mode { get; set; } = TradeMode.InstantAndInPerson;

    /// <summary>거래소 분류: "map"(PoE1 지도), "map.waystone", "map.tablet".</summary>
    public string Category { get; set; } = "map";

    /// <summary>거래소 희귀도("rare", "nonunique"). null이면 조건 없음.</summary>
    public string? Rarity { get; set; } = "rare";

    /// <summary>베이스 이름(서판 종류 "균열 서판"). null이면 조건 없음.</summary>
    public string? BaseType { get; set; }

    /// <summary>있어야 하는 옵션들. 옵션 하나는 같은 글자의 거래소 id 여러 개일 수 있다.</summary>
    public List<IReadOnlyList<string>> WantMods { get; } = [];

    /// <summary>true면 <see cref="WantMods"/>가 모두 있어야, false면 하나라도 있으면 된다.</summary>
    public bool WantAll { get; set; }

    /// <summary>
    /// 영향 지도 조건: 영향 하나(쉐이퍼, 정복자, ...)마다 그 고정 옵션 id들(그중 하나라도 있으면 그 영향).
    /// </summary>
    public List<IReadOnlyList<string>> InfluenceGroups { get; } = [];

    /// <summary>true면 <see cref="InfluenceGroups"/>의 영향이 모두 있어야(태초자 + 엘더), false면 하나라도 있으면 된다.</summary>
    public bool InfluenceAll { get; set; }

    /// <summary>POST /api/trade/search/{league} 본문. 가격 낮은 순.</summary>
    public JsonObject BuildQuery()
    {
        var mapFilters = new JsonObject();
        if (TierMin is not null || TierMax is not null)
        {
            var tier = new JsonObject();
            if (TierMin is { } lo) tier["min"] = lo;
            if (TierMax is { } hi) tier["max"] = hi;
            mapFilters["map_tier"] = tier;
        }
        foreach (var (filter, min) in HeaderMins)
            if (min > 0)
                mapFilters[filter] = new JsonObject { ["min"] = min };

        // PoE2 비로그인 거래소는 필터 개수 제한이 엄격하다(pseudo_number_of_affix_mods 포함 3개 초과 시 400).
        // 중복 조건은 뺀다:
        // - 경로석은 map_filters(등급·희귀도 등)가 있으면 분류(map.waystone)가 중복이고,
        //   옵션 3개 이상(4·6·7·8모드)이면 일반·마법(최대 2개)이 배제돼 희귀도(rare)도 중복이다(고유 경로석 없음).
        // - 서판은 베이스(type)를 고르면 분류(map.tablet)가 중복이다.
        bool isWaystone = Category == "map.waystone";
        bool omitCategory = (isWaystone && mapFilters.Count > 0)
                            || (Category == "map.tablet" && BaseType is { Length: > 0 });
        bool omitRarity = isWaystone && ModCount >= 3;

        var typeFilters = new JsonObject();
        if (!omitCategory)
            typeFilters["category"] = new JsonObject { ["option"] = Category };
        if (!omitRarity && Rarity is { Length: > 0 } rarity)
            typeFilters["rarity"] = new JsonObject { ["option"] = rarity };

        var filters = new JsonObject();
        if (typeFilters.Count > 0)
            filters["type_filters"] = new JsonObject { ["filters"] = typeFilters };
        if (mapFilters.Count > 0)
            filters["map_filters"] = new JsonObject { ["filters"] = mapFilters };
        var miscFilters = new JsonObject();
        if (Corrupted is { } corrupted)
            miscFilters["corrupted"] = new JsonObject { ["option"] = corrupted ? "true" : "false" };
        if (ExcludeValdo)
            miscFilters["foil_variation"] = new JsonObject { ["option"] = "none" };
        if (miscFilters.Count > 0)
            filters["misc_filters"] = new JsonObject { ["filters"] = miscFilters };

        var statFilters = new JsonArray();
        if (ModCount is { } count)
            statFilters.Add(new JsonObject { ["id"] = AffixCountStat, ["value"] = new JsonObject { ["min"] = count, ["max"] = count } });
        var stats = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = statFilters });

        // 원하는 옵션: 옵션마다 "같은 글자 id 중 하나라도"(count ≥ 1). 모두면 옵션마다 묶음 하나, 하나라도면 한 묶음.
        static JsonObject CountGroup(IEnumerable<string> ids) => new()
        {
            ["type"] = "count",
            ["value"] = new JsonObject { ["min"] = 1 },
            ["filters"] = new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["id"] = id }).ToArray()),
        };
        if (InfluenceGroups.Count > 0)
        {
            if (InfluenceAll)
                foreach (var group in InfluenceGroups)
                    stats.Add(CountGroup(group));
            else
                stats.Add(CountGroup(InfluenceGroups.SelectMany(g => g).Distinct()));
        }
        if (WantMods.Count > 0)
        {
            if (WantAll)
                foreach (var mod in WantMods)
                    stats.Add(CountGroup(mod));
            else
                stats.Add(CountGroup(WantMods.SelectMany(m => m).Distinct()));
        }

        var query = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = TradeQueryBuilder.StatusOption(Mode) },
        };
        if (BaseType is { Length: > 0 } type)
            query["type"] = type;
        query["filters"] = filters;
        query["stats"] = stats;
        return new JsonObject
        {
            ["query"] = query,
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
    }
}

/// <summary>한 판매자가 올린 지도 매물들.</summary>
public sealed class MapSeller
{
    public required string Account { get; init; }
    public string? Character { get; init; }
    public bool Online { get; init; }
    public required IReadOnlyList<TradeListing> Listings { get; init; }

    public int Count => Listings.Count;

    /// <summary>화폐별 가격 합계. 예: [("chaos", 45), ("divine", 1)]. 가격 없는 매물은 뺀다.</summary>
    public IReadOnlyList<(string Currency, double Amount)> Totals =>
        Listings.Where(l => l.PriceAmount is not null && l.PriceCurrency is not null)
            .GroupBy(l => l.PriceCurrency!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Sum(l => l.PriceAmount!.Value)))
            .OrderByDescending(t => t.Item2)
            .ToList();

    /// <summary>
    /// 매물을 한꺼번에 사겠다는 귓속말. 매물 하나면 거래소가 준 귓속말을 그대로 쓴다.
    /// <paramref name="currencyName"/>은 화폐 id("chaos")를 보여줄 이름으로 바꾼다.
    /// <paramref name="itemWord"/>는 한글 귓속말의 아이템 이름("지도", "경로석", "서판"),
    /// <paramref name="englishWord"/>는 영문 귓속말의 이름("maps", "waystones", "tablets").
    /// </summary>
    public string BulkWhisper(bool korean, string league, Func<string, string> currencyName, string itemWord = "지도", string englishWord = "maps")
    {
        if (Count == 1 && Listings[0].Whisper is { } single)
            return single;
        var total = string.Join(" + ", Totals.Select(t => $"{Format(t.Amount)} {currencyName(t.Currency)}"));
        var name = Character ?? Account;
        if (korean)
            return total.Length > 0
                ? $"@{name} 안녕하세요, {league} 리그에 올리신 {itemWord} {Count}개를 모두 사고 싶습니다. 합계 {total} 맞나요?"
                : $"@{name} 안녕하세요, {league} 리그에 올리신 {itemWord} {Count}개를 모두 사고 싶습니다.";
        return total.Length > 0
            ? $"@{name} Hi, I'd like to buy all {Count} of your {englishWord} listed in {league} for {total} total."
            : $"@{name} Hi, I'd like to buy all {Count} of your {englishWord} listed in {league}.";
    }

    private static string Format(double v) => v.ToString(v == Math.Floor(v) ? "0" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>매물을 판매자별로 묶는다. 많이 파는 판매자를 먼저, 같으면 접속 중인 판매자를 먼저.</summary>
    public static IReadOnlyList<MapSeller> Group(IEnumerable<TradeListing> listings) =>
        listings
            .GroupBy(l => l.AccountName ?? l.CharacterName ?? "?", StringComparer.OrdinalIgnoreCase)
            .Select(g => new MapSeller
            {
                Account = g.Key,
                Character = g.Select(l => l.CharacterName).FirstOrDefault(c => !string.IsNullOrEmpty(c)),
                Online = g.Any(l => l.SellerOnline),
                Listings = g.ToList(),
            })
            .OrderByDescending(s => s.Count)
            .ThenByDescending(s => s.Online)
            .ToList();
}
