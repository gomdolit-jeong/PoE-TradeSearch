using System.Text.Json.Nodes;

namespace PoETradeSearch.Core.Trade;

/// <summary>검색 창이 쓰는 거래소 API 부분(검색, 가져오기, 웹 주소). 테스트에서 가짜로 바꿀 수 있다.</summary>
public interface ITradeSearchApi
{
    TradeServer Server { get; }
    Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default);
    Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default);
    string WebSearchUrl(string league, string queryId);
}
