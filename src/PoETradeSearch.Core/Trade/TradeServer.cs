using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// PoE1 거래소 사이트. 둘 다 같은 API와 stat ID를 쓴다. 카카오는 글자가 한글이고 카카오 렐름
/// 플레이어만 나오므로 한글 클라이언트는 그쪽에서 검색해야 한다.
/// </summary>
public sealed record TradeServer(string Id, string DisplayName, string BaseUrl, ClientLanguage Language)
{
    public static readonly TradeServer Global = new("global", "글로벌 (pathofexile.com)", "https://www.pathofexile.com", ClientLanguage.English);
    public static readonly TradeServer Kakao = new("kakao", "카카오 (poe.kakaogames.com)", "https://poe.kakaogames.com", ClientLanguage.Korean);

    public static IReadOnlyList<TradeServer> All { get; } = [Kakao, Global];

    public static TradeServer ForLanguage(ClientLanguage language) => language == ClientLanguage.Korean ? Kakao : Global;

    public static TradeServer FromId(string? id) => All.FirstOrDefault(s => s.Id == id) ?? Kakao;

    public string StatsUrl => $"{BaseUrl}/api/trade/data/stats";
    public string LeaguesUrl => $"{BaseUrl}/api/trade/data/leagues";
    public string StaticDataUrl => $"{BaseUrl}/api/trade/data/static";
    public string ItemsUrl => $"{BaseUrl}/api/trade/data/items";

    public string WebSearchUrl(string league, string queryId) =>
        $"{BaseUrl}/trade/search/{Uri.EscapeDataString(league)}/{queryId}";

    public override string ToString() => DisplayName;
}
