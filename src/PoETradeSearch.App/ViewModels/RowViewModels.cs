using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PoETradeSearch.Core.Data;
using PoETradeSearch.Core.Parsing;
using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.App.ViewModels;

/// <summary>검색 창의 옵션 한 줄: 체크박스, 글자, 최소/최대 칸.</summary>
public sealed partial class ModFilterRow : ObservableObject
{
    public required MatchedMod Match { get; init; }

    public bool IsMatched => Match.IsMatched;
    public string Text => Match.DisplayText;

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _minText = "";
    [ObservableProperty] private string _maxText = "";

    /// <summary>
    /// 분열된 옵션일 때: 켜면 이 옵션이 분열된 매물만, 끄면 같은 옵션을 일반 접미/접두로 찾아서
    /// 분열되지 않은 아이템도 찾는다.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FractureToggleText), nameof(Hint), nameof(HasHint))]
    private bool _searchAsFractured = true;

    /// <summary>분열된 옵션은 고정 태그 대신 줄 안에 켜고 끄는 토글이 있다.</summary>
    public bool IsFracturedMod => Match.Source[0].Type == ModType.Fractured;

    public string FractureToggleText => SearchAsFractured ? "분열" : "분열 X";

    /// <summary>일반 태그는 분열(토글이 있음)을 뺀 모든 옵션 종류에 보인다.</summary>
    public bool ShowTag => HasTag && !IsFracturedMod;

    public string Tag => Match.Option is { } option
        ? (option == 1 ? "열린 방" : "닫힌 방")
        : Match.Mercenary is { } part
        ? (part == MercenaryPart.Skill ? "스킬" : "보조")
        : Match.Source[0].Type switch
    {
        ModType.Implicit when Match.Source[0].FromCorruption => "타락 고정",
        ModType.Implicit => "고정",
        ModType.Crafted => "제작",
        ModType.Fractured => "분열",
        ModType.Enchant => "인챈트",
        ModType.Scourge => "스컬지",
        ModType.Crucible => "도가니",
        ModType.Rune => "룬",
        ModType.Desecrated => "모독",
        ModType.Imbued => "부여",
        _ => "",
    };

    public bool HasTag => Tag.Length > 0;

    // 연대기의 닫힌 방은 태그도 회색으로 보인다. 그 밖에는 Theme.xaml의 보라색 배지 그대로.
    private bool IsClosedRoom => Match.Option == 2;
    public Brush TagForeground => IsClosedRoom ? Palette.TagGrayText : Palette.ModCrafted;
    public Brush TagBackground => IsClosedRoom ? Palette.TagNeutral : Palette.TagPurple;

    /// <summary>고정 옵션(인챈트, 내재)이 먼저 오고, 아이템 자체 옵션은 따로 묶인다.</summary>
    public bool IsFixedMod => Match.Source[0].Type is ModType.Implicit or ModType.Enchant or ModType.Rune;

    /// <summary>접두어/접미어(상세 복사에서만 알 수 있다). 옵션 머리의 묶음 체크박스가 쓴다.</summary>
    public ModAffix Affix => IsFixedMod ? ModAffix.Unknown : Match.Source[0].Affix;

    /// <summary>여기서 묶음이 바뀌므로 이 줄 위에 선을 긋는다(검색 뷰모델이 정한다).</summary>
    public bool StartsNewGroup { get; set; }

    // 연대기의 닫힌 방은 태그만으로는 눈에 덜 띄어 글자도 흐린 회색으로 보인다.
    public Brush TextColor => Match.Option == 2 ? Palette.TextFaint : Match.Source[0].Type switch
    {
        ModType.Crafted or ModType.Enchant => Palette.ModCrafted,
        ModType.Fractured => Palette.ModFractured,
        _ => Palette.ModBlue,
    };

    /// <summary>"#"이 있는 옵션만 최소/최대를 받을 수 있다.</summary>
    public bool HasValue => Match.SearchValue is not null;

