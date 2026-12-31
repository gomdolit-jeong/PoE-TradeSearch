using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// PoE2 룬형태 조합 오버레이 창. 검색 창처럼 단축키로 커서 옆에 띄우고,
/// Esc 또는 바깥 클릭으로 닫는다(고정 ON일 때는 바깥을 클릭해도 유지).
/// </summary>
public partial class RuneshapeWindow : Window
{
    private const double BaseWidth = 560, BaseHeight = 720, BaseMinWidth = 460, BaseMinHeight = 420;
    private bool _closing;

    public RuneshapeWindow(RuneshapeViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Deactivated += (_, _) =>
        {
            if (!_closing && !ViewModel.IsPinned)
                Close();
        };
        Closing += (_, _) => _closing = true;
    }

    public RuneshapeViewModel ViewModel { get; }

    public void ApplyScale(double scale)
    {
        RootBorder.LayoutTransform = scale == 1.0 ? Transform.Identity : new ScaleTransform(scale, scale);
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(BaseMinWidth * scale, area.Width);
        MinHeight = Math.Min(BaseMinHeight * scale, area.Height);
        Width = Math.Min(BaseWidth * scale, area.Width);
        Height = Math.Min(BaseHeight * scale, area.Height);
    }

    public void PlaceNearCursor()
    {
        Native.NativeMethods.GetCursorPos(out var p);
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
        var cursor = new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY);
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(cursor.X + 24, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(cursor.Y - 120, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
