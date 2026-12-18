using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>카카오 점검 중: API 요청이 점검 안내 페이지(HTML)로 넘어가면 서버 장애로 다뤄 글로벌로 넘어가야 한다.</summary>
public class TradeApiMaintenanceTests
{
    private const string InspectionUrl = "https://pathofexile.kakaogames.com/inspection";

    /// <summary>모든 요청을 점검 페이지로 넘긴 것처럼(자동 리디렉션 뒤 모습) HTML을 200으로 돌려준다.</summary>
    private sealed class InspectionHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, InspectionUrl),
                Content = new StringContent("<!DOCTYPE html><html></html>", Encoding.UTF8, "text/html"),
            });
    }

    private sealed class StubApi(TradeServer server) : ITradeSearchApi
    {
        public TradeServer Server => server;
        public Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default) =>
            Task.FromResult(new TradeSearchResult("global-id", ["a"], 1));
        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TradeListing>>([]);
        public string WebSearchUrl(string league, string queryId) => "";
    }

    private static TradeApiClient KakaoClient() =>
        new(new HttpClient(new InspectionHandler()), new RateLimiter(), TradeServer.Kakao);

    [Fact]
    public async Task Leagues_on_inspection_page_count_as_server_down()
    {
        var ex = await Assert.ThrowsAsync<TradeApiException>(() => KakaoClient().GetLeaguesAsync());
        Assert.True(FallbackSearchApi.IsServerDown(ex));
    }

    [Fact]
    public async Task Search_on_inspection_page_falls_back_to_global()
    {
        bool fellBack = false;
        var api = new FallbackSearchApi(KakaoClient(),
            () => Task.FromResult<ITradeSearchApi>(new StubApi(TradeServer.Global)), () => fellBack = true);

        var result = await api.SearchAsync("Covens", new JsonObject { ["query"] = new JsonObject() });

        Assert.True(fellBack);
        Assert.Equal("global-id", result.QueryId);
    }
}
