using DeadlockScout.Core.Abstractions;
using System.Threading.RateLimiting;
using DeadlockScout.Core.Diagnostics;
using DeadlockScout.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DeadlockScout.Api.Http;

/// <summary>
/// One token bucket per <see cref="EndpointFamily"/>, sized from settings and kept below the documented per-IP caps.
/// Requests queue (in order) rather than fail, so a burst at lobby time is smoothed instead of producing 429s.
/// Foreground requests may carry <see cref="PriorityOption"/> so background work never starves them.
/// </summary>
public sealed class RateLimitedHandler : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<RequestPriority> PriorityOption = new("DeadlockScout.Priority");

    private readonly RateLimiterRegistry _registry;
    private readonly Func<RequestPriority, CancellationToken, Task> _gate;
    private readonly ILogger _log;
    private readonly DiagnosticsLog? _diagnostics;

    /// <param name="registry">Shared bucket state. Register it as a singleton: HttpClientFactory rebuilds handler chains every few minutes, and a bucket that restarted with them would forget what it had spent.</param>
    public RateLimitedHandler(RateLimiterRegistry registry, Func<RequestPriority, CancellationToken, Task>? gate = null, ILogger<RateLimitedHandler>? log = null,
                              DiagnosticsLog? diagnostics = null)
    {
        _registry = registry;
        _gate = gate ?? ((_, _) => Task.CompletedTask);
        _log = log ?? NullLogger<RateLimitedHandler>.Instance;
        _diagnostics = diagnostics;
    }

    /// <summary>Convenience for tests: private buckets from the given limits.</summary>
    public RateLimitedHandler(RateLimitSettings limits, Func<RequestPriority, CancellationToken, Task>? gate = null)
        : this(new RateLimiterRegistry(limits), gate) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var priority = request.Options.TryGetValue(PriorityOption, out var p) ? p : RequestPriority.Foreground;
        // A background request during a live match would wait for its end and be killed by the HTTP timeout first
        // (30 s): refuse it at once instead, so the caller can log it quietly and try again after the match.
        var gate = _gate(priority, ct);
        if (!gate.IsCompleted)
            throw new BackgroundDeferredException($"{request.RequestUri!.AbsolutePath} deferred until the match ends");
        await gate.ConfigureAwait(false);

        var family = EndpointFamilies.Classify(request.RequestUri!);
        var limiter = _registry.Get(family);
        var lease = limiter.AttemptAcquire(1);
        if (!lease.IsAcquired && family == EndpointFamily.LiveUrl)
        {
            // live/url's bucket refills a token every quarter hour: a request queued here would only be killed by the
            // 30 s HTTP timeout and look like a failed attempt (Dec 8). Say how long until the next token instead, so
            // the caller can wait for it (1.0.6).
            var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : LiveUrlRefill(limiterSize: 1);
            lease.Dispose();
            _log.LogWarning("{Family} rate limit reached; {Path} can be asked again in {Wait}", family, request.RequestUri!.AbsolutePath, wait);
            throw new LocalRateLimitException(family, wait);
        }
        if (!lease.IsAcquired)
        {
            // Say so: a request held here sends nothing, so without this line a long wait (live/url's bucket refills
            // hourly) looks like the app silently doing nothing. The per-minute buckets queue for seconds at lobby time,
            // which is normal and only worth a debug line.
            lease.Dispose();
            _log.Log(family == EndpointFamily.LiveUrl ? LogLevel.Warning : LogLevel.Debug,
                "{Family} rate limit reached; {Path} waits for the next token", family, request.RequestUri!.AbsolutePath);
            var waitStarted = System.Diagnostics.Stopwatch.StartNew();
            lease = await limiter.AcquireAsync(1, ct).ConfigureAwait(false);
            _diagnostics?.RateLimitWait(family.ToString(), waitStarted.Elapsed);
        }
        using var _ = lease;
        if (!lease.IsAcquired)
            throw new HttpRequestException($"Rate limiter queue for {family} is full; request dropped.", null, System.Net.HttpStatusCode.TooManyRequests);
        return await base.SendAsync(request, ct).ConfigureAwait(false);
    }

    private static TimeSpan LiveUrlRefill(int limiterSize) => TimeSpan.FromMinutes(15);
}

/// <summary>A request our own rate limiter held back without sending it, with how long until it may be asked again.</summary>
public sealed class LocalRateLimitException(EndpointFamily family, TimeSpan retryAfter)
    : HttpRequestException($"{family} rate limit reached; next request in {retryAfter:mm\\:ss}", null, System.Net.HttpStatusCode.TooManyRequests)
{
    public EndpointFamily Family { get; } = family;
    public TimeSpan RetryAfter { get; } = retryAfter;
}

/// <summary>Process-wide token buckets, one per endpoint family, sized from settings and kept below the documented per-IP caps.</summary>
public sealed class RateLimiterRegistry : IDisposable
{
    private readonly Dictionary<EndpointFamily, RateLimiter> _limiters;

    public RateLimiterRegistry(IOptionsMonitor<ScoutSettings> settings) : this(settings.CurrentValue.Api.Limits) { }

    public RateLimiterRegistry(RateLimitSettings limits)
    {
        _limiters = new()
        {
            [EndpointFamily.MatchHistory] = PerMinute(limits.MatchHistoryPerMin),
            [EndpointFamily.HeroStats] = PerMinute(limits.HeroStatsPerMin),
            [EndpointFamily.Metadata] = PerMinute(limits.MetadataPerMin),
            [EndpointFamily.Analytics] = PerMinute(limits.AnalyticsPerMin),
            // A token back every 60/n minutes rather than all n at the top of the hour (1.0.6): spent in one bad minute,
            // the bucket used to stay empty for up to an hour, longer than a match.
            [EndpointFamily.LiveUrl] = new TokenBucketRateLimiter(new()
            {
                TokenLimit = Math.Max(1, limits.LiveUrlPerHour),
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromMinutes(60.0 / Math.Max(1, limits.LiveUrlPerHour)),
                QueueLimit = 4,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true,
            }),
            [EndpointFamily.LiveQuery] = PerMinute(limits.LiveQueryPerMin),
            [EndpointFamily.Assets] = PerMinute(10),
            [EndpointFamily.Default] = PerMinute(limits.DefaultPerMin),
        };
    }

    public RateLimiter Get(EndpointFamily family) => _limiters[family];

    /// <summary>Smooth bucket: the per-minute quota is spread over the minute (one token every 60/n seconds, burst of n/4).</summary>
    private static RateLimiter PerMinute(int perMinute)
    {
        perMinute = Math.Max(1, perMinute);
        int burst = Math.Max(1, perMinute / 4);
        return new TokenBucketRateLimiter(new()
        {
            TokenLimit = burst,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromSeconds(60.0 / perMinute),
            QueueLimit = 1000,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });
    }

    public void Dispose() { foreach (var l in _limiters.Values) l.Dispose(); }
}

public enum RequestPriority { Foreground, Background }
