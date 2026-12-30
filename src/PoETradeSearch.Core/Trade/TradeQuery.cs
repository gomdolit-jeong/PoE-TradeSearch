using PoETradeSearch.Core.Data;
using System.Text.Json.Nodes;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>색깔별 최소 홈 개수. null이면 그 색은 조건 없음.</summary>
public readonly record struct SocketColours(int? Red, int? Green, int? Blue, int? White)
{
    public bool Any => Red is not null || Green is not null || Blue is not null || White is not null;
}

public enum TradeMode
{
    /// <summary>상인 탭 즉시 구매(골드 수수료)와 직접 거래할 온라인 판매자 모두.</summary>
    InstantAndInPerson,
    /// <summary>상인 탭 매물만: 판매자 없이 사고 골드 수수료를 낸다.</summary>
    InstantOnly,
    /// <summary>지금 온라인인 판매자만. 귓속말로 거래한다.</summary>
    InPersonOnly,
    /// <summary>오프라인 판매자까지 모두.</summary>
    Any,
}

/// <summary>검색 창의 옵션 한 줄: 켜짐 여부와 선택적인 최소/최대.</summary>
public sealed class StatFilter
{
    public required string StatId { get; init; }

    /// <summary>
    /// 글자가 똑같은 다른 거래소 옵션들. 예: 고정 "아이템 희귀도 +#%"는 장비용과 지도용이 따로 있다.
    /// 있으면 이 중 하나라도 맞는 매물을 찾는다(count 묶음).
    /// </summary>
    public IReadOnlyList<string> AlternativeIds { get; init; } = [];

    /// <summary>최소를 비워 둔 채로도 이 값 이상이어야 하는 <see cref="AlternativeIds"/>의 stat들.</summary>
    public IReadOnlyDictionary<string, double> AlternativeMinimums { get; init; } = new Dictionary<string, double>();

    public bool Enabled { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }

    /// <summary>선택형 stat의 값(연대기 방: 1 = 열린 방, 2 = 닫힌 방). 있으면 최소/최대 대신 보낸다.</summary>
    public int? Option { get; set; }
}

/// <summary>아이템 하나의 거래소 검색 요청을 만드는 데 필요한 모든 것.</summary>
public sealed class TradeQueryOptions
{
    public required ParsedItem Item { get; init; }
    public List<StatFilter> Stats { get; } = [];

    /// <summary>이 베이스(예: "Amethyst Ring")만 검색한다. 고유 아이템은 늘 이름 + 베이스를 쓴다.</summary>
    public bool UseBaseType { get; set; }

    /// <summary>마법 아이템 이름에서 찾은 베이스("기민한 자수정 반지 - 학자" → "자수정 반지"). 못 찾으면 null.</summary>
    public string? MagicBaseType { get; set; }

    public int? ItemLevelMin { get; set; }
    /// <summary>어떤 매물을 볼지: 상인 탭 즉시 구매(골드 비용), 직접 거래, 또는 둘 다.</summary>
    /// <remarks>기본은 즉시 구매만: 직접 거래 매물은 귓속말에 답이 없는 경우가 많아 싼 가격에 속기 쉽다.</remarks>
    public TradeMode Mode { get; set; } = TradeMode.InstantOnly;

    /// <summary>null = 상관없음, true = 타락만, false = 타락 제외.</summary>
    public bool? Corrupted { get; set; }

    /// <summary>
    /// 매물에 꼭 있어야 하는 아이템 표시("fractured", "synthesised", ...). 각각 game-data.json의
    /// 거래소 필터로 보낸다("fractured" → misc_filters.fractured_item = true).
    /// </summary>
    public HashSet<string> RequiredFlags { get; } = [];

    public bool FracturedItem { get => RequiredFlags.Contains(FlagIds.Fractured); set => SetFlag(FlagIds.Fractured, value); }
    public bool Synthesised { get => RequiredFlags.Contains(FlagIds.Synthesised); set => SetFlag(FlagIds.Synthesised, value); }
    public bool SearingExarch { get => RequiredFlags.Contains(FlagIds.Searing); set => SetFlag(FlagIds.Searing, value); }
    public bool EaterOfWorlds { get => RequiredFlags.Contains(FlagIds.Tangled); set => SetFlag(FlagIds.Tangled, value); }

    private void SetFlag(string id, bool on)
    {
        if (on) RequiredFlags.Add(id);
        else RequiredFlags.Remove(id);
    }

