using System.Net;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Caching;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeadlockScout.Api.Live;

/// <summary>
/// Finds a match's broadcast URL: <c>live/url</c> on the API once per match (cached), with retries while the API is
/// unreachable. Valve hands broadcast URLs only to a Steam client that spectates the match, which the API does for us.
/// The URL cannot be guessed: current relay addresses carry a per-broadcast token
/// (<c>http://dist1-ord1.steamcontent.com/tv/{match_id}_{token}</c>, seen Oct 27, 2026).
/// </summary>
public sealed class BroadcastUrlResolver
{
    private readonly IDeadlockApi _api;
    private readonly ICache _cache;
    private readonly ILogger _log;
    private readonly DeadlockScout.Core.Diagnostics.DiagnosticsLog? _diagnostics;

    public BroadcastUrlResolver(IDeadlockApi api, ICache cache, ILogger<BroadcastUrlResolver>? log = null,
                                DeadlockScout.Core.Diagnostics.DiagnosticsLog? diagnostics = null)
    {
        _diagnostics = diagnostics;
        _api = api;
        _cache = cache;
        _log = log ?? NullLogger<BroadcastUrlResolver>.Instance;
    }

    /// <summary>Delays between attempts; replaceable in tests.</summary>
    /// <remarks>
    /// Long, because live/url allows a few requests an hour (1.0.6): 30 s, 2 min, then 5 min between attempts. Time spent
    /// waiting for our own rate limiter's next token is waited out on top and does not count as an attempt.
    /// </remarks>
    public Func<int, TimeSpan> Backoff { get; init; } = attempt => attempt switch { 1 => TimeSpan.FromSeconds(30), 2 => TimeSpan.FromMinutes(2), _ => TimeSpan.FromMinutes(5) };
    /// <summary>How many times one lookup waits for our own rate limiter's next token.</summary>
    public int MaxTokenWaits { get; init; } = 4;
    /// <summary>The longest wait for our own rate limiter's next token before giving up.</summary>
    public TimeSpan MaxTokenWait { get; init; } = TimeSpan.FromMinutes(16);
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
    public int MaxAttempts { get; init; } = 4;

    public async Task<string?> ResolveAsync(long matchId, CancellationToken ct)
    {
        int attempt = 0, held = 0;
        while (attempt < MaxAttempts)
        {
            try
            {
                return await _cache.GetOrCreateAsync(CacheKeys.LiveUrl(matchId), TimeSpan.FromHours(6),
                    c => _api.LiveUrlAsync(matchId, c), staleWhileRevalidate: false, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
            {
                _log.LogWarning("Match {MatchId} has no live broadcast: {Message}", matchId, ex.Message);
                return null;
            }
            // Our own limiter had no token, so nothing was sent: wait for the next one without spending an attempt (1.0.6).
            catch (DeadlockScout.Api.Http.LocalRateLimitException ex) when (ex.RetryAfter <= MaxTokenWait && held++ < MaxTokenWaits)
            {
                _log.LogInformation("live/url for match {MatchId}: next allowed request in {Wait}; waiting for it", matchId, ex.RetryAfter);
                var wait = ex.RetryAfter + TimeSpan.FromSeconds(1);
                _diagnostics?.LiveUrlTokenWait(wait);
                await Delay(wait, ct).ConfigureAwait(false);
            }
            // HttpClient reports its own timeout as a cancellation (TaskCanceledException over a TimeoutException). Only the
            // caller's token means stop: a timed-out live/url is a failure like any other and is asked again (1.0.1; on
            // Nov 18 one timeout ended the whole match's feed without a word).
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                attempt++;
                _log.LogWarning("live/url for match {MatchId} failed (attempt {Attempt} of {Max}): {Message}", matchId, attempt, MaxAttempts, ex.Message);
                if (attempt < MaxAttempts) await Delay(Backoff(attempt), ct).ConfigureAwait(false);
            }
        }
        return null;
    }
}
