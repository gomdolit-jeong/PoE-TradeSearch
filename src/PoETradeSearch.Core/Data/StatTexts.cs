using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoETradeSearch.Core.Data;

/// <summary>
/// 거래소 옵션 목록의 글자와 다르게 쓰이는 아이템 옵션 글자 하나.
/// 예: 아이템은 "명중 시 적 실명 유발", 거래소는 "명중 시 #%의 확률로 적 실명 유발"(값 100).
/// </summary>
/// <param name="Text">아이템 글자. "#"는 수치 자리이고, 여러 줄 옵션은 줄바꿈으로 잇는다.</param>
/// <param name="Stat">묶음 이름을 뺀 거래소 stat 번호("stat_3423006863").</param>
/// <param name="Value">글자에 수치가 없을 때 검색에 쓰는 값. 없으면 "있음"으로 찾는다.</param>
/// <param name="Negate">거래소 값의 부호가 아이템 글자와 반대다("상실 5" → "획득 -5").</param>
/// <param name="PresenceOnly">거래소 글자와 수치 자리 수가 달라 값을 쓸 수 없다. "있음"으로만 찾는다.</param>
public sealed record StatText(
    [property: JsonPropertyName("t")] string Text,
    [property: JsonPropertyName("s")] string Stat,
    [property: JsonPropertyName("v")] double? Value = null,
    [property: JsonPropertyName("n")] bool Negate = false,
    [property: JsonPropertyName("p")] bool PresenceOnly = false);

/// <summary>
/// 내장 stat-texts.json(tools/build-stat-texts.py가 만든다)과 game-data.json의 statTextAliases를 합친 목록.
/// </summary>
public static class StatTexts
{
    private static readonly Lazy<IReadOnlyList<StatText>> Embedded = new(Load);

    public static IEnumerable<StatText> All =>
        GameData.Current.StatTextAliases.Select(a => new StatText(a.Key, a.Value)).Concat(Embedded.Value);

    private static IReadOnlyList<StatText> Load()
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("PoETradeSearch.Core.Data.stat-texts.json")
            ?? throw new InvalidOperationException("stat-texts.json 리소스가 없습니다.");
        return JsonSerializer.Deserialize<TextsFile>(stream)!.Texts;
    }

    private sealed class TextsFile
    {
        [JsonPropertyName("texts")] public List<StatText> Texts { get; set; } = [];
    }
}
