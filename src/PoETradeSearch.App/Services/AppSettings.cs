using System.IO;
using System.Text.Json;

namespace PoETradeSearch.App.Services;

/// <summary>%LOCALAPPDATA%\PoETradeSearch\settings.json에 저장되는 사용자 설정.</summary>
public sealed class AppSettings
{
    public const uint DefaultHotkeyModifiers = 0x0002; // MOD_CONTROL
    public const uint DefaultHotkeyKey = 0x44;         // D
    public const uint DefaultRuneshapeHotkeyModifiers = 0x0002; // MOD_CONTROL
    public const uint DefaultRuneshapeHotkeyKey = 0x52;         // R

    public string? League { get; set; }

    /// <summary>PoE2 리그. PoE1과 따로 기억해서 두 게임을 번갈아 써도 리그가 섞이지 않는다.</summary>
    public string? Poe2League { get; set; }

    /// <summary>"kakao" 또는 "global". 복사한 아이템의 언어에 맞춰 자동으로 바뀐다.</summary>
    public string? Server { get; set; }

    /// <summary>RegisterHotKey 조합키(MOD_ALT/MOD_CONTROL/MOD_SHIFT)와 가상 키 코드.</summary>
    public uint HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;
    public uint HotkeyKey { get; set; } = DefaultHotkeyKey;

    /// <summary>PoE2 룬형태 조합 오버레이 전역 단축키(기본 Ctrl+R).</summary>
    public uint RuneshapeHotkeyModifiers { get; set; } = DefaultRuneshapeHotkeyModifiers;
    public uint RuneshapeHotkeyKey { get; set; } = DefaultRuneshapeHotkeyKey;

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

    /// <summary>지도 탐색기에서 마지막으로 쓴 조건.</summary>
    public MapExplorerSettings MapExplorer { get; set; } = new();

    /// <summary>PoE2 경로석 탐색기 설정(지도와 따로 저장).</summary>
    public MapExplorerSettings WaystoneExplorer { get; set; } = new() { ModCount = 6, TierMin = 15 };

    /// <summary>PoE2 서판 탐색기 설정.</summary>
    public MapExplorerSettings TabletExplorer { get; set; } = new() { ModCount = 0, TierMin = null };

    /// <summary>지도 탐색기에서 마지막으로 본 PoE2 화면: "waystone" 또는 "tablet".</summary>
    public string? Poe2MapKind { get; set; }

    public sealed class MapExplorerSettings
    {
        /// <summary>판매자 찾기: 옵션 개수(6, 8, 0 = 상관없음).</summary>
        public int ModCount { get; set; } = 8;
        public int? TierMin { get; set; } = 16;
        public int? TierMax { get; set; }
        /// <summary>판매자 찾기의 머리 줄 최소값(거래소 필터 id → 값).</summary>
        public Dictionary<string, int> TradeMins { get; set; } = [];
        /// <summary>판매자 찾기에서 발도 지도(반짝이)를 뺀다.</summary>
        public bool ExcludeValdo { get; set; } = true;
        /// <summary>판매자 찾기의 베이스(서판 종류, 영문 이름). null이면 전체.</summary>
        public string? BaseType { get; set; }

        /// <summary>정규식: "ko" 또는 "en". null이면 영문.</summary>
        public string? RegexLanguage { get; set; }
        /// <summary>정규식에서 피할 옵션(거래소 영문 문구).</summary>
        public List<string> Avoid { get; set; } = [];
        /// <summary>정규식에서 원하는 옵션(거래소 영문 문구)과, 모두 있어야 하는지(false = 하나라도).</summary>
        public List<string> Want { get; set; } = [];
        public bool WantAll { get; set; }
        /// <summary>정규식의 머리 줄 최소값(머리 줄 id → 값).</summary>
        public Dictionary<string, int> RegexMins { get; set; } = [];
        /// <summary>정규식의 머리 줄 최소값을 하나라도 맞으면 되는지(false = 모두).</summary>
        public bool HeaderAny { get; set; }
    }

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
