using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// 거래소 사이트 하나: 게임(PoE1/PoE2)과 지역(글로벌/카카오)의 조합. 같은 게임이면 두 지역이 같은 API와
/// stat ID를 쓰고 매물도 같다(2026-12 같은 조건으로 두 사이트를 검색해 매물·판매자가 같음을 확인). 카카오는 글자가 한글이라
/// 한글 클라이언트의 옵션 글자는 카카오 데이터로 맞춘다.
/// PoE2는 같은 사이트의 /api/trade2 아래에 있고, 검색·웹 주소에 렐름("poe2/")이 들어간다.
/// </summary>
public sealed record TradeServer(string Id, string DisplayName, string BaseUrl, ClientLanguage Language,
                                 GameVersion Game = GameVersion.Poe1)
{
    public static readonly TradeServer Global = new("global", "PoE1 · 글로벌", "https://www.pathofexile.com", ClientLanguage.English);
    public static readonly TradeServer Kakao = new("kakao", "PoE1 · 카카오", "https://poe.kakaogames.com", ClientLanguage.Korean);
    public static readonly TradeServer Global2 = new("global2", "PoE2 · 글로벌", "https://www.pathofexile.com", ClientLanguage.English, GameVersion.Poe2);
    public static readonly TradeServer Kakao2 = new("kakao2", "PoE2 · 카카오", "https://poe.kakaogames.com", ClientLanguage.Korean, GameVersion.Poe2);

    public static IReadOnlyList<TradeServer> All { get; } = [Kakao, Global, Kakao2, Global2];

    public static TradeServer For(ClientLanguage language, GameVersion game) =>
        All.First(s => s.Language == language && s.Game == game);

    public static TradeServer ForLanguage(ClientLanguage language) => For(language, GameVersion.Poe1);

    public static TradeServer FromId(string? id) => All.FirstOrDefault(s => s.Id == id) ?? Kakao;

    /// <summary>검색 창 머리에 붙이는 짧은 이름: "카카오", "PoE2 카카오".</summary>
    public string ShortName => (Game == GameVersion.Poe2 ? "PoE2 " : "") + (Language == ClientLanguage.Korean ? "카카오" : "글로벌");

    /// <summary>API 경로: PoE1 "trade", PoE2 "trade2".</summary>
    private string ApiName => Game == GameVersion.Poe2 ? "trade2" : "trade";

    /// <summary>검색·웹 주소의 렐름 부분. PoE1(PC)은 없고 PoE2는 "poe2/".</summary>
    private string RealmPath => Game == GameVersion.Poe2 ? "poe2/" : "";

    /// <summary>리그 목록에서 이 서버의 리그를 고르는 렐름 값.</summary>
    public string LeagueRealm => Game == GameVersion.Poe2 ? "poe2" : "pc";

    public string StatsUrl => $"{BaseUrl}/api/{ApiName}/data/stats";
    public string LeaguesUrl => $"{BaseUrl}/api/{ApiName}/data/leagues";
    public string StaticDataUrl => $"{BaseUrl}/api/{ApiName}/data/static";
    public string ItemsUrl => $"{BaseUrl}/api/{ApiName}/data/items";

    public string SearchUrl(string league) => $"{BaseUrl}/api/{ApiName}/search/{RealmPath}{Uri.EscapeDataString(league)}";

    public string FetchUrl(IEnumerable<string> ids, string queryId) =>
        $"{BaseUrl}/api/{ApiName}/fetch/{string.Join(",", ids)}?query={queryId}";

    public string WebSearchUrl(string league, string queryId) =>
        $"{BaseUrl}/{ApiName}/search/{RealmPath}{Uri.EscapeDataString(league)}/{queryId}";

    /// <summary>
    /// 비로그인 검색 API가 400(복잡도 제한, PoE2의 판매자 계정 필터 등)으로 거절할 때
    /// 브라우저 로그인 세션에서 바로 열 수 있는 ?q= 주소.
    /// </summary>
    public string WebQueryUrl(string league, string queryJson) =>
        $"{BaseUrl}/{ApiName}/search/{RealmPath}{Uri.EscapeDataString(league)}?q={Uri.EscapeDataString(queryJson)}";

    public override string ToString() => DisplayName;
}
