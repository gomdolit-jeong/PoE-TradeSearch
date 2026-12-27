using PoETradeSearch.Core.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>거래소 stat에 맞춘 아이템 옵션 하나.</summary>
/// <param name="Source">이 매칭이 다루는 아이템 옵션 줄(여러 줄 옵션이면 두 줄).</param>
/// <param name="Stat">맞춘 거래소 stat. 맞는 게 없으면 null.</param>
/// <param name="AlternativeIds">글자가 완전히 같은 다른 stat ID들(거래소에 몇 개 중복이 있다).</param>
/// <param name="Values">stat의 "#" 자리 값들. "감소"를 "증가"에 맞췄으면 이미 부호를 뒤집었다.</param>
/// <param name="SearchValue">거래소가 거르는 값: 값 하나, 또는 "# ~ # 추가"면 평균.</param>
public sealed record MatchedMod(
    IReadOnlyList<ItemMod> Source,
    StatDefinition? Stat,
    IReadOnlyList<string> AlternativeIds,
    IReadOnlyList<double> Values,
    double? SearchValue)
{
    public bool IsMatched => Stat is not null;
    public string DisplayText => string.Join(" / ", Source.Select(s => s.Text));

    /// <summary>
    /// 상세 복사에서 온 글자일 때, <see cref="SearchValue"/>와 같은 단위의 티어 범위("# ~ # 추가"면 평균).
    /// "물리 피해 11(11-14)~23(21-25) 추가" → 16~19.5.
    /// </summary>
    public ValueRange? SearchRange { get; init; }

    /// <summary>stat의 "#" 자리가 아이템 줄의 몇 번째 숫자(0부터, 이어진 줄 전체 기준)를 가져갔는지.</summary>
    internal IReadOnlyList<int> ValueOrdinals { get; init; } = [];
    internal bool Negated { get; init; }

    /// <summary>
    /// <see cref="AlternativeIds"/> 중 값이 있어야 이 글자가 되는 stat의 최솟값.
    /// "명중 시 적이 취약성 저주에 걸림"은 수치 없는 stat과 "#%의 확률로" stat(100)이 따로 있다.
    /// </summary>
    public IReadOnlyDictionary<string, double> AlternativeMinimums { get; init; } = new Dictionary<string, double>();

    /// <summary>선택형 stat의 값: 앗조아틀의 연대기 방은 1 = 열린 방, 2 = 닫힌 방. 그 밖에는 null.</summary>
    public int? Option { get; init; }

    /// <summary>용병 소환장의 스킬/보조 젬 줄이면 그 종류. 그 밖에는 null.</summary>
    public MercenaryPart? Mercenary { get; init; }
}

public enum MercenaryPart { Skill, Support }

/// <summary>
/// 읽은 아이템 옵션을 거래소 stat ID에 맞춘다.
/// <para>
/// stat 글자와 아이템 줄은 모두 숫자나 "#"(부호 포함)을 "#"로 바꾼 "모양" 키로 줄인다.
/// 모양이 같은 후보는 stat 글자로 만든 정규식으로 다시 확인해서, 글자 안에 숫자가 그대로 있는 stat
/// ("...60초 동안 그 옵션을 얻음")은 맞는 줄에만 맞춰진다.
/// </para>
/// </summary>
public sealed partial class StatMatcher
{
    private static readonly Dictionary<ModType, string> TypeToGroup = new()
    {
        [ModType.Explicit] = "explicit",
        [ModType.Implicit] = "implicit",
        [ModType.Crafted] = "crafted",
        [ModType.Enchant] = "enchant",
        [ModType.Fractured] = "fractured",
        [ModType.Scourge] = "scourge",
        [ModType.Crucible] = "crucible",
        // PoE2: 룬 옵션은 "rune" 묶음에 있지만 항목 종류가 "augment"다.
        [ModType.Rune] = "augment",
        [ModType.Desecrated] = "desecrated",
        [ModType.Imbued] = "imbued",
    };

    private static readonly (string From, string To)[] OppositeWords =
    [
        ("increased", "reduced"), ("reduced", "increased"),
        ("more", "less"), ("less", "more"),
        ("증가", "감소"), ("감소", "증가"),
        ("증폭", "감폭"), ("감폭", "증폭"),
        ("가속", "감속"), ("감속", "가속"),
    ];

