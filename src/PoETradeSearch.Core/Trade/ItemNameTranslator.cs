using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// 카카오 아이템 이름(한글)을 글로벌 거래소 이름(영문)으로 바꾼다. 카카오가 안 될 때 한글 아이템을 글로벌에서
/// 검색하는 데 쓴다. 옵션은 두 서버가 같은 stat ID를 쓰므로 바꿀 필요가 없고, 이름("name")과 베이스("type")만 바꾼다.
///
/// 두 서버의 /data/items는 같은 순서지만 카카오에 없는 항목이 글로벌에 몇 개 끼어 있다. 그래서
/// 1) 항목 모양(고유 여부, 구분자, 표시)이 같은 것끼리 최소 편집으로 맞대고, 어느 최적 정렬에서나 같은 짝만 확정한다.
/// 2) 확정된 고유 아이템의 베이스 짝(한글 베이스 → 영문 베이스)과 화폐 id 짝으로 남은 후보를 거르고,
///    순서가 뒤바뀌지 않는다는 점(앞뒤 확정 짝 사이)으로 후보를 좁히기를 더 줄지 않을 때까지 되풀이한다.
/// 끝까지 짝을 못 정한 항목은 번역하지 않는다(틀린 이름으로 검색하지 않도록).
/// </summary>
public sealed class ItemNameTranslator
{
    // 한글 베이스(type) → 영문. 같은 한글이 서로 다른 영문으로 짝지어지면 null(믿을 수 없음).
    private readonly Dictionary<string, string?> _types;
    // 앞뒤 공백을 다듬은 한글 고유 이름 → 거래소에 적힌 영문 이름.
    private readonly Dictionary<string, string?> _names;

    public static ItemNameTranslator Empty { get; } = new(new(), new());

    private ItemNameTranslator(Dictionary<string, string?> types, Dictionary<string, string?> names)
    {
        _types = types;
        _names = names;
    }

    public int Count => _types.Count + _names.Count;

    /// <summary>한글 베이스 이름의 영문 이름. 모르면 null.</summary>
    public string? Type(string? korean) =>
        korean is not null && _types.TryGetValue(korean.Trim(), out var english) ? english : null;

    /// <summary>한글 고유 아이템 이름의 영문 이름. 모르면 null.</summary>
    public string? UniqueName(string? korean) =>
        korean is not null && _names.TryGetValue(korean.Trim(), out var english) ? english : null;

