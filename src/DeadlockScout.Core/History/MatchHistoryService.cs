using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Caching;
using DeadlockScout.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeadlockScout.Core.History;

/// <summary>
/// Builds the match history page. The history is the cached list the session view and post-match report share (one
/// call per 10 minutes at most). Each finished match's detail is cached for good under <see cref="CacheKeys.MatchDetail"/>,
/// so only matches not seen before are asked for, all in one bulk metadata call; a match the API has not processed yet
/// shows without detail and is asked for again next time. The page works without any detail at all.
/// Matches the app saw you play (<see cref="PlayedMatches"/>) that the history does not list yet are asked for in the
/// same bulk call: once processed they join the history from their metadata, until then they are processing cards.
/// </summary>
public sealed class MatchHistoryService
{
    /// <summary>How far back the rank chart reaches.</summary>
    public static readonly TimeSpan RankWindow = TimeSpan.FromDays(30);
    /// <summary>How many history rows the trends can cover; they come from the same cached history call, so no extra cost.</summary>
    public const int TrendGames = 100;

    private readonly IDeadlockApi _api;
    private readonly ICache _cache;
    private readonly IClock _clock;
    private readonly PlayedMatches? _played;
    private readonly ILogger _log;

    public MatchHistoryService(IDeadlockApi api, ICache cache, IClock clock, ILogger<MatchHistoryService>? log = null, PlayedMatches? played = null)
    {
        _api = api;
        _cache = cache;
        _clock = clock;
        _played = played;
        _log = log ?? NullLogger<MatchHistoryService>.Instance;
    }

    /// <summary>
    /// The page from the cache alone (0.8), with no call at all: the history list as last fetched, even when it has
    /// expired, and only the details already cached. Null when nothing was ever cached. The window shows it at once and
    /// then <see cref="GetAsync"/> brings what is new.
    /// </summary>
    public async Task<MatchHistoryPage?> GetCachedAsync(uint me, int count, CancellationToken ct)
    {
        if (me == 0 || await _cache.GetAnyAsync<List<MatchHistoryEntry>>(CacheKeys.MatchHistory(me), ct).ConfigureAwait(false) is not { } cached)
            return null;
        return await BuildAsync(me, count, null, cached.ToList(), fetch: false, ct).ConfigureAwait(false);
    }

    /// <param name="since">Only games that started at or after it (the weekly summary's two weeks); null for the newest <paramref name="count"/>.</param>
    public async Task<MatchHistoryPage> GetAsync(uint me, int count, CancellationToken ct, DateTimeOffset? since = null)
    {
        var history = me == 0 ? new List<MatchHistoryEntry>() : await _cache.GetOrCreateAsync(CacheKeys.MatchHistory(me), TimeSpan.FromMinutes(10),
            async c => (await _api.MatchHistoryAsync(me, c).ConfigureAwait(false)).ToList(), staleWhileRevalidate: true, ct).ConfigureAwait(false);
        return await BuildAsync(me, count, since, history.ToList(), fetch: true, ct).ConfigureAwait(false); // a copy: the cached list is shared
    }

