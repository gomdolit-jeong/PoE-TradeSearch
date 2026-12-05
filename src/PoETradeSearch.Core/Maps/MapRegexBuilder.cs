using System.Text;
using PoETradeSearch.Core.Data;

namespace PoETradeSearch.Core.Maps;

/// <summary>정규식을 만들 조건: 피할 옵션과 머리 줄 최소 수치(id → 최소값).</summary>
public sealed class MapRegexRequest
{
    public List<MapModEntry> Avoid { get; } = [];
    public Dictionary<string, int> HeaderMins { get; } = [];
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
/// 예: "!반사|재생 불가" "획득물: .(8[6-9]|9[0-9]|[1-9][0-9][0-9])%"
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

        // 피할 옵션: 고르지 않은 옵션과 다른 지도 줄에는 없는, 가장 짧은 글자 조각.
        var avoid = new List<string>();
        foreach (var mod in request.Avoid)
        {
            if (mod.Text(language) is { } text) avoid.Add(text);
            else skipped.Add(mod.DisplayText);
        }
        if (avoid.Count > 0)
        {
            var selected = avoid.ToHashSet();
            var others = catalog.Mods.Select(m => m.Text(language)).OfType<string>()
                .Where(t => !selected.Contains(t))
                .Concat(catalog.Others(language))
                .Select(t => t.ToLowerInvariant())
                .ToList();
            // 너무 짧으면 지도 이름(무작위 희귀 이름)에 걸릴 수 있어 영문 4글자, 한글 3글자부터 쓴다.
            var tokens = CoverTokens(avoid, others, language == MapLanguage.Korean ? 3 : 4);
            groups.Add("\"!" + string.Join("|", tokens) + "\"");
        }

        // 머리 줄 수치: "Atlas Drops: +86%" → "drops: .(8[6-9]|9[0-9]|[1-9][0-9][0-9])%"
        foreach (var header in headers)
        {
            if (!request.HeaderMins.TryGetValue(header.Id, out var min) || min <= 0)
                continue;
            var label = language == MapLanguage.Korean ? header.Ko : header.En;
            if (string.IsNullOrWhiteSpace(label))
            {
                skipped.Add(header.Label);
                continue;
            }
            var key = label.Trim().Split(' ')[^1].ToLowerInvariant();
            groups.Add($"\"{key}: .({AtLeast(min)})%\"");
        }

        return new MapRegexResult(string.Join(" ", groups), skipped);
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
    /// </summary>
    public static string ShortestUnique(string text, IReadOnlyList<string> others, int minLength)
    {
        var lower = text.ToLowerInvariant();
        var fragments = Fragments(lower).ToList();
        int longest = fragments.Count == 0 ? 0 : fragments.Max(f => f.Text.Length);
        for (int length = Math.Min(minLength, longest); length <= longest; length++)
        {
            foreach (var (fragment, _) in fragments)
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

    /// <summary>조각(".*"로 이은 것 포함)이 글자에 들어 있는지. 대소문자는 이미 맞췄다고 본다.</summary>
    public static bool Matches(string text, string token)
    {
        int at = 0;
        foreach (var part in token.Split(".*"))
        {
            int found = text.IndexOf(part, at, StringComparison.Ordinal);
            // ".*"의 "."은 줄바꿈에 맞지 않는다.
            if (found < 0 || (at > 0 && text.IndexOf('\n', at, found - at) >= 0))
                return false;
            at = found + part.Length;
        }
        return true;
    }

    // 게임에서는 # 자리에 숫자가, 줄바꿈 자리에 다른 줄이 오므로 그 사이의 고정 글자만 쓴다.
    // JoinsPrevious = 앞 조각과 같은 줄이라 ".*"로 이을 수 있다.
    private static IEnumerable<(string Text, bool JoinsPrevious)> Fragments(string text)
    {
        var current = new StringBuilder();
        bool sameLine = false;
        foreach (var c in text)
        {
            if (c == '#' || c == '%' || c == '\n' || char.IsDigit(c) || Special.Contains(c))
            {
                if (current.Length > 0)
                {
                    yield return (current.ToString(), sameLine);
                    sameLine = true;
                    current.Clear();
                }
                if (c == '\n')
                    sameLine = false;
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) yield return (current.ToString(), sameLine);
    }

    /// <summary>
    /// <paramref name="min"/> 이상인 1~3자리 정수에 맞는 정규식(괄호 없이 |로 이은 것).
    /// 예: 86 → "[1-9][0-9][0-9]|8[6-9]|9[0-9]". 뒤에 "%"가 붙으므로 순서는 결과에 상관없다.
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
            // 남은 자리가 모두 0이면 그 뒤는 아무 숫자나 된다.
            if (digits[i..].All(c => c == '0'))
            {
                alternatives.Add(prefix + Repeat("[0-9]", k - i));
                break;
            }
            int d = digits[i] - '0';
            if (i == k - 1)
            {
                alternatives.Add(prefix + Range(d, 9));
                break;
            }
            if (d < 9)
                alternatives.Add(prefix + Range(d + 1, 9) + Repeat("[0-9]", k - i - 1));
        }
        for (int length = k + 1; length <= 3; length++)
            alternatives.Add("[1-9]" + Repeat("[0-9]", length - 1));

        alternatives.Reverse();
        return string.Join("|", alternatives);
    }

    private static string Range(int lo, int hi) => lo == hi ? lo.ToString() : $"[{lo}-{hi}]";
    private static string Repeat(string s, int n) => string.Concat(Enumerable.Repeat(s, n));
}
