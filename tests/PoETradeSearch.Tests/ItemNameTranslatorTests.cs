using System.Text.Json.Nodes;
using PoETradeSearch.Core.Trade;
using Xunit;

namespace PoETradeSearch.Tests;

/// <summary>한글 아이템을 글로벌에서 검색할 때 이름을 영문으로 바꾸기(두 서버 /data/items 맞대기).</summary>
public class ItemNameTranslatorTests
{
    private static string Items(params (string Group, string Entries)[] groups) =>
        "{\"result\":[" + string.Join(",", groups.Select(g => $"{{\"id\":\"{g.Group}\",\"label\":\"x\",\"entries\":[{g.Entries}]}}")) + "]}";

    private static string Base(string type) => $"{{\"type\":\"{type}\"}}";
    private static string Unique(string name, string type) =>
        $"{{\"type\":\"{type}\",\"text\":\"{name} {type}\",\"name\":\"{name}\",\"flags\":{{\"unique\":true}}}}";

    [Fact]
    public void Same_shaped_lists_pair_in_order()
    {
        var t = ItemNameTranslator.Build(
            Items(("accessory", $"{Base("자수정 반지")},{Unique("밤의 손길", "자수정 반지")}")),
            Items(("accessory", $"{Base("Amethyst Ring")},{Unique("Touch of Night", "Amethyst Ring")}")));

        Assert.Equal("Amethyst Ring", t.Type("자수정 반지"));
        Assert.Equal("Touch of Night", t.UniqueName("밤의 손길 ")); // 카카오 이름 끝 공백은 무시
    }

    [Fact]
    public void Extra_global_base_is_placed_by_unique_bases()
    {
        // 글로벌에만 있는 베이스 "New Boots"가 베이스 목록 가운데 끼어 있다. 모양만으로는 어디인지 모르지만,
        // 고유 아이템의 베이스(가죽 장화 → Leather Boots)로 앞뒤가 정해진다.
        var kakao = Items(("armour", string.Join(",",
            Base("천 장화"), Base("가죽 장화"), Base("강철 장화"),
            Unique("가", "천 장화"), Unique("나", "강철 장화"))));
        var global = Items(("armour", string.Join(",",
            Base("Cloth Boots"), Base("New Boots"), Base("Leather Boots"), Base("Steel Boots"),
            Unique("A", "Cloth Boots"), Unique("B", "Steel Boots"))));

        var t = ItemNameTranslator.Build(kakao, global);

        Assert.Equal("Cloth Boots", t.Type("천 장화"));
        Assert.Equal("Steel Boots", t.Type("강철 장화"));
        Assert.Equal("A", t.UniqueName("가"));
        Assert.Equal("B", t.UniqueName("나"));
        // 끼어든 자리가 "가죽 장화" 앞인지 뒤인지 고유 아이템으로 알 수 없으면 번역하지 않는다.
        Assert.Null(t.Type("가죽 장화"));
    }

    [Fact]
    public void Anchor_pins_an_ambiguous_run()
    {
        var kakao = Items(("currency", string.Join(",", Base("카오스 오브"), Base("신성한 오브"), Base("소멸의 오브"))));
        var global = Items(("currency", string.Join(",", Base("Chaos Orb"), Base("New Orb"), Base("Divine Orb"), Base("Orb of Annulment"))));

        Assert.Null(ItemNameTranslator.Build(kakao, global).Type("소멸의 오브"));

        var t = ItemNameTranslator.Build(kakao, global, [KeyValuePair.Create("신성한 오브", "Divine Orb")]);
        Assert.Null(t.Type("카오스 오브")); // "New Orb"가 앞에 끼었을 수도 있다
        Assert.Equal("Divine Orb", t.Type("신성한 오브"));
        Assert.Equal("Orb of Annulment", t.Type("소멸의 오브"));
    }

    [Fact]
    public void Granted_skill_stats_give_gem_anchors()
    {
        var anchors = ItemNameTranslator.GrantedSkillAnchors(
            [new StatDefinition("skill.firebolt", "스킬 부여: #레벨 화염 화살", "skill")],
            [new StatDefinition("skill.firebolt", "Grants Skill: Level # Firebolt", "skill"),
             new StatDefinition("skill.other", "Grants Skill: Level # Other", "skill")]).ToList();
        Assert.Equal([KeyValuePair.Create("화염 화살", "Firebolt")], anchors);
    }

    [Fact]
    public void Number_suffix_places_gap_in_gem_run()
    {
        // PoE2 보조 젬: 고유 아이템이 없지만 끝의 로마 숫자가 같아야 짝이 되므로 끼어든 항목의 자리가 정해진다.
        var kakao = Items(("gem", string.Join(",", Base("추격 I"), Base("추격 II"), Base("대담"))));
        var global = Items(("gem", string.Join(",", Base("Pursuit I"), Base("Pursuit II"), Base("Pursuit III"), Base("Dauntless"))));

        var t = ItemNameTranslator.Build(kakao, global);

        Assert.Equal("Pursuit I", t.Type("추격 I"));
        Assert.Equal("Pursuit II", t.Type("추격 II"));
        Assert.Equal("Dauntless", t.Type("대담"));
    }

