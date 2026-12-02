using System.Text.Json.Nodes;

namespace PoETradeSearch.Core.Update;

/// <summary>GitHub 최신 릴리스와 그 zip(/repos/{owner}/{repo}/releases/latest에서).</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string PageUrl, string ZipUrl, long ZipSize, string? Sha256)
{
    public const string Repository = "gomdolit-jeong/PoE-TradeSearch";
    public const string LatestApiUrl = $"https://api.github.com/repos/{Repository}/releases/latest";
    public const string ReleasesPageUrl = $"https://github.com/{Repository}/releases/latest";

    /// <summary>"v0.7.2" → 0.7.2. 프리릴리스나 이상한 태그("v0.8.0-beta")는 null이 되어 무시된다.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        var text = tag.Trim().TrimStart('v', 'V');
        return Version.TryParse(text, out var v) ? Normalize(v) : null;
    }

    /// <summary>major.minor.build만 비교해서 0.7.1과 0.7.1.0을 같은 버전으로 본다.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public static bool IsNewer(ReleaseInfo release, Version current) => release.Version > Normalize(current);

    /// <summary>GitHub API 응답을 읽는다. 쓸 수 없는 릴리스(초안, 프리릴리스, zip 없음)면 null.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root)
            return null;
        if (root["draft"]?.GetValue<bool>() == true || root["prerelease"]?.GetValue<bool>() == true)
            return null;

        var tag = root["tag_name"]?.GetValue<string>();
        if (ParseTag(tag) is not { } version)
            return null;

        var zip = (root["assets"] as JsonArray)?
            .OfType<JsonObject>()
            .FirstOrDefault(a => a["name"]?.GetValue<string>() is { } n
                                 && n.StartsWith("PoETradeSearch", StringComparison.OrdinalIgnoreCase)
                                 && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (zip?["browser_download_url"]?.GetValue<string>() is not { } zipUrl)
            return null;

        // GitHub는 올린 파일마다 "sha256:<16진수>"를 준다.
        var digest = zip["digest"]?.GetValue<string>();
        string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? digest["sha256:".Length..].ToLowerInvariant()
            : null;

        return new ReleaseInfo(version, tag!, root["html_url"]?.GetValue<string>() ?? ReleasesPageUrl, zipUrl,
                               zip["size"]?.GetValue<long>() ?? 0, sha);
    }
}
