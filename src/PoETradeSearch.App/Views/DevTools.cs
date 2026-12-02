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
        if (s >= 0 && s + 1 < args.Length)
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
