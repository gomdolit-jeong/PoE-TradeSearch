namespace PoETradeSearch.Core.Parsing;

/// <summary>아이템이 나온 게임. 두 게임은 실행 파일 이름이 같아서 창 제목이나 복사 글자로 구분한다.</summary>
public enum GameVersion
{
    Poe1,
    Poe2,
}

public static class GameDetector
{
    /// <summary>PoE2 창 제목은 "Path of Exile 2", PoE1은 "Path of Exile"이다(카카오 클라이언트도 같다).</summary>
    public static GameVersion? FromWindowTitle(string? title) =>
        title is null ? null
        : title.StartsWith("Path of Exile 2", StringComparison.OrdinalIgnoreCase) ? GameVersion.Poe2
        : title.StartsWith("Path of Exile", StringComparison.OrdinalIgnoreCase) ? GameVersion.Poe1
        : null;

    // PoE2 복사 글자에만 있는 줄. 요구 사항이 한 줄("요구 사항: 레벨 11, 21 힘")이고, 홈은 "S"로 적는다.
    private static readonly string[] Poe2Markers =
    [
        "\n요구 사항: ", "\nRequires: ", "\n홈: S", "\nSockets: S", " (rune)",
        "아이템 종류: 경로석", "Item Class: Waystones",
        "아이템 종류: 서판", "Item Class: Tablet",
    ];

    // PoE1 복사 글자에만 있는 줄: 요구 사항이 여러 줄("요구사항:" / "Requirements:" 머리 줄).
    private static readonly string[] Poe1Markers = ["\n요구사항:", "\nRequirements:"];

    /// <summary>복사 글자만 보고 게임을 짐작한다. 화폐처럼 표시가 없으면 null.</summary>
    public static GameVersion? FromItemText(string text)
    {
        var normalized = text.Replace("\r\n", "\n");
        if (Poe2Markers.Any(m => normalized.Contains(m, StringComparison.Ordinal)))
            return GameVersion.Poe2;
        if (Poe1Markers.Any(m => normalized.Contains(m, StringComparison.Ordinal)))
            return GameVersion.Poe1;
        return null;
    }
}
