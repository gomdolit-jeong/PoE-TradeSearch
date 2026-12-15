namespace PoETradeSearch.Core.Parsing;

public enum ClientLanguage
{
    English,
    Korean,
}

/// <summary>
/// 언어별로 고정된 복사 글자 형식의 말: 머리 줄 이름과 희귀도. 이것들은 시즌마다 바뀌지
/// 않는다. 바뀌는 아이템 표시, 영향력, 이름 앞말은 Data/game-data.json
/// (<see cref="Data.GameData"/>).
/// 한글 문자열은 카카오 클라이언트 기준(출처: Awakened PoE Trade의 ko/client_strings.js, MIT).
/// "(implicit)", "(augmented)" 같은 옵션 표시는 모든 클라이언트에서 영어 그대로다.
/// </summary>
public sealed class ClientStrings
{
    public required ClientLanguage Language { get; init; }
    public required string ItemClass { get; init; }
    public required string Rarity { get; init; }
    public required string ItemLevel { get; init; }
    public required string Quality { get; init; }
    public required string Sockets { get; init; }
    public required string StackSize { get; init; }
    public required string GemLevel { get; init; }
    public required string Note { get; init; }
    /// <summary>지도의 "몬스터 레벨: 83" 줄. 아이템 레벨 뒤에 따로 있지만 옵션이 아니다.</summary>
    public required string MonsterLevel { get; init; }
    /// <summary>발도 지도의 "보상: 반짝이 거대한 파멸" 줄.</summary>
    public required string Reward { get; init; }
    /// <summary>"기억 가닥: 71" 줄(PoE1). 거래소 misc_filters.memory_level로 검색한다.</summary>
    public required string MemoryStrands { get; init; }
    public required IReadOnlyDictionary<string, ItemRarity> Rarities { get; init; }

    public static readonly ClientStrings English = new()
    {
        Language = ClientLanguage.English,
        ItemClass = "Item Class:",
        Rarity = "Rarity:",
        ItemLevel = "Item Level",
        Quality = "Quality",
        Sockets = "Sockets",
        StackSize = "Stack Size",
        GemLevel = "Level",
        Note = "Note:",
        MonsterLevel = "Monster Level",
        Reward = "Reward",
        MemoryStrands = "Memory Strands",
        Rarities = new Dictionary<string, ItemRarity>
        {
            ["Normal"] = ItemRarity.Normal,
            ["Magic"] = ItemRarity.Magic,
            ["Rare"] = ItemRarity.Rare,
            ["Unique"] = ItemRarity.Unique,
            ["Gem"] = ItemRarity.Gem,
            ["Currency"] = ItemRarity.Currency,
            ["Divination Card"] = ItemRarity.DivinationCard,
        },
    };

    public static readonly ClientStrings Korean = new()
    {
        Language = ClientLanguage.Korean,
        ItemClass = "아이템 종류:",
        Rarity = "아이템 희귀도:",
        ItemLevel = "아이템 레벨",
        Quality = "퀄리티",
        Sockets = "홈",
        StackSize = "중첩 개수",
        GemLevel = "레벨",
        Note = "메모:",
        MonsterLevel = "몬스터 레벨",
        Reward = "보상",
        MemoryStrands = "기억 가닥",
        Rarities = new Dictionary<string, ItemRarity>
        {
            ["일반"] = ItemRarity.Normal,
            ["마법"] = ItemRarity.Magic,
            ["희귀"] = ItemRarity.Rare,
            ["고유"] = ItemRarity.Unique,
            ["젬"] = ItemRarity.Gem,
            ["화폐"] = ItemRarity.Currency,
            ["점술 카드"] = ItemRarity.DivinationCard,
        },
    };

    public static IReadOnlyList<ClientStrings> All { get; } = [English, Korean];

    /// <summary>글자가 어느 언어의 머리 줄로 시작하는지. PoE 아이템이 아니면 null.</summary>
    public static ClientStrings? Detect(string text)
    {
        foreach (var s in All)
            if (text.StartsWith(s.ItemClass, StringComparison.Ordinal) || text.StartsWith(s.Rarity, StringComparison.Ordinal))
                return s;
        return null;
    }
}