    private static ItemNameTranslator Simple() => ItemNameTranslator.Build(
        Items(("armour", $"{Base("가죽 장화")},{Unique("밤의 손길", "가죽 장화")}"),
              ("gem", Base("연쇄 번개"))),
        Items(("armour", $"{Base("Leather Boots")},{Unique("Touch of Night", "Leather Boots")}"),
              ("gem", Base("Arc"))));

    [Fact]
    public void Query_names_are_translated()
    {
        var body = JsonNode.Parse("""{"query":{"name":"밤의 손길","type":"가죽 장화","stats":[]}}""")!.AsObject();
        var missing = Simple().TranslateQuery(body);

        Assert.Empty(missing);
        Assert.Equal("Touch of Night", body["query"]!["name"]!.GetValue<string>());
        Assert.Equal("Leather Boots", body["query"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Transfigured_gem_option_is_translated()
    {
        var body = JsonNode.Parse("""{"query":{"type":{"option":"연쇄 번개","discriminator":"alt_x"}}}""")!.AsObject();
        Simple().TranslateQuery(body);
        Assert.Equal("Arc", body["query"]!["type"]!["option"]!.GetValue<string>());
        Assert.Equal("alt_x", body["query"]!["type"]!["discriminator"]!.GetValue<string>());
    }

    [Fact]
    public void Unknown_base_is_dropped_and_reported()
    {
        var body = JsonNode.Parse("""{"query":{"type":"모르는 베이스","filters":{"type_filters":{"filters":{"category":{"option":"armour"}}}}}}""")!.AsObject();
        var missing = Simple().TranslateQuery(body);

        Assert.Equal(["모르는 베이스"], missing);
        Assert.False(body["query"]!.AsObject().ContainsKey("type"));
        Assert.NotNull(body["query"]!["filters"]); // 분류 조건은 그대로
    }

    [Fact]
    public void Unknown_base_without_category_cannot_be_searched()
    {
        // 젬·화폐처럼 분류 조건이 없으면 베이스를 빼고 검색할 수 없다.
        var body = JsonNode.Parse("""{"query":{"type":"모르는 젬"}}""")!.AsObject();
        Assert.Throws<InvalidOperationException>(() => Simple().TranslateQuery(body));
    }

    [Fact]
    public void Unknown_unique_name_cannot_be_searched()
    {
        var body = JsonNode.Parse("""{"query":{"name":"모르는 고유","type":"가죽 장화"}}""")!.AsObject();
        Assert.Throws<InvalidOperationException>(() => Simple().TranslateQuery(body));
    }
}

/// <summary>카카오가 안 되면 글로벌로 바꿔 다시 검색하기.</summary>
public class FallbackSearchApiTests
{
    private sealed class FakeApi(TradeServer server, Exception? error = null) : ITradeSearchApi
    {
        public int Searches;
        public TradeServer Server => server;
        public Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
        {
            Searches++;
            return error is null ? Task.FromResult(new TradeSearchResult(server.Id, [], 0)) : Task.FromException<TradeSearchResult>(error);
        }
        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TradeListing>>([]);
        public string WebSearchUrl(string league, string queryId) => server.Id;
    }

    [Theory]
    [InlineData(524)]
    [InlineData(503)]
    public async Task Server_error_switches_to_global(int status)
    {
        var kakao = new FakeApi(TradeServer.Kakao, new TradeApiException(status, "down"));
        var global = new FakeApi(TradeServer.Global);
        bool marked = false;
        var api = new FallbackSearchApi(kakao, () => Task.FromResult<ITradeSearchApi>(global), () => marked = true);

        var result = await api.SearchAsync("Standard", new JsonObject());

        Assert.Equal("global", result.QueryId);
        Assert.True(api.FellBack && marked);
        Assert.Equal("global", api.WebSearchUrl("Standard", "x"));
        await api.SearchAsync("Standard", new JsonObject()); // 그 뒤로는 글로벌만
        Assert.Equal(1, kakao.Searches);
    }

    [Fact]
    public async Task Connection_failure_and_timeout_switch_too()
    {
        foreach (Exception error in new Exception[] { new HttpRequestException("x"), new TaskCanceledException() })
        {
            var api = new FallbackSearchApi(new FakeApi(TradeServer.Kakao, error),
                () => Task.FromResult<ITradeSearchApi>(new FakeApi(TradeServer.Global)));
            await api.SearchAsync("Standard", new JsonObject());
            Assert.True(api.FellBack);
        }
    }

    [Fact]
    public async Task Rate_limit_or_bad_request_does_not_switch()
    {
        var api = new FallbackSearchApi(new FakeApi(TradeServer.Kakao, new TradeApiException(429, "limit")),
            () => Task.FromResult<ITradeSearchApi>(new FakeApi(TradeServer.Global)));
        await Assert.ThrowsAsync<TradeApiException>(() => api.SearchAsync("Standard", new JsonObject()));
        Assert.False(api.FellBack);
    }
}
