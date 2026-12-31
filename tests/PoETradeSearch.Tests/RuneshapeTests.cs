using PoETradeSearch.App.Services;
using PoETradeSearch.App.ViewModels;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

public class RuneshapeTests
{
    [Fact]
    public void Built_in_catalog_loads_all_runes_and_recipes()
    {
        var catalog = RuneshapeCatalog.BuiltIn;
        Assert.Equal(33, catalog.Runes.Count);
        Assert.True(catalog.Recipes.Count >= 300);
        // 모든 조합식의 룬 id가 룬 목록에 들어 있어야 한다.
        Assert.All(catalog.Recipes, r => Assert.All(r.Runes, id => Assert.True(catalog.RuneById.ContainsKey(id))));
        Assert.Contains(catalog.Recipes, r => r.Reward == "알두르의 유산");
        Assert.Contains(catalog.Recipes, r => r.Reward == "칼란드라의 거울");
        Assert.Contains(catalog.Recipes, r => r.Reward == "고유 투구");
        Assert.Contains(catalog.Recipes, r => r.Reward == "고유 장갑");
        Assert.Contains(catalog.Recipes, r => r.Reward == "고유 장화");
        Assert.Contains(catalog.Recipes, r => r.Reward == "고유 갑옷");
        Assert.Contains(catalog.Recipes, r => r.Reward == "아주 희귀한 고유 아이템");
    }

    [Fact]
    public void Scan_result_auto_selects_active_runes_and_ranks_craftable_then_one_missing()
    {
        var scan = new RuneshapeScanResult(
            ["RemnantRuneCelestial", "RemnantRuneTempest", "RemnantRuneLightning", "RemnantRunePrismatic"],
            ["RemnantRuneWisdom"],
            []);
        var vm = new RuneshapeViewModel(RuneshapeCatalog.BuiltIn, CurrencyCatalog.Empty, initialScan: scan);

        Assert.True(vm.HasScannedRunes);
        Assert.True(vm.AllowOneMissing);
        Assert.Contains("4개 인식", vm.ScanStatusText);
        // '바로 가능'(0개 부족)이 먼저 오고, 그다음 '1개 부족'(고유 투구 등)이 와야 한다.
        Assert.NotEmpty(vm.Recipes);
        Assert.Contains(vm.Recipes, r => r.MissingCount == 0);
        Assert.Contains(vm.Recipes, r => r.Reward == "고유 투구" && r.MissingCount == 1);
        Assert.True(vm.Recipes[0].MissingCount <= vm.Recipes[^1].MissingCount);
    }

    [Fact]
    public void Optional_real_screenshot_scan_recognizes_left_panel_runes()
    {
        var path = Environment.GetEnvironmentVariable("POE_RUNE_SCREENSHOT");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var scan = RuneshapeScreenScanner.ScanImageFile(path);
        Assert.Equal(4, scan.Rows.Count);
        Assert.Equal(
            ["RemnantRuneCelestial", "RemnantRuneTempest", "RemnantRuneLightning", "RemnantRunePrismatic"],
            scan.ActiveRunes);
        Assert.Equal(["RemnantRuneWisdom"], scan.InactiveRunes);
    }

    [Fact]
    public void Filters_by_reward_category_and_selected_runes()
    {
        var catalog = RuneshapeCatalog.BuiltIn;

        var uniques = catalog.Filter(null, "고유", new HashSet<string>(), onlyCraftable: false);
        Assert.NotEmpty(uniques);
        Assert.All(uniques, r => Assert.Equal("고유", r.Category));

        var mirrors = catalog.Filter("칼란드라", "전체", new HashSet<string>(), onlyCraftable: false);
        Assert.Single(mirrors);
        Assert.Equal("칼란드라의 거울", mirrors[0].Reward);

        var selected = new HashSet<string> { "RemnantRareRunePower" };
        var containing = catalog.Filter(null, "전체", selected, onlyCraftable: false);
        Assert.NotEmpty(containing);
        Assert.All(containing, r => Assert.Contains("RemnantRareRunePower", r.Runes));

        // 권능 룬 하나만 골랐을 때 '선택한 룬만으로 제작'은 권능 룬만으로 구성된 조합만 돌려준다.
        var craftable = catalog.Filter(null, "전체", selected, onlyCraftable: true);
        Assert.NotEmpty(craftable);
        Assert.All(craftable, r => Assert.All(r.Runes, id => Assert.Equal("RemnantRareRunePower", id)));
    }

