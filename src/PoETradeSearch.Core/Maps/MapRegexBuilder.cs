using System.Text;
using PoETradeSearch.Core.Data;

namespace PoETradeSearch.Core.Maps;

/// <summary>정규식을 만들 조건: 피할 옵션, 원하는 옵션, 머리 줄 최소 수치(id → 최소값).</summary>
public sealed class MapRegexRequest
{
    /// <summary>하나라도 있으면 표시하지 않는다.</summary>
    public List<MapModEntry> Avoid { get; } = [];

    /// <summary>있어야 표시한다. <see cref="WantAll"/>이 false면 하나라도, true면 모두.</summary>
    public List<MapModEntry> Want { get; } = [];
    public bool WantAll { get; set; }

    public Dictionary<string, int> HeaderMins { get; } = [];

    /// <summary>머리 줄 수치 조건: false면 모두 맞아야, true면 하나라도 맞으면 된다.</summary>
    public bool HeaderAny { get; set; }
}

/// <summary>만든 정규식과, 그 언어 문구가 없어 빠진 조건.</summary>
public sealed record MapRegexResult(string Regex, IReadOnlyList<string> Skipped)
{
    /// <summary>게임 창고/상점 검색창의 글자 수 제한.</summary>
    public const int GameLimit = 250;

    public int Length => Regex.Length;
    public bool TooLong => Length > GameLimit;
}

/// <summary>
/// 게임 검색창(창고, 상점)에 붙여 넣을 지도 정규식을 만든다.
/// 따옴표 묶음 여러 개는 모두 맞아야 하고(그리고), 묶음 안의 |는 하나라도(또는), 앞의 !는 반대다.
/// 예: "!반사|재생 불가|from$" "허상|환기자" "획득물:.*(9.|8[6-9]|\d..)%". 끝의 $는 그 글자로 끝나는 줄.
/// </summary>
public static class MapRegexBuilder
{
    // 정규식에서 뜻이 있는 글자. 고른 글자 조각에는 넣지 않는다(이스케이프 없이 쓰려고).
    private const string Special = "\\.+*?()[]{}|^$\"";

    public static MapRegexResult Build(MapRegexRequest request, MapLanguage language, MapModCatalog catalog,
                                       IEnumerable<GameData.MapHeaderDefinition> headers)
    {
        var groups = new List<string>();
        var skipped = new List<string>();

        // 피할 옵션: "!a|b" (하나라도 있으면 빼기)
        var avoid = Texts(request.Avoid, language, skipped);
        if (avoid.Count > 0)
            groups.Add("\"!" + string.Join("|", Tokens(avoid, catalog, language, merge: true)) + "\"");

        // 원하는 옵션: 하나라도면 "a|b", 모두면 "a" "b" (따옴표 묶음끼리는 모두 맞아야 한다)
        var want = Texts(request.Want, language, skipped);
        if (want.Count > 0)
        {
            var tokens = Tokens(want, catalog, language, merge: !request.WantAll);
            if (request.WantAll)
                groups.AddRange(tokens.Select(t => "\"" + t + "\""));
            else
                groups.Add("\"" + string.Join("|", tokens) + "\"");
        }

        // 머리 줄 수치: "Atlas Drops: +86%" → "drops:.*(9.|8[6-9]|\d..)%"
        var headerList = headers.ToList();
        var headerGroups = new List<string>();
        foreach (var header in headerList)
        {
            if (!request.HeaderMins.TryGetValue(header.Id, out var min) || min <= 0)
                continue;
            var label = language == MapLanguage.Korean ? header.Ko : header.En;
            if (string.IsNullOrWhiteSpace(label))
            {
                skipped.Add(header.Label);
                continue;
            }
            // 수치 뒤가 "%"면 그 글자로, 단위가 없으면 줄 끝($)으로 수의 끝을 잡는다.
            var end = header.Unit.Length > 0 ? header.Unit : "$";
            headerGroups.Add($"{HeaderKey(label, headerList, catalog, language)}.*({AtLeast(min)}){end}");
        }
        if (request.HeaderAny && headerGroups.Count > 1)
            groups.Add("\"" + string.Join("|", headerGroups) + "\"");
        else
            groups.AddRange(headerGroups.Select(g => "\"" + g + "\""));

        return new MapRegexResult(string.Join(" ", groups), skipped);
    }