    /// <summary>
    /// 두 서버의 스킬 부여 옵션(같은 stat ID)에서 스킬 이름 짝을 뽑는다. 젬 묶음에는 고유 아이템이 없어
    /// 베이스 짝을 얻을 수 없으므로 이것을 기준점으로 쓴다.
    /// "Grants Skill: Level # Lightning Bolt" ↔ "스킬 부여: #레벨 낙뢰" → (낙뢰, Lightning Bolt).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> GrantedSkillAnchors(
        IEnumerable<StatDefinition> kakaoStats, IEnumerable<StatDefinition> globalStats)
    {
        const string englishPrefix = "Grants Skill: Level # ", koreanPrefix = "스킬 부여: #레벨 ";
        var english = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in globalStats)
            if (s.Text.StartsWith(englishPrefix, StringComparison.Ordinal))
                english.TryAdd(s.Id, s.Text[englishPrefix.Length..].Trim());
        foreach (var s in kakaoStats)
            if (s.Text.StartsWith(koreanPrefix, StringComparison.Ordinal) && english.TryGetValue(s.Id, out var e))
                yield return KeyValuePair.Create(s.Text[koreanPrefix.Length..].Trim(), e);
    }

    /// <param name="kakaoItemsJson">카카오 /data/items 응답.</param>
    /// <param name="globalItemsJson">같은 게임의 글로벌 /data/items 응답.</param>
    /// <param name="anchors">미리 아는 짝(한글 → 영문). 예: 두 서버 /data/static의 같은 id 화폐 이름.</param>
    public static ItemNameTranslator Build(string kakaoItemsJson, string globalItemsJson,
                                           IEnumerable<KeyValuePair<string, string>>? anchors = null)
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, e) in anchors ?? [])
            known.TryAdd(k.Trim(), e);

        var kakao = ReadGroups(kakaoItemsJson);
        var global = ReadGroups(globalItemsJson);
        var types = new Dictionary<string, string?>(StringComparer.Ordinal);
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (id, k) in kakao)
        {
            if (!global.TryGetValue(id, out var g))
                continue;
            foreach (var (i, j) in Align(k, g, known))
            {
                Add(types, k[i].Type, g[j].Type);
                if (k[i].Name is { } kn && g[j].Name is { } gn)
                    Add(names, kn, gn);
            }
        }
        return new ItemNameTranslator(types, names);
    }

    private static void Add(Dictionary<string, string?> map, string korean, string english)
    {
        var key = korean.Trim();
        if (map.TryGetValue(key, out var old))
        {
            if (old != english)
                map[key] = null; // 같은 한글이 여러 영문에 짝지어졌다: 쓰지 않는다
        }
        else
            map[key] = english;
    }

    private sealed record Entry(string Type, string? Name, string Shape);

    private static Dictionary<string, List<Entry>> ReadGroups(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var groups = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (group.GetProperty("id").GetString() is not { } id || !group.TryGetProperty("entries", out var entries))
                continue;
            var list = new List<Entry>();
            foreach (var e in entries.EnumerateArray())
            {
                var type = e.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                string? name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
                // 모양: 고유 여부, 구분자, 표시. 언어와 상관없이 두 서버에서 같아야 짝이 될 수 있다.
                var disc = e.TryGetProperty("disc", out var d) ? d.GetString() : null;
                var flags = e.TryGetProperty("flags", out var f) ? f.GetRawText() : null;
                list.Add(new Entry(type, name, $"{name is not null}|{disc}|{flags}|{NumberSuffix(type)}"));
            }
            groups[id] = list;
        }
        return groups;
    }

    // 이름 끝의 로마 숫자·숫자("보조 젬 II" ↔ "Support II")는 언어와 상관없이 같으므로 모양에 넣는다.
    // PoE2 보조 젬처럼 고유 아이템이 없는 묶음에서 짝을 정하는 실마리가 된다.
    private static string NumberSuffix(string type)
    {
        int space = type.LastIndexOf(' ');
        var last = space < 0 ? "" : type[(space + 1)..];
        return last.Length > 0 && (last.All(char.IsAsciiDigit) || last.All(c => c is 'I' or 'V' or 'X')) ? last : "";
    }

    /// <summary>카카오 목록 k와 글로벌 목록 g에서 확실한 짝(k 번호, g 번호)만 돌려준다.</summary>
    private static IEnumerable<(int, int)> Align(List<Entry> k, List<Entry> g, Dictionary<string, string> anchors)
    {
        int n = k.Count, m = g.Count;
        // 모양이 모두 같으면 순서대로 짝이다.
        if (n == m && Enumerable.Range(0, n).All(i => k[i].Shape == g[i].Shape))
        {
            for (int i = 0; i < n; i++)
                yield return (i, i);
            yield break;
        }

        var candidates = Candidates(k, g);
        Narrow(k, g, candidates, anchors);
        for (int i = 0; i < n; i++)
            if (candidates[i].Count == 1)
                yield return (i, candidates[i][0]);
    }

    /// <summary>
    /// 모양이 같은 것끼리만 짝짓고 나머지는 빼는(비용 1) 최소 편집 정렬에서, i번이 짝지어질 수 있는 모든 j.
    /// 앞쪽·뒤쪽 비용표를 만들어 f[i][j] + b[i+1][j+1]이 최소인 칸만 고른다.
    /// </summary>
    private static List<int>[] Candidates(List<Entry> k, List<Entry> g)
    {
        int n = k.Count, m = g.Count, w = m + 1;
        var f = new int[(n + 1) * w];
        var b = new int[(n + 1) * w];
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= m; j++)
            {
                if (i == 0 || j == 0) { f[i * w + j] = i + j; continue; }
                int v = Math.Min(f[(i - 1) * w + j], f[i * w + j - 1]) + 1;
                if (k[i - 1].Shape == g[j - 1].Shape)
                    v = Math.Min(v, f[(i - 1) * w + j - 1]);
                f[i * w + j] = v;
            }
        for (int i = n; i >= 0; i--)
            for (int j = m; j >= 0; j--)
            {
                if (i == n || j == m) { b[i * w + j] = (n - i) + (m - j); continue; }
                int v = Math.Min(b[(i + 1) * w + j], b[i * w + j + 1]) + 1;
                if (k[i].Shape == g[j].Shape)
                    v = Math.Min(v, b[(i + 1) * w + j + 1]);
                b[i * w + j] = v;
            }

        int best = f[n * w + m];
        var result = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            result[i] = [];
            for (int j = 0; j < m; j++)
                if (k[i].Shape == g[j].Shape && f[i * w + j] + b[(i + 1) * w + j + 1] == best)
                    result[i].Add(j);
        }
        return result;
    }

    /// <summary>베이스 짝과 순서로 후보를 더 줄지 않을 때까지 거른다.</summary>
    private static void Narrow(List<Entry> k, List<Entry> g, List<int>[] candidates, Dictionary<string, string> anchors)
    {
        int n = k.Count;
        for (bool changed = true; changed;)
        {
            changed = false;

            // 확정된 짝에서 한글 베이스 → 영문 베이스(고유 아이템의 베이스도 여기서 나온다).
            var pairs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var (kk, e) in anchors)
                pairs[kk] = [e];
            for (int i = 0; i < n; i++)
                if (candidates[i].Count == 1)
                {
                    var key = k[i].Type.Trim();
                    if (!pairs.TryGetValue(key, out var set))
                        pairs[key] = set = [];
                    set.Add(g[candidates[i][0]].Type);
                }

            for (int i = 0; i < n; i++)
            {
                if (candidates[i].Count < 2 || !pairs.TryGetValue(k[i].Type.Trim(), out var english) || english.Count != 1)
                    continue;
                changed |= Keep(candidates, i, j => english.Contains(g[j].Type));
            }

            // 순서: 앞의 확정 짝보다 뒤, 뒤의 확정 짝보다 앞이어야 한다.
            int last = -1;
            for (int i = 0; i < n; i++)
            {
                if (candidates[i].Count == 1) last = candidates[i][0];
                else changed |= Keep(candidates, i, j => j > last);
            }
            int next = int.MaxValue;
            for (int i = n - 1; i >= 0; i--)
            {
                if (candidates[i].Count == 1) next = candidates[i][0];
                else changed |= Keep(candidates, i, j => j < next);
            }
        }
    }

    // 조건에 맞는 후보만 남긴다. 하나도 안 남으면 그대로 둔다(모순이면 확정하지 않는다).
    private static bool Keep(List<int>[] candidates, int i, Func<int, bool> keep)
    {
        var kept = candidates[i].Where(keep).ToList();
        if (kept.Count == 0 || kept.Count == candidates[i].Count)
            return false;
        candidates[i] = kept;
        return true;
    }

    /// <summary>
    /// 검색 요청 본문의 한글 이름을 영문으로 바꾼다(query.name, query.type, 지도 완료 보상).
    /// 바꾸지 못한 베이스(분류 조건이 있을 때)와 보상 조건은 빼고 그 이름을 돌려준다.
    /// 고유 아이템 이름이나 분류 없는 검색의 베이스를 모르면 검색할 수 없으므로 예외.
    /// </summary>
    public IReadOnlyList<string> TranslateQuery(JsonObject body)
    {
        var missing = new List<string>();
        if (body["query"] is not JsonObject query)
            return missing;

        if (query["name"]?.GetValue<string>() is { } name)
            query["name"] = UniqueName(name)
                ?? throw new InvalidOperationException($"'{name.Trim()}'의 글로벌 거래소 이름을 찾지 못해 글로벌에서 검색할 수 없습니다.");

        switch (query["type"])
        {
            case JsonValue v when v.GetValue<string>() is { } type:
                if (Type(type) is { } englishType) query["type"] = englishType;
                else if (query["filters"]?["type_filters"]?["filters"]?["category"] is null)
                    // 분류 조건이 없는 검색(젬, 화폐, 카드...)은 베이스를 빼면 아무 아이템이나 나온다.
                    throw new InvalidOperationException($"'{type}'의 글로벌 거래소 이름을 찾지 못해 글로벌에서 검색할 수 없습니다.");
                else { query.Remove("type"); missing.Add(type); }
                break;
            case JsonObject transfigured when transfigured["option"]?.GetValue<string>() is { } option:
                if (Type(option) is { } englishGem) transfigured["option"] = englishGem;
                else throw new InvalidOperationException($"'{option}'의 글로벌 거래소 이름을 찾지 못해 글로벌에서 검색할 수 없습니다.");
                break;
        }

        if (query["filters"]?["map_filters"]?["filters"] is JsonObject mapFilters
            && mapFilters["map_completion_reward"]?["option"]?.GetValue<string>() is { } reward)
        {
            if (UniqueName(reward) is { } englishReward)
                mapFilters["map_completion_reward"]!["option"] = englishReward;
            else
            {
                mapFilters.Remove("map_completion_reward");
                missing.Add(reward);
            }
        }
        return missing;
    }
}

