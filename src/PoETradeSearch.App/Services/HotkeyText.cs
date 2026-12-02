using System.Windows.Input;
using PoETradeSearch.App.Native;

namespace PoETradeSearch.App.Services;

/// <summary>WPF 키, RegisterHotKey 값, 사용자에게 보이는 글자("Ctrl+D") 사이를 변환한다.</summary>
public static class HotkeyText
{
    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    public static uint ToModifiers(ModifierKeys modifiers)
    {
        uint m = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) m |= NativeMethods.MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Alt)) m |= NativeMethods.MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Shift)) m |= NativeMethods.MOD_SHIFT;
        return m;
    }

    /// <summary>
    /// 글자 키 하나만 쓰면 채팅 중에도 눌리므로 F1~F12 말고는 조합키가 필요하다.
    /// Ctrl+C / Ctrl+V는 이 도구가 게임에 Ctrl+Alt+C를 보내기 때문에 막는다.
    /// </summary>
    public static bool IsAllowed(uint modifiers, Key key)
    {
        bool function = key is >= Key.F1 and <= Key.F12;
        if (modifiers == 0 && !function)
            return false;
        if (modifiers == NativeMethods.MOD_CONTROL && key is Key.C or Key.V)
            return false;
        return true;
    }

    public static string Describe(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>();
        if ((modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        parts.Add(KeyName(KeyInterop.KeyFromVirtualKey((int)virtualKey)));
        return string.Join("+", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (int)(key - Key.NumPad0),
        Key.OemTilde => "`",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemPipe => "\\",
        _ => key.ToString(),
    };
}
