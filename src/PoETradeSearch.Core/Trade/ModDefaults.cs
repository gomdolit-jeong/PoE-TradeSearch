using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>검색 창을 열 때 어떤 옵션을 어떤 값으로 체크할지.</summary>
public static class ModDefaults
{
    /// <summary>
    /// 아이템이 어떤 변종인지 정하는 숫자 옵션이라 정확한 값으로 검색한다:
    /// 스킬 군 주얼 패시브 개수, 목소리의 홈 / 빈 패시브 개수(game-data.json "variantStats").
    /// </summary>
    private static IReadOnlyList<string> VariantStatNumbers => GameData.Current.VariantStats;

    /// <summary>스킬 군 주얼에 새 특출 패시브와 옵션 티어가 열리는 아이템 레벨 구간.</summary>
    private static IReadOnlyList<int> ClusterItemLevelSteps => GameData.Current.ClusterItemLevelSteps;

    /// <summary>
    /// 스킬 군 주얼은 아이템 레벨이 붙을 수 있는 특출 패시브를 정하므로, 아이템이 속한 구간의
    /// 시작값부터 검색한다: 83 → 75 이상, 84 → 84 이상. 고유 아이템은 필요 없다.
    /// </summary>
    public static int? ClusterItemLevelMin(ParsedItem item)
    {
        if (!IsClusterJewel(item) || item.Rarity == ItemRarity.Unique || item.ItemLevel is not { } ilvl)
            return null;
        foreach (var step in ClusterItemLevelSteps)
            if (ilvl >= step)
                return step;
        return null;
    }

    public static bool IsClusterJewel(ParsedItem item) =>
        item.BaseType is { } b && (b.EndsWith("Cluster Jewel", StringComparison.Ordinal) || b.Contains("군 주얼", StringComparison.Ordinal));

    /// <summary>
    /// 목록 중 하나를 고르는 옵션: 금지된 불꽃/살점 특출, 희망의 실 고리 크기,
    /// 기름 부여, 스킬 군 주얼 종류. 거래소는 선택마다 따로 id를 준다: "explicit.stat_1190333629|4194".
    /// </summary>
    public static bool IsChoiceStat(StatDefinition stat) => stat.Id.Contains('|');

    public static bool IsVariantStat(StatDefinition stat) =>
        IsChoiceStat(stat) || IsTimelessSeed(stat) || VariantStatNumbers.Contains(StatNumber(stat.Id));

    /// <summary>무궁한 주얼의 지도자와 시드: 시드가 반경 안 모든 패시브를 정한다.</summary>
    public static bool IsTimelessSeed(StatDefinition stat) =>
        stat.Id.StartsWith(StatMatcher.TimelessStatPrefix, StringComparison.Ordinal);

    public static bool EnabledByDefault(ParsedItem item, MatchedMod match)
    {
        if (match.Stat is null)
            return false;
        var type = match.Source[0].Type;

        // 용병 소환장은 빌드(종류)로 검색하고, 스킬과 보조 젬은 사용자가 고른 것만 조건에 넣는다.
        if (match.Mercenary is not null)
            return false;

        // 연대기는 3등급 방이 값을 정한다. 열린 3등급 방만 기본으로 켠다.
        if (match.Option is { } option)
            return option == 1 && match.Stat.Id.EndsWith("_3", StringComparison.Ordinal);

        // 스킬 군 주얼 인챈트(패시브 개수, 작은 패시브 종류)가 주얼이 무엇인지 정한다.
        if (type == ModType.Enchant)
            return IsClusterJewel(item) && IsVariantStat(match.Stat);

        // 부여된 젬은 어떤 보조가 붙었는지로 값이 정해진다.
        if (type == ModType.Imbued)
            return true;

        // 결합된 내재 옵션은 무작위이고, 그걸 보고 아이템을 산다.
        if (type == ModType.Implicit && item.Synthesised)
            return true;

        // 내재 옵션이 곧 아이템인 종류(살덩이: "장착 중인 장화로 받는 보너스 #% 증가").
        if (type == ModType.Implicit && GameData.Current.ClassRule(item.ItemClass)?.CheckImplicits == true)
            return true;

        // 흔적 아이템의 흔적 고정 속성은 아이템마다 달라서 그걸 보고 산다.
        if (type == ModType.Implicit && item.Vestigial)
            return true;

        // 바알 오브로 붙은 내재 옵션은 드물고, 무엇이 붙었는지로 값이 정해진다.
        if (type == ModType.Implicit && match.Source.Any(m => m.FromCorruption))
            return true;

        // 고유 아이템은 이름으로 검색한다. 변종을 가르는 옵션만 체크한다:
        // - 선택 옵션과 변종 개수(금지된 특출, 목소리 홈, 희망의 실 고리)
        // - "#"이 없는 고정 글자 옵션. 예: 과대망상의 "추가 패시브 스킬 1개는 순수한 고통".
        //   모든 아이템에 있는 고정 옵션(헤드헌터의 "그 옵션을 얻음")도 체크되지만 모든 매물에
        //   맞으므로 결과를 줄이지 않는다.
        // - 삿된 고유 아이템의 변이된 옵션(상세 복사가 표시할 때)
        if (item.Rarity == ItemRarity.Unique)
            return IsVariantStat(match.Stat) || !match.Stat.Text.Contains('#') || match.Source.Any(m => m.Mutated);

        // PoE2 희귀 경로석은 개별 전투 옵션 대신 옵션 개수(6모드·8모드)로 시세를 본다.
        // 고정 옵션은 유지하고 일반 접두·접미 옵션은 기본으로 끈다.
        if (TradeQueryOptions.IsModCountDefault(item))
            return type == ModType.Implicit;

        // 희귀/마법/일반: 아이템이 굴린 옵션과 베이스 고정 옵션. 고정 옵션은 베이스마다 달라서
        // (톱니바퀴 반지처럼) 분류로 검색할 때 빠지면 엉뚱하게 싼 매물과 비교된다.
        // 제작 옵션은 끈다(사는 사람이 작업대로 붙일 수 있음). PoE2 룬 옵션도 홈에 룬을 박아 바꿀 수 있어서 끈다.
        return type is ModType.Explicit or ModType.Fractured or ModType.Implicit or ModType.Desecrated;
    }

    /// <summary>변종 개수는 정확한 값으로 검색한다("3 이상"이 아니라 홈 3개).</summary>
    public static bool UseExactValue(MatchedMod match) =>
        match.Stat is not null && (IsTimelessSeed(match.Stat) || VariantStatNumbers.Contains(StatNumber(match.Stat.Id)));

    private static string StatNumber(string id)
    {
        var dot = id.IndexOf('.');
        var bar = id.IndexOf('|');
        var start = dot + 1;
        var end = bar >= 0 ? bar : id.Length;
        return id[start..end];
    }
}