    /// <summary>
    /// 삿된 고유 아이템: true = 삿된 것만, false = 일반만, null = 둘 다. 삿된 버전은 일반 옵션 하나가
    /// 없어서 두 버전의 가격이 따로 매겨진다.
    /// </summary>
    public bool? Foulborn { get; set; }

    /// <summary>흔적 아이템: true = 흔적 아이템만, null = 상관없음. misc_filters.vestigial로 보낸다.</summary>
    public bool? Vestigial { get; set; }

    /// <summary>발도 지도 완료 보상(고유 아이템 이름). map_filters.map_completion_reward로 보낸다.</summary>
    public string? MapReward { get; set; }

    /// <summary>꼭 있어야 하는 영향력("shaper", "elder", ...). 매물에 모두 있어야 한다.</summary>
    public List<string> Influences { get; } = [];

    public int? LinksMin { get; set; }

    /// <summary>홈 전체 개수 최소. null이면 상관없음.</summary>
    public int? SocketsMin { get; set; }

    /// <summary>색깔별(R, G, B, W) 최소 홈 개수. 홈 필터가 켜져 있을 때만 쓴다.</summary>
    public SocketColours SocketColours { get; set; }

    public int? QualityMin { get; set; }
    public int? QualityMax { get; set; }
    public int? GemLevelMin { get; set; }
    public int? GemLevelMax { get; set; }
    /// <summary>기억 가닥 범위. misc_filters.memory_level로 보낸다(PoE1).</summary>
    public int? MemoryStrandsMin { get; set; }
    public int? MemoryStrandsMax { get; set; }

    /// <summary>접두어+접미어 옵션 개수 범위(6모드 = 6~6, 8모드 = 8~8). pseudo.pseudo_number_of_affix_mods로 보낸다.</summary>
    public int? AffixCountMin { get; set; }
    public int? AffixCountMax { get; set; }

    /// <summary>변형 젬: 기본 젬과 구분자(<see cref="GemCatalog"/> 참고).</summary>
    public GemCatalog.GemType? TransfiguredGem { get; set; }

    /// <summary>용병 소환장: 빌드에 맞는 거래소 종류와 구분자. 베이스 일치가 켜져 있으면 이 빌드만 찾는다.</summary>
    public GemCatalog.GemType? MercenaryWarrant { get; set; }

    /// <summary>거래소에 적힌 고유 이름(끝에 공백이 붙은 것 등, <see cref="GemCatalog"/> 참고). null이면 아이템 이름 그대로.</summary>
    public string? UniqueName { get; set; }

    /// <summary>false = 싼 순서(기본), true = 최근에 올린 순서.</summary>
    public bool NewestFirst { get; set; }

    /// <summary>
    /// 아이템에 맞는 기본값: 가격을 크게 바꾸는 속성(분열, 결합, 영향력, 5~6링크)은 유지하고,
    /// 고유 아이템과 젬은 타락 여부를 맞춘다.
    /// 젬은 레벨과 퀄리티도 최솟값으로 유지한다.
    /// </summary>
    public static TradeQueryOptions DefaultsFor(ParsedItem item, GemCatalog? gems = null)
    {
        bool gem = item.Rarity == ItemRarity.Gem;
        // PoE2 홈("S S")은 색과 연결이 없다. 룬 홈 개수는 기본으로 조건에 넣지 않는다.
        bool poe1 = item.Game == GameVersion.Poe1;
        // 미확인 마법 서판에는 접두·접미사가 없어 복사한 이름이 그대로 거래소 베이스다.
        bool unidentifiedTablet = item.Rarity == ItemRarity.Magic && item.Unidentified
            && item.BaseType is not null && ItemCategories.For(item) == "map.tablet";
        bool waystoneModCount = IsModCountDefault(item);
        var options = new TradeQueryOptions
        {
            Item = item,
            UseBaseType = item.Rarity is not (ItemRarity.Rare or ItemRarity.Magic) || IsRareSearchedByBase(item) || unidentifiedTablet,
            MagicBaseType = unidentifiedTablet ? item.BaseType
                : item.Rarity == ItemRarity.Magic ? gems?.FindBaseIn(item.BaseType) : null,
            LinksMin = poe1 && item.MaxLinks >= 5 ? item.MaxLinks : null,
            // 흰 홈은 드물고 비싸서(예: 디알라의 악의) 기본으로 유지한다.
            SocketColours = poe1 && item.SocketsOfColour('W') > 0 ? new SocketColours(null, null, null, item.SocketsOfColour('W')) : default,
            Corrupted = item.Rarity is ItemRarity.Unique or ItemRarity.Gem ? item.Corrupted : null,
            Foulborn = item.Rarity == ItemRarity.Unique && !item.Unidentified ? item.Foulborn : null,
            Vestigial = item.Vestigial ? true : null,
            MapReward = item.MapReward,
            ItemLevelMin = ModDefaults.ClusterItemLevelMin(item),
            GemLevelMin = gem ? item.GemLevel : null,
            QualityMin = gem && item.Quality > 0 ? item.Quality : null,
            AffixCountMin = waystoneModCount ? item.AffixCount : null,
            AffixCountMax = waystoneModCount ? item.AffixCount : null,
            TransfiguredGem = gem ? gems?.FindTransfigured(item.BaseType) : null,
            UniqueName = item.Rarity == ItemRarity.Unique ? gems?.FindUniqueName(item.Name) : null,
            MercenaryWarrant = gems?.FindMercenaryWarrant(item.MercenaryBuild),
        };
        options.Influences.AddRange(item.Influences);
        // 거래소 필터가 있는 표시(분열, 결합, 총주교, 포식자, 새 시즌 표시)는 모두 기본으로 유지한다.
        foreach (var flag in GameData.Current.SearchableFlags)
            if (item.HasFlag(flag.Id) && !(flag.Id == FlagIds.Fractured && HasFracturedMod(item)))
                options.RequiredFlags.Add(flag.Id);
        return options;
    }

