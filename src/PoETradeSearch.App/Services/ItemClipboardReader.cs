using System.Diagnostics;
using System.Windows;
using PoETradeSearch.App.Native;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.App.Services;

/// <summary>단축키를 눌렀을 때 앞에 있는 창.</summary>
public sealed record ForegroundInfo(string Title, uint ProcessId, string? ProcessName, bool? Elevated)
{
    /// <summary>
    /// PoE1 실행 파일: PathOfExile.exe, PathOfExile_x64.exe, PathOfExileSteam.exe, PathOfExile_x64Steam.exe,
    /// PathOfExile_KG.exe(카카오), PathOfExileEGS.exe(에픽)… 모두 "PathOfExile"로 시작한다.
    /// 프로세스 이름을 못 읽을 때를 대비해 창 제목도 본다.
    /// </summary>
    public bool IsGame =>
        ProcessName?.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase) == true ||
        Title.StartsWith("Path of Exile", StringComparison.OrdinalIgnoreCase);

    /// <summary>창 제목으로 본 게임("Path of Exile 2" / "Path of Exile"). 두 게임의 실행 파일 이름이 같아서 제목으로 가른다.</summary>
    public GameVersion? Game => GameDetector.FromWindowTitle(Title);

    public override string ToString() =>
        $"title='{Title}' pid={ProcessId} process={ProcessName ?? "?"} elevated={Elevated?.ToString() ?? "?"}";

    public static ForegroundInfo Current()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        string? name = null;
        try { name = Process.GetProcessById((int)pid).ProcessName; } catch { }
        return new ForegroundInfo(NativeMethods.GetForegroundWindowTitle(), pid, name, NativeMethods.IsProcessElevated(pid));
    }
}

/// <summary>
/// PoE에서 마우스 아래 아이템을 복사 키 한 번으로 복사하고 클립보드를 읽는다.
/// 단축키 한 번 = 복사 한 번이라 GGG가 외부 도구에 허용하는 범위 안이다.
/// </summary>
public static class ItemClipboardReader
{
    public static bool SelfElevated { get; } = Environment.IsPrivilegedProcess;

    /// <summary>복사된 아이템 글자. 시간 안에 아이템 같은 글자가 클립보드에 오지 않으면 null.</summary>
    /// <param name="hotkeyVk">단축키의 주 키(Ctrl+D의 D). 이 키를 뗄 때까지 기다린다.</param>
    public static async Task<string?> CopyItemUnderCursorAsync(ushort hotkeyVk, TimeSpan timeout)
    {
        // 클립보드를 비우지 않는다: Clipboard.Clear()는 몇 초씩 걸릴 수 있고(클립보드 기록, 다른 앱),
        // 그 사이 마우스가 아이템을 벗어날 수 있다. 대신 변경 번호를 기억해 두고 바뀌기를 기다린다.
        var previous = TryGetClipboardText();
        var sequenceBefore = NativeMethods.GetClipboardSequenceNumber();

        // 단축키의 주 키를 뗄 때까지 잠깐 기다린다. 그래야 게임이 Ctrl+D+C가 아니라 Ctrl+C로 받는다.
        var releaseDeadline = DateTime.UtcNow.AddMilliseconds(300);
        while (NativeMethods.IsKeyDown(hotkeyVk) && DateTime.UtcNow < releaseDeadline)
            await Task.Delay(10);
        if (NativeMethods.IsKeyDown(hotkeyVk))
            Log.Warn("단축키의 D 키가 300ms 안에 떼어지지 않아 그대로 Ctrl+C를 보냅니다");

        // Shift를 떼서 게임이 정확히 Ctrl+Alt+C로 받게 한다.
        if (NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT))
            NativeMethods.SendKeys((NativeMethods.VK_SHIFT, true));

        // Ctrl+Alt+C는 게임의 상세 복사다. 같은 글자에 옵션마다 티어와 굴림 범위("97(85-109)%")가
        // 붙고, 검색 창은 이걸 최소/최대 기본값으로 쓴다.
        bool ctrlHeld = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
        bool altHeld = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
        var keys = new List<(ushort, bool)>();
        if (!ctrlHeld) keys.Add((NativeMethods.VK_CONTROL, false));
        if (!altHeld) keys.Add((NativeMethods.VK_MENU, false));
        keys.Add((NativeMethods.VK_C, false));
        keys.Add((NativeMethods.VK_C, true));
        if (!altHeld) keys.Add((NativeMethods.VK_MENU, true));
        if (!ctrlHeld) keys.Add((NativeMethods.VK_CONTROL, true));
        var (sent, error) = NativeMethods.SendKeys([.. keys]);
        Log.Info($"Ctrl+Alt+C 전송: ctrl누름={ctrlHeld} alt누름={altHeld} 이벤트 {sent}/{keys.Count}개 성공" + (error != 0 ? $" 오류={error}" : ""));

        var started = DateTime.UtcNow;
        var deadline = started + timeout;
        string? lastSeen = null;
        bool changed = false;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
            if (NativeMethods.GetClipboardSequenceNumber() == sequenceBefore)
                continue;
            changed = true;
            var text = TryGetClipboardText();
            if (ItemTextParser.LooksLikeItem(text))
            {
                Log.Info($"클립보드에서 아이템 텍스트 확인 ({(DateTime.UtcNow - started).TotalMilliseconds:0}ms, {text!.Length}자)");
                RestoreLater(previous);
                return text;
            }
            lastSeen = text;
        }

        Log.Warn(!changed
            ? $"{timeout.TotalMilliseconds:0}ms 동안 클립보드가 바뀌지 않음 — 게임이 Ctrl+C를 받지 못했거나 마우스가 아이템 위에 없음"
            : $"클립보드에 아이템이 아닌 내용이 들어옴: {(lastSeen is null ? "(텍스트 아님)" : Shorten(lastSeen))}");
        return null;
    }

    /// <summary>
    /// 검색 창이 뜬 뒤에 사용자가 쓰던 클립보드 글자를 되돌린다. 그래서 클립보드가 느려도
    /// 검색이 늦어지지 않는다.
    /// </summary>
    private static void RestoreLater(string? previous)
    {
        if (previous is null || ItemTextParser.LooksLikeItem(previous))
            return;
        Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            var sw = Stopwatch.StartNew();
            TrySetClipboardText(previous);
            if (sw.ElapsedMilliseconds > 200)
                Log.Info($"이전 클립보드 복원에 {sw.ElapsedMilliseconds}ms 걸림");
        });
    }

    private static string Shorten(string s) => s.Length > 80 ? s[..80].Replace("\n", "\\n") + "…" : s.Replace("\n", "\\n");

    // 다른 프로세스가 클립보드를 잠깐 잠글 수 있어서 모든 접근을 예외 처리로 감싼다.
    private static string? TryGetClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch { return null; }
    }

    private static void TrySetClipboardText(string text)
    {
        // copy:false면 느린 OleFlushClipboard를 건너뛴다. 이 앱이 실행 중인 동안 글자는 그대로 남는다.
        try { Clipboard.SetDataObject(text, false); } catch { }
    }
}
