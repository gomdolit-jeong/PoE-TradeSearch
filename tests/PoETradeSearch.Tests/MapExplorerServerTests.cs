using System.Text.Json.Nodes;
using PoETradeSearch.App.Services;
using PoETradeSearch.App.ViewModels;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>지도 탐색기 오른쪽 위 서버·리그 바꾸기.</summary>
public class MapExplorerServerTests
{
    private sealed class FakeApi(TradeServer server) : ITradeSearchApi
    {
        public string? LastLeague { get; private set; }
        public TradeServer Server => server;

        public Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
        {
            LastLeague = league;
            return Task.FromResult(new TradeSearchResult("q1", [], 0));
        }

        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TradeListing>>([]);

        public string WebSearchUrl(string league, string queryId) => $"https://example.test/{league}/{queryId}";
    }

    private static readonly League Covens = new("Covens", "마녀단");
    private static readonly League HardcoreCovens = new("Hardcore Covens", "Hardcore Covens");

    private static MapExplorerViewModel Create(ITradeSearchApi api) =>
        new(new AppSettings(), api, Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])))
        {
            Leagues = [Covens, HardcoreCovens],
        };

    [Fact]
    public async Task Changing_server_switches_api_and_league()
    {
        var global = new FakeApi(TradeServer.Global);
        TradeServer? asked = null;
        var vm = Create(new FakeApi(TradeServer.Kakao));
        vm.ServerChanged = server =>
        {
            asked = server;
            return Task.FromResult(new MapExplorerTarget(global, [new League("Standard", "Standard")], new League("Standard", "Standard"), CurrencyCatalog.Empty));
        };
        Assert.Equal("PoE1 카카오", vm.LeagueGameText);

        await vm.ChangeServerAsync(TradeServer.Global);

        Assert.Equal(TradeServer.Global, asked);
        Assert.Equal(TradeServer.Global, vm.Server);
        Assert.Equal("PoE1 글로벌", vm.LeagueGameText);
        Assert.Equal("Standard", vm.LeagueId);
        Assert.Single(vm.Leagues);
        // 판매자 찾기는 설정 파일을 저장하므로(실제 사용자 설정을 덮어씀) 여기서는 부르지 않는다.
    }

    [Fact]
    public void Changing_league_shows_hardcore_and_tells_the_main_window()
    {
        var vm = Create(new FakeApi(TradeServer.Kakao));
        League? told = null;
        vm.LeagueChanged = (_, league) => told = league;

        vm.ChangeLeague(HardcoreCovens);

        Assert.Equal(HardcoreCovens, told);
        Assert.Equal("Hardcore Covens", vm.LeagueId);
        Assert.Equal("하드코어", vm.LeagueModeText);
        Assert.True(vm.HasLeagueMode);
    }

    // ---------------- PoE2 경로석 / 서판 ----------------

    private static MapExplorerTarget Poe2Target(ITradeSearchApi api) =>
        new(api, [new League("Standard", "스탠다드")], new League("Standard", "스탠다드"), CurrencyCatalog.Empty);

    [Fact]
    public async Task Poe2_server_switches_to_waystones()
    {
        var vm = Create(new FakeApi(TradeServer.Kakao));
        vm.ServerChanged = _ => Task.FromResult(Poe2Target(new FakeApi(TradeServer.Kakao2)));
        Assert.Equal(MapKind.Map, vm.Kind);

        await vm.ChangeServerAsync(TradeServer.Kakao2);

        Assert.Equal(MapKind.Waystone, vm.Kind);
        Assert.True(vm.IsPoe2);
        Assert.Equal("경로석", vm.ItemWord);
        Assert.Equal("PoE2 카카오", vm.LeagueGameText);
        Assert.False(vm.HasFoilFilter);
        Assert.Contains(vm.TradeHeaders, h => h.Definition.TradeFilter == "map_bonus");
        Assert.Contains(vm.ModCountOptions, o => o.Value == 6);

        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        var type = query["filters"]!["type_filters"]!["filters"]!;
        Assert.Equal("map.waystone", type["category"]!["option"]!.GetValue<string>());
        Assert.Equal("rare", type["rarity"]!["option"]!.GetValue<string>());
        // PoE2 거래소에는 발도 지도(반짝이 변형) 필터가 없다.
        Assert.Null(query["filters"]!["misc_filters"]?["filters"]?["foil_variation"]);
    }

    [Fact]
    public async Task Poe2_tablets_search_by_type_in_the_server_language()
    {
        var settings = new AppSettings { Poe2MapKind = "tablet" };
        settings.TabletExplorer.BaseType = "Breach Tablet";
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));
        vm.ServerChanged = _ => Task.FromResult(Poe2Target(new FakeApi(TradeServer.Kakao2)));

        await vm.ChangeServerAsync(TradeServer.Kakao2);

        Assert.Equal(MapKind.Tablet, vm.Kind);
        Assert.True(vm.TabletMode);
        Assert.False(vm.HasTier);
        Assert.False(vm.HasModCount);
        Assert.True(vm.SellerUsesWantMods);
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Equal("균열 서판", query["type"]!.GetValue<string>());
        Assert.Equal("map.tablet", query["filters"]!["type_filters"]!["filters"]!["category"]!["option"]!.GetValue<string>());
        Assert.Null(query["filters"]!["map_filters"]);
    }
    [Fact]
    public void Poe1_nightmare_maps_search_by_type_without_tier()
    {
        var settings = new AppSettings();
        settings.MapExplorer.BaseType = "Nightmare Map";
        settings.MapExplorer.TierMin = 17;
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));

        // 지도는 콤보 상자 대신 '악몽 지도 판매자 찾기' 탭으로 고른다.
        Assert.True(vm.HasBaseTypeTab);
        Assert.False(vm.ShowBaseTypeCombo);
        Assert.Equal("악몽 지도 판매자 찾기", vm.BaseTypeTabText);
        Assert.True(vm.BaseTypeTab);
        Assert.False(vm.SellerTab);
        Assert.False(vm.ShowFoilFilter);
        Assert.Equal("악몽 지도", vm.SelectedBaseType!.Text);
        // 악몽 지도는 거래소에서 모두 16티어라 등급 칸을 숨기고 조건에서도 뺀다.
        Assert.False(vm.ShowTier);
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Equal("악몽 지도", query["type"]!.GetValue<string>());
        Assert.Null(query["filters"]!["map_filters"]?["filters"]?["map_tier"]);

        vm.SellerTab = true;
        Assert.False(vm.BaseTypeTab);
        Assert.True(vm.ShowTier);
        Assert.True(vm.ShowFoilFilter);
        Assert.Null(vm.BuildSellerSearch().BuildQuery()["query"]!["type"]);

        vm.RegexTab = true;
        vm.BaseTypeTab = true;
        Assert.False(vm.RegexTab);
        Assert.Equal("Nightmare Map", vm.SelectedBaseType!.Value);
    }

    [Fact]
    public void Poe1_originator_tab_requires_the_implicit_and_any_rarity()
    {
        var settings = new AppSettings();
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));

        Assert.True(vm.HasImplicitTab);
        Assert.Equal("태초자 지도 판매자 찾기", vm.ImplicitTabText);
        Assert.True(vm.SellerTab);
        Assert.False(vm.ImplicitTab);
        var plain = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.DoesNotContain("implicit.stat_2696470877", plain.ToJsonString());

        vm.ImplicitTab = true;
        Assert.True(vm.ImplicitTab);
        Assert.False(vm.SellerTab);
        Assert.False(vm.BaseTypeTab);
        Assert.True(vm.ShowTier); // 등급, 옵션 개수 조건은 그대로 쓴다
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Contains("\"implicit.stat_2696470877\"", query["stats"]!.ToJsonString());
        Assert.Null(query["filters"]!["type_filters"]!["filters"]!["rarity"]); // 마법 지도도 찾는다

        // 정규식 화면에 갔다 와도 태초자 탭이 남는다
        vm.RegexTab = true;
        Assert.False(vm.ImplicitTab);
        vm.RegexTab = false;
        Assert.True(vm.ImplicitTab);

        vm.BaseTypeTab = true;
        Assert.False(vm.ImplicitTab);
        Assert.DoesNotContain("implicit.stat_2696470877", vm.BuildSellerSearch().BuildQuery().ToJsonString());
    }
}
