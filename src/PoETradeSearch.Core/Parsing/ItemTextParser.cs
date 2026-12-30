using System.Globalization;
using System.Text.RegularExpressions;
using PoETradeSearch.Core.Data;

namespace PoETradeSearch.Core.Parsing;

/// <summary>
/// 아이템 위에서 Ctrl+C를 누르면 PoE1이 클립보드에 넣는 글자를 읽는다. 영문(글로벌)과
/// 한글(카카오) 클라이언트 모두 된다. 상세 복사(Ctrl+Alt+C) 형식도 받으며,
/// "{ Prefix Modifier ... }" 머리 줄은 건너뛴다.
/// </summary>
public static partial class ItemTextParser
{
    private const string SectionSeparator = "--------";

    private static readonly Dictionary<string, ModType> ModSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["implicit"] = ModType.Implicit,
        ["crafted"] = ModType.Crafted,
        ["enchant"] = ModType.Enchant,
        ["fractured"] = ModType.Fractured,
        ["scourge"] = ModType.Scourge,
        ["crucible"] = ModType.Crucible,
        ["rune"] = ModType.Rune,
        ["desecrated"] = ModType.Desecrated,
    };

    [GeneratedRegex(@"[+-]?\d+(?:\.\d+)?")]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"^(?<text>.*?)\s*\((?<kind>implicit|crafted|enchant|fractured|scourge|crucible|rune|desecrated)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex ModSuffixRegex();

    [GeneratedRegex(@"^(?<key>[^:]+):\s*(?<value>.*)$")]
    private static partial Regex KeyValueRegex();


    // 부여된 젬의 보조 효과 줄. 혼자 한 구역을 이룬다.
    [GeneratedRegex(@"^(?:\d+레벨 .+ 보조 효과 적용|Supported by Level \d+ .+)$")]
    private static partial Regex ImbuedSupportRegex();

    public static bool LooksLikeItem(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        ClientStrings.Detect(text) is not null &&
        text.Contains(SectionSeparator, StringComparison.Ordinal);

    public static ParsedItem Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!LooksLikeItem(text))
            throw new FormatException("Clipboard text is not a Path of Exile item.");

        var strings = ClientStrings.Detect(text)!;
        var item = new ParsedItem
        {
            RawText = text, Language = strings.Language,
            Game = GameDetector.FromItemText(text) ?? GameVersion.Poe1,
        };
        var sections = SplitSections(text);

        ParseHeader(sections[0], item, strings);

        // "아이템 레벨" 앞의 구역은 속성/요구 사항/홈이다.
        // 옵션 구역은 그 뒤에 온다. 아이템 레벨이 없는 아이템(젬, 화폐)에는 신경 쓸 옵션 구역이 없다.
        bool pastItemLevel = false;
        // 직접 옵션이 있는 첫 구역 뒤에 켜진다. 고유 아이템은 그 뒤 구역이 설명 문구일 수 있다.
        bool explicitSectionSeen = false;
        // game-data.json의 아이템 종류 규칙(살덩이: 옵션 구역이 하나이고 모든 옵션이 내재 옵션).
        var rule = GameData.Current.ClassRule(item.ItemClass);
        int modSections = 0;
        // 앗조아틀의 연대기: 열린 방 목록을 읽은 뒤면 true(다음 구역이 닫힌 방 목록일 수 있다).
        bool templeSeen = false;
        // 용병 소환장: 빌드 줄을 읽은 뒤면 true(그 뒤 구역들이 스킬 목록이다).
        bool mercenarySeen = false;
        // 상세 복사에서는 2줄짜리 복합 옵션도 머리 줄({ ... }) 하나당 접두/접미 1개로 센다.
        bool sawAffixHeader = false;
        int affixHeaderCount = 0;

        for (int i = 1; i < sections.Count; i++)
        {
            var section = sections[i];

            if (TryParseTempleRooms(section, item, ref templeSeen))
                continue;

            if (TryParseFlagSection(section, item, strings))
                continue;

            if (TryParseMercenary(section, item, strings, ref mercenarySeen))
                continue;

            if (item.Rarity == ItemRarity.Gem && section.Count == 1 && ImbuedSupportRegex().IsMatch(section[0]))
            {
                item.Mods.Add(ParseModLine(section[0])! with { Type = ModType.Imbued });
                continue;
            }

            // "아이템 레벨" 앞은 모두 속성/요구 사항/홈이다. 무기 속성 구역은 일반 줄("한손 도끼")로
            // 시작하므로 "이름: 값" 줄만 읽고 나머지는 건너뛴다.
            // "아이템 레벨" 뒤에서는 "이름: 값" 모양만으로는 부족하다. 스킬 군 주얼 옵션이 이렇게 생겼다:
            // "Added Small Passive Skills also grant: +5 to Maximum Mana".
            if (!pastItemLevel)
            {
                foreach (var line in section)
                    if (!ModSuffixRegex().IsMatch(line))
                        ParseKeyValue(line, item, strings, ref pastItemLevel);
                continue;
            }

            // 지도의 "몬스터 레벨: 83"은 속성이다. 옵션으로 읽으면 같은 글자의 거래소 옵션
            // (일부 특수 지도에만 있음)으로 검색해서 결과가 0개가 된다.
            if (section.All(l => IsKeyValue(l, strings.MonsterLevel)))
            {
                foreach (var line in section)
                    ParseKeyValue(line, item, strings, ref pastItemLevel);
                continue;
            }

            if (rule?.MaxModSections is { } max && modSections >= max)
                continue; // 예: "마녀단 여왕의 왕관"의 설명 문구

            if (IsModSection(section, item, strings, explicitSectionSeen))
            {
                modSections++;
                bool hasExplicit = false;
                bool mutatedHeader = false;
                bool implicitHeader = false;
                bool enchantHeader = false;
                bool corruptedHeader = false;
                bool fracturedHeader = false;
                bool craftedHeader = false;
                bool hasHeader = false;
                bool headerCounted = false;
                var affix = ModAffix.Unknown;
                int? tier = null;
                foreach (var line in section)
                {
                    // 상세 복사의 머리 줄은 그 아래 줄(들)을 설명한다. 내재 옵션 줄은 거기서
                    // "(implicit)" 꼬리가 빠지므로 "{ 고정 속성 부여 — ... }" / "{ Implicit Modifier — ... }"가
                    // 유일한 표시다. 삿된 머리 줄은 변이된 옵션을 가리킨다.
                    if (line.StartsWith('{'))
                    {
                        var headers = GameData.Current.ModHeaders;
                        mutatedHeader = GameData.ContainsAny(line, headers.Mutated);
                        implicitHeader = GameData.ContainsAny(line, headers.Implicit);
                        corruptedHeader = implicitHeader && GameData.ContainsAny(line, headers.Corrupted);
                        // "{ 분열된 접미어 속성 부여 "- 바메스" (등급: 1) — 카오스, 저항 }": 옵션 이름과 태그는 빼고 본다.
                        var headerName = line.Split('"', '—')[0];
                        enchantHeader = headerName.Contains("Enchant", StringComparison.OrdinalIgnoreCase)
                                        || headerName.Contains("인챈트", StringComparison.Ordinal);
                        fracturedHeader = GameData.ContainsAny(headerName, headers.Fractured);
                        craftedHeader = GameData.ContainsAny(headerName, headers.Crafted);
                        affix = GameData.ContainsAny(headerName, headers.Prefix) ? ModAffix.Prefix
                              : GameData.ContainsAny(headerName, headers.Suffix) ? ModAffix.Suffix
                              : ModAffix.Unknown;
                        var tierMatch = TierRegex.Match(line);
                        tier = tierMatch.Success ? int.Parse(tierMatch.Groups[1].Value) : null;
                        hasHeader = true;
                        headerCounted = false;
                        continue;
                    }
                    // 옵션 아래의 도움말: ("능력치"는 힘, 민첩, 지능입니다), (Attributes are Strength, ...)
                    if (line.StartsWith('(') && line.EndsWith(')'))
                        continue;
                    var mod = ParseModLine(line);
                    if (mod is null)
                        continue;
                    // 살덩이의 일반 복사(Ctrl+C)에는 "(implicit)" 표시가 없지만 옵션이 모두 내재 옵션이다.
                    if (enchantHeader && mod.Type == ModType.Explicit)
                        mod = mod with { Type = ModType.Enchant };
                    else if ((implicitHeader || rule?.ModsAreImplicit == true) && mod.Type == ModType.Explicit)
                        mod = mod with { Type = ModType.Implicit };
                    if (corruptedHeader)
                        mod = mod with { FromCorruption = true };
                    if (fracturedHeader && mod.Type == ModType.Explicit)
                        mod = mod with { Type = ModType.Fractured };
                    else if (craftedHeader && mod.Type == ModType.Explicit)
                        mod = mod with { Type = ModType.Crafted };
                    if (mutatedHeader)
                        mod = mod with { Mutated = true };
                    if (affix != ModAffix.Unknown && mod.Type is not (ModType.Implicit or ModType.Enchant or ModType.Rune))
                        mod = mod with { Affix = affix };
                    if (tier is not null)
                        mod = mod with { Tier = tier };
                    item.Mods.Add(mod);
                    bool isAffixMod = mod.Type is ModType.Explicit or ModType.Fractured or ModType.Crafted or ModType.Desecrated;
                    if (isAffixMod && hasHeader)
                    {
                        sawAffixHeader = true;
                        if (!headerCounted)
                        {
                            affixHeaderCount++;
                            headerCounted = true;
                        }
                    }
                    // 룬 옵션 구역(PoE2)은 고정 옵션처럼 직접 옵션 앞에 온다.
                    hasExplicit |= mod.Type is not (ModType.Implicit or ModType.Enchant or ModType.Rune);
                }
                explicitSectionSeen |= hasExplicit;
            }
        }

        // "(fractured)" 옵션이 있으면 표시 줄을 못 알아봤어도 분열된 아이템이다.
        if (item.Mods.Any(m => m.Type == ModType.Fractured))
            item.FracturedItem = true;

        if (item.Rarity is ItemRarity.Rare or ItemRarity.Magic)
        {
            int count = sawAffixHeader
                ? affixHeaderCount
                : item.Mods.Count(m => m.Type is ModType.Explicit or ModType.Fractured or ModType.Crafted or ModType.Desecrated);
            if (count > 0)
                item.AffixCount = count;
        }

        return item;
    }

    // 상세 복사 머리 줄의 등급: "(등급: 1)", "(Tier: 1)". 제작 옵션의 "(단계: 4)"/"(Rank: 4)"는 다른 뜻이라 뺀다.
    private static readonly System.Text.RegularExpressions.Regex TierRegex =
        new(@"\((?:등급|Tier):\s*(\d+)\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly string[] UnscalableTails = ["— 변경이 불가능한 값", "— Unscalable Value"];

    public static ItemMod? ParseModLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0 || line.StartsWith('{'))
            return null;

        // 상세 복사는 품질 등으로 바뀌지 않는 옵션 뒤에 이 표시를 붙인다. 거래소 옵션 글자에는 없다.
        foreach (var tail in UnscalableTails)
            if (line.EndsWith(tail, StringComparison.Ordinal))
                line = line[..^tail.Length].TrimEnd();
        // 한글 상세 복사는 이름 뒤에 "(...)"를 끼운다: "지도에 드록스의 시타델(...) 등장".
        // 거래소 글자는 "지도에 드록스의 시타델 등장"이다.
        line = line.Replace("(...)", "", StringComparison.Ordinal);

        var type = ModType.Explicit;
        var match = ModSuffixRegex().Match(line);
        if (match.Success)
        {
            type = ModSuffixes[match.Groups["kind"].Value];
            line = match.Groups["text"].Value;
        }

        // 상세 복사(Ctrl+Alt+C)는 숫자마다 뒤에 티어 범위를 붙인다: "물리 피해 97(85-109)% 증가",
        // "물리 피해 11(11-14)~23(21-25) 추가". 숫자마다 범위를 기억한 뒤 글자에서는 뺀다.
        var ranges = new List<ValueRange?>();
        var clean = new System.Text.StringBuilder();
        int last = 0;
        foreach (Match m in NumberWithRangeRegex().Matches(line))
        {
            clean.Append(line, last, m.Groups["value"].Index + m.Groups["value"].Length - last);
            last = m.Index + m.Length;
            ranges.Add(m.Groups["lo"].Success
                ? new ValueRange(ParseNumber(m.Groups["lo"].Value), ParseNumber(m.Groups["hi"].Value))
                : null);
        }
        clean.Append(line, last, line.Length - last);
        line = clean.ToString();

        var values = new List<double>();
        foreach (Match m in NumberRegex().Matches(line))
            values.Add(ParseNumber(m.Value));

        // 거래소 옵션 글자가 부호를 쓰므로 틀에도 부호를 남긴다("+#").
        var template = NumberRegex().Replace(line, m => m.Value[0] is '+' or '-' ? m.Value[0] + "#" : "#");

        return new ItemMod(line, template, values, type)
        {
            Ranges = ranges.Count == values.Count && ranges.Any(r => r is not null) ? ranges : null,
        };
    }

    private static double ParseNumber(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    // 숫자 하나와, 있으면 그 뒤의 상세 복사 범위 "(최소-최대)". 범위는 음수일 수 있다: "(-10--5)".
    [GeneratedRegex(@"(?<value>[+-]?\d+(?:\.\d+)?)(?:\((?<lo>-?\d+(?:\.\d+)?)-(?<hi>-?\d+(?:\.\d+)?)\))?")]
    private static partial Regex NumberWithRangeRegex();

    private static List<List<string>> SplitSections(string text)
    {
        var sections = new List<List<string>> { new() };
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line == SectionSeparator)
            {
                sections.Add([]);
                continue;
            }
            if (line.Length > 0)
                sections[^1].Add(line);
        }
        sections.RemoveAll(s => s.Count == 0);
        return sections;
    }

    private static void ParseHeader(List<string> header, ParsedItem item, ClientStrings strings)
    {
        var nameLines = new List<string>();
        foreach (var line in header)
        {
            if (line.StartsWith(strings.ItemClass, StringComparison.Ordinal))
                item.ItemClass = line[strings.ItemClass.Length..].Trim();
            else if (line.StartsWith(strings.Rarity, StringComparison.Ordinal))
                item.Rarity = strings.Rarities.GetValueOrDefault(line[strings.Rarity.Length..].Trim(), ItemRarity.Unknown);
            else
                nameLines.Add(line);
        }

        if (nameLines.Count >= 2)
        {
            item.Name = nameLines[0];
            // "삿된 뒤틀린 시계"는 삿된 "뒤틀린 시계"다: 거래소에는 원래 이름과 삿된 아이템 필터로 검색한다.
            if (item.Rarity == ItemRarity.Unique && GameData.StripPrefix(item.Name, GameData.Current.NamePrefixes.Foulborn) is { } plain)
            {
                item.Foulborn = true;
                item.Name = plain;
            }
            item.BaseType = nameLines[1];
        }
        else if (nameLines.Count == 1)
        {
            item.BaseType = nameLines[0];
        }

        // "상급 매복자" / "Superior Ambusher": 품질이 붙은 일반 아이템의 이름이다. 거래소 베이스는 "매복자".
        if (item.Rarity == ItemRarity.Normal && item.BaseType is { } superior
            && GameData.StripPrefix(superior, GameData.Current.NamePrefixes.Superior) is { } plainSuperior)
            item.BaseType = plainSuperior;

        // "흔적 용사의 연모양 방패" / "Vestigial ...": 거래소 베이스는 "용사의 연모양 방패"이고
        // 흔적 아이템은 별도 필터로 검색한다. 점술 카드 "흔적 없음" 같은 이름은 건드리지 않도록 장비 희귀도만 본다.
        if (item.Rarity is ItemRarity.Normal or ItemRarity.Magic or ItemRarity.Rare or ItemRarity.Unique
            && item.BaseType is { } vestigialBase
            && GameData.StripPrefix(vestigialBase, GameData.Current.NamePrefixes.Vestigial) is { Length: > 0 } plainVestigial)
        {
            item.DisplayBaseType = vestigialBase;
            item.BaseType = plainVestigial;
            item.Vestigial = true;
        }

        // "결합된 철제 반지" / "Synthesised Iron Ring": 거래소는 베이스를 "철제 반지"로 알고
        // 결합된 아이템은 별도 필터로 검색한다.
        if (item.BaseType is { } baseType && GameData.StripPrefix(baseType, GameData.Current.NamePrefixes.Synthesised) is { } plainBase)
        {
            item.BaseType = plainBase;
            item.Synthesised = true;
        }

        // game-data.json "itemClassRules"에 규칙이 있는 아이템 종류. 예: 살덩이:
        // "상위 그을린 다리"는 "그을린 다리"로 검색한다(거래소 베이스가 모든 등급을 포함).
        if (GameData.Current.ClassRule(item.ItemClass) is { } rule)
        {
            if (item.BaseType is { } tiered && GameData.StripPrefix(tiered, rule.BasePrefixes) is { } untiered)
            {
                item.DisplayBaseType = tiered;
                item.BaseType = untiered;
            }
            // 살덩이 같은 아이템은 희귀도 줄이 없다.
            if (item.Rarity == ItemRarity.Unknown && rule.Rarity is { } rarity && Enum.TryParse<ItemRarity>(rarity, true, out var r))
                item.Rarity = r;
        }
    }

    /// <summary>
    /// 앗조아틀의 연대기의 방 목록 구역: "열린 방:" 머리 줄 아래가 열린 방이고, 그 뒤의 다른 "...:" 머리 줄
    /// (같은 구역이든 다음 구역이든) 아래는 닫힌 방이다.
    /// </summary>
    private static bool TryParseTempleRooms(List<string> section, ParsedItem item, ref bool templeSeen)
    {
        bool openHeader = GameData.Current.TempleRooms.OpenHeaders.Contains(section[0]);
        if (!openHeader && !(templeSeen && IsBareHeader(section[0])))
            return false;

        templeSeen = true;
        bool open = openHeader;
        foreach (var line in section.Skip(1))
        {
            if (IsBareHeader(line))
            {
                open = false;
                continue;
            }
            item.TempleRooms.Add(new TempleRoom(line, open));
        }
        return true;
    }

    // 용병 보조 젬 줄: "관통 (등급: 2)", "Pierce (Tier: 2)".
    [GeneratedRegex(@"^(?<name>.+?)\s*\((?:등급|Tier):\s*(?<tier>\d+)\)$")]
    private static partial Regex MercenarySupportRegex();

    /// <summary>
    /// 용병 소환장: "빌드: 우물의 군목" / "용병 레벨: 83" 구역을 읽고, 그 뒤의 구역마다 첫 줄은 스킬,
    /// 나머지 "이름 (등급: N)" 줄은 그 스킬의 보조 젬으로 읽는다. 문장(마침표로 끝나는 줄)이 있는
    /// 구역은 사용 안내라서 건너뛴다.
    /// </summary>
    private static bool TryParseMercenary(List<string> section, ParsedItem item, ClientStrings strings, ref bool mercenarySeen)
    {
        if (!mercenarySeen)
        {
            var words = GameData.Current.Mercenary;
            string? build = null;
            int? level = null;
            foreach (var line in section)
            {
                var m = KeyValueRegex().Match(line);
                if (!m.Success)
                    continue;
                var key = m.Groups["key"].Value.Trim();
                var value = m.Groups["value"].Value.Trim();
                if (words.BuildKeys.Contains(key) && value.Length > 0)
                    build = value;
                else if (words.LevelKeys.Contains(key))
                    level = FirstInt(value);
            }
            if (build is null)
                return false;
            item.MercenaryBuild = build;
            item.MercenaryLevel = level;
            mercenarySeen = true;
            return true;
        }

        if (section.Any(l => l.EndsWith('.') || l.StartsWith(strings.Note, StringComparison.Ordinal)))
            return false;
        var supports = new List<MercenarySupport>();
        foreach (var line in section.Skip(1))
        {
            var m = MercenarySupportRegex().Match(line);
            if (m.Success)
                supports.Add(new MercenarySupport(m.Groups["name"].Value, int.Parse(m.Groups["tier"].Value), line));
        }
        item.MercenarySkills.Add(new MercenarySkill(section[0], supports));
        return true;
    }

    // 값 없이 콜론으로 끝나는 머리 줄("Obstructed Rooms:").
    private static bool IsBareHeader(string line) => line.EndsWith(':') && !line.StartsWith('"');

    /// <summary>"타락" 이나 "결합된 아이템" 같은 표시 말만 있는 구역.</summary>
    private static bool TryParseFlagSection(List<string> section, ParsedItem item, ClientStrings strings)
    {
        var data = GameData.Current;
        bool allFlags = section.All(l => data.FlagByText(l) is not null || data.InfluenceByText(l) is not null);
        if (!allFlags)
            return false;

        foreach (var line in section)
        {
            if (data.InfluenceByText(line) is { } influence)
                item.Influences.Add(influence.Id);
            else
                item.Flags.Add(data.FlagByText(line)!.Id);
        }
        return true;
    }

    private static bool IsKeyValue(string line, string key)
    {
        var m = KeyValueRegex().Match(line);
        return m.Success && m.Groups["key"].Value.Trim() == key && !ModSuffixRegex().IsMatch(line);
    }

    private static bool IsKeyValueSection(List<string> section)
    {
        // "요구 사항:" 머리 줄은 값이 비어 있다. 그 밖에는 모두 "이름: 값"이어야 한다.
        return section.All(l => KeyValueRegex().IsMatch(l) && !ModSuffixRegex().IsMatch(l));
    }

    private static void ParseKeyValue(string line, ParsedItem item, ClientStrings strings, ref bool pastItemLevel)
    {
        var m = KeyValueRegex().Match(line);
        if (!m.Success)
            return;

        var key = m.Groups["key"].Value.Trim();
        var value = m.Groups["value"].Value.Trim();

        if (key == strings.ItemLevel)
        {
            item.ItemLevel = FirstInt(value);
            pastItemLevel = true;
        }
        else if (key == strings.Quality)
            item.Quality = FirstInt(value);
        else if (key == strings.Sockets)
            item.Sockets = value;
        else if (key == strings.StackSize)
            item.StackSize = FirstInt(value);
        else if (key == strings.MemoryStrands)
            item.MemoryStrands = FirstInt(value);
        else if (key == strings.GemLevel && item.Rarity == ItemRarity.Gem && item.GemLevel is null)
            item.GemLevel = FirstInt(value);
        else if (key == strings.Reward && value.Length > 0)
        {
            // 발도 지도: "보상: 반짝이 거대한 파멸" → "거대한 파멸". 속성 목록에도 그대로 남긴다.
            item.MapReward = GameData.StripPrefix(value, GameData.Current.NamePrefixes.Foil) ?? value;
            item.Properties.TryAdd(key, value);
        }
        else if (value.Length > 0) // "요구 사항:" 같은 머리 줄은 값이 없다
            item.Properties.TryAdd(key, value);
    }

    /// <summary>
    /// "아이템 레벨" 뒤의 구역이 옵션인지 판단한다. 가격 메모, 사용 안내
    /// ("장착된 주얼 홈에 넣으세요...")와 고유 아이템 설명 문구는 걸러낸다.
    /// </summary>
    private static bool IsModSection(List<string> section, ParsedItem item, ClientStrings strings, bool explicitSectionSeen)
    {
        if (section.Any(l => l.StartsWith(strings.Note, StringComparison.Ordinal)))
            return false;
        if (section.Any(l => GameData.Current.UsageHints.Any(h => l.StartsWith(h, StringComparison.Ordinal))))
            return false;

        // 큰따옴표로 감싼 구역은 설명 문구다. 희귀 아이템에도 붙는다("새로운 계곡, ... 받아들였다.").
        // 옵션 줄은 따옴표로 시작하지 않는다.
        if (section[0].StartsWith('"') && section[^1].EndsWith('"'))
            return false;

        // 그 밖의 설명 문구는 고유 아이템에만 있으므로 다른 희귀도는 남은 구역이 모두 옵션이다.
        if (item.Rarity != ItemRarity.Unique)
            return true;

        // 고유 아이템은 내재 옵션 다음 첫 구역이 직접 옵션이다. 숫자가 없어도 그렇다
        // ("Allocates Tasalio, Cleansing Water if you have the matching modifier on Forbidden Flesh").
        if (!explicitSectionSeen)
            return true;

        // 그 뒤로는 옵션처럼 보이는 구역만. 설명 문구에는 숫자나 옵션 표시가 없다.
        return section.Any(l => ModSuffixRegex().IsMatch(l) || NumberRegex().IsMatch(l) || l.StartsWith('{'));
    }

    private static int? FirstInt(string value)
    {
        var m = NumberRegex().Match(value);
        return m.Success ? (int)double.Parse(m.Value, CultureInfo.InvariantCulture) : null;
    }
}
