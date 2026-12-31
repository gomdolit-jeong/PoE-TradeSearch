using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PoETradeSearch.App.Native;
using PoETradeSearch.App.Services;
using PoETradeSearch.App.ViewModels;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 설정 창. 설정, 데이터, 검색 흐름은 <see cref="MainViewModel"/>에 있고, 이 클래스는 실제 창이 필요한
/// 부분만 한다: 전역 단축키(창 핸들이 필요), 키보드로 새 단축키 받기,
/// 검색 창 열기, "실행 중" 표시.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new(AppSettings.Load());
    private readonly StatusOverlay _overlay;
    private GlobalHotkey? _hotkey;
    private GlobalHotkey? _runeshapeHotkey;
    private SearchWindow? _searchWindow;
    private RuneshapeWindow? _runeshapeWindow;
    private MapExplorerWindow? _mapExplorer;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _overlay = new StatusOverlay { DataContext = _vm };
        if (Settings.OverlayLeft is { } left && Settings.OverlayTop is { } top)
            _overlay.Position = new Point(left, top);
        _overlay.Moved += p =>
        {
            Settings.OverlayLeft = p.X;
            Settings.OverlayTop = p.Y;
            Settings.Save();
        };

        _vm.SearchRequested += OpenSearchWindow;
        _vm.MapExplorerRequested += OpenMapExplorer;
        _vm.RuneshapeRequested += OpenRuneshapeWindow;
        _vm.LoginRequested += OpenLoginWindow;
        _vm.ExitRequested += Close;
        _vm.PropertyChanged += Vm_PropertyChanged;

        SourceInitialized += (_, _) =>
        {
            RegisterHotkey();
            UpdateRuneshapeHotkeyText();
            _foregroundTimer.Tick += (_, _) => CheckForeground();
            _foregroundTimer.Start();
            CheckForeground();
            SyncRuneshapeHotkey();
        };
        Loaded += async (_, _) =>
        {
            await _vm.InitializeAsync();
            await DevTools.RunCommandLineAsync(this, _vm, () => _searchWindow);
        };
        // 사용자가 이 창으로 돌아올 때마다 확인한다(예: 게임을 켠 뒤).
        Activated += (_, _) => _vm.CheckRunningGameElevation();
        Closed += (_, _) =>
        {
            _vm.Stop();
            _foregroundTimer.Stop();
            _hotkey?.Dispose();
            _runeshapeHotkey?.Dispose();
            Application.Current.Shutdown();
        };
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ShowOverlay):
                UpdateOverlay();
                break;
            case nameof(MainViewModel.SelectedScale):
                _searchWindow?.ApplyScale(_vm.SelectedScale.Value);
                _runeshapeWindow?.ApplyScale(_vm.SelectedScale.Value);
                break;
            case nameof(MainViewModel.SelectedServer):
            case nameof(MainViewModel.OnlyInGame):
                SyncRuneshapeHotkey();
                break;
        }
    }

    private void UpdateOverlay()
    {
        // PoE(또는 표시를 옮기는 중인 이 앱 창) 위에서만 보이고, 다른 게임 중에는 숨긴다.
        if (_vm.ShowOverlay && _overlayContextInFront)
        {
            if (!_overlay.IsVisible)
                _overlay.ShowBadge();
        }
        else
        {
            _overlay.Hide();
        }
    }

    // ---------------- 앞에 있는 창 ----------------

    private readonly DispatcherTimer _foregroundTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private IntPtr _lastForeground;
    private bool _overlayContextInFront;
    private Core.Parsing.GameVersion? _foregroundGame;
    private bool _editingRuneshapeHotkey;

    /// <summary>1초에 몇 번 앞에 있는 창을 확인한다. 창이 바뀔 때만 프로세스를 찾아본다.</summary>
    private void CheckForeground()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == _lastForeground)
            return;
        _lastForeground = hwnd;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        bool inFront;
        Core.Parsing.GameVersion? fgGame;
        if (pid == Environment.ProcessId)
        {
            inFront = true;
            fgGame = null;
        }
        else
        {
            string? name = null;
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { }
            var fg = new ForegroundInfo(NativeMethods.GetForegroundWindowTitle(), pid, name, null);
            inFront = fg.IsGame;
            fgGame = fg.IsGame ? fg.Game : null;
        }

        _foregroundGame = fgGame;
        _vm.ForegroundGame = fgGame;
        SyncRuneshapeHotkey();

        if (inFront == _overlayContextInFront)
            return;
        _overlayContextInFront = inFront;
        UpdateOverlay();
    }

    private void MoveOverlayButton_Click(object sender, RoutedEventArgs e) => _overlay.BeginMove();

    private void OpenLoginWindow(Core.Parsing.ClientLanguage language)
    {
        var dialog = new TradeLoginWindow(language) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.SessionId is { Length: > 0 } sessionId)
            _vm.CompleteLogin(language, sessionId);
    }

    private void ResetOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        Settings.OverlayLeft = Settings.OverlayTop = null;
        Settings.Save();
        _overlay.Position = null;
    }

    /// <summary>검색 창은 한 번에 하나: 단축키를 새로 누르면 이전 창을 바꾼다.</summary>
    private void OpenSearchWindow(SearchViewModel search)
    {
        _searchWindow?.Close();
        _searchWindow = new SearchWindow(search) { Owner = null };
        _searchWindow.Closed += (s, _) => { if (ReferenceEquals(_searchWindow, s)) _searchWindow = null; };
        _searchWindow.ApplyScale(_vm.SelectedScale.Value);
        _searchWindow.PlaceNearCursor();
        _searchWindow.Show();
        _searchWindow.Activate();
    }

    private IntPtr _runeshapeGameHwnd;

    /// <summary>룬형태 조합 오버레이 창. 화면에서 조합을 인식했으면 게임 패널 옆에, 아니면 커서 옆에 띄운다.</summary>
    private void OpenRuneshapeWindow(RuneshapeViewModel vm)
    {
        _runeshapeWindow?.Close();
        _runeshapeWindow = new RuneshapeWindow(vm) { Owner = null };
        _runeshapeWindow.Closed += (s, _) =>
        {
            if (ReferenceEquals(_runeshapeWindow, s))
            {
                _runeshapeWindow = null;
                SyncRuneshapeHotkey();
            }
        };
        _runeshapeWindow.ApplyScale(_vm.SelectedScale.Value);
        if (!vm.HasScannedRunes || !_runeshapeWindow.PlaceBesideGamePanel(_runeshapeGameHwnd))
            _runeshapeWindow.PlaceNearCursor();
        _runeshapeWindow.Show();
        _runeshapeWindow.Activate();
        SyncRuneshapeHotkey();
    }

    /// <summary>지도 탐색기는 하나만 띄운다. 이미 열려 있으면 앞으로 가져온다.</summary>
    private void OpenMapExplorer(MapExplorerViewModel explorer)
    {
        if (_mapExplorer is not null)
        {
            if (_mapExplorer.WindowState == WindowState.Minimized)
                _mapExplorer.WindowState = WindowState.Normal;
            _mapExplorer.Activate();
            return;
        }
        _mapExplorer = new MapExplorerWindow(explorer);
        _mapExplorer.Closed += (_, _) => _mapExplorer = null;
        _mapExplorer.ApplyScale(_vm.SelectedScale.Value);
        _mapExplorer.Show();
    }

    // ---------------- 단축키 ----------------

    private AppSettings Settings => _vm.Settings;
    private string HotkeyDescription => HotkeyText.Describe(Settings.HotkeyModifiers, Settings.HotkeyKey);
    private string RuneshapeHotkeyDescription => HotkeyText.Describe(Settings.RuneshapeHotkeyModifiers, Settings.RuneshapeHotkeyKey);

    private bool RegisterHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _vm.HotkeyText = HotkeyDescription;
        HotkeyBox.Text = HotkeyDescription;
        try
        {
            _hotkey = new GlobalHotkey(this, Settings.HotkeyModifiers, Settings.HotkeyKey, HotkeyDescription);
            _hotkey.Pressed += async (_, _) => await _vm.OnHotkeyAsync();
            _vm.StatusText = $"대기 중 — 게임에서 아이템에 마우스를 올리고 {HotkeyDescription}를 누르세요";
            return true;
        }
        catch (Exception ex)
        {
            _vm.StatusText = $"단축키 {HotkeyDescription}를 등록하지 못했습니다. 다른 프로그램이 쓰고 있을 수 있어요. 다른 조합으로 바꿔 주세요.";
            Log.Error("단축키 등록 실패", ex);
            return false;
        }
    }

    private void UpdateRuneshapeHotkeyText()
    {
        _vm.RuneshapeHotkeyText = RuneshapeHotkeyDescription;
        if (!_editingRuneshapeHotkey)
            RuneshapeHotkeyBox.Text = RuneshapeHotkeyDescription;
    }

    /// <summary>
    /// PoE2가 앞에 있을 때만 룬 조합 전역 단축키를 등록하고, PoE1이나 다른 창에서는 풀어둔다.
    /// </summary>
    private void SyncRuneshapeHotkey()
    {
        UpdateRuneshapeHotkeyText();
        bool want = !_editingRuneshapeHotkey
            && _vm.ShouldActivateRuneshapeHotkey(_foregroundGame, _runeshapeWindow is not null);
        if (!want)
        {
            _runeshapeHotkey?.Dispose();
            _runeshapeHotkey = null;
            return;
        }
        if (_runeshapeHotkey is not null && _runeshapeHotkey.Description == RuneshapeHotkeyDescription)
            return;
        RegisterRuneshapeHotkey();
    }

    private bool RegisterRuneshapeHotkey()
    {
        _runeshapeHotkey?.Dispose();
        _runeshapeHotkey = null;
        UpdateRuneshapeHotkeyText();
        try
        {
            _runeshapeHotkey = new GlobalHotkey(this, Settings.RuneshapeHotkeyModifiers, Settings.RuneshapeHotkeyKey, RuneshapeHotkeyDescription);
            _runeshapeHotkey.Pressed += (_, _) =>
            {
                if (_runeshapeWindow is not null)
                {
                    _runeshapeWindow.Close();
                    return;
                }
                if (_vm.ShouldHandleRuneshapeHotkey())
                {
                    var fg = NativeMethods.GetForegroundWindow();
                    _runeshapeGameHwnd = _foregroundGame == Core.Parsing.GameVersion.Poe2 ? fg : IntPtr.Zero;
                    _vm.OpenRuneshapeFromGame(_runeshapeGameHwnd);
                }
            };
            return true;
        }
        catch (Exception ex)
        {
            RuneshapeHotkeyHintText.Text = $"{RuneshapeHotkeyDescription} 등록 실패";
            Log.Warn($"룬 조합 단축키({RuneshapeHotkeyDescription}) 등록 실패: {ex.Message}");
            return false;
        }
    }

    // 칸에 포커스가 있는 동안은 전역 단축키를 풀어서, 지금 조합을 눌러도 칸으로 들어오게 한다.
    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        HotkeyBox.Text = "키 조합을 누르세요...";
        HotkeyHintText.Text = "Esc: 취소";
    }

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        HotkeyHintText.Text = "아이템 시세 검색";
        if (_hotkey is null)
            RegisterHotkey();
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            ClearHotkeyFocus(); // 이전 단축키를 되돌린다
            return;
        }
        if (HotkeyText.IsModifierKey(key))
            return; // 실제 키를 기다린다

        uint modifiers = HotkeyText.ToModifiers(Keyboard.Modifiers);
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (!HotkeyText.IsAllowed(modifiers, key))
        {
            HotkeyBox.Text = "Ctrl/Alt/Shift와 함께, 또는 F1~F12";
            return;
        }
        if (modifiers == Settings.RuneshapeHotkeyModifiers && vk == Settings.RuneshapeHotkeyKey)
        {
            HotkeyHintText.Text = "룬 조합 키와 같은 조합은 쓸 수 없습니다";
            ClearHotkeyFocus();
            return;
        }

        var previous = (Settings.HotkeyModifiers, Settings.HotkeyKey);
        Settings.HotkeyModifiers = modifiers;
        Settings.HotkeyKey = vk;
        if (RegisterHotkey())
        {
            Settings.Save();
        }
        else
        {
            (Settings.HotkeyModifiers, Settings.HotkeyKey) = previous;
            RegisterHotkey();
        }
        ClearHotkeyFocus();
    }

    private void ClearHotkeyFocus()
    {
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, this);
    }

    private void HotkeyResetButton_Click(object sender, RoutedEventArgs e)
    {
        Settings.HotkeyModifiers = AppSettings.DefaultHotkeyModifiers;
        Settings.HotkeyKey = AppSettings.DefaultHotkeyKey;
        Settings.Save();
        RegisterHotkey();
    }

    private void RuneshapeHotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _editingRuneshapeHotkey = true;
        _runeshapeHotkey?.Dispose();
        _runeshapeHotkey = null;
        RuneshapeHotkeyBox.Text = "키 조합을 누르세요...";
        RuneshapeHotkeyHintText.Text = "Esc: 취소";
    }

    private void RuneshapeHotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _editingRuneshapeHotkey = false;
        RuneshapeHotkeyHintText.Text = "PoE2 전용";
        SyncRuneshapeHotkey();
    }

    private void RuneshapeHotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            ClearHotkeyFocus();
            return;
        }
        if (HotkeyText.IsModifierKey(key))
            return;

        uint modifiers = HotkeyText.ToModifiers(Keyboard.Modifiers);
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (!HotkeyText.IsAllowed(modifiers, key))
        {
            RuneshapeHotkeyBox.Text = "Ctrl/Alt/Shift와 함께, 또는 F1~F12";
            return;
        }
        if (modifiers == Settings.HotkeyModifiers && vk == Settings.HotkeyKey)
        {
            RuneshapeHotkeyHintText.Text = "검색 키와 같은 조합은 쓸 수 없습니다";
            ClearHotkeyFocus();
            return;
        }

        // 키가 사용 가능한지 한 번 시험 등록해 보고, PoE2가 아니면 바로 다시 풀어준다.
        var previous = (Settings.RuneshapeHotkeyModifiers, Settings.RuneshapeHotkeyKey);
        Settings.RuneshapeHotkeyModifiers = modifiers;
        Settings.RuneshapeHotkeyKey = vk;
        if (RegisterRuneshapeHotkey())
        {
            Settings.Save();
        }
        else
        {
            (Settings.RuneshapeHotkeyModifiers, Settings.RuneshapeHotkeyKey) = previous;
        }
        _editingRuneshapeHotkey = false;
        SyncRuneshapeHotkey();
        ClearHotkeyFocus();
    }

    private void RuneshapeHotkeyResetButton_Click(object sender, RoutedEventArgs e)
    {
        Settings.RuneshapeHotkeyModifiers = AppSettings.DefaultRuneshapeHotkeyModifiers;
        Settings.RuneshapeHotkeyKey = AppSettings.DefaultRuneshapeHotkeyKey;
        Settings.Save();
        _runeshapeHotkey?.Dispose();
        _runeshapeHotkey = null;
        SyncRuneshapeHotkey();
    }
}
