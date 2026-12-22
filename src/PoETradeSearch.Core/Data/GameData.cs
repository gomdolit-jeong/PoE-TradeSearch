using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoETradeSearch.Core.Data;

/// <summary>
/// 시즌마다 바뀔 수 있는 게임 용어와 거래소 필터 정의(아이템 표시, 영향력, 이름 앞에 붙는 말,
/// 아이템 종류, ...). 프로그램에 내장된 Data/game-data.json에 있어서, 새 시즌 메커니즘은 보통
/// 코드 수정 대신 JSON 항목 하나로 끝난다. 사용자가 복사한 파일로 다시 빌드하지 않고
/// 바꿀 수도 있다: <see cref="Load"/> 참고.
/// </summary>
public sealed class GameData
{
    /// <summary>아이템 아래의 "분열된 아이템" 같은 줄. <see cref="TradeFilter"/>가 있으면 검색 칩이 된다.</summary>
    public sealed record ItemFlagDefinition(
        string Id,
        IReadOnlyList<string> Text,
        string? TradeFilter = null,
        string? Label = null,
        string? Tooltip = null);

    public sealed record InfluenceDefinition(string Id, IReadOnlyList<string> Text, string Label);

    public sealed record PrefixDefinitions(IReadOnlyList<string> Foulborn, IReadOnlyList<string> Synthesised, IReadOnlyList<string> Superior,
                                           IReadOnlyList<string>? Foil = null, IReadOnlyList<string>? Vestigial = null)
    {
        /// <summary>
        /// 흔적 아이템 베이스 앞의 "흔적 "/"Vestigial "(흔적 고정 속성이 하나 더 붙은 아이템).
        /// 거래소 베이스는 앞말 없는 이름이고 흔적 여부는 misc_filters.vestigial로 검색한다.
        /// </summary>
        public IReadOnlyList<string> Vestigial { get; init; } = Vestigial ?? [];

        /// <summary>발도 지도 보상 이름 앞의 "반짝이 "/"Foil "(성유물 버전). 거래소 보상 필터는 이름만 받는다.</summary>
        public IReadOnlyList<string> Foil { get; init; } = Foil ?? [];
    }

    public sealed record ModHeaderWords(IReadOnlyList<string> Implicit, IReadOnlyList<string> Corrupted, IReadOnlyList<string> Mutated,
                                        IReadOnlyList<string>? Fractured = null, IReadOnlyList<string>? Crafted = null,
                                        IReadOnlyList<string>? Prefix = null, IReadOnlyList<string>? Suffix = null)
    {
        /// <summary>분열된 옵션의 머리 줄. 한글 상세 복사는 옵션 줄에 "(fractured)"를 붙이지 않는다.</summary>
        public IReadOnlyList<string> Fractured { get; init; } = Fractured ?? [];

        /// <summary>제작 옵션의 머리 줄("대가의 제작 접두어 속성 부여"). 옵션 줄에 "(crafted)"가 없다.</summary>
        public IReadOnlyList<string> Crafted { get; init; } = Crafted ?? [];

        /// <summary>접두어 옵션의 머리 줄("접두어 속성 부여", "Prefix Modifier").</summary>
        public IReadOnlyList<string> Prefix { get; init; } = Prefix ?? [];

        /// <summary>접미어 옵션의 머리 줄("접미어 속성 부여", "Suffix Modifier").</summary>
        public IReadOnlyList<string> Suffix { get; init; } = Suffix ?? [];
    }

    /// <summary>
    /// 아이템 종류별 특별 처리("살덩이" / "Viscera", ...): 거래소에 없는 베이스 이름 앞말
    /// ("상위 " / "Greater "), 희귀도 줄이 없을 때의 희귀도, 내재 옵션을 체크할지,
    /// 희귀 아이템이어도 베이스로 검색할 베이스("쉐이퍼 수호자 지도").
    /// </summary>
    public sealed record ItemClassRule(
        IReadOnlyList<string> ItemClass,
        IReadOnlyList<string>? BasePrefixes = null,
        string? Rarity = null,
        bool CheckImplicits = false,
        bool ModsAreImplicit = false,
        int? MaxModSections = null,
        IReadOnlyList<string>? RareBaseTypes = null,
        bool RareSearchByBase = false)
    {
        public IReadOnlyList<string> BasePrefixes { get; init; } = BasePrefixes ?? [];
        public IReadOnlyList<string> RareBaseTypes { get; init; } = RareBaseTypes ?? [];
    }

