using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    private static RuneshapeRecipe Recipe(string reward) => RuneshapeCatalog.BuiltIn.Recipes.First(r => r.Reward == reward);

    [Fact]
    public void Scan_result_shows_only_recipes_on_screen_until_a_rune_is_picked()
    {
        var scan = new RuneshapeScanResult(
        [
            new([new("RemnantRuneCelestial", 0.9)], [Recipe("고유 투구")]),
            new([new("RemnantRuneCelestial", 0.9)], [Recipe("고유 갑옷")]),
            new([new("RemnantRuneCelestial", 0.9)], []),
        ]);
        var vm = new RuneshapeViewModel(RuneshapeCatalog.BuiltIn, CurrencyCatalog.Empty, initialScan: scan);

        Assert.True(vm.HasScannedRunes);
        Assert.True(vm.OnlyOnScreen);
        Assert.Contains("조합 2개 인식 (목록에 없는 조합 1개)", vm.ScanStatusText);
        Assert.Equal(["고유 갑옷", "고유 투구"], vm.Recipes.Select(r => r.Reward).Order());

        // 룬을 직접 고르면 전체 목록에서 찾는다.
        vm.Runes.First(r => r.Id == "RemnantRareRunePower").IsSelected = true;
        Assert.False(vm.OnlyOnScreen);
        Assert.Contains(vm.Recipes, r => r.Reward == "칼란드라의 거울");
    }

    [Fact]
    public void Empty_scan_shows_the_whole_catalog()
    {
        var vm = new RuneshapeViewModel(RuneshapeCatalog.BuiltIn, CurrencyCatalog.Empty, initialScan: RuneshapeScanResult.Empty);
        Assert.False(vm.HasScannedRunes);
        Assert.False(vm.OnlyOnScreen);
        Assert.Equal(RuneshapeCatalog.BuiltIn.Recipes.Count, vm.Recipes.Count);
    }

    /// <summary>
    /// 게임 패널을 본떠 그린 그림: 룬 6개 이상이면 두 줄 높이가 되고, 룬 색은 종류마다 다르다(희귀 보라, 풍요 노랑, 지혜 은색).
    /// </summary>
    [Theory]
    [InlineData(720)]
    [InlineData(900)]
    [InlineData(1080)]
    [InlineData(1440)]
    [InlineData(2160)]
    public void Scanner_reads_rows_at_any_resolution(int clientHeight)
    {
        string[] rewards = ["고유 투구", "올로스의 영웅담", "카오스 오브 x3", "무작위 화폐 5개", "칼란드라의 거울", "고유 갑옷"];
        var (pixels, width, height) = DrawPanel(rewards.Select(Recipe).ToList(), clientHeight);

        var scan = RuneshapeScreenScanner.ScanBgra(pixels, width, height, clientHeight);

        Assert.Equal(rewards, scan.Rows.Select(r => Assert.Single(r.Recipes).Reward));
    }

    [Fact]
    public void Scanner_finds_nothing_without_the_panel()
    {
        var pixels = new byte[600 * 780 * 4];
        new Random(1).NextBytes(pixels);
        Assert.Empty(RuneshapeScreenScanner.ScanBgra(pixels, 600, 780, 1080).Rows);
        Assert.Empty(RuneshapeScreenScanner.ScanBgra(new byte[pixels.Length], 600, 780, 1080).Rows);
    }

    private static (byte[] Pixels, int Width, int Height) DrawPanel(IReadOnlyList<RuneshapeRecipe> recipes, int clientHeight)
    {
        const double s = 2; // 4K로 그린 뒤 원하는 해상도로 매끄럽게 줄인다
        int width = (int)(600 * s), height = (int)(780 * s);
        var pixels = new byte[width * height * 4];
        void Fill(double x0, double y0, double x1, double y1, Func<double, double, (int R, int G, int B)?> color)
        {
            for (int y = (int)(y0 * s); y < Math.Min(height, y1 * s); y++)
                for (int x = (int)(x0 * s); x < Math.Min(width, x1 * s); x++)
                    if (color((x + 0.5) / s, (y + 0.5) / s) is { } c)
                        (pixels[(y * width + x) * 4 + 2], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4]) = ((byte)c.R, (byte)c.G, (byte)c.B);
        }

        Fill(0, 0, 600, 780, (_, _) => (110, 102, 85));
        double top = 152;
        foreach (var recipe in recipes)
        {
            double rowHeight = recipe.Runes.Count > 5 ? 73 : 40;
            Fill(52, top, 545, top + rowHeight, (_, _) => (180, 170, 150));
            for (int col = 0; col < recipe.Runes.Count; col++)
            {
                var id = recipe.Runes[col];
                bool silver = id == "RemnantRuneWisdom";
                (int, int, int) ink = silver ? (235, 235, 235) : id == "RemnantRuneOpulent" ? (235, 210, 40)
                    : id.StartsWith("RemnantRare") ? (105, 45, 150) : (45, 32, 25);
                double cx = 72 + col * 40.5, cy = top + 20;
                Fill(cx - 17, cy - 17, cx + 17, cy + 17, (_, _) => (130, 70, 45));
                Fill(cx - 15.5, cy - 15.5, cx + 15.5, cy + 15.5, (_, _) => silver ? (140, 132, 120) : (215, 195, 165));
                var (icon, iconW, iconH) = LoadIcon(id);
                Fill(cx - 15.5, cy - 15.5, cx + 15.5, cy + 15.5, (x, y) =>
                {
                    int ix = (int)((x - cx + 18) / 36 * iconW), iy = (int)((y - cy + 18) / 36 * iconH), i = (iy * iconW + ix) * 4;
                    double lum = (0.299 * icon[i + 2] + 0.587 * icon[i + 1] + 0.114 * icon[i]) / 255;
                    return icon[i + 3] > 127 && lum > 0.55 ? ink : null;
                });
            }
            top += rowHeight + 7;
        }

        // 게임이 작은 해상도에서 그림을 줄이는 것처럼 영역 평균으로 줄인다.
        double ratio = 2160.0 / clientHeight;
        int w = (int)(width / ratio), h = (int)(height / ratio);
        var result = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    double sum = 0, weight = 0;
                    for (int sy = (int)(y * ratio); sy < Math.Min(height, (y + 1) * ratio); sy++)
                    {
                        for (int sx = (int)(x * ratio); sx < Math.Min(width, (x + 1) * ratio); sx++)
                        {
                            double area = (Math.Min(sy + 1, (y + 1) * ratio) - Math.Max(sy, y * ratio))
                                * (Math.Min(sx + 1, (x + 1) * ratio) - Math.Max(sx, x * ratio));
                            sum += area * pixels[(sy * width + sx) * 4 + c];
                            weight += area;
                        }
                    }
                    result[(y * w + x) * 4 + c] = (byte)(sum / weight);
                }
            }
        }
        return (result, w, h);
    }

    private static (byte[] Pixels, int Width, int Height) LoadIcon(string runeId)
    {
        using var stream = typeof(RuneshapeScreenScanner).Assembly.GetManifestResourceStream("PoETradeSearch.g.resources")!;
        using var reader = new System.Resources.ResourceReader(stream);
        var png = reader.Cast<System.Collections.DictionaryEntry>()
            .First(e => (string)e.Key == $"assets/runes/{runeId.ToLowerInvariant()}.png").Value;
        var frame = new FormatConvertedBitmap(
            BitmapDecoder.Create((Stream)png!, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        return (pixels, frame.PixelWidth, frame.PixelHeight);
    }

    [Fact]
    public void Optional_real_screenshot_scan_recognizes_left_panel_recipes()
    {
        var path = Environment.GetEnvironmentVariable("POE_RUNE_SCREENSHOT");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var scan = RuneshapeScreenScanner.ScanImageFile(path);
        Assert.Equal(4, scan.Rows.Count);
        // 장갑과 장화는 룬 순서가 같아서 둘 다 나온다.
        Assert.Equal(["고유 투구", "고유 장갑", "고유 장화", "고유 장갑", "고유 장화", "고유 갑옷"],
            scan.Rows.SelectMany(r => r.Recipes).Select(r => r.Reward));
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

    [Theory]
    [InlineData(0, null, 0, true)]
    [InlineData(3, "RemnantRuneFire", 2, true)]
    [InlineData(5, "RemnantRuneFire", 2, true)]   // 룬이 슬롯보다 적은 조합도 된다
    [InlineData(2, "RemnantRuneFire", 2, false)]  // 슬롯보다 긴 조합은 안 된다
    [InlineData(3, "RemnantRuneFire", 1, false)]  // 룬은 있지만 자리가 다르다
    [InlineData(5, "RemnantRuneFire", 4, false)]  // 조합 길이를 넘는 자리
    [InlineData(3, "RemnantRuneFire", 0, true)]   // 자리를 모르면 들어 있기만 하면 된다
    [InlineData(3, "RemnantRuneMoon", 0, false)]
    public void Recipe_fits_remnant_by_slot_count_and_inscribed_rune_position(int slots, string? rune, int position, bool expected)
    {
        var recipe = new RuneshapeRecipe("보상", "기타", ["RemnantRuneCold", "RemnantRuneFire", "RemnantRuneStone"], "", "보상", 1);
        Assert.Equal(expected, recipe.FitsRemnant(slots, rune, position));
    }

    [Fact]
    public void Remnant_filter_searches_the_whole_catalog_and_resets()
    {
        var scan = new RuneshapeScanResult([new([new("RemnantRuneCelestial", 0.9)], [Recipe("고유 투구")])]);
        var vm = new RuneshapeViewModel(RuneshapeCatalog.BuiltIn, CurrencyCatalog.Empty, initialScan: scan);

        vm.SlotCountIndex = 1; // 2칸
        vm.InscribedRuneIndex = vm.InscribedRunes.ToList().FindIndex(r => r.Id == "RemnantRuneAdaptive");
        vm.InscribedPosition = 1;
        Assert.False(vm.OnlyOnScreen);
        Assert.Contains(vm.Recipes, r => r.Reward == "제왕의 오브");              // 적응형 → 달
        Assert.DoesNotContain(vm.Recipes, r => r.Reward == "방어구 장인의 고철 x4"); // 달 → 적응형
        Assert.All(vm.Recipes, r =>
        {
            Assert.Equal(2, r.Recipe.Runes.Count);
            Assert.Equal([true, false], r.RuneBadges.Select(b => b.IsMatched));
        });
        Assert.Contains("2칸 유적 · 적응형 룬 1번째", vm.SummaryText);

        // 슬롯을 줄여 고른 자리가 없어지면 자리만 '모름'으로 돌아간다.
        vm.SlotCountIndex = 4; // 5칸
        vm.InscribedPosition = 5;
        vm.SlotCountIndex = 2; // 3칸
        Assert.Equal(0, vm.InscribedPosition);
        Assert.Equal(["모름", "1번째", "2번째", "3번째"], vm.InscribedPositions);

        vm.ClearFiltersCommand.Execute(null);
        Assert.False(vm.HasInscribedRune);
        Assert.Equal(11, vm.InscribedPositions.Count);
        Assert.Equal(RuneshapeCatalog.BuiltIn.Recipes.Count, vm.Recipes.Count);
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