/// <summary>
/// 한글 아이템을 글로벌 거래소에서 검색하는 API: 보내기 전에 요청 본문의 이름을 영문으로 바꾼다.
/// 나머지(가져오기, 웹 주소)는 글로벌 API 그대로.
/// </summary>
public sealed class TranslatingSearchApi(ITradeSearchApi inner, ItemNameTranslator translator) : ITradeSearchApi
{
    public TradeServer Server => inner.Server;

    /// <summary>글로벌에서 검색하는 까닭(검색 창에 알린다). 사용자가 글로벌을 골랐으면 null.</summary>
    public string? Reason { get; init; }

    /// <summary>마지막 검색에서 영문 이름을 몰라 뺀 조건(한글 이름). 없으면 빈 목록.</summary>
    public IReadOnlyList<string> LastMissing { get; private set; } = [];

    public Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
    {
        var copy = (JsonObject)body.DeepClone();
        LastMissing = translator.TranslateQuery(copy);
        return inner.SearchAsync(league, copy, ct);
    }

    public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
        inner.FetchAsync(resultIds, queryId, ct);

    public string WebSearchUrl(string league, string queryId) => inner.WebSearchUrl(league, queryId);
}

/// <summary>
/// 카카오에서 먼저 검색하고, 카카오가 안 되면(연결 실패, 시간 초과, 5xx) 글로벌 검색 API로 바꿔 다시 검색한다.
/// 한 번 바뀌면 그 뒤 가져오기·웹 주소도 글로벌 것을 쓴다(검색 id가 그 서버 것이므로).
/// </summary>
public sealed class FallbackSearchApi(ITradeSearchApi primary, Func<Task<ITradeSearchApi>> fallback, Action? onFallback = null)
    : ITradeSearchApi
{
    private readonly ITradeSearchApi _primary = primary;

    /// <summary>지금 쓰는 API: 처음에는 카카오, 바뀐 뒤에는 글로벌.</summary>
    public ITradeSearchApi Active { get; private set; } = primary;

    public bool FellBack => !ReferenceEquals(Active, _primary);

    public TradeServer Server => Active.Server;

    /// <summary>서버가 안 되는 상황의 오류인지. 요청 제한(429)이나 잘못된 요청(4xx)은 서버 문제가 아니다.</summary>
    public static bool IsServerDown(Exception ex, CancellationToken ct = default) => ex switch
    {
        TradeApiException api => api.StatusCode >= 500,
        TaskCanceledException => !ct.IsCancellationRequested, // HttpClient 시간 초과
        HttpRequestException => true,
        _ => false,
    };

    public async Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
    {
        if (FellBack)
            return await Active.SearchAsync(league, body, ct);
        try
        {
            return await _primary.SearchAsync(league, body, ct);
        }
        catch (Exception ex) when (IsServerDown(ex, ct))
        {
            onFallback?.Invoke();
            Active = await fallback();
            return await Active.SearchAsync(league, body, ct);
        }
    }

    public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
        Active.FetchAsync(resultIds, queryId, ct);

    public string WebSearchUrl(string league, string queryId) => Active.WebSearchUrl(league, queryId);
}