    // 분열된 옵션이 있으면 그 옵션을 분열 옵션(fractured.stat_...)으로 따로 찾는다.
    // 그것만으로 분열된 아이템으로 좁혀지므로 "분열된 아이템만"은 기본으로 켜지 않는다.
    private static bool HasFracturedMod(ParsedItem item) => item.Mods.Any(m => m.Type == ModType.Fractured);

    /// <summary>
    /// PoE2 희귀 경로석은 개별 전투 옵션 대신 등급(베이스)과 모드 수(6모드·8모드)로 시세를 본다.
    /// </summary>
    public static bool IsModCountDefault(ParsedItem item) =>
        item.Rarity == ItemRarity.Rare && item.AffixCount is > 0 && ItemCategories.For(item) == "map.waystone";

    // 희귀 지도는 보통 "지도" 분류로만 찾지만 "쉐이퍼 수호자 지도"는 거래소에서 따로 된 베이스다.
    // PoE2 경로석은 등급이 베이스 이름에 있어서("경로석 (15등급)") 희귀도 늘 베이스로 찾는다.
    private static bool IsRareSearchedByBase(ParsedItem item) =>
        item.Rarity == ItemRarity.Rare && item.BaseType is { } baseType
        && GameData.Current.ClassRule(item.ItemClass) is { } rule
        && (rule.RareSearchByBase || rule.RareBaseTypes.Contains(baseType));
}

public static class TradeQueryBuilder
{
    /// <summary>거래소의 "# Modifiers" / "# 속성 부여"(접두어 + 접미어 수) 의사 옵션.</summary>
    public const string AffixCountStat = "pseudo.pseudo_number_of_affix_mods";

