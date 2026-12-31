using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// PoE2 룬형태 조합 오버레이 창. 게임 화면에서 조합을 인식했으면 게임 패널 오른쪽에, 아니면 커서 옆에 띄우고,
/// Esc 또는 바깥 클릭으로 닫는다(고정 ON일 때는 바깥을 클릭해도 유지).
/// </summary>
public partial class RuneshapeWindow : Window
{
    private const double BaseWidth = 560, BaseHeight = 720, BaseMinWidth = 460, BaseMinHeight = 420;
    /// <summary>게임 패널의 오른쪽 끝(창 높이에 대한 비율).</summary>
    private const double PanelRightEdge = 0.55;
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

    /// <summary>게임의 '룬형태 조합' 패널을 가리지 않도록 그 오른쪽에 붙인다('다시 스캔'도 가려지지 않는다).</summary>
    public bool PlaceBesideGamePanel(IntPtr gameHwnd)
    {
        var origin = new Native.NativeMethods.POINT();
        if (!Native.NativeMethods.GetClientRect(gameHwnd, out var rect) || !Native.NativeMethods.ClientToScreen(gameHwnd, ref origin))
            return false;
        int clientWidth = rect.Right - rect.Left, clientHeight = rect.Bottom - rect.Top;
        if (clientWidth <= 0 || clientHeight <= 0)
            return false;

        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
        double left = origin.X / dpi.DpiScaleX, top = origin.Y / dpi.DpiScaleY;
        double width = clientWidth / dpi.DpiScaleX, height = clientHeight / dpi.DpiScaleY;
        Left = Math.Clamp(left + height * PanelRightEdge, left, Math.Max(left, left + width - Width));
        Top = Math.Clamp(top + height * 0.03, top, Math.Max(top, top + height - Height));
        return true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
