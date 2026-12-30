using PoETradeSearch.Core.Data;

namespace PoETradeSearch.Core.Parsing;

public enum ItemRarity
{
    Unknown,
    Normal,
    Magic,
    Rare,
    Unique,
    Gem,
    Currency,
    DivinationCard,
}

public enum ModType
{
    Explicit,
    Implicit,
    Crafted,
    Enchant,
    Fractured,
    Scourge,
    Crucible,
    /// <summary>PoE2 홈에 박은 룬/증강물이 주는 옵션: "냉기 피해 12~20 추가 (rune)".</summary>
    Rune,
    /// <summary>PoE2 모독된 옵션: "(desecrated)".</summary>
    Desecrated,
    /// <summary>부여된 젬의 보조 효과: "1레벨 번개 피해 추가 보조 효과 적용".</summary>
    Imbued,
}

/// <summary>옵션이 붙은 자리. 상세 복사의 머리 줄("접두어 속성 부여")에서만 알 수 있다.</summary>
public enum ModAffix
{
    Unknown,
    Prefix,
    Suffix,
}

/// <summary>
/// 아이템 글자의 옵션 한 줄.
/// </summary>
/// <param name="Text">"(implicit)" 같은 꼬리를 뗀 원래 줄. 예: "+52 to maximum Life".</param>
/// <param name="Template">숫자를 "#"로 바꾼 줄. 예: "+# to maximum Life". 거래소 stat ID를 찾는 데 쓴다.</param>
/// <param name="Values">줄에 있는 숫자들, 순서대로.</param>
public sealed record ItemMod(string Text, string Template, IReadOnlyList<double> Values, ModType Type)
{
    /// <summary>
    /// 상세 복사(Ctrl+Alt+C)에서 읽은 값마다의 티어 범위: "97(85-109)%" → 85~109.
    /// <see cref="Values"/>와 길이가 같고, 범위가 없던 숫자는 null. 일반 복사에서 온 글자면
    /// 전체가 null.
    /// </summary>
    public IReadOnlyList<ValueRange?>? Ranges { get; init; }

    /// <summary>삿된 고유 아이템의 변이된 옵션(상세 복사의 머리 줄이 표시할 때).</summary>
    public bool Mutated { get; init; }

    /// <summary>타락(바알 오브)으로 붙은 내재 옵션(상세 복사의 머리 줄이 그렇다고 할 때).</summary>
    public bool FromCorruption { get; init; }

    /// <summary>접두어/접미어. 일반 복사(Ctrl+C)와 고유 옵션은 알 수 없다(Unknown).</summary>
    public ModAffix Affix { get; init; }

    /// <summary>상세 복사 머리 줄의 등급: "(등급: 1)" / "(Tier: 1)" → 1. 없으면 null.</summary>
    public int? Tier { get; init; }
}

public readonly record struct ValueRange(double Min, double Max);

/// <summary>앗조아틀의 연대기의 방 하나: 게임 글자 그대로의 이름("폭풍 제조기 (1등급)")과 열림 여부.</summary>
public sealed record TempleRoom(string Name, bool Open);

/// <summary>용병 소환장의 보조 젬 하나: "관통 (등급: 2)" → 이름 "관통", 등급 2.</summary>
public sealed record MercenarySupport(string Name, int Tier, string Text);

/// <summary>용병 소환장의 스킬 하나와 거기 연결된 보조 젬들. 보조 젬이 없는 스킬(오라 등)도 있다.</summary>
public sealed record MercenarySkill(string Name, IReadOnlyList<MercenarySupport> Supports);

public sealed class ParsedItem
{
    /// <summary>글자가 온 클라이언트 언어: 영문(글로벌) 또는 한글(카카오).</summary>
    public ClientLanguage Language { get; set; }

    /// <summary>
    /// 아이템이 나온 게임. 해석기는 복사 글자로 짐작하고(모르면 PoE1), 단축키로 복사했을 때는
    /// 앞에 있던 게임 창 제목으로 정한다.
    /// </summary>
    public GameVersion Game { get; set; }

    public string? ItemClass { get; set; }
    public ItemRarity Rarity { get; set; }

    /// <summary>고유/희귀 아이템 이름. 예: "Storm Loop". 일반/마법 아이템은 null.</summary>
    public string? Name { get; set; }

    /// <summary>베이스 종류. 예: "Amethyst Ring". 마법 아이템은 마법 이름 전체.</summary>
    public string? BaseType { get; set; }

    /// <summary>거래소용으로 다듬기 전, 게임에 보이는 그대로의 베이스("상위 그을린 다리" → BaseType "그을린 다리").</summary>
    public string? DisplayBaseType { get => _displayBaseType ?? BaseType; set => _displayBaseType = value; }
    private string? _displayBaseType;