    public IReadOnlyList<ItemFlagDefinition> ItemFlags { get; init; } = [];
    public IReadOnlyList<InfluenceDefinition> Influences { get; init; } = [];
    public PrefixDefinitions NamePrefixes { get; init; } = new([], [], []);
    public ModHeaderWords ModHeaders { get; init; } = new([], [], []);
    public IReadOnlyList<string> VariantStats { get; init; } = [];
    public IReadOnlyList<int> ClusterItemLevelSteps { get; init; } = [];
    public IReadOnlyDictionary<string, string> CurrencyNames { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> ItemCategories { get; init; } = new Dictionary<string, string>();

    /// <summary>PoE2 아이템 종류 → PoE2 거래소 분류(/api/trade2/data/filters). PoE1과 분류 id가 다르다.</summary>
    public IReadOnlyDictionary<string, string> Poe2ItemCategories { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<ItemClassRule> ItemClassRules { get; init; } = [];

    /// <summary>
    /// 아이템 옵션 글자가 거래소 옵션 목록의 글자와 다른 옵션: 아이템 글자("#"는 수치) → 묶음 이름을 뺀 거래소 stat 번호
    /// ("받는 카오스 피해의 #%가 에너지 보호막에 막힘" → "stat_1865744989").
    /// </summary>
    public IReadOnlyDictionary<string, string> StatTextAliases { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// 앗조아틀의 연대기 방 목록 읽기. OpenHeaders = 열린 방 목록의 머리 줄("열린 방:"), 그 뒤의 다른
    /// "...:" 머리 줄부터는 닫힌 방이다. Aliases = 아이템 글자와 거래소 글자가 다른 방(아이템 글자 → 거래소 stat id).
    /// </summary>
    public sealed record TempleRoomWords(IReadOnlyList<string> OpenHeaders, IReadOnlyDictionary<string, string>? Aliases = null)
    {
        public IReadOnlyDictionary<string, string> Aliases { get; init; } = Aliases ?? new Dictionary<string, string>();
    }

    public TempleRoomWords TempleRooms { get; init; } = new(["Open Rooms:", "열린 방:"]);

    /// <summary>
    /// 용병 소환장 읽기. BuildKeys = 빌드 줄의 이름("빌드: 우물의 군목"), LevelKeys = 용병 레벨 줄의 이름.
    /// 빌드 줄 뒤의 구역들이 스킬(첫 줄)과 그 보조 젬("관통 (등급: 2)")이다.
    /// </summary>
    public sealed record MercenaryWords(IReadOnlyList<string> BuildKeys, IReadOnlyList<string> LevelKeys);

    public MercenaryWords Mercenary { get; init; } = new(["Build", "빌드"], ["Mercenary Level", "용병 레벨"]);

    /// <summary>옵션이 아니라 사용법을 설명하는 줄의 시작("Place into...", "마을이나 은신처에...").</summary>
    public IReadOnlyList<string> UsageHints { get; init; } = [];

    /// <summary>옵션이 거래소의 성역 묶음에 있는 아이템의 베이스 이름에 들어가는 말("바리야", "성역").</summary>
    public IReadOnlyList<string> SanctumBases { get; init; } = [];

    /// <summary>
    /// 지도 머리 줄 수치 하나("Atlas Drops: +86%"). En/Ko는 콜론 앞 글자, 비면 그 언어에서 못 쓴다. Hint는 화면 설명.
    /// Unit은 수치 뒤 글자("%"). 경로석 "부활 횟수: 2"처럼 단위가 없으면 빈 글자.
    /// </summary>
    public sealed record MapHeaderDefinition(string Id, string Label, string? En = null, string? Ko = null, string? TradeFilter = null,
                                              string? Hint = null, string Unit = "%");

    /// <summary>서판 종류 하나("균열 서판" / "Breach Tablet"): 판매자 찾기에서 고를 수 있다.</summary>
    public sealed record MapBaseTypeDefinition(string En, string Ko);

    /// <summary>
    /// 고정 옵션으로 가려 찾는 지도 탭("영향 지도": 쉐이퍼·엘더·정복자·태초자의 영향을 받은 지도).
    /// </summary>
    /// <param name="Label">탭 이름 앞부분. 예: "영향 지도" → "영향 지도 판매자 찾기".</param>
    /// <param name="Stat">선택지가 없을 때 꼭 있어야 하는 거래소 옵션 id(예전 game-data.json 형식).</param>
    public sealed record MapImplicitTabDefinition(string Label, string? Stat = null)
    {
        /// <summary>고를 수 있는 영향 종류. 고른 것 중 하나라도 있는 지도를 찾는다.</summary>
        public IReadOnlyList<MapImplicitChoice> Choices { get; init; } = [];
    }

    /// <summary>영향 지도 선택지 하나("정복자": 네 정복자의 시타델 옵션 중 하나).</summary>
    public sealed record MapImplicitChoice(string Label, IReadOnlyList<string> Stats)
    {
        /// <summary>더 좁혀 고를 수 있는 세부 종류(엘더: 조종자·박멸자..., 정복자: 바란·베리타니아...). 비면 없음.</summary>
        public IReadOnlyList<MapImplicitChoice> Variants { get; init; } = [];
    }

    /// <summary>지도 탐색기 데이터: 정규식에서 고를 옵션(거래소 영문 문구)과 머리 줄 수치.</summary>
    /// <remarks>
    /// Mods는 목록 위에 먼저 보이는 자주 쓰는 옵션. 그 밖의 지도 옵션(17티어 등)은 거래소 옵션 중
    /// AutoStarts로 시작하거나 AutoContains 말이 들어 있고, AutoExclude 말이 없는 것을 자동으로 더한다.
    /// 판매자 찾기 설정(분류, 희귀도, 옵션 개수 등)의 기본값은 PoE1 지도에 맞춰 두었다.
    /// </remarks>
    public sealed record MapExplorerData(IReadOnlyList<MapHeaderDefinition>? Headers = null, IReadOnlyList<string>? Mods = null,
                                         IReadOnlyList<string>? AutoStarts = null, IReadOnlyList<string>? AutoExclude = null)
    {
        public IReadOnlyList<MapHeaderDefinition> Headers { get; init; } = Headers ?? [];
        public IReadOnlyList<string> Mods { get; init; } = Mods ?? [];
        public IReadOnlyList<string> AutoStarts { get; init; } = AutoStarts ?? [];
        public IReadOnlyList<string> AutoExclude { get; init; } = AutoExclude ?? [];

        /// <summary>이 말이 들어 있는 거래소 옵션도 자동으로 더한다(서판의 "in Map", "Map has" 등).</summary>
        public IReadOnlyList<string> AutoContains { get; init; } = [];

        /// <summary>옵션이 아닌데 아이템에 늘 나오는 줄(사용 설명, "타락" 등, 한글/영문). 정규식 조각이 여기에 걸리지 않게 한다.</summary>
        public IReadOnlyList<string> OtherLines { get; init; } = [];

        /// <summary>화면과 귓속말에 쓰는 아이템 이름("지도", "경로석", "서판").</summary>
        public string ItemWord { get; init; } = "지도";

        /// <summary>영문 귓속말에 쓰는 아이템 이름("maps", "waystones", "tablets").</summary>
        public string EnglishWord { get; init; } = "maps";

        /// <summary>거래소 분류(type_filters.category): "map", "map.waystone", "map.tablet".</summary>
        public string Category { get; init; } = "map";

        /// <summary>거래소 희귀도(type_filters.rarity): "rare", "nonunique" 등. 비면 조건 없음.</summary>
        public string? Rarity { get; init; } = "rare";

        /// <summary>판매자 찾기의 옵션 개수 선택지(정확히 그 개수). 비면 옵션 개수 칸을 숨긴다.</summary>
        public IReadOnlyList<int> ModCounts { get; init; } = [8, 6];

        /// <summary>등급(map_tier) 칸을 보일지.</summary>
        public bool HasTier { get; init; } = true;

        /// <summary>발도 지도(반짝이) 제외 칸을 보일지(PoE1 지도만).</summary>
        public bool FoilFilter { get; init; } = true;

        /// <summary>판매자 찾기에서 고를 베이스(서판 종류). 비면 칸을 숨긴다.</summary>
        public IReadOnlyList<MapBaseTypeDefinition> BaseTypes { get; init; } = [];

        /// <summary>고정 옵션으로 가려 찾는 탭(PoE1 영향 지도). 없으면 탭을 숨긴다.</summary>
        public MapImplicitTabDefinition? ImplicitTab { get; init; }

        /// <summary>판매자 찾기에도 정규식 화면의 "원하는 옵션"을 조건으로 쓴다(서판).</summary>
        public bool SellerUsesWantMods { get; init; }
    }

    public MapExplorerData MapExplorer { get; init; } = new();

    /// <summary>PoE2 경로석 탐색기 데이터.</summary>
    public MapExplorerData WaystoneExplorer { get; init; } = new();

    /// <summary>PoE2 서판 탐색기 데이터.</summary>
    public MapExplorerData TabletExplorer { get; init; } = new();

    /// <summary>앱 데이터 폴더에 두는 사용자 파일 이름.</summary>
    public const string FileName = "game-data.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    private static GameData? _current;

    /// <summary>지금 쓰는 데이터: 사용자 파일을 읽었으면 그것, 아니면 내장 파일.</summary>
    public static GameData Current
    {
        get => _current ??= BuiltIn();
        set => _current = value;
    }

    /// <summary>데이터를 어디서 읽었는지(설정 창에 표시).</summary>
    public static string Source { get; private set; } = "내장";

    public static GameData Parse(string json) =>
        JsonSerializer.Deserialize<GameData>(json, JsonOptions) ?? throw new FormatException("game-data.json is empty.");

    public static GameData BuiltIn()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PoETradeSearch.Core.Data.game-data.json")
            ?? throw new InvalidOperationException("Embedded game-data.json is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// <paramref name="directory"/>/game-data.json이 있고 올바르면 그것을, 아니면 내장 데이터를 쓴다.
    /// 사용자 파일은 있는데 읽지 못하면 오류 메시지를 돌려준다.
    /// </summary>
    public static string? Load(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            Current = BuiltIn();
            Source = "내장";
            return null;
        }
        try
        {
            Current = Parse(File.ReadAllText(path));
            Source = path;
            return null;
        }
        catch (Exception ex)
        {
            Current = BuiltIn();
            Source = "내장";
            return $"{path}를 읽지 못해 기본값을 씁니다: {ex.Message}";
        }
    }

    // ---------------- 찾기 ----------------

    public ItemFlagDefinition? FlagByText(string line) => ItemFlags.FirstOrDefault(f => f.Text.Contains(line));
    public ItemFlagDefinition? Flag(string id) => ItemFlags.FirstOrDefault(f => f.Id == id);
    public InfluenceDefinition? InfluenceByText(string line) => Influences.FirstOrDefault(i => i.Text.Contains(line));
    public string InfluenceLabel(string id) => Influences.FirstOrDefault(i => i.Id == id)?.Label ?? id;

    public ItemClassRule? ClassRule(string? itemClass) =>
        itemClass is null ? null : ItemClassRules.FirstOrDefault(r => r.ItemClass.Contains(itemClass.Trim()));

    /// <summary>거래소 필터로 검색하는 표시(칩으로 보인다).</summary>
    public IEnumerable<ItemFlagDefinition> SearchableFlags => ItemFlags.Where(f => f.TradeFilter is not null);

    public static string? StripPrefix(string text, IEnumerable<string> prefixes)
    {
        foreach (var p in prefixes)
            if (text.StartsWith(p, StringComparison.Ordinal))
                return text[p.Length..];
        return null;
    }

    public static bool ContainsAny(string text, IEnumerable<string> words) =>
        words.Any(w => text.Contains(w, StringComparison.Ordinal));
}

/// <summary>파서와 쿼리 생성기가 따로 다루는 아이템 표시 id.</summary>
public static class FlagIds
{
    public const string Corrupted = "corrupted";
    public const string Unidentified = "unidentified";
    public const string Mirrored = "mirrored";
    public const string Split = "split";
    public const string Fractured = "fractured";
    public const string Synthesised = "synthesised";
    public const string Searing = "searing";
    public const string Tangled = "tangled";
}