    /// <summary>티어 범위, "# ~ # 추가" 평균, 분열 토글 설명을 옵션 아래에 보여준다.</summary>
    public string? Hint
    {
        get
        {
            if (!Match.IsMatched)
                return Match.Option is not null
                    ? "거래소에서 이 방 이름을 찾지 못해 검색에 쓸 수 없습니다"
                    : Match.Mercenary is not null
                    ? "거래소에서 이 스킬/보조 젬 이름을 찾지 못해 검색에 쓸 수 없습니다"
                    : "거래소에서 찾을 수 없는 옵션이라 검색에 쓸 수 없습니다";
            var hints = new List<string>();
            if (Match.SearchRange is { } range && !ModDefaults.UseExactValue(Match))
            {
                // 상세 복사 머리 줄에 등급이 있으면 "1등급 범위", 없으면(고정 옵션 등) 그냥 "범위".
                var tierText = Match.Source[0].Tier is { } tier ? $"{tier}등급 범위" : "범위";
                hints.Add($"({tierText} {Format(range.Min)}~{Format(range.Max)})"); // 현재 수치는 옵션 글자에 이미 보인다
            }
            if (Match.Values.Count > 1)
                hints.Add($"{string.Join(" ~ ", Match.Values.Select(Format))}의 평균값 {Format(Match.SearchValue!.Value)}(으)로 검색합니다");
            if (IsFracturedMod)
                hints.Add(SearchAsFractured
                    ? "이 옵션이 분열된 것만 찾습니다 (왼쪽 '분열'을 누르면 일반 옵션으로도 찾음)"
                    : "분열 여부와 상관없이 이 옵션이 붙은 것을 찾습니다");
            return hints.Count > 0 ? string.Join(" · ", hints) : null;
        }
    }

    public bool HasHint => Hint is not null;

    /// <param name="sharesStat">
    /// 아이템의 다른 옵션도 같은 stat인지(단일 물리 피해 % + 복합 물리 피해 %). 거래소는 둘을 더한 값으로
    /// 거르므로, 한 옵션의 등급 최댓값을 넣으면 이 아이템 자체가 결과에서 빠진다.
    /// </param>
    public static ModFilterRow Create(MatchedMod match, ParsedItem item, bool sharesStat = false)
    {
        var value = match.SearchValue is { } v ? Format(v) : "";
        string min = value, max = "";
        if (ModDefaults.UseExactValue(match))
        {
            // 변종 개수(스킬 군 패시브, 목소리 홈)는 정확한 값으로 검색한다.
            max = value;
        }
        else if (match.SearchRange is { } range)
        {
            // 상세 복사: 이 티어의 최솟값부터. 예: "97(85-109)%"면 85~.
            // 수치가 티어 범위보다 낮을 수 있다(타락 지도 "아이템 희귀도 +9(10-20)%"). 그때도 이 아이템
            // 자체가 결과에서 빠지지 않도록 자기 수치보다 높게 잡지 않는다.
            min = Format(match.SearchValue is { } current ? Math.Min(range.Min, current) : range.Min);
            // 등급을 아는 옵션은 그 등급의 최댓값까지만 찾는다. 수치가 범위보다 높으면 자기 수치까지.
            if (match.Source[0].Tier is not null && !sharesStat)
                max = Format(match.SearchValue is { } own ? Math.Max(range.Max, own) : range.Max);
        }
        // 그 밖에는 최소 = 아이템 자체 수치. 등급을 모르는 옵션(일반 복사, 고정, 제작, 고유)의 최대는 비워 둔다.

        return new ModFilterRow
        {
            Match = match,
            Enabled = ModDefaults.EnabledByDefault(item, match),
            MinText = min,
            MaxText = max,
        };
    }

    public StatFilter? ToFilter()
    {
        if (Match.Stat is null)
            return null;
        bool asExplicit = IsFracturedMod && !SearchAsFractured;
        return new StatFilter
        {
            StatId = asExplicit ? TradeQueryBuilder.AsExplicit(Match.Stat.Id) : Match.Stat.Id,
            AlternativeIds = Match.AlternativeIds.Select(id => asExplicit ? TradeQueryBuilder.AsExplicit(id) : id).ToList(),
            AlternativeMinimums = Match.AlternativeMinimums.ToDictionary(
                a => asExplicit ? TradeQueryBuilder.AsExplicit(a.Key) : a.Key, a => a.Value),
            Enabled = Enabled,
            Min = ParseNumber(MinText),
            Max = ParseNumber(MaxText),
            Option = Match.Option,
        };
    }

