using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 지도 탐색기 창. 상태와 명령은 <see cref="MapExplorerViewModel"/>에 있고, 이 클래스는 창 크기 배율,
/// 서버·리그 메뉴, 닫힐 때 검색 취소만 한다.
/// </summary>
public partial class MapExplorerWindow : Window
{
    private const double BaseWidth = 1000, BaseHeight = 780;

    public MapExplorerWindow(MapExplorerViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.InitializeAsync();
        Closed += (_, _) => viewModel.Cancel();
    }

    public MapExplorerViewModel ViewModel { get; }

    /// <summary>오른쪽 위 서버·리그 표시를 누르면: 위에 서버(카카오/글로벌), 아래에 지금 서버의 리그 목록.</summary>
    private void LeagueButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = (UIElement)sender,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            LayoutTransform = RootPanel.LayoutTransform, // 화면 크기 배율을 메뉴에도
        };
        foreach (var server in ViewModel.Servers)
        {
            bool current = server == ViewModel.Server;
            var item = new MenuItem
            {
                Header = server.DisplayName,
                IsChecked = current,
                FontWeight = current ? FontWeights.Bold : FontWeights.Normal,
            };
            item.Click += async (_, _) => await ViewModel.ChangeServerAsync(server);
            menu.Items.Add(item);
        }
        if (ViewModel.Leagues.Count > 0)
            menu.Items.Add(new Separator());
        foreach (var league in ViewModel.Leagues)
        {
            bool current = league.Id == ViewModel.LeagueId;
            var item = new MenuItem
            {
                Header = league.Text == league.Id ? league.Text : $"{league.Text}  ({league.Id})",
                IsChecked = current,
                FontWeight = current ? FontWeights.Bold : FontWeights.Normal,
            };
            if (SearchViewModel.IsHardcoreLeague(league.Id))
                item.Foreground = Palette.Danger;
            item.Click += (_, _) => ViewModel.ChangeLeague(league);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>"화면 크기" 설정을 적용한다. 창이 화면보다 커지지 않게 한다.</summary>
    public void ApplyScale(double scale)
    {
        RootPanel.LayoutTransform = scale == 1.0 ? Transform.Identity : new ScaleTransform(scale, scale);
        var area = SystemParameters.WorkArea;
        Width = Math.Min(BaseWidth * scale, area.Width);
        Height = Math.Min(BaseHeight * scale, area.Height);
    }
}
