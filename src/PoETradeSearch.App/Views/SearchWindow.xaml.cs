using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 검색 창. 상태와 명령은 모두 <see cref="SearchViewModel"/>에 있고, 이 클래스는 창 자체에 관한 것만
/// 한다: 위치, 크기 배율, 끌기, 닫기.
/// </summary>
public partial class SearchWindow : Window
{
    // 100%일 때 창 크기(XAML과 같음).
    private const double BaseWidth = 480, BaseHeight = 740, BaseMinWidth = 440, BaseMinHeight = 400, ExchangeHeight = 290;
    private bool _closing;

    public SearchWindow(SearchViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        // 바깥(게임이나 다른 창)을 누르면 Esc처럼 닫힌다.
        // 드롭다운과 툴팁은 이 창의 팝업이라 창을 벗어난 것으로 치지 않는다.
        Deactivated += (_, _) => { if (!_closing) Close(); };
        Closing += (_, _) => _closing = true;
        Closed += (_, _) => viewModel.Cancel();
        Loaded += async (_, _) => await viewModel.SearchAsync();
    }

    public SearchViewModel ViewModel { get; }

    /// <summary>글자와 컨트롤 배율("화면 크기" 설정)을 적용하고 창이 화면 안에 있게 한다.</summary>
    public void ApplyScale(double scale)
    {
        RootBorder.LayoutTransform = scale == 1.0 ? Transform.Identity : new ScaleTransform(scale, scale);
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(BaseMinWidth * scale, area.Width);
        // 파우스트 아이템은 시세만 보여주므로 결과 자리가 필요 없다.
        double baseHeight = ViewModel.IsExchangeItem ? ExchangeHeight : BaseHeight;
        double baseMinHeight = Math.Min(BaseMinHeight, baseHeight);
        MinHeight = Math.Min(baseMinHeight * scale, area.Height);
        Width = Math.Min(BaseWidth * scale, area.Width);
        Height = Math.Min(baseHeight * scale, area.Height);
    }

    /// <summary>창을 마우스 커서 옆에 놓는다. 화면 작업 영역 밖으로는 나가지 않는다.</summary>
    public void PlaceNearCursor()
    {
        Native.NativeMethods.GetCursorPos(out var p);
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
        var cursor = new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY);
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(cursor.X + 24, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(cursor.Y - 120, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    /// <summary>리그 표시를 눌렀다: 이 서버의 리그 목록을 띄우고, 고르면 그 리그에서 다시 찾는다.</summary>
    private void LeagueButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanChangeLeague)
            return;
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = (UIElement)sender,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            LayoutTransform = RootBorder.LayoutTransform, // 화면 크기 배율을 메뉴에도
        };
        foreach (var league in ViewModel.Leagues)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = league.Text == league.Id ? league.Text : $"{league.Text}  ({league.Id})",
                IsCheckable = false,
                IsChecked = league.Id == ViewModel.LeagueId,
                FontWeight = league.Id == ViewModel.LeagueId ? FontWeights.Bold : FontWeights.Normal,
            };
            if (SearchViewModel.IsHardcoreLeague(league.Id))
                item.Foreground = Palette.Danger;
            item.Click += async (_, _) => await ViewModel.ChangeLeagueAsync(league);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
