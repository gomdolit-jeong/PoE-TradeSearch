using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.App.Services;

/// <summary>
/// 카카오·글로벌 거래소 로그인 세션 쿠키(POESESSID)를 Windows 사용자 암호화(DPAPI)로 보관한다.
/// 같은 지역이면 PoE1과 PoE2가 같은 사이트의 세션을 공유한다.
/// </summary>
public static class TradeSessionStore
{
    private static readonly object Sync = new();
    private static readonly ConcurrentDictionary<ClientLanguage, string> Sessions = new();
    private static bool _loaded;

    private static string FilePath => Path.Combine(TradeDataCache.CacheDirectory, "sessions.json");

    public static bool IsLoggedIn(ClientLanguage language) => Get(language) is { Length: > 0 };

    public static string? Get(ClientLanguage language)
    {
        EnsureLoaded();
        return Sessions.TryGetValue(language, out var value) ? value : null;
    }

    /// <summary>거래소 호스트에 맞는 POESESSID만 돌려준다. 다른 사이트(poe.ninja, GitHub 등)에는 절대 보내지 않는다.</summary>
    public static string? GetForHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;
        if (host.Equals("poe.kakaogames.com", StringComparison.OrdinalIgnoreCase))
            return Get(ClientLanguage.Korean);
        if (host.Equals("www.pathofexile.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("pathofexile.com", StringComparison.OrdinalIgnoreCase))
            return Get(ClientLanguage.English);
        return null;
    }

    public static void Set(ClientLanguage language, string sessionId)
    {
        EnsureLoaded();
        var trimmed = sessionId.Trim();
        if (trimmed.Length == 0)
        {
            Clear(language);
            return;
        }
        Sessions[language] = trimmed;
        Save();
    }

    public static void Clear(ClientLanguage language)
    {
        EnsureLoaded();
        if (Sessions.TryRemove(language, out _))
            Save();
    }

    private static void EnsureLoaded()
    {
        if (_loaded)
            return;
        lock (Sync)
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                if (!File.Exists(FilePath))
                    return;
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
                if (map is null)
                    return;
                foreach (var (key, encoded) in map)
                {
                    var lang = KeyToLanguage(key);
                    if (lang is null || string.IsNullOrWhiteSpace(encoded))
                        continue;
                    if (Unprotect(encoded) is { Length: > 0 } plain)
                        Sessions[lang.Value] = plain;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("거래소 세션 읽기 실패: " + ex.Message);
            }
        }
    }

    private static void Save()
    {
        lock (Sync)
        {
            try
            {
                if (Sessions.IsEmpty)
                {
                    if (File.Exists(FilePath))
                        File.Delete(FilePath);
                    return;
                }
                Directory.CreateDirectory(TradeDataCache.CacheDirectory);
                var map = new Dictionary<string, string>();
                foreach (var (lang, plain) in Sessions)
                    map[LanguageToKey(lang)] = Protect(plain);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                Log.Warn("거래소 세션 저장 실패: " + ex.Message);
            }
        }
    }

    private static string LanguageToKey(ClientLanguage language) =>
        language == ClientLanguage.Korean ? "kakao" : "global";

    private static ClientLanguage? KeyToLanguage(string key) => key switch
    {
        "kakao" => ClientLanguage.Korean,
        "global" => ClientLanguage.English,
        _ => null,
    };

    private static string Protect(string plain)
    {
        var bytes = Encoding.UTF8.GetBytes(plain);
        var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    private static string? Unprotect(string encoded)
    {
        try
        {
            var encrypted = Convert.FromBase64String(encoded);
            var bytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>거래소 호스트로 나가는 요청에만 저장된 POESESSID 쿠키를 붙인다.</summary>
public sealed class TradeSessionHandler : DelegatingHandler
{
    public TradeSessionHandler() : base(new SocketsHttpHandler { UseCookies = false }) { }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (TradeSessionStore.GetForHost(request.RequestUri?.Host) is { } sessionId)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", $"POESESSID={sessionId}");
        }
        return base.SendAsync(request, cancellationToken);
    }
}
