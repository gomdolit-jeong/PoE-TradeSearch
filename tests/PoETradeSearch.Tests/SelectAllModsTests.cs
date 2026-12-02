using PoETradeSearch.App.ViewModels;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>옵션 머리의 "전체" 체크박스: 검색할 수 있는 옵션을 한꺼번에 켜고 끈다.</summary>
public class SelectAllModsTests
{
    private const string Map = """
        아이템 종류: 지도
        아이템 희귀도: 희귀
        천공 여정
        지도 (16등급)
        --------
        아이템 레벨: 83
        --------
        { 고정 속성 부여 }
        지도에 드록스의 시타델(...) 등장 — 변경이 불가능한 값
        --------
        몬스터 피해 23% 증가
        지역에 허상 등장
        거래소에 없는 옵션 12% 증가
        """;

    private static SearchViewModel Create()
    {
        var item = ItemTextParser.Parse(Map);
        var matcher = new StatMatcher(
        [
            new("implicit.stat_2563183002|4", "지도에 드록스의 시타델 등장", "implicit"),
            new("explicit.stat_1890519597", "몬스터 피해 #% 증가", "explicit"),
            new("explicit.stat_2436559047", "지역에 허상 등장", "explicit"),
        ]);
        return new SearchViewModel(item, matcher.Match(item), new NoApi(), CurrencyCatalog.Empty, null, "Covens", "마녀단");
    }

    [Fact]
    public void Shows_partial_when_only_some_options_are_on()
    {
        var vm = Create();
        vm.Mods.First(r => r.IsMatched).Enabled = false;
        Assert.Null(vm.AllModsEnabled);
        Assert.True(vm.HasSearchableMods);
    }

    [Fact]
    public void Turns_every_searchable_option_off_and_on()
    {
        var vm = Create();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.AllModsEnabled = false;
        Assert.All(vm.Mods, r => Assert.False(r.Enabled));
        Assert.False(vm.AllModsEnabled);
        Assert.Contains(nameof(SearchViewModel.AllModsEnabled), changed);

        vm.AllModsEnabled = true;
        Assert.All(vm.Mods.Where(r => r.IsMatched), r => Assert.True(r.Enabled));
        // 거래소 옵션과 맞춰지지 않은 줄은 켜지 않는다(검색에 쓸 수 없다).
        Assert.All(vm.Mods.Where(r => !r.IsMatched), r => Assert.False(r.Enabled));
        Assert.True(vm.AllModsEnabled);
    }

    [Fact]
    public void Clicking_one_option_updates_the_header_box()
    {
        var vm = Create();
        vm.AllModsEnabled = true;
        vm.Mods.First(r => r.IsMatched).Enabled = false;
        Assert.Null(vm.AllModsEnabled);
    }

    private sealed class NoApi : ITradeSearchApi
    {
        public TradeServer Server => TradeServer.Kakao;
        public Task<TradeSearchResult> SearchAsync(string league, System.Text.Json.Nodes.JsonObject body, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<TradeListing>> FetchAsync(IEnumerable<string> resultIds, string queryId, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public string WebSearchUrl(string league, string queryId) => "";
    }
}
