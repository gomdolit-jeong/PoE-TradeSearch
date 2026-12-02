using System.IO;
using System.Text.Json;

namespace PoETradeSearch.App.Services;

/// <summary>%LOCALAPPDATA%\PoETradeSearch\settings.json에 저장되는 사용자 설정.</summary>
public sealed class AppSettings
{
    public const uint DefaultHotkeyModifiers = 0x0002; // MOD_CONTROL
    public const uint DefaultHotkeyKey = 0x44;         // D

    public string? League { get; set; }

    /// <summary>"kakao" 또는 "global". 복사한 아이템의 언어에 맞춰 자동으로 바뀐다.</summary>
    public string? Server { get; set; }

    /// <summary>RegisterHotKey 조합키(MOD_ALT/MOD_CONTROL/MOD_SHIFT)와 가상 키 코드.</summary>
    public uint HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
    public uint HotkeyKey { get; set; } = DefaultHotkeyKey;

    public bool OnlyInGame { get; set; } = true;

    /// <summary>실행 중인 걸 본 게임 프로세스가 끝나면 이 앱도 닫는다.</summary>
    public bool ExitWithGame { get; set; } = true;

    /// <summary>화면 맨 위의 작은 "실행 중" 표시.</summary>
    public bool ShowOverlay { get; set; } = true;

    /// <summary>표시를 끌어다 놓은 위치(화면 단위). null이면 맨 위 가운데.</summary>
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }

    /// <summary>창과 글자 배율: 1.0 = 100%. 크거나 해상도가 높은 화면은 키우고(예: 가로 2560), 작은 화면은 줄인다.</summary>
    public double UiScale { get; set; } = 1.0;

    public static readonly double[] UiScales = [0.75, 0.85, 0.9, 1.0, 1.15, 1.3, 1.5, 1.75, 2.0];

    private static string FilePath => Path.Combine(TradeDataCache.CacheDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings()
                : new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(TradeDataCache.CacheDirectory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 설정은 편의 기능이라 저장에 실패해도 앱이 멈추면 안 된다.
        }
    }
}
