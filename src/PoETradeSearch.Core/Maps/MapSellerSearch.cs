using System.Globalization;
using System.Text.Json.Nodes;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Core.Maps;

/// <summary>
/// 옵션이 N개(6모드, 8모드)인 희귀 지도를 파는 판매자를 찾는 거래소 조건.
/// 옵션 개수는 거래소의 "# Modifiers"(접두어 + 접미어 수) 의사 옵션으로 찾는다.
/// </summary>
public sealed class MapSellerSearch
{
    public const string AffixCountStat = "pseudo.pseudo_number_of_affix_mods";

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

        var filters = new JsonObject
        {
            ["type_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject
                {
                    ["category"] = new JsonObject { ["option"] = "map" },
                    ["rarity"] = new JsonObject { ["option"] = "rare" },
                },
            },
        };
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

        return new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = TradeQueryBuilder.StatusOption(Mode) },
                ["filters"] = filters,
                ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = statFilters }),
            },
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
    /// </summary>
    public string BulkWhisper(bool korean, string league, Func<string, string> currencyName)
    {
        if (Count == 1 && Listings[0].Whisper is { } single)
            return single;
        var total = string.Join(" + ", Totals.Select(t => $"{Format(t.Amount)} {currencyName(t.Currency)}"));
        var name = Character ?? Account;
        if (korean)
            return total.Length > 0
                ? $"@{name} 안녕하세요, {league} 리그에 올리신 지도 {Count}개를 모두 사고 싶습니다. 합계 {total} 맞나요?"
                : $"@{name} 안녕하세요, {league} 리그에 올리신 지도 {Count}개를 모두 사고 싶습니다.";
        return total.Length > 0
            ? $"@{name} Hi, I'd like to buy all {Count} of your maps listed in {league} for {total} total."
            : $"@{name} Hi, I'd like to buy all {Count} of your maps listed in {league}.";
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
