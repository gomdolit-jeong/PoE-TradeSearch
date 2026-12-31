using System.Reflection;
using System.Text.Json;

namespace PoETradeSearch.Core.Data;

/// <summary>PoE2 룬형태 조합에 쓰이는 룬 하나.</summary>
public sealed record RuneshapeRune(string Id, string Name, bool Rare)
{
    /// <summary>버튼에 넣는 짧은 이름("화염 룬" → "화염", "천공의 룬" → "천공").</summary>
    public string ShortName => Name.EndsWith(" 룬", StringComparison.Ordinal)
        ? Name[..^2].TrimEnd('의')
        : Name;
}

/// <summary>PoE2 룬형태 조합식 하나(필요한 룬 순서와 보상).</summary>
public sealed record RuneshapeRecipe(
    string Reward,
    string Category,
    IReadOnlyList<string> Runes,
    string Level,
    string LookupName,
    int Quantity)
{
    /// <summary>
    /// 베리시움 유적에서 고를 수 있는 조합인지 본다. 룬 개수는 슬롯 수 이하여야 하고,
    /// 유적에 이미 새겨진 룬이 조합의 같은 자리에 있어야 한다.
    /// </summary>
    /// <param name="slotCount">유적의 슬롯 수. 0이면 따지지 않는다.</param>
    /// <param name="inscribedRune">새겨진 룬 id. null이면 따지지 않는다.</param>
    /// <param name="position">새겨진 룬의 자리(왼쪽부터 1). 0이면 어느 자리든 맞는 것으로 본다.</param>
    public bool FitsRemnant(int slotCount, string? inscribedRune, int position)
    {
        if (slotCount > 0 && Runes.Count > slotCount)
            return false;
        if (inscribedRune is null)
            return true;
        return position > 0
            ? position <= Runes.Count && Runes[position - 1] == inscribedRune
            : Runes.Contains(inscribedRune);
    }
}

/// <summary>
/// PoE2 룬형태 조합(Runeshape Combinations) 내장 목록.
/// tools/build-runeshapes.py로 Data/runeshapes.json을 갱신한다.
/// </summary>
public sealed class RuneshapeCatalog
{
    private const string ResourceName = "PoETradeSearch.Core.Data.runeshapes.json";

    private static readonly Lazy<RuneshapeCatalog> BuiltInLazy = new(LoadBuiltIn);

    public static RuneshapeCatalog BuiltIn => BuiltInLazy.Value;

    public static readonly string[] Categories = ["전체", "화폐", "합금", "룬·핵", "고유", "젬", "기타"];

    public RuneshapeCatalog(IReadOnlyList<RuneshapeRune> runes, IReadOnlyList<RuneshapeRecipe> recipes)
    {
        Runes = runes;
        Recipes = recipes;
        RuneById = runes.ToDictionary(r => r.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<RuneshapeRune> Runes { get; }
    public IReadOnlyList<RuneshapeRecipe> Recipes { get; }
    public IReadOnlyDictionary<string, RuneshapeRune> RuneById { get; }

    /// <summary>
    /// 검색어, 분류, 선택한 룬으로 조합식을 거른다.
    /// <paramref name="onlyCraftable"/>가 false면 선택한 룬을 모두 포함하는 조합을,
    /// true면 선택한 룬들만으로 만들 수 있는 조합을 돌려준다.
    /// </summary>
    public IReadOnlyList<RuneshapeRecipe> Filter(string? query, string? category,
                                                 IReadOnlySet<string> selectedRunes, bool onlyCraftable)
    {
        var q = query?.Trim() ?? "";
        bool filterCategory = !string.IsNullOrEmpty(category) && category != "전체";

        var result = new List<RuneshapeRecipe>();
        foreach (var rec in Recipes)
        {
            if (filterCategory && rec.Category != category)
                continue;

            if (selectedRunes.Count > 0)
            {
                if (onlyCraftable)
                {
                    if (!rec.Runes.All(selectedRunes.Contains))
                        continue;
                }
                else
                {
                    if (!selectedRunes.All(id => rec.Runes.Contains(id)))
                        continue;
                }
            }

            if (q.Length > 0 && !MatchesQuery(rec, q))
                continue;

            result.Add(rec);
        }
        return result;
    }

    private bool MatchesQuery(RuneshapeRecipe rec, string query)
    {
        if (rec.Reward.Contains(query, StringComparison.OrdinalIgnoreCase)
            || rec.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
            || rec.Level.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var id in rec.Runes)
            if (RuneById.TryGetValue(id, out var rune)
                && rune.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static RuneshapeCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var runes = new List<RuneshapeRune>();
        foreach (var r in root.GetProperty("runes").EnumerateArray())
        {
            runes.Add(new RuneshapeRune(
                r.GetProperty("id").GetString()!,
                r.GetProperty("name").GetString()!,
                r.TryGetProperty("rare", out var rare) && rare.GetBoolean()));
        }

        var recipes = new List<RuneshapeRecipe>();
        foreach (var rec in root.GetProperty("recipes").EnumerateArray())
        {
            var reward = rec.GetProperty("reward").GetString()!;
            var category = rec.GetProperty("category").GetString() ?? "기타";
            var level = rec.TryGetProperty("level", out var lv) ? lv.GetString() ?? "" : "";
            var lookup = rec.TryGetProperty("itemName", out var itemName) ? itemName.GetString() ?? reward : reward;
            var qty = rec.TryGetProperty("quantity", out var q) && q.ValueKind == JsonValueKind.Number ? q.GetInt32() : 1;
            var ids = rec.GetProperty("runes").EnumerateArray().Select(e => e.GetString()!).ToList();
            recipes.Add(new RuneshapeRecipe(reward, category, ids, level, lookup, qty));
        }

        return new RuneshapeCatalog(runes, recipes);
    }

    private static RuneshapeCatalog LoadBuiltIn()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"내장 리소스 {ResourceName} 이 없습니다.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
