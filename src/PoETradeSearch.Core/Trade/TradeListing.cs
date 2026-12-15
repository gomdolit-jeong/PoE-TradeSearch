using PoETradeSearch.Core.Data;
using System.Globalization;
using System.Text.Json;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.Core.Trade;

public enum ListingModKind { Enchant, Implicit, Fractured, Explicit, Crafted }

public sealed record ListingMod(string Text, ListingModKind Kind);

/// <summary>GET /api/trade/fetch/{ids}의 결과 하나.</summary>
public sealed class TradeListing
{
    public string Id { get; init; } = "";
    public double? PriceAmount { get; init; }
    public string? PriceCurrency { get; init; }
    public string? AccountName { get; init; }
    public string? CharacterName { get; init; }
    public bool SellerOnline { get; init; }
    public DateTimeOffset? Indexed { get; init; }
    public string? Whisper { get; init; }

    /// <summary>
    /// 상인 탭 즉시 구매 매물(골드 수수료, "은신처 방문"). 응답 listing에 골드 수수료 "fee"가 있으면 그렇다
    /// (카카오 실제 응답으로 확인. 로그인 세션이면 "hideout_token"도 올 수 있어 같이 본다).
    /// 없으면 판매자에게 귓속말하는 직접 거래 매물이다.
    /// </summary>
    public bool InstantBuyout { get; init; }

    public string? Name { get; init; }
    public string? TypeLine { get; init; }
    public int? ItemLevel { get; init; }
    public bool Corrupted { get; init; }

    /// <summary>매물 아이템의 희귀도(API "frameType"). 모르면 Unknown.</summary>
    public ItemRarity Rarity { get; init; }

    public List<ListingMod> Mods { get; } = [];

    /// <summary>앗조아틀의 연대기 매물의 방 목록. 다른 아이템은 비어 있다.</summary>
    public List<TempleRoom> TempleRooms { get; } = [];

    /// <summary>
    /// 연대기의 방은 "additionalProperties"에 온다: 값 없는 머리 줄("열린 방:")과 그 아래 방마다 한 줄
    /// (name 빈 글자, values[0][0] = 방 이름). 열린 방 머리 줄 뒤의 다른 머리 줄부터는 닫힌 방이다.
    /// </summary>
    private void ReadTempleRooms(JsonElement item)
    {
        if (!item.TryGetProperty("additionalProperties", out var props) || props.ValueKind != JsonValueKind.Array)
            return;
        bool? open = null;
        foreach (var p in props.EnumerateArray())
        {
            var name = Str(p, "name") ?? "";
            bool hasValue = p.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array
                            && values.GetArrayLength() > 0 && values[0].ValueKind == JsonValueKind.Array
                            && values[0].GetArrayLength() > 0 && values[0][0].ValueKind == JsonValueKind.String;
            if (name.Length > 0 && !hasValue)
            {
                if (GameData.Current.TempleRooms.OpenHeaders.Contains(name)) open = true;
                else if (open is not null) open = false;
                continue;
            }
            if (open is { } isOpen && name.Length == 0 && hasValue)
                TempleRooms.Add(new TempleRoom(values[0][0].GetString()!, isOpen));
        }
    }

    /// <summary>용병 소환장 매물의 빌드 이름("우물의 군목"). 다른 아이템은 null.</summary>
    public string? MercenaryBuild { get; private set; }

    /// <summary>용병 소환장 매물의 스킬과 보조 젬. 다른 아이템은 비어 있다.</summary>
    public List<MercenarySkill> MercenarySkills { get; } = [];

