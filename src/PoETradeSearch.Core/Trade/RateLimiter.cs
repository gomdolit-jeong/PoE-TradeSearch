using System.Net;
using System.Net.Http.Headers;

namespace PoETradeSearch.Core.Trade;

/// <summary>GGG 요청 제한을 넘길 요청을 보내는 대신 던진다.</summary>
public sealed class RateLimitedException(TimeSpan wait)
    : Exception($"Rate limited, retry in {Math.Ceiling(wait.TotalSeconds)}s.")
{
    public TimeSpan Wait { get; } = wait;
}

/// <summary>
/// 거래소 API가 정책(search, fetch, ...)마다 돌려주는 X-Rate-Limit-* 헤더를 따른다.
/// <para>
/// "X-Rate-Limit-Ip: 5:10:60,15:60:300"은 10초에 최대 5번(넘으면 60초 차단), 60초에 15번, ...이라는 뜻이다.
/// "X-Rate-Limit-Ip-State: 1:10:0,1:60:0"은 각 구간에 이미 보낸 요청 수와 걸려 있는 차단이다.
/// 구간이 꽉 차면 지날 때까지 보내지 않아서 사용자가 차단되는 일이 없다.
/// </para>
/// </summary>
public sealed class RateLimiter
{
    /// <summary>짧은 대기는 조용히 넘기고, 긴 대기는 사용자에게 알린다.</summary>
    public static readonly TimeSpan MaxSilentWait = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, DateTimeOffset> _blockedUntil = new();
    private readonly Func<DateTimeOffset> _now;

    public RateLimiter(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    public async Task WaitAsync(string policy, CancellationToken ct = default)
    {
        TimeSpan wait;
        lock (_blockedUntil)
            wait = _blockedUntil.TryGetValue(policy, out var until) ? until - _now() : TimeSpan.Zero;

        if (wait <= TimeSpan.Zero)
            return;
        if (wait > MaxSilentWait)
            throw new RateLimitedException(wait);
        await Task.Delay(wait, ct);
    }

    public void Update(string policy, HttpStatusCode status, HttpResponseHeaders headers)
    {
        var block = TimeSpan.Zero;

        if (status == HttpStatusCode.TooManyRequests)
        {
            var retry = headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
            block = Max(block, retry);
        }

        foreach (var rule in RuleNames(headers))
        {
            var limits = Header(headers, $"X-Rate-Limit-{rule}");
            var state = Header(headers, $"X-Rate-Limit-{rule}-State");
            if (limits is null || state is null)
                continue;
            block = Max(block, ComputeBlock(limits, state));
        }

        if (block <= TimeSpan.Zero)
            return;
        lock (_blockedUntil)
        {
            var until = _now() + block;
            if (!_blockedUntil.TryGetValue(policy, out var current) || current < until)
                _blockedUntil[policy] = until;
        }
    }

    /// <summary>"최대:기간:벌칙,..." 제한과 "횟수:기간:차단,..." 상태로 기다릴 시간을 구한다.</summary>
    public static TimeSpan ComputeBlock(string limits, string state)
    {
        var limitParts = limits.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var stateParts = state.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var block = TimeSpan.Zero;

        for (int i = 0; i < Math.Min(limitParts.Length, stateParts.Length); i++)
        {
            var l = limitParts[i].Split(':');
            var s = stateParts[i].Split(':');
            if (l.Length < 3 || s.Length < 3)
                continue;
            if (!int.TryParse(l[0], out var max) || !int.TryParse(l[1], out var period) ||
                !int.TryParse(s[0], out var count) || !int.TryParse(s[2], out var activeBan))
                continue;

            if (activeBan > 0)
                block = Max(block, TimeSpan.FromSeconds(activeBan));
            else if (count >= max)
                block = Max(block, TimeSpan.FromSeconds(period));
        }
        return block;
    }

    private static IEnumerable<string> RuleNames(HttpResponseHeaders headers) =>
        (Header(headers, "X-Rate-Limit-Rules") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? Header(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
