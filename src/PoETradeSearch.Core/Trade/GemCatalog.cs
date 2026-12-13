using System.Text.Json;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// /api/trade/data/items에서 쓰는 것들.
/// - 변형 젬: 복사된 이름("Arc of Surging", "뇌동의 연쇄 번개")은
///   기본 젬과 구분자로 검색해야 한다: {"type": {"option": "Arc", "discriminator": "alt_x"}}.
/// - 장비 베이스 이름: 마법 아이템 이름("기민한 자수정 반지 - 학자")에서 베이스("자수정 반지")를 찾는다.
/// - 고유 아이템 이름: 카카오 거래소에는 끝에 공백이 붙은 이름("들불 체관 ")이 있어,
///   다듬은 이름으로 찾으면 "Unknown item name" 오류가 난다. 거래소에 적힌 그대로의 이름을 돌려준다.
/// </summary>
public sealed class GemCatalog
{
    public sealed record GemType(string Type, string Discriminator);

    private readonly Dictionary<string, GemType> _byName;

    // 용병 소환장 빌드 이름("우물의 군목") → 거래소 종류("AbyssalTemplar", 구분자 "mercenary_warrant").
    private readonly Dictionary<string, GemType> _mercenaryBuilds = new(StringComparer.OrdinalIgnoreCase);

    private const string MercenaryWarrantDisc = "mercenary_warrant";

    // 앞뒤 공백을 다듬은 고유 이름 → 거래소에 적힌 이름. 둘이 다른 것만 담는다.
    private readonly Dictionary<string, string> _uniqueNames;

    // 마법 아이템이 될 수 있는 분류의 베이스 이름. 긴 것부터: "자수정 반지"가 "반지"보다 먼저.
    private readonly List<string> _bases;

    // 마법 아이템이 있는 분류. 젬, 카드, 화폐, 몬스터 같은 분류는 뺀다.
    private static readonly HashSet<string> MagicGroups =
    [
        "accessory", "armour", "weapon", "flask", "jewel", "tincture", "heistequipment", "idol", "graft", "chart",
    ];

    public static GemCatalog Empty { get; } = new([], [], []);

    private GemCatalog(Dictionary<string, GemType> byName, IEnumerable<string> bases, Dictionary<string, string> uniqueNames)
    {
        _byName = byName;
        _uniqueNames = uniqueNames;
        _bases = bases.Distinct().OrderByDescending(b => b.Length).ToList();
    }

    /// <summary>
    /// 마법 아이템 이름 안에 낱말 단위로 들어 있는 가장 긴 베이스 이름. 못 찾으면 null.
    /// "기민한 자수정 반지 - 학자" → "자수정 반지", "Seething Divine Life Flask of Staunching" → "Divine Life Flask".
    /// </summary>
    public string? FindBaseIn(string? magicName)
    {
        if (string.IsNullOrWhiteSpace(magicName))
            return null;
        foreach (var b in _bases)
        {
            for (int i = magicName.IndexOf(b, StringComparison.Ordinal); i >= 0; i = magicName.IndexOf(b, i + 1, StringComparison.Ordinal))
            {
                int end = i + b.Length;
                if ((i == 0 || magicName[i - 1] == ' ') && (end == magicName.Length || magicName[end] == ' '))
                    return b;
            }
        }
        return null;
    }

    public int Count => _byName.Count;

    /// <summary>
    /// 용병 소환장의 빌드에 맞는 거래소 종류. 거래소 항목 글자가 "용병 소환장 (우물의 군목)" /
    /// "Mercenary Warrant (Chaplain of the Well)"라서 괄호 안 이름으로 찾는다. 못 찾으면 null.
    /// </summary>
    public GemType? FindMercenaryWarrant(string? build) =>
        build is not null && _mercenaryBuilds.TryGetValue(build.Trim(), out var w) ? w : null;

    public GemType? FindTransfigured(string? name) =>
        name is not null && _byName.TryGetValue(name, out var g) ? g : null;

    /// <summary>거래소에 공백이 더 붙어 적힌 고유 이름이면 그 이름, 아니면 null(받은 이름 그대로 쓰면 된다).</summary>
    public string? FindUniqueName(string? name) =>
        name is not null && _uniqueNames.TryGetValue(name.Trim(), out var exact) ? exact : null;

    public static GemCatalog Parse(string itemsJson)
    {
        using var doc = JsonDocument.Parse(itemsJson);
        var byName = new Dictionary<string, GemType>(StringComparer.OrdinalIgnoreCase);
        var bases = new List<string>();
        var uniqueNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var mercenaryBuilds = new Dictionary<string, GemType>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (!group.TryGetProperty("entries", out var entries))
                continue;
            foreach (var e in entries.EnumerateArray())
                if (e.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } uniqueName && uniqueName != uniqueName.Trim())
                    uniqueNames.TryAdd(uniqueName.Trim(), uniqueName);
            foreach (var e in entries.EnumerateArray())
                if (e.TryGetProperty("disc", out var wd) && wd.GetString() == MercenaryWarrantDisc
                    && e.TryGetProperty("text", out var wt) && wt.GetString() is { } warrantText
                    && e.TryGetProperty("type", out var wtype) && wtype.GetString() is { } warrantType
                    && warrantText.LastIndexOf('(') is var open and >= 0 && warrantText.EndsWith(')'))
                    mercenaryBuilds.TryAdd(warrantText[(open + 1)..^1].Trim(), new GemType(warrantType, MercenaryWarrantDisc));
            var groupId = group.GetProperty("id").GetString();
            if (groupId is not null && MagicGroups.Contains(groupId))
            {
                // 고유 아이템("name"이 있음)과 구분자가 붙은 항목은 베이스가 아니다.
                foreach (var e in entries.EnumerateArray())
                    if (!e.TryGetProperty("name", out _) && !e.TryGetProperty("disc", out _)
                        && e.TryGetProperty("type", out var t) && t.GetString() is { Length: > 0 } baseName)
                        bases.Add(baseName);
                continue;
            }
            if (groupId != "gem")
                continue;
            foreach (var e in entries.EnumerateArray())
            {
                if (e.TryGetProperty("disc", out var disc) && e.TryGetProperty("text", out var text) &&
                    e.TryGetProperty("type", out var type) &&
                    text.GetString() is { } name && type.GetString() is { } baseType && disc.GetString() is { } d)
                    byName.TryAdd(name, new GemType(baseType, d));
            }
        }
        var catalog = new GemCatalog(byName, bases, uniqueNames);
        foreach (var (build, type) in mercenaryBuilds)
            catalog._mercenaryBuilds[build] = type;
        return catalog;
    }
}
