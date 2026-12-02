using System.Globalization;
using System.Text.Json;

namespace PoETradeSearch.Core.Trade;

/// <summary>poe.ninja에서 받은 아이템 하나의 최근 화폐 거래소(파우스트) 시세, 카오스 기준.</summary>
public sealed record ExchangePrice(string Id, double ChaosValue, double? Change7Days);

/// <summary>
/// poe.ninja가 GGG의 시간 단위 거래 기록으로 만든 화폐 거래소(파우스트) 시세. 파우스트 주문은
/// 거래소 사이트에 나오지 않아서 이 비율을 볼 방법은 이것뿐이다. 아이템 id는 거래소의
/// static id("divine", "accelerating-catalyst")와 같아서 <see cref="CurrencyCatalog.FindByName"/>로 이어진다.
/// 주소는 poe.ninja 사이트 자체의 (문서 없는) API다.
/// </summary>
public sealed class ExchangePrices
{
    /// <summary>
    /// poe.ninja 거래소 분류. id만으로는 분류를 알 수 없어서 모두 받는다.
    /// 기폭제와 수확 생기 결정은 Currency, 군단 상징·파편은 Fragment, 실낱(3.30)은 Thread에 있다.
    /// </summary>
    public static readonly string[] Types =
    [
        "Currency", "Fragment", "Essence", "Fossil", "Resonator", "Oil", "DeliriumOrb", "Omen", "Tattoo",
        "DivinationCard", "AllflameEmber", "Artifact", "Runegraft", "Thread",
    ];

    public static string OverviewUrl(string league, string type) =>
        $"https://poe.ninja/poe1/api/economy/exchange/current/overview?league={Uri.EscapeDataString(league)}&type={type}";

    private readonly Dictionary<string, ExchangePrice> _byId;

    private ExchangePrices(Dictionary<string, ExchangePrice> byId, double? divineChaos)
    {
        _byId = byId;
        DivineChaos = divineChaos;
    }

    public static ExchangePrices Empty { get; } = new([], null);

    /// <summary>디바인 오브 1개가 몇 카오스인지(알 때).</summary>
    public double? DivineChaos { get; }

    public int Count => _byId.Count;

    public ExchangePrice? Find(string? id) => id is not null && _byId.TryGetValue(id, out var p) ? p : null;

    /// <summary>여러 분류의 overview 응답을 합친다.</summary>
    public static ExchangePrices Parse(IEnumerable<string> overviewJsons)
    {
        var byId = new Dictionary<string, ExchangePrice>(StringComparer.OrdinalIgnoreCase);
        double? divineChaos = null;
        foreach (var json in overviewJsons)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            // core.rates.divine = 1카오스당 디바인
            if (divineChaos is null && root.TryGetProperty("core", out var core)
                && core.TryGetProperty("rates", out var rates) && rates.TryGetProperty("divine", out var d)
                && d.ValueKind == JsonValueKind.Number && d.GetDouble() > 0)
                divineChaos = 1 / d.GetDouble();

            if (!root.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var line in lines.EnumerateArray())
            {
                if (!line.TryGetProperty("id", out var idProp) || idProp.GetString() is not { } id
                    || !line.TryGetProperty("primaryValue", out var v) || v.ValueKind != JsonValueKind.Number)
                    continue;
                double? change = line.TryGetProperty("sparkline", out var s) && s.ValueKind == JsonValueKind.Object
                                 && s.TryGetProperty("totalChange", out var c) && c.ValueKind == JsonValueKind.Number
                    ? c.GetDouble()
                    : null;
                byId.TryAdd(id, new ExchangePrice(id, v.GetDouble(), change));
            }
        }
        return new ExchangePrices(byId, divineChaos);
    }

    /// <summary>거래소 가격("199 chaos", "1.5 divine", "970 alt")을 파우스트 비율로 환산한 카오스. 모르면 null.</summary>
    public double? ChaosValueOf(double? amount, string? currency)
    {
        if (amount is not { } a || currency is null)
            return null;
        if (currency.Equals("chaos", StringComparison.OrdinalIgnoreCase))
            return a;
        if (Find(currency) is { ChaosValue: > 0 } p)
            return a * p.ChaosValue;
        return currency.Equals("divine", StringComparison.OrdinalIgnoreCase) && DivineChaos is { } div ? a * div : null;
    }

    /// <summary>
    /// 거래소 결과를 파우스트 비율로 환산한 값으로 싼 순서대로 다시 정렬한다. 거래소는 자체 비율로
    /// 화폐를 환산하므로 "199 chaos" 매물이 더 싼 디바인 매물보다 위에 올 수 있다. 값을 모르는
    /// 결과(낯선 화폐, 가격 없음)는 제자리에 두고 나머지를 그 사이 자리에 정렬해 넣는다.
    /// 안정 정렬이라 값이 같으면 거래소 순서를 지킨다.
    /// </summary>
    public static List<T> SortByValue<T>(IReadOnlyList<T> items, Func<T, double?> value)
    {
        var known = items.Select((item, i) => (item, i, v: value(item))).Where(x => x.v is not null).ToList();
        var sorted = known.OrderBy(x => x.v!.Value).ThenBy(x => x.i).Select(x => x.item).ToList();
        var result = items.ToList();
        for (int k = 0; k < known.Count; k++)
            result[known[k].i] = sorted[k];
        return result;
    }

    /// <summary>"약 3.2 디바인 (548 카오스) · 7일 +12%" 같은 짧은 설명. 카오스 자신이거나 시세가 없으면 null.</summary>
    public string? Describe(string? id) =>
        DescribeValue(id) is not { } value ? null
        : Change7DaysText(id) is { } change ? $"{value} · 7일 {change}"
        : value;

    /// <summary>가격만: "약 3.2 디바인 (548 카오스)", "약 12 카오스", "1 카오스에 약 8개".</summary>
    public string? DescribeValue(string? id)
    {
        if (Find(id) is not { } p || p.ChaosValue <= 0 || p.Id.Equals("chaos", StringComparison.OrdinalIgnoreCase))
            return null;

        var c = p.ChaosValue;
        if (DivineChaos is { } div && c >= div * 0.8 && !p.Id.Equals("divine", StringComparison.OrdinalIgnoreCase))
            return $"약 {Num(c / div)} 디바인 ({c.ToString("N0", CultureInfo.InvariantCulture)} 카오스)";
        if (c >= 1)
            return $"약 {Num(c)} 카오스";
        return $"1 카오스에 약 {Num(1 / c)}개";
    }

    /// <summary>최근 7일 변화 "+12%" / "-3%". 모르거나 (거의) 그대로면 null.</summary>
    public string? Change7DaysText(string? id) =>
        Find(id)?.Change7Days is { } ch && Math.Abs(ch) >= 0.5
            ? $"{(ch > 0 ? "+" : "")}{ch.ToString("0", CultureInfo.InvariantCulture)}%"
            : null;

    // 작은 수는 유효 숫자 두 자리쯤, 큰 수는 소수점 없이.
    private static string Num(double v) => v.ToString(v >= 100 ? "N0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
}