    /// <summary>
    /// 머리 줄 이름의 짧은 끝부분 + ":"(예: "drops:", "획득물:"). 콜론을 붙여서 "Quality (Rarity): +20%" 같은
    /// 품질 줄에는 걸리지 않고, 다른 머리 줄(":"을 붙인 것)과 지도 옵션 글자에는 없는 것 중 가장 짧은 것을 쓴다.
    /// </summary>
    private static string HeaderKey(string label, IReadOnlyList<GameData.MapHeaderDefinition> headers, MapModCatalog catalog,
                                    MapLanguage language)
    {
        var lower = label.Trim().ToLowerInvariant();
        var others = headers.Select(h => language == MapLanguage.Korean ? h.Ko : h.En)
            .Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t.Trim(), label.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(t => t!.Trim().ToLowerInvariant() + ":")
            .Concat(catalog.Mods.Select(m => m.Text(language)).OfType<string>().Select(t => t.ToLowerInvariant()))
            .Concat(catalog.Others(language).Select(t => t.ToLowerInvariant()))
            .ToList();
        // 짧으면 모르는 줄("Quality: +20%" 등)에 걸릴 수 있어 영문 5글자, 한글 3글자부터.
        int minLength = language == MapLanguage.Korean ? 3 : 5;
        for (int length = Math.Min(minLength, lower.Length); length < lower.Length; length++)
        {
            var key = lower[^length..] + ":";
            if (key[0] != ' ' && !others.Any(o => o.Contains(key, StringComparison.Ordinal)))
                return key;
        }
        return lower + ":";
    }

    private static List<string> Texts(IEnumerable<MapModEntry> mods, MapLanguage language, List<string> skipped)
    {
        var texts = new List<string>();
        foreach (var mod in mods)
        {
            if (mod.Text(language) is { } text) texts.Add(text);
            else skipped.Add(mod.DisplayText);
        }
        return texts;
    }

    /// <summary>
    /// 고른 문구들의 조각. 조각은 고르지 않은 옵션과 다른 지도 줄에는 없어야 한다.
    /// <paramref name="merge"/>가 false면(원하는 옵션 "모두") 문구마다 따로 조각을 만든다.
    /// </summary>
    private static IReadOnlyList<string> Tokens(List<string> texts, MapModCatalog catalog, MapLanguage language, bool merge)
    {
        var selected = texts.ToHashSet();
        var others = catalog.Mods.Select(m => m.Text(language)).OfType<string>()
            .Where(t => !selected.Contains(t))
            .Concat(catalog.Others(language))
            .Select(t => t.ToLowerInvariant())
            .ToList();
        // 너무 짧으면 지도 이름(무작위 희귀 이름)에 걸릴 수 있어 영문 4글자, 한글 3글자부터 쓴다.
        int minLength = language == MapLanguage.Korean ? 3 : 4;
        if (merge)
            return CoverTokens(texts, others, minLength);
        return texts.Select(t => t.ToLowerInvariant()).Distinct()
            .Select(t => ShortestUnique(t, others, minLength)).Distinct().ToList();
    }