    public int? ItemLevel { get; set; }
    public int? Quality { get; set; }
    public int? GemLevel { get; set; }
    /// <summary>"기억 가닥: 71"의 수. 없으면 null.</summary>
    public int? MemoryStrands { get; set; }
    public string? Sockets { get; set; }
    public int? StackSize { get; set; }

    /// <summary>
    /// 아이템 아래 표시 줄의 id("corrupted", "fractured", ...; game-data.json "itemFlags" 참고).
    /// 새 시즌 표시도 코드 수정 없이 여기에 들어온다.
    /// </summary>
    public HashSet<string> Flags { get; } = [];

    public bool Corrupted { get => HasFlag(FlagIds.Corrupted); set => SetFlag(FlagIds.Corrupted, value); }
    public bool Unidentified { get => HasFlag(FlagIds.Unidentified); set => SetFlag(FlagIds.Unidentified, value); }
    public bool Mirrored { get => HasFlag(FlagIds.Mirrored); set => SetFlag(FlagIds.Mirrored, value); }
    public bool Split { get => HasFlag(FlagIds.Split); set => SetFlag(FlagIds.Split, value); }
    public bool Synthesised { get => HasFlag(FlagIds.Synthesised); set => SetFlag(FlagIds.Synthesised, value); }

    /// <summary>"분열된 아이템" 줄: 옵션이 하나 이상 분열되어 바꿀 수 없다.</summary>
    public bool FracturedItem { get => HasFlag(FlagIds.Fractured); set => SetFlag(FlagIds.Fractured, value); }

    public bool SearingExarch { get => HasFlag(FlagIds.Searing); set => SetFlag(FlagIds.Searing, value); }
    public bool EaterOfWorlds { get => HasFlag(FlagIds.Tangled); set => SetFlag(FlagIds.Tangled, value); }

    public bool HasFlag(string id) => Flags.Contains(id);

    public void SetFlag(string id, bool on)
    {
        if (on) Flags.Add(id);
        else Flags.Remove(id);
    }

    /// <summary>발도 지도 완료 보상인 고유 아이템 이름("거대한 파멸"). "반짝이"/"Foil" 앞말은 뗐다.</summary>
    public string? MapReward { get; set; }

    /// <summary>삿된 고유 아이템: 옵션 하나가 변이된 옵션으로 바뀌었다. <see cref="Name"/>에서는 앞말을 뗀다.</summary>
    public bool Foulborn { get; set; }

    /// <summary>흔적 아이템: 베이스 앞에 "흔적 "이 붙고 흔적 고정 속성이 있다. <see cref="BaseType"/>에서는 앞말을 뗀다.</summary>
    public bool Vestigial { get; set; }

    /// <summary>쉐이퍼/엘더/정복자 영향력: "shaper", "elder", "crusader", "hunter", "redeemer", "warlord".</summary>
    public List<string> Influences { get; } = [];

    /// <summary>가장 큰 연결 홈 묶음의 크기: "B-B-B-B-B B" → 5. 홈이 없으면 0.</summary>
    public int MaxLinks => Sockets is null
        ? 0
        : Sockets.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(g => g.Split('-').Length).DefaultIfEmpty(0).Max();

    /// <summary>홈 전체 개수: "R-G-B B" → 4.</summary>
    public int SocketCount => SocketLetters.Count();

    /// <summary>한 색의 홈 개수: 'R', 'G', 'B', 'W'(흰색), 'A'(심연).</summary>
    public int SocketsOfColour(char colour) => SocketLetters.Count(c => c == colour);

    private IEnumerable<char> SocketLetters => (Sockets ?? "").Where(char.IsLetter).Select(char.ToUpperInvariant);

    /// <summary>그 밖의 "이름: 값" 속성(방어도, 회피, 물리 피해, ...).</summary>
    public Dictionary<string, string> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ItemMod> Mods { get; } = [];

    /// <summary>
    /// 희귀·마법 아이템의 접두어+접미어 개수(6모드 = 6, 8모드 = 8).
    /// 상세 복사에서는 2줄짜리 복합 옵션도 머리 줄({ ... }) 하나당 1개로 센다.
    /// </summary>
    public int? AffixCount { get; set; }

    /// <summary>앗조아틀의 연대기의 방 목록(열린 방, 닫힌 방). 다른 아이템은 비어 있다.</summary>
    public List<TempleRoom> TempleRooms { get; } = [];

    /// <summary>용병 소환장의 빌드 이름("우물의 군목"). 다른 아이템은 null.</summary>
    public string? MercenaryBuild { get; set; }

    /// <summary>용병 소환장의 용병 레벨. 다른 아이템은 null.</summary>
    public int? MercenaryLevel { get; set; }

    /// <summary>용병 소환장의 스킬 목록(보조 젬 포함). 다른 아이템은 비어 있다.</summary>
    public List<MercenarySkill> MercenarySkills { get; } = [];

    public string RawText { get; set; } = "";
}
