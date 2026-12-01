using System.Globalization;
using System.Text.Json;

namespace PoETradeSearch.Core.Trade;

/// <summary>One item's recent Currency Exchange (Faustus) price from poe.ninja, in chaos.</summary>
public sealed record ExchangePrice(string Id, double ChaosValue, double? Change7Days);

/// <summary>
/// Currency Exchange (Faustus) prices that poe.ninja builds from GGG's hourly exchange history. Faustus orders
/// are not on the trade site, so this is the only way to see those ratios. Item ids are the trade site's
/// static ids ("divine", "accelerating-catalyst"), so <see cref="CurrencyCatalog.FindByName"/> leads here.
/// The endpoint is poe.ninja's own (undocumented) site API.
/// </summary>
public sealed class ExchangePrices
{
    /// <summary>poe.ninja exchange categories. Every one is fetched because an id doesn't tell its category.</summary>
    public static readonly string[] Types =
    [
        "Currency", "Fragment", "Essence", "Fossil", "Resonator", "Oil", "DeliriumOrb", "Omen", "Tattoo",
        "DivinationCard", "AllflameEmber", "Artifact", "Runegraft",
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

    /// <summary>How many chaos one Divine Orb is worth, if known.</summary>
    public double? DivineChaos { get; }

    public int Count => _byId.Count;

    public ExchangePrice? Find(string? id) => id is not null && _byId.TryGetValue(id, out var p) ? p : null;

    /// <summary>Combines the overview responses of several categories.</summary>
    public static ExchangePrices Parse(IEnumerable<string> overviewJsons)
    {
        var byId = new Dictionary<string, ExchangePrice>(StringComparer.OrdinalIgnoreCase);
        double? divineChaos = null;
        foreach (var json in overviewJsons)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            // core.rates.divine = divines per chaos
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

    /// <summary>A trade price ("199 chaos", "1.5 divine", "970 alt") in chaos at Faustus rates; null if unknown.</summary>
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
    /// Re-sorts trade results by their value at Faustus rates, cheapest first. The trade site converts
    /// currencies at its own rate, so a "199 chaos" listing can sit above cheaper divine ones. Results whose
    /// value is unknown (odd currency, no price) keep their position; the others are sorted into the rest.
    /// The sort is stable, so equal values keep the trade site's order.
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

    /// <summary>Short Korean text such as "약 3.2 디바인 (548 카오스) · 7일 +12%"; null for chaos itself or no price.</summary>
    public string? Describe(string? id) =>
        DescribeValue(id) is not { } value ? null
        : Change7DaysText(id) is { } change ? $"{value} · 7일 {change}"
        : value;

    /// <summary>The price alone: "약 3.2 디바인 (548 카오스)", "약 12 카오스" or "1 카오스에 약 8개".</summary>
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

    /// <summary>"+12%" / "-3%" over the last 7 days; null when unknown or (almost) unchanged.</summary>
    public string? Change7DaysText(string? id) =>
        Find(id)?.Change7Days is { } ch && Math.Abs(ch) >= 0.5
            ? $"{(ch > 0 ? "+" : "")}{ch.ToString("0", CultureInfo.InvariantCulture)}%"
            : null;

    // 2 significant-ish digits for small numbers, none for large ones.
    private static string Num(double v) => v.ToString(v >= 100 ? "N0" : v >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);
}
