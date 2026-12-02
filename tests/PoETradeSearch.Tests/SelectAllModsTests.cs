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

    [Fact]
    public void Fixed_and_item_boxes_toggle_only_their_own_rows()
    {
        var vm = Create();
        Assert.True(vm.HasSearchableFixedMods);
        Assert.True(vm.HasSearchableOtherMods);
        var fixedRows = vm.Mods.Where(r => r.IsMatched && r.IsFixedMod).ToList();
        var itemRows = vm.Mods.Where(r => r.IsMatched && !r.IsFixedMod).ToList();
        Assert.Single(fixedRows);
        Assert.Equal(2, itemRows.Count);

        vm.AllModsEnabled = true;
        vm.FixedModsEnabled = false;
        Assert.All(fixedRows, r => Assert.False(r.Enabled));
        Assert.All(itemRows, r => Assert.True(r.Enabled));
        Assert.False(vm.FixedModsEnabled);
        Assert.True(vm.OtherModsEnabled);
        Assert.Null(vm.AllModsEnabled);

        vm.OtherModsEnabled = false;
        Assert.All(itemRows, r => Assert.False(r.Enabled));
        Assert.False(vm.AllModsEnabled);

        // 한 줄만 켜면 그 묶음만 가운데 상태가 된다.
        itemRows[0].Enabled = true;
        Assert.Null(vm.OtherModsEnabled);
        Assert.False(vm.FixedModsEnabled);
    }

    [Fact]
    public void Prefix_and_suffix_boxes_follow_the_advanced_copy_headers()
    {
        var item = ItemTextParser.Parse("""
            아이템 종류: 반지
            아이템 희귀도: 희귀
            아마겟돈의 매듭
            자수정 반지
            --------
            아이템 레벨: 85
            --------
            { 고정 속성 부여 — 카오스, 저항 }
            카오스 저항 +23(17-23)%
            --------
            { 접두어 속성 부여 "방출된" (등급: 2) — 피해, 원소, 공격 }
            공격 스킬의 원소 피해 33(31-36)% 증가
            { 대가의 제작 접두어 속성 부여 "개량된" — 마나 }
            마나 최대치 +40(36-40)
            { 분열된 접미어 속성 부여 "- 거장" (등급: 2) — 능력치 }
            지능 +50(43-50)
            { 접미어 속성 부여 "- 거신" (등급: 2) — 능력치 }
            힘 +50(43-50)
            """);
        Assert.Equal([ModAffix.Unknown, ModAffix.Prefix, ModAffix.Prefix, ModAffix.Suffix, ModAffix.Suffix],
                     item.Mods.Select(m => m.Affix));

        var matcher = new StatMatcher(
        [
            new("implicit.stat_2923486259", "카오스 저항 +#%", "implicit"),
            new("explicit.stat_387439868", "공격 스킬의 원소 피해 #% 증가", "explicit"),
            new("explicit.stat_1050105434", "마나 최대치 +#", "explicit"),
            new("explicit.stat_328541901", "지능 +#", "explicit"),
            new("explicit.stat_4080418644", "힘 +#", "explicit"),
        ]);
        var vm = new SearchViewModel(item, matcher.Match(item), new NoApi(), CurrencyCatalog.Empty, null, "Covens", "마녀단");
        Assert.True(vm.HasSearchablePrefixMods);
        Assert.True(vm.HasSearchableSuffixMods);
        Assert.False(vm.HasSearchableOtherMods);

        vm.AllModsEnabled = true;
        vm.SuffixModsEnabled = false;
        Assert.Equal([true, true, true, false, false], vm.Mods.Select(r => r.Enabled));
        Assert.True(vm.PrefixModsEnabled);
        Assert.True(vm.FixedModsEnabled);

        vm.PrefixModsEnabled = false;
        Assert.Equal([true, false, false, false, false], vm.Mods.Select(r => r.Enabled));
    }

    [Theory]
    [InlineData("희귀", "접두·접미")]
    [InlineData("고유", "기타")]
    public void Unknown_affix_group_is_named_by_rarity(string rarity, string label)
    {
        var item = ItemTextParser.Parse(Map.Replace("아이템 희귀도: 희귀", "아이템 희귀도: " + rarity));
        var vm = new SearchViewModel(item, [], new NoApi(), CurrencyCatalog.Empty, null, "Covens", "마녀단");
        Assert.Equal(label, vm.OtherModsLabel);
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