    /// <summary>
    /// 고른 문구마다 다른 문구(<paramref name="others"/>)에는 없는 가장 짧은 조각을 찾는다. 이미 고른 조각에
    /// 걸리는 문구는 따로 조각을 만들지 않는다(예: "th e" 하나로 Elemental Weakness와 Enfeeble을 함께 잡음).
    /// </summary>
    public static IReadOnlyList<string> CoverTokens(IReadOnlyList<string> texts, IReadOnlyList<string> others, int minLength)
    {
        var lowered = texts.Select(t => t.ToLowerInvariant()).Distinct().ToList();
        var candidates = lowered.Select(t => (Text: t, Token: ShortestUnique(t, others, minLength))).ToList();

        var tokens = new List<string>();
        // 여러 문구를 한꺼번에 잡는 조각을 먼저 쓴다. 같으면 짧은 것부터.
        foreach (var (text, token) in candidates
                     .OrderByDescending(c => lowered.Count(t => Matches(t, c.Token)))
                     .ThenBy(c => c.Token.Length))
        {
            if (tokens.Any(t => Matches(text, t)))
                continue;
            tokens.Add(token);
        }
        return tokens;
    }

    /// <summary>
    /// <paramref name="text"/>의 고정 글자(숫자, #, 정규식 기호 사이) 중 <paramref name="others"/> 어디에도 없는
    /// 가장 짧은 조각. 한 조각으로 안 되면(예: "물리 피해의 #%를 반사"와 "물리 피해의 #%를 추가 카오스...")
    /// 숫자 앞뒤 조각을 ".*"로 잇는다("피해의.*를 반사"). 그래도 없으면 가장 긴 고정 글자를 쓴다.
    /// 줄 끝 조각은 "$"를 붙여 그 글자로 끝나는 줄만 잡을 수 있다: "Players cannot Block"은
    /// "Players cannot Block Spell Damage" 안에 통째로 들어 있지만 "lock$"으로 구분된다.
    /// </summary>
    public static string ShortestUnique(string text, IReadOnlyList<string> others, int minLength)
    {
        var lower = text.ToLowerInvariant();
        var fragments = Fragments(lower).ToList();
        int longest = fragments.Count == 0 ? 0 : fragments.Max(f => f.Text.Length);
        for (int length = Math.Min(minLength, longest); length <= longest; length++)
        {
            foreach (var (fragment, _, _) in fragments)
            {
                for (int start = 0; start + length <= fragment.Length; start++)
                {
                    var piece = fragment.Substring(start, length);
                    if (piece[0] == ' ' || piece[^1] == ' ')
                        continue;
                    if (!others.Any(o => o.Contains(piece, StringComparison.Ordinal)))
                        return piece;
                }
            }
            // 같은 길이의 줄 끝 조각 + "$" (한 글자 더 길다)
            foreach (var (fragment, _, endsLine) in fragments)
            {
                if (!endsLine || length > fragment.Length)
                    continue;
                var token = fragment[^length..] + "$";
                if (token[0] != ' ' && !others.Any(o => Matches(o, token)))
                    return token;
            }
        }

        // 앞 조각의 끝 + ".*" + 뒷 조각의 시작. 줄이 바뀌는 곳은 잇지 않는다.
        string? best = null;
        for (int i = 1; i < fragments.Count; i++)
        {
            if (!fragments[i].JoinsPrevious)
                continue;
            var (a, b) = (fragments[i - 1].Text, fragments[i].Text);
            for (int total = 2; total <= a.Length + b.Length && (best is null || total + 2 < best.Length); total++)
            {
                for (int x = Math.Max(1, total - b.Length); x <= Math.Min(a.Length, total - 1); x++)
                {
                    var head = a[^x..];
                    var tail = b[..(total - x)];
                    if (head[0] == ' ' || tail[^1] == ' ')
                        continue;
                    var token = head + ".*" + tail;
                    if (token.Length - 2 < minLength || others.Any(o => Matches(o, token)))
                        continue;
                    best = token;
                    break;
                }
                if (best is not null && best.Length == total + 2)
                    break;
            }
        }
        if (best is not null)
            return best;
        // 다른 옵션 글자 안에 통째로 들어 있는 옵션(예: "Players cannot Block" ⊂ "... Block Spell Damage")은
        // 구분할 수 없다. 그래도 첫 줄 전체를 ".*"로 이어서 최대한 좁게 잡는다("지역 .* 증가").
        var firstLine = fragments.TakeWhile((f, i) => i == 0 || f.JoinsPrevious).Select(f => f.Text);
        var whole = string.Join(".*", firstLine).Trim();
        return whole.Length > 0 ? whole : lower;
    }

