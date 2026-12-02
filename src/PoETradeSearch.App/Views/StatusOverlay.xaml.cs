using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PoETradeSearch.App.Native;

namespace PoETradeSearch.App.Views;

/// <summary>
/// "PoE 검색기 실행 중 · Ctrl+D" 표시. 기본은 주 화면 맨 위 가운데이고, 옮기기 모드에서 사용자가
/// 다른 곳으로 끌 수 있다. 평소에는 포커스를 받지 않고 마우스 클릭이 게임으로 통과한다.
/// 창 모드 / 테두리 없는 전체 화면에서 게임 위에 보인다. 독점 전체 화면 게임은 다른 창을 모두 가린다.
/// </summary>
public partial class StatusOverlay : Window
{
    private IntPtr _hwnd;
    private Point? _position;
    private bool _moving;

    public StatusOverlay()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetClickThrough(_hwnd, true);
        };
        SizeChanged += (_, _) => Place();
    }

    /// <summary>사용자가 표시를 새 위치에 놓았다(화면 단위 left, top).</summary>
    public event Action<Point>? Moved;

    /// <summary>저장된 위치. 기본(맨 위 가운데)이면 null.</summary>
    public Point? Position
    {
        get => _position;
        set
        {
            _position = value;
            Place();
        }
    }

    public void ShowBadge()
    {
        Show();
        Place();
    }

    /// <summary>사용자가 표시를 한 번 끌 수 있게 한다. 놓으면 다시 클릭이 통과한다.</summary>
    public void BeginMove()
    {
        ShowBadge();
        _moving = true;
        NativeMethods.SetClickThrough(_hwnd, false);
        MoveHint.Visibility = Visibility.Visible;
        Badge.BorderBrush = (Brush)FindResource("Gold");
        Badge.BorderThickness = new Thickness(1);
        Badge.CornerRadius = new CornerRadius(8);
        Cursor = Cursors.SizeAll;
    }

    private void EndMove()
    {
        _moving = false;
        NativeMethods.SetClickThrough(_hwnd, true);
        MoveHint.Visibility = Visibility.Collapsed;
        Badge.BorderBrush = (Brush)FindResource("BorderStrong");
        Cursor = null;
        _position = new Point(Left, Top);
        ApplyShape();
        Moved?.Invoke(_position.Value);
    }

    private void Badge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_moving)
            return;
        DragMove(); // 버튼을 떼면 돌아온다
        EndMove();
    }

    private void Place()
    {
        var screen = SystemParameters.WorkArea;
        if (_position is { } p)
        {
            // 저장한 뒤 해상도가 바뀌었어도 화면 안에 있게 한다.
            Left = Math.Clamp(p.X, SystemParameters.VirtualScreenLeft,
                Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth));
            Top = Math.Clamp(p.Y, SystemParameters.VirtualScreenTop,
                Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight));
        }
        else
        {
            Left = screen.Left + (screen.Width - ActualWidth) / 2;
            Top = 0;
        }
        if (!_moving)
            ApplyShape();
    }

    /// <summary>화면 맨 위에 닿으면 위쪽 모서리는 평평하게, 그 밖에는 사방을 둥글게.</summary>
    private void ApplyShape()
    {
        bool atTop = Top <= SystemParameters.VirtualScreenTop + 1;
        Badge.CornerRadius = atTop ? new CornerRadius(0, 0, 8, 8) : new CornerRadius(8);
        Badge.BorderThickness = atTop ? new Thickness(1, 0, 1, 1) : new Thickness(1);
    }
}