    public static string Format(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    public static double? ParseNumber(string? text)
    {
        if (text is null)
            return null;
        text = text.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}

/// <summary>
/// "아이템" 줄의 토글 칩: game-data.json의 아이템 표시(분열, 결합, 작열의 총주교, ...),
/// 영향력, 또는 삿된 아이템 필터.
/// </summary>
public sealed partial class ChipViewModel : ObservableObject
{
    public enum ChipKind { Flag, Influence, Foulborn, Vestigial, MapReward }

    public required ChipKind Kind { get; init; }

    /// <summary>표시나 영향력 id("fractured", "shaper"). 삿된 아이템 칩에서는 쓰지 않는다.</summary>
    public required string Id { get; init; }

    public required string Label { get; init; }
    public string? Tooltip { get; init; }

    [ObservableProperty] private bool _isChecked;
}

/// <summary>목록에 보이는 검색 결과 하나.</summary>
public sealed class ListingView
{
    public required TradeListing Listing { get; init; }
    public required int Rank { get; init; }
    public required CurrencyCatalog Currencies { get; init; }

    /// <summary><see cref="DivineHint"/>에 쓰는 파우스트 비율. 받지 못했으면 null.</summary>
    public ExchangePrices? Rates { get; init; }

    public string PriceAmount => Listing.PriceAmount is { } a ? ModFilterRow.Format(a) : "—";

    /// <summary>파우스트 비율로 환산한 카오스 값. 결과를 다시 정렬할 때 쓴다.</summary>
    public double? ChaosValue => Rates?.ChaosValueOf(Listing.PriceAmount, Listing.PriceCurrency);

    /// <summary>
    /// 디바인이 아닌 가격이 1디바인 이상이면 "(≈1.16 디바인)". 예: 디바인이 171일 때 "199 카오스".
    /// 이런 매물은 디바인 가격 옆에서 싸 보이지만 실제로는 그렇지 않다.
    /// </summary>
    public string DivineHint =>
        Rates?.DivineChaos is { } div && ChaosValue is { } c && c >= div
        && !string.Equals(Listing.PriceCurrency, "divine", StringComparison.OrdinalIgnoreCase)
            ? $" (≈{(c / div).ToString(c / div >= 10 ? "0.#" : "0.##", System.Globalization.CultureInfo.InvariantCulture)} 디바인)"
            : "";

    // 짧은 통칭("카오스", game-data.json의 "currencyNames")을 먼저, 없으면 서버가 주는 이름.
    public string PriceCurrency => Listing.PriceCurrency is not { } c
        ? "가격 없음"
        : GameData.Current.CurrencyNames.FirstOrDefault(n => string.Equals(n.Key, c, StringComparison.OrdinalIgnoreCase)).Value
          ?? Currencies.Find(c)?.Name ?? c;

    public string? PriceIcon => Currencies.Find(Listing.PriceCurrency)?.ImageUrl;

    public string Title => string.Join(" ", new[] { Listing.Name, Listing.TypeLine }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>게임처럼 희귀도마다 다른 이름 색(마법 파랑, 희귀 노랑, 고유 주황, ...). 모르면 금색.</summary>
    public Brush TitleColor => Listing.Rarity == ItemRarity.Unknown ? Palette.Gold : Palette.Rarity(Listing.Rarity);

    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (Listing.GemLevel is { } gemLevel && Listing.ItemLevel is null or 0) parts.Add($"젬 레벨 {gemLevel}");
            if (Listing.Quality is { } quality) parts.Add($"퀄리티 {quality}%");
            if (Listing.ItemLevel is { } ilvl and > 0) parts.Add($"아이템 레벨 {ilvl}");
            if (Listing.MemoryStrands is { } strands) parts.Add($"기억 가닥 {strands}");
            if (Listing.Corrupted) parts.Add("타락");
            return string.Join("  ·  ", parts);
        }
    }

    public bool IsCorrupted => Listing.Corrupted;

    /// <summary>젬: 결과 줄에 "20레벨 · 퀄 20%"(와 "타락")를 바로 보여준다.</summary>
    public string GemInfo
    {
        get
        {
            if (Listing.GemLevel is null || Listing.ItemLevel is > 0)
                return "";
            var parts = new List<string> { $"{Listing.GemLevel}레벨", $"퀄 {Listing.Quality ?? 0}%" };
            if (Listing.Corrupted) parts.Add("타락");
            return string.Join(" · ", parts);
        }
    }

    public Brush OnlineColor => Listing.SellerOnline ? Palette.Online : Palette.TextFaint;

    /// <summary>거래 방식 표시: 상인 탭 즉시 구매("즉시") 또는 귓속말 직접 거래("직접").</summary>
    public string TradeKind => Listing.InstantBuyout ? "즉시" : "직접";

    public string TradeKindTooltip => Listing.InstantBuyout
        ? "즉시 구매: 상인 탭 매물이라 판매자 없이 바로 삽니다 (골드 수수료, 웹 거래소의 '은신처 방문')"
        : "직접 거래: 판매자에게 귓속말을 보내 만나서 거래해야 합니다";

    public Brush TradeKindColor => Listing.InstantBuyout ? Palette.Online : Palette.Gold;
    public string ListedAgo => Listing.Indexed is { } t ? Ago(DateTimeOffset.UtcNow - t) : "";

    public IReadOnlyList<ModLineView> TopMods => Listing.Mods
        .Where(m => m.Kind is ListingModKind.Enchant or ListingModKind.Implicit)
        .Select(ModLineView.From).ToList();

    public IReadOnlyList<ModLineView> MainMods => Listing.Mods
        .Where(m => m.Kind is not (ListingModKind.Enchant or ListingModKind.Implicit))
        .Select(ModLineView.From)
        .Concat(Listing.TempleRooms.Select(ModLineView.From))
        .Concat(MercenaryLines())
        .ToList();

    /// <summary>용병 소환장: 빌드, 그리고 스킬마다 한 줄과 그 아래 보조 젬(3등급은 금색).</summary>
    private IEnumerable<ModLineView> MercenaryLines()
    {
        if (Listing.MercenaryBuild is { } build)
            yield return new ModLineView($"빌드: {build}", Palette.Gold, null);
        foreach (var skill in Listing.MercenarySkills)
        {
            yield return new ModLineView(skill.Name, Palette.ModBlue, "스킬");
            foreach (var support in skill.Supports)
                yield return new ModLineView("   " + support.Text, support.Tier >= 3 ? Palette.Gold : Palette.ModCrafted, null);
        }
    }

    public bool HasTopMods => TopMods.Count > 0;

    private static string Ago(TimeSpan span) => span.TotalMinutes switch
    {
        < 1 => "방금 등록",
        < 60 => $"{(int)span.TotalMinutes}분 전",
        < 60 * 24 => $"{(int)span.TotalHours}시간 전",
        _ => $"{(int)span.TotalDays}일 전",
    };
}

public sealed record ModLineView(string Text, Brush Color, string? Tag)
{
    public bool HasTag => Tag is not null;

