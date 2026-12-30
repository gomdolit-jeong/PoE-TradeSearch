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
        Assert.Contains(vm.ModCountOptions, o => o.Value == 6 && o.Text == "6개 (6모드)");
        Assert.Contains(vm.ModCountOptions, o => o.Value == 8 && o.Text == "8개 (8모드)");

        // 기본 경로석(15등급 이상 + 6모드): PoE2 비로그인 복잡도 제한(3개)을 넘지 않게
        // 중복 category(map_tier가 있음)와 rarity(3모드 이상이라 희귀)를 뺀다.
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Null(query["filters"]!["type_filters"]);
        Assert.Equal(15, query["filters"]!["map_filters"]!["filters"]!["map_tier"]!["min"]!.GetValue<int>());
        var affix = Assert.Single(query["stats"]![0]!["filters"]!.AsArray());
        Assert.Equal(TradeQueryBuilder.AffixCountStat, affix!["id"]!.GetValue<string>());
        Assert.Equal(6, affix["value"]!["min"]!.GetValue<int>());
        Assert.Equal(6, affix["value"]!["max"]!.GetValue<int>());
        // PoE2 거래소에는 발도 지도(반짝이 변형) 필터가 없다.
        Assert.Null(query["filters"]!["misc_filters"]?["filters"]?["foil_variation"]);

        // 8모드 + 등급 비움: map_filters가 없으므로 분류(map.waystone)는 유지하고 희귀도만 뺀다.
        vm.SelectedModCount = vm.ModCountOptions.Single(o => o.Value == 8);
        vm.TierMinText = "";
        var noTier = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Equal("map.waystone", noTier["filters"]!["type_filters"]!["filters"]!["category"]!["option"]!.GetValue<string>());
        Assert.Null(noTier["filters"]!["type_filters"]!["filters"]!["rarity"]);
        Assert.Equal(8, noTier["stats"]![0]!["filters"]![0]!["value"]!["min"]!.GetValue<int>());

        // 옵션 개수 '상관없음' + 15등급: 희귀도(rare)는 유지하고 분류는 뺀다.
        vm.SelectedModCount = vm.ModCountOptions.Single(o => o.Value == 0);
        vm.TierMinText = "15";
        var anyCount = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Null(anyCount["filters"]!["type_filters"]!["filters"]!["category"]);
        Assert.Equal("rare", anyCount["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]!.GetValue<string>());
        Assert.Empty(anyCount["stats"]![0]!["filters"]!.AsArray());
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
        // 베이스(type)를 고르면 중복 category는 빼서 PoE2 복잡도 제한을 아낀다.
        Assert.Null(query["filters"]!["type_filters"]!["filters"]!["category"]);
        Assert.Equal("nonunique", query["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]!.GetValue<string>());
        Assert.Null(query["filters"]!["map_filters"]);

        // 서판 종류 전체(베이스 없음)면 category(map.tablet)로 검색한다.
        vm.SelectedBaseType = vm.BaseTypeOptions[0];
        var allTablets = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Null(allTablets["type"]);
        Assert.Equal("map.tablet", allTablets["filters"]!["type_filters"]!["filters"]!["category"]!["option"]!.GetValue<string>());
    }
    [Fact]
    public void Poe1_nightmare_maps_search_by_type_without_tier()
    {
        var settings = new AppSettings();
        settings.MapExplorer.BaseType = "Nightmare Map";
        settings.MapExplorer.TierMin = 17;
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));

        // 지도는 콤보 상자 대신 '악몽 지도만' 체크박스로 고르고, 열 때마다 일반 지도에서 시작한다.
        Assert.True(vm.HasBaseTypeCheck);
        Assert.False(vm.ShowBaseTypeCombo);
        Assert.Equal("악몽 지도만", vm.BaseTypeCheckText);
        Assert.False(vm.BaseTypeChecked);
        Assert.True(vm.SellerTab);
        Assert.Null(vm.BuildSellerSearch().BuildQuery()["query"]!["type"]);

        vm.BaseTypeChecked = true;
        Assert.True(vm.SellerTab);
        Assert.False(vm.ShowFoilFilter);
        Assert.Equal("악몽 지도", vm.SelectedBaseType!.Text);
        // 악몽 지도는 거래소에서 모두 16티어라 등급 칸을 숨기고 조건에서도 뺀다.
        Assert.False(vm.ShowTier);
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Equal("악몽 지도", query["type"]!.GetValue<string>());
        Assert.Null(query["filters"]!["map_filters"]?["filters"]?["map_tier"]);

        vm.BaseTypeChecked = false;
        Assert.True(vm.ShowTier);
        Assert.True(vm.ShowFoilFilter);
        Assert.Null(vm.BuildSellerSearch().BuildQuery()["query"]!["type"]);
    }

    [Fact]
    public void Poe1_influence_choices_filter_maps_and_any_rarity()
    {
        var settings = new AppSettings();
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));

        Assert.True(vm.HasInfluence);
        Assert.Equal(["쉐이퍼", "엘더", "정복자", "태초자"], vm.ImplicitChoices.Select(c => c.Label));

        // 기본은 일반 지도: 영향 조건 없이 희귀 지도
        var plain = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Single((JsonArray)plain["stats"]!);
        Assert.Equal("rare", plain["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]!.GetValue<string>());

        // 태초자 + 엘더, '모두': 영향마다 묶음, 희귀도 조건 없음(마법 지도도 찾는다)
        vm.ImplicitChoices.Single(c => c.Label == "태초자").IsChecked = true;
        vm.ImplicitChoices.Single(c => c.Label == "엘더").IsChecked = true;
        vm.InfluenceAll = true;
        var query = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Null(query["filters"]!["type_filters"]!["filters"]!["rarity"]);
        var both = (JsonArray)query["stats"]!;
        Assert.Equal(3, both.Count);
        Assert.Contains("implicit.stat_1792283443|2", both[1]!.ToJsonString());
        Assert.Contains("implicit.stat_2696470877", both[2]!.ToJsonString());

        // '모두'를 끄면 둘 중 하나라도(묶음 하나)
        vm.InfluenceAll = false;
        var either = (JsonArray)vm.BuildSellerSearch().BuildQuery()["query"]!["stats"]!;
        Assert.Equal(2, either.Count);
        Assert.Equal(2, ((JsonArray)either[1]!["filters"]!).Count);

        // 정복자만: 네 시타델 옵션 중 하나라도
        vm.ImplicitChoices.Single(c => c.Label == "태초자").IsChecked = false;
        vm.ImplicitChoices.Single(c => c.Label == "엘더").IsChecked = false;
        vm.ImplicitChoices.Single(c => c.Label == "정복자").IsChecked = true;
        var conq = (JsonArray)vm.BuildSellerSearch().BuildQuery()["query"]!["stats"]!;
        Assert.Equal(2, conq.Count);
        Assert.Equal(4, ((JsonArray)conq[1]!["filters"]!).Count);

        // 악몽 지도만과 함께 쓸 수 있다
        vm.BaseTypeChecked = true;
        var nightmare = vm.BuildSellerSearch().BuildQuery()["query"]!;
        Assert.Equal("악몽 지도", nightmare["type"]!.GetValue<string>());
        Assert.Contains("implicit.stat_2563183002|1", nightmare["stats"]!.ToJsonString());
    }

    [Fact]
    public void Poe1_influence_variants_narrow_elder_and_conqueror()
    {
        var settings = new AppSettings();
        var vm = new MapExplorerViewModel(settings, new FakeApi(TradeServer.Kakao), Covens.Id, Covens.Text, CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));

        var elder = vm.ImplicitChoices.Single(c => c.Label == "엘더");
        var conqueror = vm.ImplicitChoices.Single(c => c.Label == "정복자");
        Assert.Equal(["전체", "조종자", "박멸자", "위압자", "정화자"], elder.VariantOptions.Select(o => o.Text));
        Assert.Equal(["전체", "바란", "베리타니아", "알-헤즈민", "드록스"], conqueror.VariantOptions.Select(o => o.Text));
        Assert.False(vm.ImplicitChoices.Single(c => c.Label == "쉐이퍼").HasVariants);

        // 엘더 전체: 엘더 영향 옵션
        elder.IsChecked = true;
        Assert.Contains("implicit.stat_1792283443|2", vm.BuildSellerSearch().BuildQuery().ToJsonString());

        // 박멸자를 고르면 박멸자 점령 옵션만
        elder.IsChecked = false;
        elder.SelectedVariant = elder.VariantOptions.Single(o => o.Text == "박멸자");
        Assert.True(elder.IsChecked); // 세부 종류를 고르면 켜진다
        var stats = vm.BuildSellerSearch().BuildQuery()["query"]!["stats"]!.ToJsonString();
        Assert.Contains("implicit.stat_3624393862|2", stats);
        Assert.DoesNotContain("implicit.stat_1792283443|2", stats);

        // 정복자 중 바란만
        elder.IsChecked = false;
        conqueror.SelectedVariant = conqueror.VariantOptions.Single(o => o.Text == "바란");
        var baran = (JsonArray)vm.BuildSellerSearch().BuildQuery()["query"]!["stats"]!;
        Assert.Equal(2, baran.Count);
        Assert.Equal("implicit.stat_2563183002|1", (string?)((JsonArray)baran[1]!["filters"]!).Single()!["id"]);
    }

    [Fact]
    public async Task OpenSeller_falls_back_to_simpler_query_when_poe2_returns_400_complexity()
    {
        var api = new ComplexityFailingApi(TradeServer.Kakao2);
        var settings = new AppSettings();
        var vm = new MapExplorerViewModel(settings, api, "Conquerors of Wraeclast", "레이클라스트의 정복자들", CurrencyCatalog.Empty,
            _ => Task.FromResult<(IReadOnlyList<StatDefinition>, IReadOnlyList<StatDefinition>)>(([], [])));
        string? opened = null;
        vm.OpenUrl = url => opened = url;
        var seller = new MapSellerView
        {
            Seller = new Core.Maps.MapSeller { Account = "seller#1234", Listings = [] },
            TotalText = "10 엑잘티드",
            CheapestText = "최저 10 엑잘티드",
        };

        await vm.OpenSellerCommand.ExecuteAsync(seller);

        Assert.Equal(2, api.Sent.Count);
        // 첫 시도는 옵션 개수 포함, 재시도는 옵션 개수를 빼고 판매자 + 등급으로 단순화한다.
        Assert.NotEmpty(api.Sent[0]["query"]!["stats"]![0]!["filters"]!.AsArray());
        Assert.Empty(api.Sent[1]["query"]!["stats"]![0]!["filters"]!.AsArray());
        Assert.Equal("seller#1234", api.Sent[1]["query"]!["filters"]!["trade_filters"]!["filters"]!["account"]!["input"]!.GetValue<string>());
        Assert.Equal(15, api.Sent[1]["query"]!["filters"]!["map_filters"]!["filters"]!["map_tier"]!["min"]!.GetValue<int>());
        Assert.Equal("https://example.test/Conquerors of Wraeclast/q-simple", opened);
    }

    private sealed class ComplexityFailingApi(TradeServer server) : ITradeSearchApi
    {
        public TradeServer Server => server;
        public List<JsonObject> Sent { get; } = [];

        public Task<TradeSearchResult> SearchAsync(string league, JsonObject body, CancellationToken ct = default)
        {
            Sent.Add(body);
            if (body["query"]!["stats"]![0]!["filters"]!.AsArray().Count > 0)
                throw new TradeApiException(400, "쿼리가 너무 복잡합니다. 사용하는 필터 개수를 줄이십시오.");
            return Task.FromResult(new TradeSearchResult("q-simple", [], 0));
        }

        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TradeListing>>([]);

        public string WebSearchUrl(string league, string queryId) => $"https://example.test/{league}/{queryId}";
    }
}