    [Fact]
    public async Task ViewModel_attaches_poe2_exchange_prices_and_sorts_by_value()
    {
        var catalog = new RuneshapeCatalog(
        [
            new("RemnantRuneFire", "화염 룬", false),
            new("RemnantRareRunePower", "권능 룬", true),
        ],
        [
            new("고유 투구", "고유", ["RemnantRuneFire"], "Lv50+", "고유 투구", 1),
            new("완벽한 카오스 오브 x3", "화폐", ["RemnantRareRunePower"], "Lv70+", "완벽한 카오스 오브", 3),
            new("알두르의 유산", "룬·핵", ["RemnantRuneFire", "RemnantRareRunePower"], "Lv78+", "알두르의 유산", 1),
        ]);
        var currencies = CurrencyCatalog.Parse("""
            {"result":[{"id":"Runes","entries":[
              {"id":"aldurs-legacy","text":"알두르의 유산"},
              {"id":"perfect-chaos","text":"완벽한 카오스 오브"}
            ]}]}
            """);
        var prices = ExchangePrices.Parse(["""
            {"core":{"items":[],"rates":{"exalted":500},"primary":"divine","secondary":"exalted"},
             "lines":[
               {"id":"aldurs-legacy","primaryValue":200},
               {"id":"perfect-chaos","primaryValue":0.1}
             ],"items":[]}
            """], GameVersion.Poe2);

        var vm = new RuneshapeViewModel(catalog, currencies, Task.FromResult(prices));
        await vm.AttachPricesAsync(Task.FromResult(prices));

        Assert.Equal(3, vm.Recipes.Count);
        Assert.Equal("알두르의 유산", vm.Recipes[0].Reward);
        Assert.Contains("200 디바인", vm.Recipes[0].PriceText);
        // 3개 묶음은 3배로 환산(0.1 * 500 * 3 = 150 엑잘)
        Assert.Equal("완벽한 카오스 오브 x3", vm.Recipes[1].Reward);
        Assert.Contains("150 엑잘", vm.Recipes[1].PriceText);
    }

    [Fact]
    public void MainViewModel_overlay_and_hotkey_activate_only_for_poe2()
    {
        var vm = new MainViewModel(new AppSettings { Server = TradeServer.Kakao.Id, OnlyInGame = true });
        vm.HotkeyText = "Ctrl+F";
        vm.RuneshapeHotkeyText = "Ctrl+R";

        // PoE1 서버가 선택되어 있고 게임 창이 없으면 룬 단축키 숨김·비활성
        Assert.False(vm.IsPoe2Server);
        Assert.Equal("PoE 검색기 실행 중 · Ctrl+F", vm.OverlayText);
        Assert.False(vm.ShouldActivateRuneshapeHotkey(GameVersion.Poe1, isRuneshapeWindowOpen: false));
        Assert.False(vm.ShouldActivateRuneshapeHotkey(null, isRuneshapeWindowOpen: false));

        // PoE2 창이 앞에 오면 설정 서버와 무관하게 룬 단축키 표시·활성
        vm.ForegroundGame = GameVersion.Poe2;
        Assert.Equal("PoE 검색기 실행 중 · 검색 Ctrl+F · 룬 Ctrl+R", vm.OverlayText);
        Assert.True(vm.ShouldActivateRuneshapeHotkey(GameVersion.Poe2, isRuneshapeWindowOpen: false));

        // PoE2 서버를 골랐더라도 PoE1 창이 앞에 오면 룬 단축키 숨김·비활성
        vm.SelectedServer = TradeServer.Kakao2;
        Assert.True(vm.IsPoe2Server);
        vm.ForegroundGame = GameVersion.Poe1;
        Assert.Equal("PoE 검색기 실행 중 · Ctrl+F", vm.OverlayText);
        Assert.False(vm.ShouldActivateRuneshapeHotkey(GameVersion.Poe1, isRuneshapeWindowOpen: false));

        // 룬 창이 이미 열려 있으면 토글 닫기를 위해 단축키 유지
        Assert.True(vm.ShouldActivateRuneshapeHotkey(null, isRuneshapeWindowOpen: true));
    }
}
