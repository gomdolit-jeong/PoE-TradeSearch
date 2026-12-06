using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

/// <summary>
/// "Item Class:" / "아이템 종류:" 줄을 거래소 분류 필터로 바꾼다(/api/trade/data/filters 참고).
/// 표는 game-data.json "itemCategories"에 있다(한글 이름은 카카오 거래소 분류 목록 기준).
/// </summary>
public static class ItemCategories
{
    public static string? FromItemClass(string? itemClass, GameVersion game = GameVersion.Poe1)
    {
        if (itemClass is null)
            return null;
        var key = itemClass.Trim();
        var table = game == GameVersion.Poe2 ? GameData.Current.Poe2ItemCategories : GameData.Current.ItemCategories;
        return table.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary><see cref="FromItemClass"/>와 같지만 스킬 군 주얼(아이템 종류 "주얼", PoE1)은 따로 분류한다.</summary>
    public static string? For(ParsedItem item) =>
        item.Game == GameVersion.Poe1 && ModDefaults.IsClusterJewel(item) ? "jewel.cluster" : FromItemClass(item.ItemClass, item.Game);
}