    /// <summary>
    /// POST /api/trade/search/{league}에 보낼 JSON 본문을 만든다. 가격 낮은 순으로 정렬한다.
    /// <paramref name="collapseAlternatives"/>가 true면 같은 문구의 중복 ID(count 묶음)를 펼치지 않고
    /// 대표 ID 하나만 and 묶음에 넣어 비로그인 쿼리 복잡도 제한을 피한다.
    /// </summary>
    public static JsonObject Build(TradeQueryOptions options, bool collapseAlternatives = false)
    {
        var item = options.Item;
        var query = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = StatusOption(options.Mode) },
        };

        switch (item.Rarity)
        {
            case ItemRarity.Unique when item.Name is not null:
                query["name"] = options.UniqueName ?? item.Name;
                if (item.BaseType is not null) query["type"] = item.BaseType;
                break;

            case ItemRarity.Normal when options.UseBaseType && options.MercenaryWarrant is { } warrant:
                // 용병 소환장은 베이스가 모두 같고, 빌드가 거래소의 종류(구분자 "mercenary_warrant")다.
                query["type"] = new JsonObject { ["option"] = warrant.Type, ["discriminator"] = warrant.Discriminator };
                break;

            case ItemRarity.Rare or ItemRarity.Normal:
                if (options.UseBaseType && item.BaseType is not null)
                    query["type"] = item.BaseType;
                break;

            case ItemRarity.Magic:
                // 마법 아이템 이름에는 접두/접미 말이 들어 있어서 그대로는 베이스로 쓸 수 없다.
                // 아이템 데이터에서 이름 안의 베이스를 찾았을 때만 그것으로 검색한다.
                if (options.UseBaseType && options.MagicBaseType is { } magicBase)
                    query["type"] = magicBase;
                break;

            case ItemRarity.Gem when options.TransfiguredGem is { } transfigured:
                query["type"] = new JsonObject
                {
                    ["option"] = transfigured.Type,
                    ["discriminator"] = transfigured.Discriminator,
                };
                break;

            default:
                // 젬, 화폐, 점술 카드, 미확인 고유 아이템: 베이스가 곧 아이템이다.
                if (item.BaseType is not null) query["type"] = item.BaseType;
                break;
        }

        var filters = new JsonObject();

        var typeFilters = new JsonObject();
        var category = ItemCategories.For(item);
        // 베이스(type)를 지정했을 때 category까지 같이 보내면 PoE2 거래소에서 비로그인 쿼리 복잡도 제한(400)에
        // 바로 걸린다(서판 3옵션만 넣어도 400, category를 빼면 5옵션도 통과). 베이스가 있으면 category는 뺀다.
        if (category is not null && !query.ContainsKey("type")
            && item.Rarity is not (ItemRarity.Unique or ItemRarity.Gem or ItemRarity.Currency or ItemRarity.DivinationCard))
            typeFilters["category"] = new JsonObject { ["option"] = category };
        if (typeFilters.Count > 0)
            filters["type_filters"] = new JsonObject { ["filters"] = typeFilters };

        bool poe2 = item.Game == GameVersion.Poe2;
        var miscFilters = new JsonObject();
        // PoE2는 아이템 레벨과 퀄리티가 type_filters에 있다(PoE1은 misc_filters).
        var levelFilters = poe2 ? typeFilters : miscFilters;
        if (options.ItemLevelMin is { } ilvl)
            levelFilters["ilvl"] = new JsonObject { ["min"] = ilvl };
        if (MinMax(options.GemLevelMin, options.GemLevelMax) is { } gemLevel)
            miscFilters["gem_level"] = gemLevel;
        if (MinMax(options.QualityMin, options.QualityMax) is { } quality)
            levelFilters["quality"] = quality;
        if (MinMax(options.MemoryStrandsMin, options.MemoryStrandsMax) is { } strands)
            miscFilters["memory_level"] = strands;
        if (poe2 && typeFilters.Count > 0 && !filters.ContainsKey("type_filters"))
            filters["type_filters"] = new JsonObject { ["filters"] = typeFilters };
        if (options.Corrupted is { } corrupted)
            miscFilters["corrupted"] = Option(corrupted);
        foreach (var id in options.RequiredFlags)
            if (GameData.Current.Flag(id)?.TradeFilter is { } tradeFilter)
                miscFilters[tradeFilter] = Option(true);
        if (options.Foulborn is { } foulborn) miscFilters["mutated"] = Option(foulborn);
        if (options.Vestigial is { } vestigial) miscFilters["vestigial"] = Option(vestigial);
        if (miscFilters.Count > 0)
            filters["misc_filters"] = new JsonObject { ["filters"] = miscFilters };

        if (options.MapReward is { } reward)
            filters["map_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject { ["map_completion_reward"] = new JsonObject { ["option"] = reward } },
            };

        // PoE2 홈은 룬 홈 개수 하나뿐이다(equipment_filters.rune_sockets). 색, 연결, 영향력은 없다.
        if (poe2)
        {
            if (options.SocketsMin is { } runeSockets)
                filters["equipment_filters"] = new JsonObject
                {
                    ["filters"] = new JsonObject { ["rune_sockets"] = new JsonObject { ["min"] = runeSockets } },
                };
            if (filters.Count > 0)
                query["filters"] = filters;
            return Finish(query, options, influences: false, collapseAlternatives);
        }

        var socketFilters = new JsonObject();
        if (options.SocketsMin is not null || options.SocketColours.Any)
        {
            var sockets = new JsonObject();
            if (options.SocketsMin is { } count) sockets["min"] = count;
            if (options.SocketColours.Red is { } r) sockets["r"] = r;
            if (options.SocketColours.Green is { } g) sockets["g"] = g;
            if (options.SocketColours.Blue is { } b) sockets["b"] = b;
            if (options.SocketColours.White is { } w) sockets["w"] = w;
            socketFilters["sockets"] = sockets;
        }
        if (options.LinksMin is { } links)
            socketFilters["links"] = new JsonObject { ["min"] = links };
        if (socketFilters.Count > 0)
            filters["socket_filters"] = new JsonObject { ["filters"] = socketFilters };

        if (filters.Count > 0)
            query["filters"] = filters;

        return Finish(query, options, influences: true, collapseAlternatives);
    }

    /// <summary>옵션 조건을 붙이고 정렬을 정해 요청 본문을 마무리한다. 영향력은 PoE1에만 있다.</summary>
    private static JsonObject Finish(JsonObject query, TradeQueryOptions options, bool influences, bool collapseAlternatives)
    {
        var statFilters = new JsonArray();
        var anyOfGroups = new List<JsonObject>();
        foreach (var stat in options.Stats.Where(s => s.Enabled))
        {
            if (collapseAlternatives || stat.AlternativeIds.Count == 0)
            {
                statFilters.Add(StatFilterJson(stat.StatId, stat));
                continue;
            }
            // 같은 글자의 옵션이 여럿이면 어느 것이 이 아이템 것인지 모르므로 "하나 이상"으로 찾는다.
            var any = new JsonArray();
            foreach (var id in stat.AlternativeIds.Prepend(stat.StatId))
                any.Add(StatFilterJson(id, stat));
            anyOfGroups.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = any });
        }
        // 영향력은 값 없는 pseudo stat으로 검색한다.
        if (influences)
            foreach (var influence in options.Influences)
                statFilters.Add(new JsonObject { ["id"] = $"pseudo.pseudo_has_{influence}_influence" });
        if (MinMax(options.AffixCountMin, options.AffixCountMax) is { } affixCount)
            statFilters.Add(new JsonObject { ["id"] = AffixCountStat, ["value"] = affixCount });
        var stats = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = statFilters });
        foreach (var group in anyOfGroups)
            stats.Add(group);
        query["stats"] = stats;

        return new JsonObject
        {
            ["query"] = query,
            ["sort"] = options.NewestFirst
                ? new JsonObject { ["indexed"] = "desc" }
                : new JsonObject { ["price"] = "asc" },
        };
    }

    private static JsonObject StatFilterJson(string id, StatFilter stat)
    {
        var filter = new JsonObject { ["id"] = id };
        var value = new JsonObject();
        if (stat.Option is { } option) value["option"] = option;
        if (stat.Min is { } min) value["min"] = min;
        if (stat.Max is { } max) value["max"] = max;
        if (value.Count == 0 && stat.AlternativeMinimums.TryGetValue(id, out var fixedMin)) value["min"] = fixedMin;
        if (value.Count > 0) filter["value"] = value;
        return filter;
    }

    private static JsonObject Option(bool value) => new() { ["option"] = value ? "true" : "false" };

    /// <summary>거래소 상태 필터 값(/api/trade/data/filters의 "status_filters" 참고).</summary>
    public static string StatusOption(TradeMode mode) => mode switch
    {
        TradeMode.InstantAndInPerson => "available",
        TradeMode.InstantOnly => "securable",
        TradeMode.InPersonOnly => "online",
        _ => "any",
    };

    private static JsonObject? MinMax(int? min, int? max)
    {
        if (min is null && max is null)
            return null;
        var o = new JsonObject();
        if (min is { } a) o["min"] = a;
        if (max is { } b) o["max"] = b;
        return o;
    }

    private const string FracturedPrefix = "fractured.";

    /// <summary>
    /// 같은 옵션을 일반 옵션으로 바꾼 것("fractured.stat_X" → "explicit.stat_X"). 분열되지 않은 아이템도
    /// 나오게 한다. 거래소의 분열 stat은 모두 번호가 같은 일반 옵션 짝이 있다.
    /// </summary>
    public static string AsExplicit(string statId) =>
        statId.StartsWith(FracturedPrefix, StringComparison.Ordinal)
            ? "explicit." + statId[FracturedPrefix.Length..]
            : statId;
}
