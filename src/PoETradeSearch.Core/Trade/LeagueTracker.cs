namespace PoETradeSearch.Core.Trade;

/// <summary>
/// 거래소 리그 목록에 새 리그(새 시즌)가 생겼는지 알아낸다. 새 시즌에는 옵션 문구와 아이템 이름이 크게
/// 바뀌므로, 앱은 이것을 보고 하루짜리 데이터 캐시를 바로 다시 받고 새 리그를 선택한다.
/// </summary>
public static class LeagueTracker
{
    /// <summary>
    /// 기록이 없을 때(처음 실행) 이미 본 것으로 치는 상설 리그. 이 밖의 리그(지금 시즌)는 처음 실행에서도
    /// 새 리그로 본다. 그래야 시즌 시작 날 처음 이 기능이 든 버전을 켜도 옛 캐시를 버리고 새 리그를 고른다.
    /// </summary>
    private static readonly string[] PermanentLeagues = ["Standard", "Hardcore", "Ruthless", "Hardcore Ruthless"];

    /// <summary>지난번에 본 리그(<paramref name="known"/>, 없으면 null)에 없던 리그 id를 목록 순서대로.</summary>
    public static IReadOnlyList<string> FindNew(IEnumerable<string> current, IReadOnlyCollection<string>? known)
    {
        var seen = new HashSet<string>(known ?? PermanentLeagues, StringComparer.Ordinal);
        return current.Distinct().Where(id => !seen.Contains(id)).ToList();
    }

    /// <summary>
    /// 새 리그 가운데 자동으로 고를 리그: 하드코어·무자비가 아닌 첫 리그. 거래소는 지금 시즌을 먼저 준다.
    /// 그런 리그가 없으면(하드코어만 새로 생김) null: 사용자가 고른 리그를 그대로 둔다.
    /// </summary>
    public static string? PickNewLeague(IReadOnlyList<string> newIds) =>
        newIds.FirstOrDefault(id => !IsHardcoreOrRuthless(id));

    private static bool IsHardcoreOrRuthless(string id) =>
        id.StartsWith("HC ", StringComparison.Ordinal)
        || id.Contains("Hardcore", StringComparison.OrdinalIgnoreCase)
        || id.Contains("Ruthless", StringComparison.OrdinalIgnoreCase);
}
