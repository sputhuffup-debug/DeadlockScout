using DeadlockScout.Api.Http;
using DeadlockScout.Api.Work;
using DeadlockScout.App.ViewModels;
using DeadlockScout.Api.Benchmarks;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Session;
using DeadlockScout.Core.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeadlockScout.App.Services;

/// <summary>
/// Keeps the session view and the weekly summary current: at startup, every <see cref="SessionSettings.RefreshHours"/>,
/// and a few minutes after each match (once the match history has it). Never while a match is live.
/// </summary>
public sealed class SessionRefreshService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(50);
    /// <summary>The match history usually lists a match a couple of minutes after it ends.</summary>
    private static readonly TimeSpan AfterMatch = TimeSpan.FromMinutes(3);

    private readonly SessionService _session;
    private readonly MatchActivityGate _gate;
    private readonly GamePaths _paths;
    private readonly OverlayState _state;
    private readonly AssetCatalog _assets;
    private readonly IOptionsMonitor<ScoutSettings> _settings;
    private readonly ILogger<SessionRefreshService> _log;
    private readonly SemaphoreSlim _matchEnded = new(0);
    private readonly MatchHistoryService _history;
    private readonly IClock _clock;
    private readonly CompositeBenchmark? _benchmark;
    private readonly SoulSourceService? _rates;
    /// <summary>The day the break nudge was last said in the tray, so it is said once a session.</summary>
    private DateTimeOffset? _nudgedOn;

    /// <summary>
    /// The session view's break nudge, once a session (a day as the session view counts it), between matches: the refresh
    /// never runs while one is live. <c>session.nudgeInTray</c> turns it off.
    /// </summary>
    public event Action<string>? BreakNudge;

    public SessionRefreshService(SessionService session, IMatchDetector detector, MatchActivityGate gate, GamePaths paths, OverlayState state,
                                 AssetCatalog assets, IOptionsMonitor<ScoutSettings> settings, ILogger<SessionRefreshService> log,
                                 MatchHistoryService history, IClock clock, CompositeBenchmark? benchmark = null, SoulSourceService? rates = null)
    {
        _benchmark = benchmark;
        _rates = rates;
        _history = history;
        _clock = clock;
        _session = session;
        _gate = gate;
        _paths = paths;
        _state = state;
        _assets = assets;
        _settings = settings;
        _log = log;
        detector.MatchEnded += _ => _matchEnded.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(StartupDelay, ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                await _gate.WaitAsync(RequestPriority.Background, ct).ConfigureAwait(false);
                try
                {
                    if (await _session.RefreshAsync(_paths.AccountId, ct).ConfigureAwait(false) is { } view)
                    {
                        _state.SetSession(view, _assets);
                        if (view.Nudge is { } nudge && _settings.CurrentValue.Session.NudgeInTray && _nudgedOn != view.Today.DayStart && !_state.InMatch)
                        {
                            _nudgedOn = view.Today.DayStart;
                            BreakNudge?.Invoke(nudge);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log.LogWarning(ex, "Session refresh failed"); }
                try { await RefreshWeeklyAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log.LogWarning(ex, "Weekly summary failed"); }
                try { await RefreshFocusAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log.LogWarning(ex, "Next-game focus failed"); }
                try { await RefreshMonthlyAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { _log.LogWarning(ex, "Monthly recap failed"); }

                var idle = TimeSpan.FromHours(Math.Max(1, _settings.CurrentValue.Session.RefreshHours));
                if (await _matchEnded.WaitAsync(idle, ct).ConfigureAwait(false))
                {
                    while (_matchEnded.CurrentCount > 0) await _matchEnded.WaitAsync(ct).ConfigureAwait(false); // collapse repeats
                    await Task.Delay(AfterMatch, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>
    /// The last full week against the one before: their games from the cached history, and the details the match history
    /// caches for good (a game not seen before is fetched once, all in one bulk call).
    /// </summary>
    private async Task RefreshWeeklyAsync(CancellationToken ct)
    {
        uint me = _paths.AccountId;
        if (me == 0) return;
        var now = _clock.UtcNow;
        var since = WeeklySummary.LastWeekStart(now, TimeZoneInfo.Local).AddDays(-7);
        var page = await _history.GetAsync(me, MaxWeeklyGames, ct, since).ConfigureAwait(false);
        _state.SetWeekly(WeeklySummary.Build(page.Games.Where(g => g.Entry.IsStandard).ToList(), now, TimeZoneInfo.Local, _settings.CurrentValue.Targets, _assets.ItemCost), _assets);
    }

    /// <summary>
    /// The next game's focus (1.1): your last 20 standard games against your rank gate, each hero's gate curve, fight rates
    /// and 10:00 counts from their caches (fetched once per hero and patch, in the background between matches).
    /// </summary>
    private async Task RefreshFocusAsync(CancellationToken ct)
    {
        uint me = _paths.AccountId;
        if (me == 0) return;
        var page = await _history.GetAsync(me, NextFocusPicker.Window, ct).ConfigureAwait(false);
        var games = page.Games.Where(g => g.Entry.IsStandard).Take(NextFocusPicker.Window).ToList();
        _state.SetRecentGames(games.Take(4).Select(g => OverlayState.RecentRow(g.Entry, _assets, _clock.UtcNow)).ToList()); // Home's newest games (2.0)
        int tier = RankGoal.Resolve(_settings.CurrentValue.Goal, page.Rank.Current);
        var bracket = RankGoal.Bracket(tier);
        var inputs = new List<(FocusGame Game, TimeSpan Duration, DateTimeOffset Start)>();
        var scores = new List<int>();
        var perHero = new Dictionary<int, HeroRates>();
        foreach (var g in games)
        {
            var r = await RatesAsync(g.Entry.HeroId, bracket, perHero, ct).ConfigureAwait(false);
            inputs.Add((NextFocusPicker.Of(g.Detail, g.Entry.Duration, _assets.ItemCost, r.Gate, r.Fight, r.At10), g.Entry.Duration, g.Entry.StartTime));
            if (GameScore.Of(g.Detail, g.Entry.Duration, r.Gate, _assets.ItemCost, r.Fight, r.At10) is { } score) scores.Add(score.Score);
        }
        _state.SetScores(scores); // Home's score tile (2.0), newest first
        // The focus stays until it is done, so its progress has a start (2.0); a new one is saved with when it began.
        var decision = FocusKeeper.Decide(_settings.CurrentValue.Focus, inputs, RankGoal.Name(tier), _clock.UtcNow);
        if (_settings is DeadlockScout.App.Services.JsonSettingsMonitor monitor && monitor.CurrentValue.Focus != decision.Settings)
            monitor.Save(monitor.CurrentValue.WithFocus(decision.Settings));
        _state.SetNextFocus(decision.Focus, decision.Progress, decision.Finished);
        _log.LogInformation("Next-game focus: {Focus} ({Progress})", decision.Focus?.Goal ?? "none (nothing stands out)", decision.Progress?.Text ?? "-");
    }

    /// <summary>A hero's gate curve, fight rates and 10:00 counts at a bracket, each null when it cannot be had.</summary>
    private sealed record HeroRates(PaceCurve? Gate, FightRates? Fight, LaneRates? At10);

    /// <summary>
    /// <paramref name="heroId"/>'s rates at <paramref name="bracket"/>, fetched once per refresh (<paramref name="seen"/>)
    /// and otherwise from their caches (once per hero and patch, in the background between matches).
    /// </summary>
    private async Task<HeroRates> RatesAsync(int heroId, RankBracket bracket, Dictionary<int, HeroRates> seen, CancellationToken ct)
    {
        if (seen.TryGetValue(heroId, out var known)) return known;
        var curves = _benchmark?.Providers.FirstOrDefault(p => p.Name == AnalyticsBucketBenchmark.ProviderName) ?? (IPaceBenchmark?)_benchmark;
        PaceCurve? gate = null; FightRates? fight = null; LaneRates? at10 = null;
        try { if (curves is not null) gate = await curves.GetAsync(heroId, bracket, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { _log.LogDebug(ex, "No gate curve for hero {Hero}", heroId); }
        try
        {
            if (_rates is not null)
            {
                fight = await _rates.GetFightAsync(heroId, bracket, ct).ConfigureAwait(false);
                at10 = await _rates.GetAt10Async(heroId, bracket, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { _log.LogDebug(ex, "No rank rates for hero {Hero}", heroId); }
        return seen[heroId] = new HeroRates(gate, fight, at10);
    }

    /// <summary>
    /// Last month on one card (2.0), in a month's first week: its standard games from the cached history, each scored
    /// against the rank gate on its hero (details the history caches for good; new ones in one bulk call). Hidden after.
    /// </summary>
    private async Task RefreshMonthlyAsync(CancellationToken ct)
    {
        uint me = _paths.AccountId;
        var now = _clock.UtcNow;
        if (me == 0 || !MonthlyRecaps.Showing(now, TimeZoneInfo.Local))
        {
            _state.SetMonthlyRecap(null, _assets);
            return;
        }
        var start = MonthlyRecaps.LastMonthStart(now, TimeZoneInfo.Local);
        var page = await _history.GetAsync(me, MaxMonthlyGames, ct, start).ConfigureAwait(false);
        var end = MonthlyRecaps.NextMonthStart(start, TimeZoneInfo.Local);
        var games = page.Games.Where(g => g.Entry.IsStandard && g.Entry.StartTime < end).ToList();
        var bracket = RankGoal.Bracket(RankGoal.Resolve(_settings.CurrentValue.Goal, page.Rank.Current));
        var perHero = new Dictionary<int, HeroRates>();
        var scored = new List<(MatchHistoryEntry, GameScoreResult?)>();
        foreach (var g in games)
        {
            var r = await RatesAsync(g.Entry.HeroId, bracket, perHero, ct).ConfigureAwait(false);
            scored.Add((g.Entry, GameScore.Of(g.Detail, g.Entry.Duration, r.Gate, _assets.ItemCost, r.Fight, r.At10)));
        }
        var recap = MonthlyRecaps.Build(scored, start, TimeZoneInfo.Local);
        _state.SetMonthlyRecap(recap, _assets);
        _log.LogInformation("Monthly recap: {Games} games", recap?.Games ?? 0);
    }

    /// <summary>A busy month, capped so it still costs one bulk call for the details not cached yet.</summary>
    private const int MaxMonthlyGames = 150;

    /// <summary>Two weeks of games, capped so a very busy fortnight still costs one bulk call.</summary>
    private const int MaxWeeklyGames = 80;

    public override void Dispose()
    {
        _matchEnded.Dispose();
        base.Dispose();
    }
}
