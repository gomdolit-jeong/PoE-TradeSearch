using System.Text.Json;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// /api/trade/data/items에서 쓰는 것들.
/// - 변형 젬: 복사된 이름("Arc of Surging", "뇌동의 연쇄 번개")은
///   기본 젬과 구분자로 검색해야 한다: {"type": {"option": "Arc", "discriminator": "alt_x"}}.
/// - 장비 베이스 이름: 마법 아이템 이름("기민한 자수정 반지 - 학자")에서 베이스("자수정 반지")를 찾는다.
/// </summary>
public sealed class GemCatalog
{
    public sealed record GemType(string Type, string Discriminator);

    private readonly Dictionary<string, GemType> _byName;

    // 마법 아이템이 될 수 있는 분류의 베이스 이름. 긴 것부터: "자수정 반지"가 "반지"보다 먼저.
    private readonly List<string> _bases;

    // 마법 아이템이 있는 분류. 젬, 카드, 화폐, 몬스터 같은 분류는 뺀다.
    private static readonly HashSet<string> MagicGroups =
    [
        "accessory", "armour", "weapon", "flask", "jewel", "tincture", "heistequipment", "idol", "graft", "chart",
    ];

    public static GemCatalog Empty { get; } = new([], []);

    private GemCatalog(Dictionary<string, GemType> byName, IEnumerable<string> bases)
    {
        _byName = byName;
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

    public GemType? FindTransfigured(string? name) =>
        name is not null && _byName.TryGetValue(name, out var g) ? g : null;

    public static GemCatalog Parse(string itemsJson)
    {
        using var doc = JsonDocument.Parse(itemsJson);
        var byName = new Dictionary<string, GemType>(StringComparer.OrdinalIgnoreCase);
        var bases = new List<string>();
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (!group.TryGetProperty("entries", out var entries))
                continue;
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
        return new GemCatalog(byName, bases);
    }
}