    /// <summary>"특정" stat 표시: 글로벌은 " (Local)", 카카오는 "(특정)".</summary>
    private static readonly string[] LocalSuffixes = [" (Local)", "(특정)"];

    // 키: "묶음|모양", 값: API가 주는 순서대로의 후보.
    private readonly Dictionary<string, List<Candidate>> _byShape = new(StringComparer.Ordinal);

    // 가장 긴 옵션의 줄 수. 아이템 줄을 이보다 많이 이어 볼 필요가 없다.
    private readonly int _maxLines;

    public int StatCount { get; }

    [GeneratedRegex(@"[+-]?(?:#|\d+(?:\.\d+)?)")]
    private static partial Regex NumberOrPlaceholderRegex();

    // 파서가 ItemMod.Values에 쓰는 것과 같은 숫자 패턴이라 순번이 Values/Ranges와 맞는다.
    [GeneratedRegex(@"[+-]?\d+(?:\.\d+)?")]
    private static partial Regex NumberOnlyRegex();

    public StatMatcher(IEnumerable<StatDefinition> stats)
    {
        var aliases = StatTexts.All.ToLookup(a => a.Stat);
        var aliased = new List<Candidate>();
        foreach (var stat in stats)
        {
            Add(new Candidate(stat, stat.Text));
            StatCount++;
            // 거래소 목록의 글자가 아이템 글자와 다른 옵션은 따로 적어 둔 아이템 글자로도 찾는다.
            foreach (var alias in aliases[stat.Id[(stat.Id.IndexOf('.') + 1)..]])
                aliased.Add(new Candidate(stat, alias.Text, alias));
        }
        // 거래소 글자가 그대로 맞는 stat이 먼저다.
        aliased.ForEach(Add);

        void Add(Candidate candidate)
        {
            var key = Key(candidate.Stat.Type, Shape(candidate.Text));
            if (!_byShape.TryGetValue(key, out var list))
                _byShape[key] = list = [];
            list.Add(candidate);
        }

        _maxLines = _byShape.Values.SelectMany(l => l).Max(c => (int?)c.Text.Count(ch => ch == '\n')) + 1 ?? 1;
        _timeless = TimelessLeaders(_byShape.Values.SelectMany(l => l).Select(c => c.Stat));
        _templeRooms = TempleRoomStats(_byShape.Values.SelectMany(l => l).Select(c => c.Stat));
        _mercenary = MercenaryStats(_byShape.Values.SelectMany(l => l).Select(c => c.Stat));
    }

    // ---------------- 용병 소환장 ----------------

    /// <summary>용병 스킬 stat("mercenary.skill_50122" "심연의 뿌리기")과 보조 젬 stat("mercenary.support_56267" "관통 (2등급)").</summary>
    public const string MercenaryStatPrefix = "mercenary.";

    // 거래소 보조 젬 글자의 등급: "관통 (2등급)", "Pierce (Tier 2)".
    [GeneratedRegex(@"^(?<name>.+?)\s*\((?:(?<tier>\d+)등급|Tier (?<tier>\d+))\)$")]
    private static partial Regex MercenaryStatTierRegex();

    // 키: "이름|등급"(스킬은 등급 0). 값: 같은 글자의 stat들(거래소에 같은 이름이 둘인 것이 있다).
    private readonly Dictionary<string, List<StatDefinition>> _mercenary;

    private static string MercenaryKey(string name, int tier) => RoomKey(name) + "|" + tier;

    private static Dictionary<string, List<StatDefinition>> MercenaryStats(IEnumerable<StatDefinition> stats)
    {
        var result = new Dictionary<string, List<StatDefinition>>(StringComparer.OrdinalIgnoreCase);
        foreach (var stat in stats)
        {
            if (!stat.Id.StartsWith(MercenaryStatPrefix, StringComparison.Ordinal))
                continue;
            var m = MercenaryStatTierRegex().Match(stat.Text);
            var key = m.Success ? MercenaryKey(m.Groups["name"].Value, int.Parse(m.Groups["tier"].Value)) : MercenaryKey(stat.Text, 0);
            if (!result.TryGetValue(key, out var list))
                result[key] = list = [];
            list.Add(stat);
        }
        return result;
    }

    private MatchedMod MercenaryMatch(string text, string key, MercenaryPart part)
    {
        var mod = new ItemMod(text, text, [], ModType.Explicit);
        var stats = _mercenary.GetValueOrDefault(key);
        return new MatchedMod([mod], stats?[0], stats?.Skip(1).Select(s => s.Id).ToList() ?? [], [], null) { Mercenary = part };
    }

