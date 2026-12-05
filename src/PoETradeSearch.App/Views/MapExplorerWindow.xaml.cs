using System.Windows;
using System.Windows.Media;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 지도 탐색기 창. 상태와 명령은 <see cref="MapExplorerViewModel"/>에 있고, 이 클래스는 창 크기 배율과
/// 닫힐 때 검색 취소만 한다.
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

    /// <summary>"화면 크기" 설정을 적용한다. 창이 화면보다 커지지 않게 한다.</summary>
    public void ApplyScale(double scale)
    {
        RootPanel.LayoutTransform = scale == 1.0 ? Transform.Identity : new ScaleTransform(scale, scale);
        var area = SystemParameters.WorkArea;
        Width = Math.Min(BaseWidth * scale, area.Width);
        Height = Math.Min(BaseHeight * scale, area.Height);
    }
}