    private async Task<MatchHistoryPage> BuildAsync(uint me, int count, DateTimeOffset? since, List<MatchHistoryEntry> history, bool fetch,
                                                    CancellationToken ct)
    {
        // Matches you played that the history does not list yet: a row built from their metadata once it came, else pending.
        var listed = history.Select(g => g.MatchId).ToHashSet();
        var unlisted = _played is null || me == 0
            ? new List<PlayedMatch>()
            : (await _played.RecentAsync(me, ct).ConfigureAwait(false)).Where(p => !listed.Contains(p.MatchId)).ToList();
        var pending = new List<PlayedMatch>();
        foreach (var p in unlisted)
        {
            if (await _cache.GetAsync<MatchHistoryEntry>(CacheKeys.PlayedEntry(me, p.MatchId), ct).ConfigureAwait(false) is { } e) Insert(history, e);
            else pending.Add(p);
        }
        var recent = Recent(history, count, since);

        var details = new Dictionary<long, MatchDetail>();
        var missing = new List<long>();
        foreach (var g in recent)
        {
            if (await _cache.GetAsync<MatchDetail>(CacheKeys.MatchDetail(me, g.MatchId), ct).ConfigureAwait(false) is { } d) details[g.MatchId] = d;
            else missing.Add(g.MatchId);
        }
        missing.AddRange(pending.Select(p => p.MatchId));
        if (fetch && missing.Count > 0)
        {
            try
            {
                foreach (var m in await _api.MatchesAsync(missing, ct).ConfigureAwait(false))
                {
                    if (HistoryMath.Detail(m, me) is not { } d) continue;
                    details[m.MatchId] = d;
                    await _cache.SetAsync(CacheKeys.MatchDetail(me, m.MatchId), d, null, ct).ConfigureAwait(false);
                    if (pending.Find(p => p.MatchId == m.MatchId) is { } played && HistoryMath.Entry(m, me) is { } entry)
                    {
                        pending.Remove(played);
                        Insert(history, entry);
                        await _cache.SetAsync(CacheKeys.PlayedEntry(me, m.MatchId), entry, PlayedMatches.Keep, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Match details unavailable for {Count} games; showing the history alone", missing.Count);
            }
            recent = Recent(history, count, since);
        }
        // A row's mode checked against its match's players (2.0.1): 8 is Street Brawl whatever the row says. A brawl
        // game counted as standard would be scored against a standard gate and feed the focus, the score tile and the
        // weekly summary. When a row changes, the page's games are picked again.
        if (CorrectModes(history, details) is > 0 and var corrected)
        {
            _log.LogInformation("Match history: {Count} games' mode set from their player count (the API's mode said otherwise)", corrected);
            recent = Recent(history, count, since);
        }

        return new MatchHistoryPage(
            HistoryMath.Summarize(recent),
            HistoryMath.Rank(history, _clock.UtcNow - RankWindow),
            recent.Select(g => new HistoryGame(g, details.GetValueOrDefault(g.MatchId))).ToList(),
            PerMode(history, TrendGames), // the trends' last 20/50/100 games, of each mode
            pending.Where(p => since is null || p.StartedAt >= since).ToList());
    }

    /// <summary>Replaces each row whose mode its match's player count contradicts; how many were replaced.</summary>
    public static int CorrectModes(List<MatchHistoryEntry> history, IReadOnlyDictionary<long, MatchDetail> details)
    {
        int changed = 0;
        for (int i = 0; i < history.Count; i++)
        {
            if (!details.TryGetValue(history[i].MatchId, out var d)) continue;
            int? mode = GameModes.Effective(history[i].GameMode, d.Team.Count + d.Enemies.Count);
            if (mode == history[i].GameMode) continue;
            history[i] = history[i] with { GameMode = mode };
            changed++;
        }
        return changed;
    }

    /// <summary>Slots a row in by start time, keeping the API's own order for the rest.</summary>
    private static void Insert(List<MatchHistoryEntry> history, MatchHistoryEntry entry)
    {
        int at = history.FindIndex(g => g.StartTime < entry.StartTime);
        history.Insert(at < 0 ? history.Count : at, entry);
    }

    /// <summary>
    /// The newest <paramref name="count"/> games of each mode (1.0.7), in the history's order: the standard view still
    /// shows its full count when Street Brawl games are among the newest, and the Street Brawl view gets its own.
    /// With <paramref name="since"/>, every game from then.
    /// </summary>
    private static List<MatchHistoryEntry> Recent(IEnumerable<MatchHistoryEntry> history, int count, DateTimeOffset? since)
    {
        if (since is not null) return history.Where(g => g.StartTime >= since).ToList();
        return PerMode(history, count);
    }

    /// <summary>The newest <paramref name="count"/> standard games and the newest <paramref name="count"/> Street Brawl ones, in order.</summary>
    public static List<MatchHistoryEntry> PerMode(IEnumerable<MatchHistoryEntry> history, int count)
    {
        int standard = 0, brawl = 0;
        var kept = new List<MatchHistoryEntry>();
        foreach (var g in history)
        {
            if (g.IsStreetBrawl ? brawl++ < count : standard++ < count) kept.Add(g);
            if (standard >= count && brawl >= count) break;
        }
        return kept;
    }
}