    /// <summary>연대기 방: 3등급 방은 금색으로 눈에 띄게, 닫힌 방은 흐리게 "닫힘" 표시.</summary>
    public static ModLineView From(TempleRoom room) => new(
        room.Name,
        !room.Open ? Palette.TextFaint : room.Name.Contains("3등급") || room.Name.Contains("Tier 3") ? Palette.Gold : Palette.ModBlue,
        room.Open ? null : "닫힘");

    public static ModLineView From(ListingMod m) => m.Kind switch
    {
        ListingModKind.Implicit => new(m.Text, Palette.ModBlue, null),
        ListingModKind.Enchant => new(m.Text, Palette.ModCrafted, "인챈트"),
        ListingModKind.Crafted => new(m.Text, Palette.ModCrafted, "제작"),
        ListingModKind.Fractured => new(m.Text, Palette.ModFractured, "분열"),
        _ => new(m.Text, Palette.ModBlue, null),
    };
}

/// <summary>코드에서 쓰는 브러시. Theme.xaml의 색과 같다.</summary>
public static class Palette
{
    public static readonly Brush ModBlue = Frozen("#8888FF");
    public static readonly Brush Gold = Frozen("#E8C77A");
    public static readonly Brush ModCrafted = Frozen("#B4B4FF");
    public static readonly Brush ModFractured = Frozen("#A29162");
    public static readonly Brush Online = Frozen("#5FBF6A");
    public static readonly Brush TextFaint = Frozen("#5C5546");
    public static readonly Brush Danger = Frozen("#D9534F");
    public static readonly Brush TagPurple = Frozen("#2A2540");
    public static readonly Brush TagNeutral = Frozen("#2A2824");
    public static readonly Brush TagGrayText = Frozen("#8A8475");

    public static Brush Rarity(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Unique => Frozen("#D7792F"),
        ItemRarity.Rare => Frozen("#FFFF77"),
        ItemRarity.Magic => Frozen("#8888FF"),
        ItemRarity.Gem => Frozen("#1BA29B"),
        ItemRarity.Currency => Frozen("#AA9E82"),
        ItemRarity.DivinationCard => Frozen("#0EBAFF"),
        _ => Frozen("#C8C8C8"),
    };

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
