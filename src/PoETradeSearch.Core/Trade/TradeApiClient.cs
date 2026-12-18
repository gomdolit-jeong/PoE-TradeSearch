using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoETradeSearch.Core.Trade;

public sealed record TradeSearchResult(string QueryId, IReadOnlyList<string> ResultIds, int Total);

public sealed record League(string Id, string Text)
{
    public override string ToString() => Text;
}

/// <summary>거래소 사이트(PoE1/PoE2, 글로벌/카카오) 하나의 클라이언트. 서버마다 요청 제한이 따로 있다.</summary>
public sealed class TradeApiClient(HttpClient http, RateLimiter limiter, TradeServer server) : ITradeSearchApi
{
    /// <summary>fetch 주소는 한 번에 결과 ID를 최대 10개까지 받는다.</summary>
    public const int FetchBatchSize = 10;

    public TradeServer Server { get; } = server;

    private string BaseUrl => Server.BaseUrl;

    public string WebSearchUrl(string league, string queryId) => Server.WebSearchUrl(league, queryId);

    public async Task<IReadOnlyList<League>> GetLeaguesAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync(Server.LeaguesUrl, ct);
        response.EnsureSuccessStatusCode();
        EnsureApiResponse(response);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var leagues = new List<League>();
        foreach (var l in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            // 목록에는 콘솔 리그도 있다. 여기서는 PC 리그(PoE2는 "poe2" 렐름)만 검색할 수 있다.
            if (l.TryGetProperty("realm", out var realm) && realm.GetString() != Server.LeagueRealm)
                continue;
            leagues.Add(new League(l.GetProperty("id").GetString()!, l.GetProperty("text").GetString()!));
        }
        return leagues;
    }

    public async Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
    {
        await limiter.WaitAsync("search", ct);
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(Server.SearchUrl(league), content, ct);
        limiter.Update("search", response.StatusCode, response.Headers);
        EnsureApiResponse(response);

        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new TradeApiException((int)response.StatusCode, ErrorMessage(json));

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var ids = root.GetProperty("result").EnumerateArray().Select(e => e.GetString()!).ToList();
        int total = root.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : ids.Count;
        return new TradeSearchResult(root.GetProperty("id").GetString()!, ids, total);
    }

    public async Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default)
    {
        var ids = resultIds.Take(FetchBatchSize).ToList();
        if (ids.Count == 0)
            return [];

        await limiter.WaitAsync("fetch", ct);
        using var response = await http.GetAsync(Server.FetchUrl(ids, queryId), ct);
        limiter.Update("fetch", response.StatusCode, response.Headers);
        EnsureApiResponse(response);

        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new TradeApiException((int)response.StatusCode, ErrorMessage(json));

        // 검색 결과 순서(싼 순서)를 지킨다.
        var listings = TradeListing.ParseFetchResponse(json);
        var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        return listings.OrderBy(l => order.GetValueOrDefault(l.Id, int.MaxValue)).ToList();
    }

    /// <summary>
    /// 점검 중인 카카오는 API 요청을 점검 안내 페이지(pathofexile.kakaogames.com/inspection)로 넘겨
    /// HTML을 200으로 돌려준다. 이것을 서버 장애(503)로 바꿔, 리그 목록·검색이 글로벌로 넘어가게 한다.
    /// </summary>
    private void EnsureApiResponse(HttpResponseMessage response)
    {
        var finalHost = response.RequestMessage?.RequestUri?.Host;
        bool redirected = finalHost is not null
            && !string.Equals(finalHost, new Uri(BaseUrl).Host, StringComparison.OrdinalIgnoreCase);
        // 실패 상태(4xx/5xx)는 원래대로 상태 코드로 다룬다. 성공(200)인데 HTML이면 점검 페이지다.
        bool html = response.IsSuccessStatusCode
            && response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true;
        if (redirected || html)
            throw new TradeApiException(503, $"거래소가 API 대신 웹 페이지를 돌려줬습니다(점검 중일 수 있음): {response.RequestMessage?.RequestUri}");
    }

    private static string ErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
                return message.GetString() ?? json;
        }
        catch (JsonException) { }
        return json.Length > 200 ? json[..200] : json;
    }
}

public sealed class TradeApiException(int statusCode, string message)
    : Exception($"Trade API error {statusCode}: {message}")
{
    public int StatusCode { get; } = statusCode;
    public string ApiMessage { get; } = message;
}