    /// <summary>
    /// 용병 소환장은 "mercenarySkills"에 스킬마다 이름과 보조 젬("supports": 이름, tier)이 오고,
    /// 빌드는 속성("빌드" / "Build")에 있다.
    /// </summary>
    private void ReadMercenary(JsonElement item)
    {
        if (!item.TryGetProperty("mercenarySkills", out var skills) || skills.ValueKind != JsonValueKind.Array)
            return;
        foreach (var skill in skills.EnumerateArray())
        {
            var supports = new List<MercenarySupport>();
            if (skill.TryGetProperty("supports", out var sup) && sup.ValueKind == JsonValueKind.Array)
                foreach (var s in sup.EnumerateArray())
                    if (Str(s, "name") is { } supportName)
                    {
                        int tier = s.TryGetProperty("tier", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0;
                        supports.Add(new MercenarySupport(supportName, tier, $"{supportName} ({tier}등급)"));
                    }
            if (Str(skill, "name") is { } skillName)
                MercenarySkills.Add(new MercenarySkill(skillName, supports));
        }
        if (item.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
            foreach (var p in props.EnumerateArray())
                if (Str(p, "name") is { } key && GameData.Current.Mercenary.BuildKeys.Contains(key)
                    && p.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0
                    && v[0].ValueKind == JsonValueKind.Array && v[0].GetArrayLength() > 0 && v[0][0].ValueKind == JsonValueKind.String)
                    MercenaryBuild = v[0][0].GetString();
    }

    /// <summary>매물 속성의 젬 레벨과 퀄리티("Level" / "레벨", "Quality" / "퀄리티").</summary>
    public int? GemLevel { get; private set; }
    public int? Quality { get; private set; }

    /// <summary>매물 속성의 기억 가닥("Memory Strands" / "기억 가닥").</summary>
    public int? MemoryStrands { get; private set; }

    private static readonly HashSet<string> LevelNames = ["Level", "레벨"];
    private static readonly HashSet<string> QualityNames = ["Quality", "퀄리티"];
    private static readonly HashSet<string> MemoryStrandsNames = ["Memory Strands", "기억 가닥"];

    private void ReadProperties(JsonElement item)
    {
        if (!item.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Array)
            return;
        foreach (var p in props.EnumerateArray())
        {
            var name = Str(p, "name");
            if (name is null || !p.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array ||
                values.GetArrayLength() == 0 || values[0].ValueKind != JsonValueKind.Array || values[0].GetArrayLength() == 0)
                continue;
            var raw = values[0][0].GetString() ?? "";
            var digits = new string(raw.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var number))
                continue;
            if (LevelNames.Contains(name)) GemLevel = number;
            else if (QualityNames.Contains(name)) Quality = number;
            else if (MemoryStrandsNames.Contains(name)) MemoryStrands = number;
        }
    }

    // frameType: 0 일반, 1 마법, 2 희귀, 3 고유, 4 젬, 5 화폐, 6 점술 카드, 9 성유물(고유의 다른 모양).
    private static ItemRarity RarityOf(int frameType) => frameType switch
    {
        0 => ItemRarity.Normal,
        1 => ItemRarity.Magic,
        2 => ItemRarity.Rare,
        3 or 9 => ItemRarity.Unique,
        4 => ItemRarity.Gem,
        5 => ItemRarity.Currency,
        6 => ItemRarity.DivinationCard,
        _ => ItemRarity.Unknown,
    };

    /// <summary>fetch 응답의 "result" 배열을 읽는다. 데이터가 빠진 아이템은 건너뛴다.</summary>
    public static List<TradeListing> ParseFetchResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TradeListing>();
        if (!doc.RootElement.TryGetProperty("result", out var results))
            return list;

        foreach (var r in results.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object)
                continue;
            if (!r.TryGetProperty("listing", out var listing) || !r.TryGetProperty("item", out var item))
                continue;

            listing.TryGetProperty("price", out var price);
            listing.TryGetProperty("account", out var account);

            var result = new TradeListing
            {
                Id = Str(r, "id") ?? "",
                PriceAmount = price.ValueKind == JsonValueKind.Object && price.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number
                    ? a.GetDouble() : null,
                PriceCurrency = price.ValueKind == JsonValueKind.Object ? Str(price, "currency") : null,
                AccountName = account.ValueKind == JsonValueKind.Object ? Str(account, "name") : null,
                CharacterName = account.ValueKind == JsonValueKind.Object ? Str(account, "lastCharacterName") : null,
                SellerOnline = account.ValueKind == JsonValueKind.Object && account.TryGetProperty("online", out var online) && online.ValueKind == JsonValueKind.Object,
                Indexed = DateTimeOffset.TryParse(Str(listing, "indexed"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null,
                Whisper = Str(listing, "whisper"),
                InstantBuyout = listing.TryGetProperty("fee", out var fee) && fee.ValueKind == JsonValueKind.Number
                                || !string.IsNullOrEmpty(Str(listing, "hideout_token")),
                Name = Str(item, "name"),
                TypeLine = Str(item, "typeLine"),
                ItemLevel = item.TryGetProperty("ilvl", out var ilvl) && ilvl.ValueKind == JsonValueKind.Number ? ilvl.GetInt32() : null,
                Corrupted = item.TryGetProperty("corrupted", out var c) && c.ValueKind == JsonValueKind.True,
                Rarity = item.TryGetProperty("frameType", out var frame) && frame.ValueKind == JsonValueKind.Number
                    ? RarityOf(frame.GetInt32()) : ItemRarity.Unknown,
            };

            result.ReadProperties(item);
            result.ReadTempleRooms(item);
            result.ReadMercenary(item);
            AddMods(result, item, "enchantMods", ListingModKind.Enchant);
            AddMods(result, item, "implicitMods", ListingModKind.Implicit);
            AddMods(result, item, "fracturedMods", ListingModKind.Fractured);
            AddMods(result, item, "explicitMods", ListingModKind.Explicit);
            AddMods(result, item, "craftedMods", ListingModKind.Crafted);
            list.Add(result);
        }
        return list;
    }

    /// <summary>
    /// 옵션은 API 버전에 따라 그냥 문자열이거나 "description"(과 "flags.crafted"/"fractured")이 있는
    /// 객체로 오므로 둘 다 받는다.
    /// </summary>
    private static void AddMods(TradeListing listing, JsonElement item, string property, ListingModKind kind)
    {
        if (!item.TryGetProperty(property, out var mods) || mods.ValueKind != JsonValueKind.Array)
            return;

        foreach (var mod in mods.EnumerateArray())
        {
            if (mod.ValueKind == JsonValueKind.String)
            {
                listing.Mods.Add(new ListingMod(StripMarkup(mod.GetString()!), kind));
                continue;
            }
            if (mod.ValueKind != JsonValueKind.Object)
                continue;

            var text = Str(mod, "description");
            if (string.IsNullOrEmpty(text))
                continue;

            var actualKind = kind;
            if (mod.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Object)
            {
                if (flags.TryGetProperty("crafted", out var cr) && cr.ValueKind == JsonValueKind.True) actualKind = ListingModKind.Crafted;
                else if (flags.TryGetProperty("fractured", out var fr) && fr.ValueKind == JsonValueKind.True) actualKind = ListingModKind.Fractured;
            }
            listing.Mods.Add(new ListingMod(StripMarkup(text), actualKind));
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static readonly System.Text.RegularExpressions.Regex Markup =
        new(@"\[(?:[^\]|]*\|)?([^\]|]*)\]", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>옵션 글자에는 링크 표기가 있을 수 있다: "[PlayerItemRarity|Item Rarity]"나 "[Life]" → 보이는 글자만.</summary>
    public static string StripMarkup(string text) => Markup.Replace(text, "$1");
}