    /// <summary>용병 소환장의 스킬마다 한 줄, 그 아래 보조 젬마다 한 줄. 값 없이 "있음"으로 검색한다.</summary>
    private IEnumerable<MatchedMod> MatchMercenary(ParsedItem item)
    {
        foreach (var skill in item.MercenarySkills)
        {
            yield return MercenaryMatch(skill.Name, MercenaryKey(skill.Name, 0), MercenaryPart.Skill);
            foreach (var support in skill.Supports)
                yield return MercenaryMatch(support.Text, MercenaryKey(support.Name, support.Tier), MercenaryPart.Support);
        }
    }

    // ---------------- 앗조아틀의 연대기 ----------------

    /// <summary>연대기 방 stat: "pseudo.pseudo_temple_gem_room_3" "다음의 방 보유: 도리아니의 학회 (3등급)".</summary>
    public const string TempleRoomStatPrefix = "pseudo.pseudo_temple_";

    // 키: 공백을 뺀 방 이름("도리아니의학회(3등급)"). 거래소 글자에 공백이 하나 더 있는 방이 있다("( 1등급)").
    private readonly Dictionary<string, StatDefinition> _templeRooms;

    private static Dictionary<string, StatDefinition> TempleRoomStats(IEnumerable<StatDefinition> stats)
    {
        var result = new Dictionary<string, StatDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var stat in stats)
        {
            if (!stat.Id.StartsWith(TempleRoomStatPrefix, StringComparison.Ordinal))
                continue;
            int colon = stat.Text.IndexOf(':');
            if (colon >= 0)
                result.TryAdd(RoomKey(stat.Text[(colon + 1)..]), stat);
        }
        return result;
    }

    private static string RoomKey(string name) => string.Concat(name.Where(c => !char.IsWhiteSpace(c)));

    private StatDefinition? FindTempleRoom(string name)
    {
        // 아이템 글자와 거래소 글자가 다른 방은 game-data.json에 stat id로 적어 둔다.
        if (GameData.Current.TempleRooms.Aliases.TryGetValue(name, out var id))
            return _templeRooms.Values.FirstOrDefault(s => s.Id == id);
        return _templeRooms.GetValueOrDefault(RoomKey(name));
    }

    /// <summary>연대기의 방마다 한 줄: 방 stat에 열린 방(1)/닫힌 방(2) 값으로 맞춘다.</summary>
    private IEnumerable<MatchedMod> MatchTempleRooms(ParsedItem item)
    {
        foreach (var room in item.TempleRooms)
        {
            var mod = new ItemMod(room.Name, room.Name, [], ModType.Explicit);
            yield return new MatchedMod([mod], FindTempleRoom(room.Name), [], [], null) { Option = room.Open ? 1 : 2 };
        }
    }

    // ---------------- 무궁한 주얼 ----------------

    /// <summary>무궁한 주얼의 거래소 시드 stat(지도자마다 하나): "explicit.pseudo_timeless_jewel_caspiro".</summary>
    public const string TimelessStatPrefix = "explicit.pseudo_timeless_jewel_";

    private readonly IReadOnlyList<(string Leader, StatDefinition Stat)> _timeless;

    // 거래소 글자에서 이름 뒤에 붙는 조사: "카디로를", "지바쿠아의", "도미누스가".
    private static readonly char[] KoreanParticles = ['를', '을', '의', '가', '이', '은', '는'];

    /// <summary>
    /// 무궁한 주얼 stat마다의 지도자 이름: 다른 무궁한 주얼 stat에는 없는 단 하나의 낱말
    /// ("카스피로를 기념하기 위해 제작한 주화 #개" → "카스피로", "Commissioned # coins to commemorate Caspiro" → "Caspiro").
    /// </summary>
    private static List<(string, StatDefinition)> TimelessLeaders(IEnumerable<StatDefinition> stats)
    {
        var timeless = stats.Where(s => s.Id.StartsWith(TimelessStatPrefix, StringComparison.Ordinal)).ToList();
        var words = timeless.ToDictionary(s => s, s => s.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var result = new List<(string, StatDefinition)>();
        foreach (var stat in timeless)
        {
            var unique = words[stat].FirstOrDefault(w => w != "#" && timeless.Count(o => words[o].Contains(w)) == 1);
            if (unique is null)
                continue;
            if (unique.Length > 2 && KoreanParticles.Contains(unique[^1]))
                unique = unique[..^1];
            result.Add((unique, stat));
        }
        return result;
    }

    /// <summary>
    /// 한글에서는 게임의 시드 줄 표현이 거래소와 다르다
    /// ("카스피로(...)의 기념 주화로 제작한 주화 36360개" vs "카스피로를 기념하기 위해 제작한 주화 #개"),
    /// 그래서 숫자가 있고 지도자 이름이 나오는 줄을 그 지도자의 stat에 맞추고, 그 숫자를 시드로 본다.
    /// </summary>
    private MatchedMod? TryMatchTimeless(ItemMod mod)
    {
        if (mod.Type != ModType.Explicit || mod.Values.Count != 1)
            return null;
        foreach (var (leader, stat) in _timeless)
        {
            if (!Regex.IsMatch(mod.Text, $@"(^|\s){Regex.Escape(leader)}(\W|[가-힣]|$)"))
                continue;
            // 시드는 정확한 값으로 검색한다. 상세 복사의 "(2000-160000)" 범위는 쓰지 않는다.
            return new MatchedMod([mod], stat, [], mod.Values, mod.Values[0]);
        }
        return null;
    }

    public IReadOnlyList<MatchedMod> Match(ParsedItem item)
    {
        // 유물, 성역 연구, 세케마의 시련 바리야의 옵션은 "sanctum" 묶음에 있고, 이동 속도처럼 장비 옵션과
        // 글자가 같은 것도 있다. 성역에만 있는 옵션이 하나라도 있으면 그 아이템의 옵션은 모두 성역 옵션이다.
        bool sanctum = ItemCategories.FromItemClass(item.ItemClass) == "sanctum.relic" ||
                       GameData.Current.SanctumBases.Any(b => item.BaseType?.Contains(b, StringComparison.Ordinal) == true);
        var results = Match(item, sanctum);
        return !sanctum && results.Any(m => m.Stat?.Type == "sanctum") ? Match(item, sanctum: true) : results;
    }

    private List<MatchedMod> Match(ParsedItem item, bool sanctum)
    {
        // 무기와 방어구의 방어/피해 옵션은 "특정" 옵션이다(아이템 자체를 바꾼다).
        var category = ItemCategories.FromItemClass(item.ItemClass);
        bool preferLocal = category is not null &&
                           (category.StartsWith("weapon.", StringComparison.Ordinal) ||
                            (category.StartsWith("armour.", StringComparison.Ordinal) && category != "armour.quiver"));
        var results = new List<MatchedMod>();

        for (int i = 0; i < item.Mods.Count; i++)
        {
            var mod = item.Mods[i];

            // 여러 줄 옵션: 먼저 이 줄에 다음 줄들을 이어서, 긴 것부터 맞춰 본다.
            var following = item.Mods.Skip(i).Take(_maxLines).TakeWhile(m => m.Type == mod.Type).ToList();
            MatchedMod? joined = null;
            for (int count = following.Count; count > 1 && joined is null; count--)
            {
                var lines = following.Take(count).ToList();
                if (TryMatch(string.Join('\n', lines.Select(l => l.Text)), mod.Type, preferLocal, sanctum) is { } match)
                    joined = WithRange(match with { Source = lines });
            }
            if (joined is not null)
            {
                results.Add(joined);
                i += joined.Source.Count - 1;
                continue;
            }

            results.Add(TryMatch(mod.Text, mod.Type, preferLocal, sanctum) is { } one
                ? WithRange(one with { Source = [mod] })
                : TryMatchTimeless(mod) ?? new MatchedMod([mod], null, [], mod.Values, null));
        }

        results.AddRange(MatchTempleRooms(item));
        results.AddRange(MatchMercenary(item));
        return results;
    }

    /// <summary>원래 줄들의 티어 범위를 검색 값의 범위로 바꾼다.</summary>
    private static MatchedMod WithRange(MatchedMod match)
    {
        var values = match.Source.SelectMany(s => s.Values).ToList();
        var ranges = match.Source.SelectMany(s => s.Ranges ?? s.Values.Select(_ => (ValueRange?)null)).ToList();
        if (match.ValueOrdinals.Count == 0 || ranges.Count != values.Count ||
            !match.ValueOrdinals.Any(o => o < ranges.Count && ranges[o] is not null))
            return match;

        // 자기 범위가 없는 숫자(혼합 수치의 고정 부분)는 그 값 그대로 친다.
        double lo = match.ValueOrdinals.Average(o => ranges[o]?.Min ?? values[o]);
        double hi = match.ValueOrdinals.Average(o => ranges[o]?.Max ?? values[o]);
        var range = match.Negated ? new ValueRange(-hi, -lo) : new ValueRange(lo, hi);
        return match with { SearchRange = range };
    }

    private MatchedMod? TryMatch(string text, ModType type, bool preferLocal, bool sanctum)
    {
        if (!TypeToGroup.TryGetValue(type, out var group))
            return null;

        // API가 따로 나열하지 않는 분열/제작/... 옵션은 일반 옵션(explicit)으로 찾는다.
        string[] groups = group == "explicit" ? ["explicit"] : [group, "explicit"];
        groups = sanctum ? ["sanctum", .. groups] : [.. groups, "sanctum"];

        foreach (var g in groups)
        {
            var result = TryMatchInGroup(text, g, preferLocal, negate: false);
            if (result is not null)
                return result;

            // "마나 소모 10% 감소"는 보통 "마나 소모 #% 증가"에 음수 값으로만 있다.
            foreach (var (from, to) in OppositeWords)
            {
                var swapped = Regex.Replace(text, $@"\b{from}\b", to);
                if (swapped == text)
                    continue;
                result = TryMatchInGroup(swapped, g, preferLocal, negate: true);
                if (result is not null)
                    return result;
            }
        }

        return null;
    }

    private MatchedMod? TryMatchInGroup(string text, string group, bool preferLocal, bool negate)
    {
        var shape = Shape(text);

        // 무기/방어구는 특정 옵션을 먼저, 그 밖에는 일반 옵션을 먼저 보고 그다음에 특정 옵션을 본다.
        var local = LocalSuffixes.Select(suffix => (Shape: shape + suffix, Suffix: suffix));
        (string Shape, string Suffix)[] shapes = preferLocal
            ? [.. local, (shape, "")]
            : [(shape, ""), .. local];

        foreach (var (s, suffix) in shapes)
        {
            if (!_byShape.TryGetValue(Key(group, s), out var candidates))
                continue;

            // 특정 옵션 후보는 정규식에 꼬리가 들어 있으므로 글자 뒤에 꼬리를 붙여서 맞춘다.
            var input = text + suffix;

            var matching = new List<(Candidate Candidate, List<double> Values, List<int> Ordinals)>();
            foreach (var c in candidates)
            {
                if (c.TryExtract(input) is { } extracted)
                    matching.Add((c, extracted.Values, extracted.Ordinals));
            }
            // 거래소에 값이 1일 때 글자로만 있는 stat("전기불꽃이 투사체 1개 추가 발사")에
            // 예전 아이템의 다른 값("... 3개 추가 발사")을 맞춘다. 값은 그 숫자로 검색한다.
            if (matching.Count == 0)
                foreach (var c in candidates)
                    if (c.TryExtractOneAsValue(input) is { } extracted)
                        matching.Add((c, extracted.Values, extracted.Ordinals));
            if (matching.Count == 0)
                continue;

            var (best, bestValues, ordinals) = matching[0];
            bool flip = negate != best.Negate;
            if (flip)
                bestValues = bestValues.Select(v => -v).ToList();

            var alternatives = matching.Skip(1)
                .Where(m => m.Candidate.Stat.Text == best.Stat.Text ||
                            (m.Candidate.Text == best.Text && m.Candidate.Negate == best.Negate))
                .Where(m => m.Candidate.Stat.Id != best.Stat.Id)
                .DistinctBy(m => m.Candidate.Stat.Id)
                .Select(m => m.Candidate)
                .ToList();

            double? searchValue = bestValues.Count > 0 ? bestValues.Average() : best.FixedValue;
            return new MatchedMod([], best.Stat, alternatives.Select(a => a.Stat.Id).ToList(), bestValues, searchValue)
            {
                AlternativeMinimums = searchValue is null
                    ? alternatives.Where(a => a.FixedValue is not null).ToDictionary(a => a.Stat.Id, a => a.FixedValue!.Value)
                    : new Dictionary<string, double>(),
                ValueOrdinals = ordinals,
                Negated = flip,
            };
        }

        return null;
    }

    private static string Key(string group, string shape) => group + "|" + shape;

    /// <summary>"+52 to maximum Life"와 "+# to maximum Life"는 둘 다 "# to maximum Life"가 된다.</summary>
    internal static string Shape(string text) => NumberOrPlaceholderRegex().Replace(text, "#");

    /// <summary>
    /// 아이템 글자를 stat 글자에 맞추는 정규식: "#"는 숫자를 잡고, 글자 안 숫자는 정확히 같아야 하며,
    /// "+"/"-" 부호는 있어도 없어도 되어 "-5% to Fire Resistance"도 "+#% to Fire Resistance"에 맞는다.
    /// </summary>
    /// <param name="oneAsValue">글자 안의 "1"도 "#"처럼 숫자를 잡는다("#"가 없는 stat에만 쓴다).</param>
    private static Regex BuildRegex(string statText, bool oneAsValue = false)
    {
        var pattern = new System.Text.StringBuilder("^");
        int last = 0;
        foreach (Match m in NumberOrPlaceholderRegex().Matches(statText))
        {
            pattern.Append(Regex.Escape(statText[last..m.Index]));
            var token = m.Value.TrimStart('+', '-');
            pattern.Append(token == "#" || (oneAsValue && token == "1")
                ? @"([+-]?\d+(?:\.\d+)?)"
                : @"[+-]?" + Regex.Escape(token));
            last = m.Index + m.Length;
        }
        pattern.Append(Regex.Escape(statText[last..]));
        pattern.Append('$');
        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
    }

    /// <param name="stat">거래소 stat.</param>
    /// <param name="text">아이템 줄과 맞춰 볼 글자: 보통 stat 글자, 별칭이면 거기 적힌 아이템 글자.</param>
    /// <param name="alias">별칭이면 그 별칭(고정 값과 부호).</param>
    private sealed class Candidate(StatDefinition stat, string text, StatText? alias = null)
    {
        private Regex? _regex;
        private Regex? _oneAsValueRegex;

        public StatDefinition Stat { get; } = stat;
        // 거래소 글자에는 줄 끝에 공백이 남은 것이 있다. 아이템 줄은 앞뒤 공백을 뗀 것이다.
        public string Text { get; } = text.Contains('\n')
            ? string.Join('\n', text.Split('\n', StringSplitOptions.TrimEntries))
            : text;
        public double? FixedValue { get; } = alias?.Value;
        public bool Negate { get; } = alias?.Negate ?? false;

        /// <summary>
        /// "#" 값들과, 각 값이 글자의 몇 번째 숫자인지(글자 안 숫자까지 모두 센다).
        /// 그래야 아이템 줄에서 맞는 티어 범위를 찾을 수 있다.
        /// </summary>
        public (List<double> Values, List<int> Ordinals)? TryExtract(string text) =>
            Extract(_regex ??= BuildRegex(Text), text) is { } extracted
                ? alias?.PresenceOnly == true ? ([], []) : extracted
                : null;

        /// <summary>
        /// "#"가 없고 글자에 "1"이 있는 stat만: 그 "1"을 값 자리로 보고 맞춘다.
        /// 거래소가 값 1일 때의 글자만 주는 stat(예전 인챈트 등)에 다른 값의 줄을 맞추려는 것.
        /// </summary>
        public (List<double> Values, List<int> Ordinals)? TryExtractOneAsValue(string text)
        {
            if (FixedValue is not null || Text.Contains('#') || !NumberOrPlaceholderRegex().Matches(Text).Any(m => m.Value.TrimStart('+', '-') == "1"))
                return null;
            return Extract(_oneAsValueRegex ??= BuildRegex(Text, oneAsValue: true), text);
        }

        private static (List<double> Values, List<int> Ordinals)? Extract(Regex regex, string text)
        {
            var m = regex.Match(text);
            if (!m.Success)
                return null;
            var numbers = NumberOnlyRegex().Matches(text);
            var values = new List<double>();
            var ordinals = new List<int>();
            for (int g = 1; g < m.Groups.Count; g++)
            {
                values.Add(double.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture));
                int index = m.Groups[g].Index;
                ordinals.Add(numbers.Count(n => n.Index < index));
            }
            return (values, ordinals);
        }
    }
}