    /// <summary>
    /// 조각(".*"로 이은 것, 끝의 "$" 포함)이 글자에 들어 있는지. 대소문자는 이미 맞췄다고 본다.
    /// "$"는 줄 끝(줄바꿈 앞이나 글자 끝)에 맞는다.
    /// </summary>
    public static bool Matches(string text, string token)
    {
        bool anchored = token.EndsWith('$');
        var parts = (anchored ? token[..^1] : token).Split(".*");
        int at = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            bool last = i == parts.Length - 1;
            int found = text.IndexOf(part, at, StringComparison.Ordinal);
            while (true)
            {
                // ".*"의 "."은 줄바꿈에 맞지 않는다.
                if (found < 0 || (i > 0 && text.IndexOf('\n', at, found - at) >= 0))
                    return false;
                int end = found + part.Length;
                if (!(last && anchored) || end == text.Length || text[end] == '\n')
                    break;
                found = text.IndexOf(part, found + 1, StringComparison.Ordinal);
            }
            at = found + part.Length;
        }
        return true;
    }

    // 게임에서는 # 자리에 숫자가, 줄바꿈 자리에 다른 줄이 오므로 그 사이의 고정 글자만 쓴다.
    // JoinsPrevious = 앞 조각과 같은 줄이라 ".*"로 이을 수 있다. EndsLine = 조각 바로 뒤가 줄 끝이다.
    private static IEnumerable<(string Text, bool JoinsPrevious, bool EndsLine)> Fragments(string text)
    {
        var current = new StringBuilder();
        bool sameLine = false;
        foreach (var c in text)
        {
            if (c == '#' || c == '%' || c == '\n' || char.IsDigit(c) || Special.Contains(c))
            {
                if (current.Length > 0)
                {
                    yield return (current.ToString(), sameLine, c == '\n');
                    sameLine = true;
                    current.Clear();
                }
                if (c == '\n')
                    sameLine = false;
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) yield return (current.ToString(), sameLine, true);
    }

    /// <summary>
    /// <paramref name="min"/> 이상인 1~3자리 정수에 맞는 짧은 정규식(괄호 없이 |로 이은 것).
    /// 예: 86 → "9.|8[6-9]|\d..". 뒤에 "%"가 붙으므로 맞는 글자는 늘 수의 끝자리들이고, 수의 끝자리는
    /// 그 수보다 크지 않으므로 맞으면 그 수도 <paramref name="min"/> 이상이다. 그래서 "."과 "\d"로 줄여도 된다.
    /// </summary>
    public static string AtLeast(int min)
    {
        min = Math.Clamp(min, 0, 999);
        var digits = min.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int k = digits.Length;
        var alternatives = new List<string>();

        for (int i = 0; i < k; i++)
        {
            var prefix = digits[..i];
            int d = digits[i] - '0';
            // 뒤 자리가 모두 0이면(마지막 자리 포함) 이 자리부터 d 이상, 뒤는 아무 글자.
            if (digits[(i + 1)..].All(c => c == '0'))
            {
                alternatives.Add(prefix + Range(d, 9) + new string('.', k - i - 1));
                break;
            }
            if (d < 9)
                alternatives.Add(prefix + Range(d + 1, 9) + new string('.', k - i - 1));
        }
        for (int length = k + 1; length <= 3; length++)
            alternatives.Add("\\d" + new string('.', length - 1));

        return string.Join("|", alternatives);
    }

    private static string Range(int lo, int hi) => lo == hi ? lo.ToString() : lo == 0 && hi == 9 ? "\\d" : $"[{lo}-{hi}]";
}
