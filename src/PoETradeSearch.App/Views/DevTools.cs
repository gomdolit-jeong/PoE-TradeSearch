using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 게임 없이 창을 확인하는 개발용 옵션:
/// "--item 파일"은 파일에 담긴 아이템 글자로 검색 창을 연다.
/// "--snapshot 폴더"는 창들을 PNG로 저장하고 종료한다(화면이 잠겨 있어도 동작).
/// "--install-update"는 새 릴리스를 찾자마자 업데이트 버튼을 누른다.
/// "--map-explorer"는 지도 탐색기를 연다(--snapshot과 같이 쓰면 판매자 찾기와 정규식 화면도 저장).
/// "--map-poe2 waystone|tablet"을 같이 주면 PoE2 카카오 서버의 경로석/서판 화면을 저장하고 원래 서버로 되돌린다.
/// </summary>
internal static class DevTools
{
    public static async Task RunCommandLineAsync(Window main, MainViewModel vm, Func<Window?> searchWindow)
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--item");
        if (i >= 0 && i + 1 < args.Length && File.Exists(args[i + 1]))
            await vm.ShowItemAsync(await File.ReadAllTextAsync(args[i + 1]));

        // 클릭 없이 업데이트 버튼을 실행한다(낮은 버전 빌드로 업데이트 흐름을 시험할 때).
        if (args.Contains("--install-update") && vm.InstallUpdateCommand.CanExecute(null))
            await vm.InstallUpdateCommand.ExecuteAsync(null);

        int s = Array.IndexOf(args, "--snapshot");
        bool snapshot = s >= 0 && s + 1 < args.Length;
        if (args.Contains("--map-explorer"))
        {
            vm.OpenMapExplorerCommand.Execute(null);
            if (snapshot && Application.Current.Windows.OfType<MapExplorerWindow>().FirstOrDefault() is { } explorer)
            {
                int k = Array.IndexOf(args, "--map-poe2");
                if (k >= 0 && k + 1 < args.Length)
                    await SnapshotPoe2ExplorerAsync(explorer, args[s + 1], args[k + 1] == "tablet");
                else
                    await SnapshotMapExplorerAsync(explorer, args[s + 1]);
            }
        }

        if (snapshot)
        {
            await Task.Delay(TimeSpan.FromSeconds(6)); // 검색이 끝나기를 기다린다
            Directory.CreateDirectory(args[s + 1]);
            SaveSnapshot(main, Path.Combine(args[s + 1], "main.png"));
            if (searchWindow() is { } search)
                SaveSnapshot(search, Path.Combine(args[s + 1], "search.png"));
            foreach (Window w in Application.Current.Windows)
                if (w is StatusOverlay overlay && overlay.IsVisible)
                    SaveSnapshot(overlay, Path.Combine(args[s + 1], "overlay.png"));
            main.Close();
        }
    }

    // 판매자 찾기를 실제로 한 번 돌리고, 정규식 화면은 예시 조건(옵션 몇 개, 최소값)으로 저장한다.
    private static async Task SnapshotMapExplorerAsync(MapExplorerWindow window, string folder)
    {
        Directory.CreateDirectory(folder);
        var explorer = window.ViewModel;
        await Task.Delay(TimeSpan.FromSeconds(2)); // 옵션 목록 불러오기
        await explorer.FindSellersAsync();
        SaveSnapshot(window, Path.Combine(folder, "map-sellers.png"));

        // 영향도 예시 조건(엘더 중 박멸자)으로 한 번 찾아 저장하고 영향 선택을 되돌린다.
        if (explorer.HasInfluence && explorer.ImplicitChoices.FirstOrDefault(c => c.Label == "엘더") is { } elder)
        {
            elder.SelectedVariant = elder.VariantOptions.FirstOrDefault(o => o.Text == "박멸자") ?? elder.SelectedVariant;
            elder.IsChecked = true;
            await explorer.FindSellersAsync();
            SaveSnapshot(window, Path.Combine(folder, "map-implicit.png"));
            elder.SelectedVariant = elder.VariantOptions.FirstOrDefault();
            elder.IsChecked = false;
        }

        explorer.RegexTab = true;
        foreach (var row in explorer.VisibleMods.Take(5))
            row.IsAvoid = true;
        foreach (var row in explorer.VisibleMods.Where(r => r.Entry.English.Contains("Mirage") || r.Entry.English.Contains("Evocator")))
            row.IsWant = true;
        if (explorer.RegexHeaders.FirstOrDefault() is { } atlas)
            atlas.MinText = "80";
        await Task.Delay(300);
        SaveSnapshot(window, Path.Combine(folder, "map-regex.png"));
        window.Close();
    }

    // PoE2 경로석/서판: 서버를 PoE2 카카오로 바꿔 판매자를 찾고 정규식 화면(옵션 목록)을 저장한다.
    // 조건은 건드리지 않고, 끝나면 원래 서버로 되돌린다(메인 창 서버 설정도 같이 돌아온다).
    private static async Task SnapshotPoe2ExplorerAsync(MapExplorerWindow window, string folder, bool tablet)
    {
        Directory.CreateDirectory(folder);
        var explorer = window.ViewModel;
        var original = explorer.Server;
        await Task.Delay(TimeSpan.FromSeconds(1));
        await explorer.ChangeServerAsync(PoETradeSearch.Core.Trade.TradeServer.Kakao2);
        if (explorer.TabletMode != tablet)
            explorer.TabletMode = tablet;
        await Task.Delay(TimeSpan.FromSeconds(3)); // 옵션 목록 불러오기
        await explorer.FindSellersAsync();
        var name = tablet ? "tablet" : "waystone";
        SaveSnapshot(window, Path.Combine(folder, $"{name}-sellers.png"));
        explorer.RegexTab = true;
        await Task.Delay(300);
        SaveSnapshot(window, Path.Combine(folder, $"{name}-regex.png"));
        await explorer.ChangeServerAsync(original);
        window.Close();
    }

    private static void SaveSnapshot(Window window, string path)
    {
        if (window.Content is not FrameworkElement root)
            return;
        root.UpdateLayout();
        // "화면 크기" 배율(LayoutTransform)까지 넣어서 PNG가 화면과 같게 한다.
        var size = root.LayoutTransform.TransformBounds(new Rect(root.RenderSize)).Size;
        if (size.Width < 1 || size.Height < 1)
            return;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        // 투명한 창 모서리가 검게 나오지 않도록 불투명한 배경을 깐다.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(size));
        }
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
