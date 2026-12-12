using System.Text.Json;

namespace PoETradeSearch.Core.Trade;

public sealed record CurrencyInfo(string Id, string Name, string? ImageUrl);

/// <summary>https://www.pathofexile.com/api/trade/data/static 의 화폐 이름과 아이콘.</summary>
public sealed class CurrencyCatalog
{
    public const string StaticDataUrl = "https://www.pathofexile.com/api/trade/data/static";
    private const string ImageHost = "https://web.poecdn.com";

    private readonly Dictionary<string, CurrencyInfo> _byId;
    private readonly Dictionary<string, CurrencyInfo> _byName;

    public static CurrencyCatalog Empty { get; } = new([]);

    private CurrencyCatalog(Dictionary<string, CurrencyInfo> byId)
    {
        _byId = byId;
        _byName = new Dictionary<string, CurrencyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in byId.Values)
            _byName.TryAdd(c.Name, c);
    }

    /// <summary>모든 항목(서버끼리 같은 id의 이름을 짝지을 때 쓴다).</summary>
    public IEnumerable<CurrencyInfo> All => _byId.Values;

    public CurrencyInfo? Find(string? id) => id is not null && _byId.TryGetValue(id, out var c) ? c : null;

    /// <summary>이름(서버 언어)이 정확히 이것인 항목. 예: "카오스 오브" → chaos.</summary>
    public CurrencyInfo? FindByName(string? name) =>
        name is not null && _byName.TryGetValue(name.Trim(), out var c) ? c : null;

    public static CurrencyCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<string, CurrencyInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (!group.TryGetProperty("entries", out var entries))
                continue;
            foreach (var e in entries.EnumerateArray())
            {
                if (!e.TryGetProperty("id", out var idProp) || idProp.GetString() is not { } id)
                    continue;
                var name = e.TryGetProperty("text", out var t) ? t.GetString() ?? id : id;
                string? image = e.TryGetProperty("image", out var img) && img.GetString() is { } path
                    ? (path.StartsWith("http", StringComparison.Ordinal) ? path : ImageHost + path)
                    : null;
                // 가격은 "Currency" 묶음의 id를 쓴다. id가 겹치면 처음 것을 남긴다.
                byId.TryAdd(id, new CurrencyInfo(id, name, image));
            }
        }
        return new CurrencyCatalog(byId);
    }
}
