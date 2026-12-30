using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Tests;

public class TradeSessionStoreTests
{
    [Theory]
    [InlineData("poe.ninja")]
    [InlineData("api.github.com")]
    [InlineData("evil-pathofexile.com")]
    [InlineData("sub.poe.kakaogames.com")]
    [InlineData("")]
    [InlineData(null)]
    public void Never_returns_session_cookie_for_non_trade_hosts(string? host)
    {
        Assert.Null(TradeSessionStore.GetForHost(host));
    }

    [Fact]
    public void Maps_trade_hosts_only_to_their_own_region()
    {
        // 기존 사용자 세션이 있으면 테스트 후 되돌린다.
        var prevKakao = TradeSessionStore.Get(ClientLanguage.Korean);
        var prevGlobal = TradeSessionStore.Get(ClientLanguage.English);
        try
        {
            TradeSessionStore.Set(ClientLanguage.Korean, "kakao-test-token");
            TradeSessionStore.Set(ClientLanguage.English, "global-test-token");

            Assert.Equal("kakao-test-token", TradeSessionStore.GetForHost("poe.kakaogames.com"));
            Assert.Equal("global-test-token", TradeSessionStore.GetForHost("www.pathofexile.com"));
            Assert.Equal("global-test-token", TradeSessionStore.GetForHost("pathofexile.com"));
            Assert.Null(TradeSessionStore.GetForHost("poe.ninja"));
            Assert.Null(TradeSessionStore.GetForHost("api.github.com"));
        }
        finally
        {
            if (prevKakao is null) TradeSessionStore.Clear(ClientLanguage.Korean);
            else TradeSessionStore.Set(ClientLanguage.Korean, prevKakao);
            if (prevGlobal is null) TradeSessionStore.Clear(ClientLanguage.English);
            else TradeSessionStore.Set(ClientLanguage.English, prevGlobal);
        }
    }
}
