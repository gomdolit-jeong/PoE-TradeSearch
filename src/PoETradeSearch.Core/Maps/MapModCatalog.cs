using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Core.Maps;

/// <summary>정규식을 만들 게임 클라이언트 언어. 게임 검색창은 화면에 보이는 글자로 찾는다.</summary>
public enum MapLanguage { Korean, English }

/// <summary>지도 옵션 하나: 거래소 영문/한글 문구와 같은 글자를 가진 거래소 옵션 id들.</summary>
public sealed record MapModEntry(string English, string? Korean, IReadOnlyList<string> StatIds)
{
    /// <summary>그 언어의 문구. 한글 문구가 없으면 null.</summary>
    public string? Text(MapLanguage language) => language == MapLanguage.Korean ? Korean : English;

    /// <summary>
    /// 거래소 목록과 다르게 아이템에 쓰이는 문구. 예: 100%면 "#%의 확률로"가 빠지고("몬스터가 명중 시 격분 충전 획득"),
    /// 값이 음수면 "more"가 "less"로 나온다.
    /// </summary>
    public IReadOnlyList<string> EnglishVariants { get; init; } = [];
    public IReadOnlyList<string> KoreanVariants { get; init; } = [];

    /// <summary>아이템에 나올 수 있는 그 언어의 문구 전부(거래소 문구 먼저). 그 언어 문구가 없으면 비어 있다.</summary>
    public IReadOnlyList<string> Shown(MapLanguage language) =>
        Text(language) is { } text ? [text, .. language == MapLanguage.Korean ? KoreanVariants : EnglishVariants] : [];

    /// <summary>목록에 보여줄 이름: 한글이 있으면 한글, 없으면 영문.</summary>
    public string DisplayText => Korean ?? English;
}

/// <summary>
/// 지도 탐색기의 옵션 목록. game-data.json의 영문 문구를 거래소 옵션 데이터(영문 서버)에서 찾아 id를 얻고,
/// 같은 id의 한글 문구를 카카오 서버 데이터에서 가져온다. 정규식이 다른 지도 줄에 잘못 걸리지 않게
/// 목록에 없는 지도 옵션 글자도 함께 모아 둔다.
/// </summary>
public sealed class MapModCatalog
{
    private MapModCatalog(IReadOnlyList<MapModEntry> mods, IReadOnlyList<string> otherEnglish, IReadOnlyList<string> otherKorean)
    {
        Mods = mods;
        OtherEnglish = otherEnglish;
        OtherKorean = otherKorean;
    }

    public IReadOnlyList<MapModEntry> Mods { get; }

    /// <summary>목록 밖의 지도 줄(다른 지도 옵션, 머리 줄 이름). 정규식 글자가 여기에 들어 있으면 안 된다.</summary>
    public IReadOnlyList<string> OtherEnglish { get; }
    public IReadOnlyList<string> OtherKorean { get; }

    public IReadOnlyList<string> Others(MapLanguage language) => language == MapLanguage.Korean ? OtherKorean : OtherEnglish;

    public static readonly MapModCatalog Empty = new([], [], []);

    // 지도 옵션으로 보이는 영문 문구의 시작. 목록 밖 옵션과 겹치지 않는 글자를 고를 때만 쓰므로 넉넉하게 잡는다.
    private static readonly string[] MapLikeStarts =
        ["Monster", "Player", "Area ", "Rare Monsters", "Unique ", "Map ", "Magic Monsters", "Buffs on Players", "+#% Monster"];

