using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Caching;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;
using Microsoft.Extensions.Options;

namespace DeadlockScout.Api.Benchmarks;

/// <summary>
/// Priority 3, optional view: your own last N games on the hero (match-history, then metadata per match, background
/// priority, each immutable and cached forever). Invalidated by a new match on the hero.
/// </summary>
public sealed class PersonalBenchmark : IPaceBenchmark
{
    public const string ProviderName = "personal";

    private readonly IDeadlockApi _api;
    private readonly ICache _cache;
    private readonly IOptionsMonitor<ScoutSettings> _settings;
    private readonly Func<uint> _me;

    public PersonalBenchmark(IDeadlockApi api, ICache cache, IOptionsMonitor<ScoutSettings> settings, Func<uint> myAccountId)
    {
        _api = api;
        _cache = cache;
        _settings = settings;
        _me = myAccountId;
    }

    public int Priority => 3;
    public string Name => ProviderName;

    public async Task<PaceCurve?> GetAsync(int heroId, RankBracket bracket, CancellationToken ct)
    {
        uint me = _me();
        if (me == 0) return null;
        var history = await _cache.GetOrCreateAsync(CacheKeys.MatchHistory(me), TimeSpan.FromMinutes(10),
            async c => (await _api.MatchHistoryAsync(me, c).ConfigureAwait(false)).ToList(), staleWhileRevalidate: true, ct).ConfigureAwait(false);
        var cfg = _settings.CurrentValue.Meter;
        var since = DateTimeOffset.UtcNow - TimeSpan.FromDays(Math.Max(1, cfg.PersonalMaxAgeDays));
        // Recent, completed games only: a game you left stops early and would drag the curve down.
        // Standard games only: a Street Brawl game is shorter and paced differently (1.0.7).
        var onHero = history.Where(h => h.HeroId == heroId && h.IsStandard && h.StartTime >= since && !h.Abandoned && (h.IsWin || h.IsLoss))
            .Take(cfg.PersonalSampleSize).ToList();
        if (onHero.Count < 3) return null;

        var key = CacheKeys.PersonalCurve(heroId, me) + $":{onHero[0].MatchId}";
        var curve = await _cache.GetOrCreateAsync<PaceCurve?>(key, null, async c =>
        {
            var series = new List<IReadOnlyList<NetWorthPoint>>();
            // The matches not cached yet in one bulk call (2.0.1): one call each went to the single-match endpoint, whose
            // 3 an hour are for asking Steam, and spent them.
            var metas = new Dictionary<long, MatchMetadata>();
            var missing = new List<long>();
            foreach (var h in onHero)
            {
                if (await _cache.GetAsync<MatchMetadata>(CacheKeys.MatchMetadata(h.MatchId), c).ConfigureAwait(false) is { } cached) metas[h.MatchId] = cached;
                else missing.Add(h.MatchId);
            }
            if (missing.Count > 0)
            {
                try
                {
                    foreach (var m in await _api.MatchesAsync(missing, c).ConfigureAwait(false))
                    {
                        metas[m.MatchId] = m;
                        await _cache.SetAsync(CacheKeys.MatchMetadata(m.MatchId), m, null, c).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !c.IsCancellationRequested)
                {
                    // Unavailable now (503, a long 429, a timeout): the curve is built from what is cached, or tried next pass.
                }
            }
            foreach (var h in onHero)
            {
                var meta = metas.GetValueOrDefault(h.MatchId);
                var mine = meta?.Players.FirstOrDefault(p => p.AccountId == me);
                if (mine is { NetWorthSeries.Count: >= 2 }) series.Add(mine.NetWorthSeries);
            }
            var built = CurveBuilder.FromSeries(heroId, RankBracket.All, "personal", ProviderName, series, minMatches: 3);
            return built.Points.Count > 1 ? built : null; // too few: not cached, so the next pass tries again
        }, staleWhileRevalidate: false, ct).ConfigureAwait(false);
        return curve;
    }
}