    /// <param name="englishTexts">game-data.json의 mapExplorer.mods (거래소 영문 문구).</param>
    /// <param name="global">영문 서버 거래소 옵션 데이터.</param>
    /// <param name="kakao">카카오 서버 거래소 옵션 데이터. 없으면 한글 문구 없이 만든다.</param>
    /// <param name="autoStarts">이 말로 시작하는 거래소 옵션도 지도 옵션으로 더한다(17티어 옵션 등). 비면 더하지 않는다.</param>
    /// <param name="autoExclude">이 말이 들어 있으면 자동으로 더하지 않는다(아틀라스 패시브, 갑충석 옵션 등).</param>
    /// <param name="autoContains">이 말이 들어 있는 거래소 옵션도 더한다(PoE2 서판의 "in Map" 등).</param>
    /// <param name="otherLines">옵션이 아닌데 아이템에 늘 나오는 줄(사용 설명, "타락" 등). 한글/영문을 섞어 둔다.</param>
    public static MapModCatalog Build(IEnumerable<string> englishTexts, IReadOnlyList<StatDefinition> global,
                                      IReadOnlyList<StatDefinition>? kakao, IEnumerable<GameData.MapHeaderDefinition>? headers = null,
                                      IReadOnlyList<string>? autoStarts = null, IReadOnlyList<string>? autoExclude = null,
                                      IReadOnlyList<string>? autoContains = null, IReadOnlyList<string>? otherLines = null)
    {
        var explicitGlobal = global.Where(s => s.Type == "explicit").ToList();
        var idsByEnglish = explicitGlobal
            .GroupBy(s => s.Text)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Id).Distinct().ToList());
        // 한 id에 문구가 여럿일 수 있다(PoE2: "Area has ..."와 "Map has ..."). 두 서버 데이터는 순서가 같아서
        // 같은 id 안에서 몇 번째인지로 짝을 맞춘다.
        var koreanByEnglish = new Dictionary<string, string>();
        var koreanById = new Dictionary<string, string>();
        if (kakao is not null)
        {
            var koreanLists = kakao.Where(s => s.Type == "explicit").GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Select(s => s.Text).ToList());
            foreach (var group in explicitGlobal.GroupBy(s => s.Id))
            {
                if (!koreanLists.TryGetValue(group.Key, out var koreans))
                    continue;
                koreanById.TryAdd(group.Key, koreans[0]);
                int i = 0;
                foreach (var s in group)
                {
                    if (i < koreans.Count)
                        koreanByEnglish.TryAdd(s.Text, koreans[i]);
                    i++;
                }
            }
        }

        // 거래소 문구와 다른 아이템 문구(번호 → 문구들)
        var shownByStat = StatTexts.All.ToLookup(t => t.Stat, t => t.Text);
        var tradeTexts = explicitGlobal.Concat(kakao ?? []).Select(s => s.Text).ToHashSet();
        List<string> Variants(string text, IEnumerable<string> ids, bool korean)
        {
            var variants = ids.SelectMany(id => shownByStat[id[(id.IndexOf('.') + 1)..].Split('|')[0]])
                .Where(t => IsKorean(t) == korean).ToList();
            // 다른 거래소 옵션으로 따로 있는 문구면 넣지 않는다.
            if (Opposite(text) is { } opposite && !tradeTexts.Contains(opposite))
                variants.Add(opposite);
            return variants.Where(t => t != text).Distinct().ToList();
        }

        // 자주 쓰는 옵션 먼저, 그다음 자동으로 모은 나머지 지도 옵션(한 줄짜리만).
        bool Auto(string t) =>
            !t.Contains('\n')
            && ((autoStarts ?? []).Any(p => t.StartsWith(p, StringComparison.Ordinal))
                || (autoContains ?? []).Any(p => t.Contains(p, StringComparison.Ordinal)))
            && !(autoExclude ?? []).Any(x => t.Contains(x, StringComparison.Ordinal));
        var autoTexts = explicitGlobal.Select(s => s.Text).Where(Auto);
        var mods = new List<MapModEntry>();
        foreach (var text in englishTexts.Concat(autoTexts).Distinct())
        {
            // 거래소 데이터에 없는 문구(시즌에 바뀐 옵션)는 건너뛴다.
            if (!idsByEnglish.TryGetValue(text, out var ids))
                continue;
            var korean = koreanByEnglish.GetValueOrDefault(text)
                         ?? ids.Select(id => koreanById.GetValueOrDefault(id)).FirstOrDefault(t => t is not null);
            mods.Add(new MapModEntry(text, korean, ids)
            {
                EnglishVariants = Variants(text, ids, korean: false),
                KoreanVariants = korean is null ? [] : Variants(korean, ids, korean: true),
            });
        }

        // 목록 밖 지도 줄: 고른 옵션과 글자가 겹치면 안 되는 줄들. 자동 수집 조건에 맞는 줄도 넣는다.
        var chosenTexts = mods.Select(m => m.English).ToHashSet();
        var otherEnglish = new List<string>();
        var otherKorean = new List<string>();
        foreach (var s in explicitGlobal)
        {
            if (chosenTexts.Contains(s.Text))
                continue;
            bool mapLike = MapLikeStarts.Concat(autoStarts ?? []).Any(p => s.Text.StartsWith(p, StringComparison.Ordinal))
                           || (autoContains ?? []).Any(p => s.Text.Contains(p, StringComparison.Ordinal));
            if (!mapLike)
                continue;
            otherEnglish.Add(s.Text);
            otherEnglish.AddRange(Variants(s.Text, [s.Id], korean: false));
            if (koreanByEnglish.GetValueOrDefault(s.Text) is { } k)
            {
                otherKorean.Add(k);
                otherKorean.AddRange(Variants(k, [s.Id], korean: true));
            }
        }
        foreach (var line in otherLines ?? [])
            (IsKorean(line) ? otherKorean : otherEnglish).Add(line);
        foreach (var h in headers ?? [])
        {
            if (!string.IsNullOrEmpty(h.En)) otherEnglish.Add(h.En);
            if (!string.IsNullOrEmpty(h.Ko)) otherKorean.Add(h.Ko);
        }

        return new MapModCatalog(mods, otherEnglish.Distinct().ToList(), otherKorean.Distinct().ToList());
    }

    private static bool IsKorean(string text) => text.Any(c => c is >= '\uAC00' and <= '\uD7A3');

    /// <summary>
    /// 플레이어에게 불리한 옵션은 값이 음수라 아이템에 반대말로 나온다:
    /// "Players have #% more Accuracy Rating" → "Players have 25% less Accuracy Rating". 해당 없으면 null.
    /// </summary>
    private static string? Opposite(string text)
    {
        if (!text.StartsWith("Player", StringComparison.Ordinal) && !text.StartsWith("플레이어", StringComparison.Ordinal))
            return null;
        foreach (var (from, to) in new[] { ("#% more ", "#% less "), ("#% increased ", "#% reduced "), ("#% 증폭", "#% 감폭"), ("#% 증가", "#% 감소") })
            if (text.Contains(from, StringComparison.Ordinal))
                return text.Replace(from, to, StringComparison.Ordinal);
        return null;
    }
}
