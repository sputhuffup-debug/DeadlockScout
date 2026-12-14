using System.Collections.Concurrent;
using System.Windows.Media;
using DeadlockScout.App.Services;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Builds;
using DeadlockScout.Core.Cues;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Laning;
using DeadlockScout.Core.Settings;
using DeadlockScout.Core.Meter;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Objectives;
using DeadlockScout.Core.PostMatch;
using DeadlockScout.Core.Scouting;
using DeadlockScout.Core.Session;

namespace DeadlockScout.App.ViewModels;

/// <summary>
/// Everything the overlay shows, written by <see cref="MatchSession"/> from background threads and read by the 1 Hz
/// overlay timer on the dispatcher through <see cref="Refresh"/>. Collections are only mutated inside Refresh/Set calls
/// that the window invokes on its thread.
/// </summary>
public sealed class OverlayState
{
    public StatusViewModel Status { get; } = new();
    /// <summary>
    /// The game's display mode as last seen with the game in front ("borderless (from Windows)"), for the setup lines;
    /// empty until then.
    /// </summary>
    public string DisplaySeen { get; set; } = "";
    public PaceStripViewModel Pace { get; } = new();
    public ScoutListViewModel Scout { get; } = new();
    public EnemyPaceViewModel EnemyPace { get; } = new();
    public BuildHintViewModel Build { get; } = new();
    public ObjectivesViewModel Objectives { get; } = new();
    public TimersViewModel Timers { get; } = new();
    /// <summary>The live game clock for the timers; replaced on Reset.</summary>
    public LiveClock Clock { get; private set; } = new();
    /// <summary>The timers' schedule and lead, set by the session from settings.</summary>
    public TimerSettings TimerSettings = new();
    public CampTimerSettings CampSettings = new();
    /// <summary>Both teams' souls from the broadcast (<see cref="TeamSoulsLead"/>); set when the roster is known.</summary>
    public TeamSoulsLead? TeamLead { get; set; }
    /// <summary>The neutral camps seen in this match's broadcast (Direct feed), for the respawn rows in the timers panel.</summary>
    public CampTracker CampTracker { get; set; } = new();
    /// <summary>Where your hero stood in the latest broadcast snapshot; the camp rows show the cleared camps nearest it.</summary>
    public (float X, float Y)? MyPosition { get; set; }
    /// <summary>The broadcast delay assumed when only the broadcast gives the clock: 0 while spectating, where you watch the broadcast itself.</summary>
    public TimeSpan AssumedDelay = TimeSpan.FromSeconds(45);
    /// <summary>The audio cues' switches, read each second so a change applies at once (set by the composition root).</summary>
    public Func<AudioSettings> AudioSettings = () => new();
    /// <summary>Cues to play: raised on the UI thread during <see cref="Refresh"/>, only in a live match (never for the demo).</summary>
    public event Action<IReadOnlyList<Cue>>? CuesFired;
    private CueTracker _cues = new();
    private IReadOnlyList<TimeSpan> _pushNowSpawns = Array.Empty<TimeSpan>();
    private readonly List<string> _soonObjectives = new();
    private TimeSpan? _cueClock;

    /// <summary>The demo lobby's clocks: the timers' at the laning phase, the objectives' just before the mid boss returns.</summary>
    public TimeSpan? DemoClock, DemoObjectiveClock;
    /// <summary>The urn's schedule, set by the session from settings (defaults 10:00, then every 5:00, checked on a real match).</summary>
    public TimeSpan UrnFirstSpawn = TimeSpan.FromMinutes(10), UrnInterval = TimeSpan.FromMinutes(5);
    /// <summary>Kept across matches: Reset() does not clear it (it puts the real one back after the demo).</summary>
    public PostMatchViewModel LastMatch { get; } = new();
    /// <summary>The camp and crate respawns seen this run, for Diagnostics' "Copy check results" (check 7). In memory only.</summary>
    public Core.Diagnostics.RecentLines Respawns { get; } = new(20);
    /// <summary>Kept across matches; the overlay shows it only while no match is live (hideout and menus).</summary>
    public SessionViewModel Session { get; } = new();
    public WeeklyViewModel Weekly { get; } = new();
    /// <summary>Home's four tiles (2.0): today, rank, pace against the gate, last week.</summary>
    public TileViewModel TodayTile { get; } = new("Today");
    public TileViewModel RankTile { get; } = new("Rank");
    public TileViewModel PaceTile { get; } = new("Pace vs the gate");
    public TileViewModel WeekTile { get; } = new("Last week");
    /// <summary>Home's score tile (2.0): your games' average score against the gate and its trend; in the pace tile's place once there are scores.</summary>
    public TileViewModel ScoreTile { get; } = new("Game score");
    private bool _hasScores;
    public bool HasScores { get => _hasScores; private set { if (_hasScores == value) return; _hasScores = value; ScoresChanged?.Invoke(); } }
    /// <summary>Raised when the score tile takes or gives back the pace tile's place.</summary>
    public event Action? ScoresChanged;
    private IReadOnlyList<int>? _realScores;

    /// <summary>Your newest games' scores (newest first) for Home's tile; held like <see cref="SetSession"/> while the demo shows.</summary>
    public void SetScores(IReadOnlyList<int> newestFirst, bool demo = false)
    {
        if (!demo)
        {
            _realScores = newestFirst;
            if (_isDemo) return;
        }
        if (GameScore.Trend(newestFirst) is not { } t) { HasScores = false; return; }
        ScoreTile.Value = $"{t.Average:0}";
        ScoreTile.Delta = (t.Average - 50) / 250.0;
        ScoreTile.Note = (t.Trend is { } d ? $"{(d >= 0 ? "+" : "−")}{Math.Abs(d):0} on the games before · " : "") + $"{newestFirst.Count} {(newestFirst.Count == 1 ? "game" : "games")}, 50 is level with the gate";
        ScoreTile.Tooltip = "The average of your newest games' scores against the rank gate on their heroes, and how the newer half did against the older half";
        HasScores = true;
    }
    /// <summary>Last month on one card (2.0), on Home in a month's first week.</summary>
    public MonthlyRecapViewModel Monthly { get; } = new();
    private (MonthlyRecap? Recap, AssetCatalog Assets)? _realRecap;

    /// <summary>Sets last month's recap; null hides the card. Held like <see cref="SetSession"/> while the demo shows.</summary>
    public void SetMonthlyRecap(MonthlyRecap? recap, AssetCatalog assets, bool demo = false)
    {
        if (!demo)
        {
            _realRecap = (recap, assets);
            if (_isDemo) return;
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (recap is null) { Monthly.HasData = false; return; }
        string month = recap.MonthStart.ToString("MMMM", inv);
        int decided = recap.Wins + recap.Losses;
        Monthly.Caption = $"{month.ToUpperInvariant()} RECAP";
        Monthly.Headline = $"{recap.Games} games · {recap.Wins} won, {recap.Losses} lost" + (decided > 0 ? $" ({100.0 * recap.Wins / decided:0}%)" : "");

        string Subranks(int n) => $"{(n >= 0 ? "+" : "−")}{Math.Abs(n)} {(Math.Abs(n) == 1 ? "subrank" : "subranks")}";
        Monthly.Rank.Value = Format.Rank(recap.BadgeEnd);
        Monthly.Rank.Delta = recap.RankChange is { } rc && rc != 0 ? rc : null;
        Monthly.Rank.Note = recap.RankChange is { } change ? $"{Subranks(change)} from {Format.Rank(recap.BadgeStart)}"
            : recap.BadgeEnd is null ? "No ranked games" : "One ranked game";
        Monthly.Rank.Tooltip = "Your rank in the month's first ranked game and its last";

        Monthly.Score.Value = recap.AverageScore is { } avg ? $"{avg:0}" : "–";
        Monthly.Score.Delta = recap.AverageScore is { } a ? (a - 50) / 250.0 : null;
        Monthly.Score.Note = recap.ScoreTrend is { } t ? $"{(t >= 0 ? "+" : "−")}{Math.Abs(t):0} from the first half to the second"
            : recap.AverageScore is null ? "No game scored against a gate" : "Too few scored games for a trend";
        Monthly.Score.Tooltip = "Your games' average score against the rank gate on their heroes; 50 is level with the gate";

        Monthly.Improved.Value = recap.Improved?.Name ?? "–";
        Monthly.Improved.Delta = recap.Improved is null ? null : 0.1;
        Monthly.Improved.Note = recap.Improved is { } i ? $"{i.Before:0} → {i.After:0} from the first half to the second" : $"No area rose {MonthlyRecaps.MinGain:0}+ points";
        Monthly.Improved.Tooltip = "The part of the score that rose the most from the month's first half to its second";

        Monthly.Best.Value = recap.Best is { } b ? $"{assets.HeroName(b.HeroId)} · {b.Score}" : "–";
        Monthly.Best.Delta = recap.Best is { } bb ? (bb.Score - 50) / 250.0 : null;
        Monthly.Best.Note = recap.Best is { } g ? $"{(g.Won ? "Won" : "Lost")} · {g.Start.ToLocalTime().ToString("MMM d", inv)}" : "";
        Monthly.Best.Tooltip = "Your highest-scoring game of the month";
        Monthly.BestMatchId = recap.Best?.MatchId ?? 0;

        Monthly.ShareLines = new[]
        {
            $"{month} · {Monthly.Headline}",
            $"Rank: {Monthly.Rank.Value}" + (recap.RankChange is { } c2 ? $" ({Subranks(c2)})" : ""),
            recap.AverageScore is { } s ? $"Average score {s:0}" + (recap.ScoreTrend is { } t2 ? $" ({(t2 >= 0 ? "+" : "−")}{Math.Abs(t2):0} over the month)" : "") : "",
            recap.Improved is { } im ? $"Most improved: {im.Name}, {im.Before:0} → {im.After:0}" : "",
            recap.Best is { } bg ? $"Best game: {assets.HeroName(bg.HeroId)}, {bg.Score} ({(bg.Won ? "won" : "lost")}, {bg.Start.ToLocalTime().ToString("MMM d", inv)})" : "",
        }.Where(l => l.Length > 0).ToList();
        Monthly.HasData = true;
    }

    /// <summary>Home's newest games (2.0), each opening in Games.</summary>
    public System.Collections.ObjectModel.ObservableCollection<RecentGameViewModel> RecentGames { get; } = new();
    private IReadOnlyList<RecentGameViewModel>? _realRecent;

    /// <summary>The four newest standard games for Home, held like <see cref="SetSession"/> while the demo shows.</summary>
    public void SetRecentGames(IReadOnlyList<RecentGameViewModel> games, bool demo = false)
    {
        if (!demo)
        {
            _realRecent = games;
            if (_isDemo) return;
        }
        OnUi(() =>
        {
            RecentGames.Clear();
            foreach (var g in games.Take(4)) RecentGames.Add(g);
        });
    }

    /// <summary>
    /// Runs a change to a bound collection on the UI thread: the session refresh and the post-match report fill them from
    /// background work, and WPF refuses a collection changed off its own thread.
    /// </summary>
    private static void OnUi(Action change)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) change();
        else dispatcher.BeginInvoke(change);
    }

    /// <summary>A history game as Home's row: "Haze · Won · 8/3/11 · 31.2k souls · 52 min ago".</summary>
    public static RecentGameViewModel RecentRow(MatchHistoryEntry e, AssetCatalog assets, DateTimeOffset now)
    {
        var ago = now - e.StartTime - e.Duration;
        string when = ago.TotalMinutes < 60 ? $"{Math.Max(1, (int)ago.TotalMinutes)} min ago"
            : ago.TotalHours < 24 ? $"{(int)ago.TotalHours} h ago"
            : ago.TotalDays < 2 ? "yesterday" : $"{(int)ago.TotalDays} days ago";
        double spm = e.Duration.TotalMinutes > 0 ? e.NetWorth / e.Duration.TotalMinutes : 0;
        return new RecentGameViewModel(e.MatchId, assets.HeroName(e.HeroId),
            e.IsWin ? "Won" : e.IsLoss ? "Lost" : "No result", e.IsWin ? 1 : e.IsLoss ? -1 : 0,
            $"{e.Kills} / {e.Deaths} / {e.Assists}", $"{Format.Count(e.NetWorth)} souls · {spm:0}/min", when);
    }
    /// <summary>The next game's focus (1.1), set between matches by the session refresh.</summary>
    public FocusViewModel Focus { get; } = new();
    private volatile NextFocus? _nextFocus;
    public NextFocus? NextFocus => _nextFocus;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, NextFocus> _focusByMatch = new();
    private DateTimeOffset _focusShownUntil;
    /// <summary>How long the focus line shows at a match's start.</summary>
    public static readonly TimeSpan FocusShownFor = TimeSpan.FromSeconds(60);

    /// <summary>Sets the next game's focus; null clears it (nothing stands out, or too few games).</summary>
    public void SetNextFocus(NextFocus? focus, FocusProgress? progress = null, string? finished = null)
    {
        _nextFocus = focus;
        _focusProgress = progress?.Text;
        _focusFinished = finished;
        if (_isDemo) return;
        ShowFocus(focus);
    }
    private string? _focusProgress, _focusFinished;

    /// <summary>A match turned out not to be a standard game (Street Brawl): no focus line, nothing to judge.</summary>
    public void CancelFocus(long matchId)
    {
        _focusByMatch.TryRemove(matchId, out _);
        Pace.Focus = "";
    }

    /// <summary>The demo lobby's focus: shown in the Overview, and remembered as the demo match's so its report judges it.</summary>
    public void SetDemoFocus(NextFocus focus, long matchId, string progress = "")
    {
        _focusByMatch[matchId] = focus;
        Focus.Progress = progress;
        Focus.Finished = "";
        ShowFocus(focus);
    }

    private void ShowFocus(NextFocus? focus)
    {
        Focus.Goal = focus is null ? "" : char.ToUpperInvariant(focus.Goal[0]) + focus.Goal[1..];
        Focus.Why = focus?.Why ?? "";
        Focus.Progress = _isDemo ? Focus.Progress : _focusProgress ?? "";
        Focus.Finished = _isDemo ? Focus.Finished : _focusFinished ?? "";
        Focus.HasData = focus is not null || Focus.Finished.Length > 0;
    }

    /// <summary>
    /// A match of yours started: its focus is remembered for the post-match report, and shown under the pace strip for
    /// <see cref="FocusShownFor"/>. Not for a spectated match or Street Brawl.
    /// </summary>
    public void StartFocus(long matchId)
    {
        if (_nextFocus is not { } focus) return;
        if (matchId > 0) _focusByMatch[matchId] = focus;
        Pace.Focus = focus.Line;
        _focusShownUntil = DateTimeOffset.UtcNow + FocusShownFor;
    }
    /// <summary>Set by the match session; the session panel hides while it is true.</summary>
    public volatile bool InMatch;
    /// <summary>The live match's mode once its roster says (<see cref="GameModes"/>), 0 before (2.0.1): OCR is off in Street Brawl.</summary>
    public volatile int MatchMode;
    /// <summary>The live match's id while one is on (0 otherwise or when only the content log saw it), for marks.</summary>
    public long CurrentMatchId;
    private DateTimeOffset _markShownUntil;

    /// <summary>Shows "Marked 14:20" in the pace strip for a few seconds.</summary>
    public void ShowMark(TimeSpan at)
    {
        Pace.Mark = $"Marked {PaceMath.FormatClock(at)}";
        _markShownUntil = DateTimeOffset.UtcNow.AddSeconds(4);
    }
    /// <summary>Watching someone else's match: the pace board covers both teams and tags each row with its team.</summary>
    public volatile bool Spectating;

    public SoulRateMeter Meter { get; private set; } = new();
    /// <summary>Mid boss and urn state from the Direct feed; replaced on Reset with <see cref="MidBossRespawn"/>.</summary>
    public ObjectiveTracker ObjectiveTracker { get; private set; } = new();
    public TimeSpan MidBossRespawn { get; set; } = ObjectiveTracker.DefaultMidBossRespawn;
    public volatile PaceCurve? Curve;
    /// <summary>Your own recent games on the hero, for the second pace line; null when there are too few.</summary>
    public volatile PaceCurve? PersonalCurve;
    /// <summary>The rank goal's curve on your hero (the tier above yours by default) and that tier's name, for the gate line.</summary>
    public volatile PaceCurve? GoalCurve;
    public string GoalRank = "";
    /// <summary>The live phase chips; off with <c>goal.phases</c>.</summary>
    public bool ShowPhases = true;
    /// <summary>Your match-history goals, checked live (empty when switched off); and your deaths so far, from the broadcast.</summary>
    public TargetSettings Targets = new();
    /// <summary>The unspent-souls line's threshold for this match; 0 while spectating or with the line off.</summary>
    public volatile int UnspentThreshold;
    /// <summary>The haunted souls warning's threshold for this match; 0 while spectating or with it off.</summary>
    public volatile int HauntedThreshold;
    /// <summary>
    /// The newest soul sample as it came, whether or not the meter kept it (the meter refuses a lower net worth, such as
    /// after souls lost at a death): the unspent-souls line reads it.
    /// </summary>
    public volatile SoulSample? LatestSample;
    /// <summary>This match's spending recap and haunted losses (<see cref="SoulsRecap"/>), fed with every soul sample.</summary>
    public volatile SoulsRecap Recap = new(0);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> _recaps = new();

    /// <summary>Keeps a finished match's recap line for its card once the post-match report comes.</summary>
    public void SetRecap(long matchId, string line) => _recaps[matchId] = line;
    public volatile int MyDeathsRaw = -1;
    public int? MyDeaths { get => MyDeathsRaw < 0 ? null : MyDeathsRaw; set => MyDeathsRaw = value ?? -1; }
    public static readonly TimeSpan MatchRetention = TimeSpan.FromHours(2);
    public readonly ConcurrentDictionary<uint, PaceCurve> EnemyCurves = new();
    public readonly ConcurrentDictionary<uint, NetWorthTick> EnemyTicks = new();
    // Each enemy's broadcast souls over the match, for their lines on the sparkline (locked: written by the session, read by Refresh).
    private readonly ConcurrentDictionary<uint, SoulRateMeter> _enemyMeters = new();
    /// <summary>Each enemy's power-spike item ids (see <see cref="ItemSpikes"/>), and the items they hold with when each showed up.</summary>
    public readonly ConcurrentDictionary<uint, IReadOnlySet<long>> EnemySpikes = new();
    public readonly ConcurrentDictionary<uint, ItemTimeline> EnemyItems = new();
    /// <summary>Each enemy's usual big items on their hero, from their own games (see <see cref="EnemyTendencies"/>).</summary>
    public readonly ConcurrentDictionary<uint, IReadOnlyList<TendencyItem>> EnemyHabits = new();
    /// <summary>Your own items this match (Direct feed), so the next-item nudge skips what you already have.</summary>
    public ItemTimeline MyItems { get; private set; } = new();
    /// <summary>Your usual big items on the hero, the goal rank's buy times and its name, for the next-item nudge.</summary>
    public volatile IReadOnlyList<UsualItem>? UsualBuild;
    public volatile IReadOnlyDictionary<long, ItemTiming>? RankItemTimings;
    public string NextItemRank = "";
    public TimeSpan LatestGameTime;
    public DateTimeOffset ScoutVisibleUntil = DateTimeOffset.MinValue;

    private Roster? _roster;
    private IReadOnlyList<ScoutRow>? _rows;
    private uint _me;
    private AssetCatalog? _assets;
    private volatile bool _rosterDirty;
    private readonly ConcurrentDictionary<uint, HeroMatchup> _matchups = new(); // lane opponent → your hero's record against theirs
    private volatile IReadOnlyDictionary<uint, int> _parties = new Dictionary<uint, int>(); // account → likely party number
    private readonly ConcurrentDictionary<uint, CounterItem> _counters = new(); // enemy → their clearest counter item for your hero
    private readonly ConcurrentDictionary<uint, RecentForm> _forms = new(); // lane opponent → their last games on their hero
    private volatile IReadOnlyList<PlayerHeroStats> _teamForm = Array.Empty<PlayerHeroStats>(); // the lobby's last 30 days on their heroes
    private volatile BuildTables? _buildTables;
    private volatile AbilityPlan? _abilityPlan;
    // The demo lobby borrows the panels. The real session line and last-match report are kept here while it shows, and
    // put back when it ends; live updates that arrive meanwhile land here too.
    private readonly object _demoGate = new();
    private volatile bool _isDemo;
    private (SessionView View, AssetCatalog Assets)? _realSession;
    /// <summary>The friends of the last real session view (never the demo's), for the match history's friend filter.</summary>
    public IReadOnlyList<TeammateRow> Friends => _realSession?.View.Teammates ?? Array.Empty<TeammateRow>();
    private (PostMatchReport Report, AssetCatalog Assets)? _realLastMatch;
    private (WeeklyReport? Report, AssetCatalog Assets)? _realWeekly;
    private string _heroBeforeDemo = "";

    /// <summary>True while the demo lobby fills the panels. A match start, <see cref="EndDemo"/> or any Reset ends it.</summary>
    public bool IsDemo => _isDemo;

    /// <summary>Clears the match data for a fresh fill; if the demo lobby was showing, it ends and the real session and last match come back.</summary>
    public void Reset()
    {
        lock (_demoGate) ResetCore();
    }

    /// <summary>
    /// Clears the panels for the demo lobby. During a match the caller pauses the match session first and resyncs it
    /// when the demo ends (see <c>MatchSession.Resync</c>).
    /// </summary>
    public void BeginDemo()
    {
        lock (_demoGate)
        {
            ResetCore();
            _heroBeforeDemo = Status.HeroName;
            _isDemo = true;
            Status.DemoButton = "Hide demo lobby";
        }
    }

    /// <summary>Takes the demo lobby down, if it is up, and restores what was there before. Never touches live match data.</summary>
    public void EndDemo()
    {
        lock (_demoGate)
            if (_isDemo) ResetCore();
    }

    private void ResetCore()
    {
        if (_isDemo)
        {
            _isDemo = false;
            Status.DemoButton = "Show demo lobby";
            Status.HeroName = _heroBeforeDemo;
            ScoutVisibleUntil = DateTimeOffset.MinValue;
            if (_realSession is { } s) SetSession(s.View, s.Assets); else Session.HasData = false;
            if (_realLastMatch is { } m) SetLastMatch(m.Report, m.Assets); else LastMatch.HasData = false;
            if (_realWeekly is { } w) SetWeekly(w.Report, w.Assets); else Weekly.HasData = false;
            if (_realRecent is { } recent) SetRecentGames(recent); else OnUi(RecentGames.Clear);
            if (_realScores is { } scores) SetScores(scores); else HasScores = false;
            if (_realRecap is { } rr) SetMonthlyRecap(rr.Recap, rr.Assets); else Monthly.HasData = false;
            ShowFocus(_nextFocus);
        }
        // The whole match stays in the meter (a sample every few seconds is a few thousand at most), so the live phases
        // can read your souls at 10:00 and 20:00 long after.
        Meter = new SoulRateMeter(TimeSpan.FromSeconds(Math.Max(30, WindowSeconds)), MatchRetention);
        ObjectiveTracker = new ObjectiveTracker(MidBossRespawn);
        CampTracker = CampTracker.For(CampSettings, TimerSettings);
        TeamLead = null;
        MyDeaths = null;
        LatestSample = null;
        MyPosition = null;
        Objectives.HasData = false;
        Clock = new LiveClock();
        DemoClock = DemoObjectiveClock = null;
        _cues = new CueTracker();
        Timers.HasData = false;
        Curve = null;
        PersonalCurve = null;
        GoalCurve = null;
        _matchups.Clear();
        _parties = new Dictionary<uint, int>();
        _counters.Clear();
        _forms.Clear();
        _demoNotes = null;
        _teamForm = Array.Empty<PlayerHeroStats>();
        _buildTables = null;
        _abilityPlan = null;
        Build.HasData = false;
        EnemyCurves.Clear();
        EnemyTicks.Clear();
        _enemyMeters.Clear();
        EnemySpikes.Clear();
        EnemyItems.Clear();
        EnemyHabits.Clear();
        MyItems = new ItemTimeline();
        UsualBuild = null;
        RankItemTimings = null;
        LatestGameTime = TimeSpan.Zero;
        _roster = null; _rows = null;
        _rosterDirty = true;
        Pace.HasData = false;
        Pace.Line = "";
        Pace.AsOf = "";
    }

    public int WindowSeconds { get; set; } = 120;
    /// <summary>Icons for the spike chips; null in tests, where every chip keeps its placeholder.</summary>
    public ItemIcons? Icons { get; init; }
    /// <summary>Your matchup notes by hero id (settings.json), read each time the lane card is laid out.</summary>
    public Func<IReadOnlyDictionary<int, string>?>? Notes { get; init; }
    private IReadOnlyDictionary<int, string>? _demoNotes;

    /// <summary>The demo lobby's notes, in place of yours, so the screenshots show a note without touching settings.json.</summary>
    public void SetDemoNotes(IReadOnlyDictionary<int, string>? notes) { _demoNotes = notes; _rosterDirty = true; }

    /// <summary>Settings changed: lay the lane card out again in case a matchup note did.</summary>
    public void RefreshNotes() => _rosterDirty = true;

    /// <summary>Every account id and name in the current lobby, for the diagnostics report to leave out.</summary>
    public IEnumerable<string> RosterSecrets()
    {
        if (_roster is not { } r) yield break;
        foreach (var p in r.Players)
        {
            yield return p.AccountId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return p.Name;
        }
    }

    public void SetRoster(Roster roster, IReadOnlyList<ScoutRow> rows, uint me, AssetCatalog assets)
    {
        _roster = roster; _rows = rows; _me = me; _assets = assets;
        _rosterDirty = true;
    }

    /// <summary>Formats the session view. Safe from any thread (scalar bindings only). While the demo shows, a real update is held for after it.</summary>
    public void SetSession(SessionView v, AssetCatalog assets, bool demo = false)
    {
        if (!demo)
        {
            _realSession = (v, assets);
            if (_isDemo) return;
        }
        var t = v.Today;
        var parts = new List<string> { t.Games == 0 ? "No games yet today" : $"Today {t.Wins}–{t.Losses}" };
        if (Math.Abs(t.Streak) >= 2) parts.Add(t.Streak > 0 ? $"won {t.Streak} in a row" : $"lost {-t.Streak} in a row");
        if (t.BadgeNow is { } badge)
            parts.Add(Format.Rank(badge) + (t.BadgeChange is { } change && change != 0 ? $" ({(change > 0 ? "+" : "−")}{Math.Abs(change)} today)" : ""));
        Session.Today = string.Join(" · ", parts);
        Session.Nudge = v.Nudge ?? "";
        Session.HeroPool = v.HeroPool.Count == 0 ? "" : "Hero pool vs meta at your rank: " + string.Join(" · ", v.HeroPool.Select(h =>
        {
            var notes = new List<string>();
            if (h.VersusMeta is { } d) notes.Add($"{(d >= 0 ? "+" : "−")}{Math.Abs(d * 100):0} vs meta");
            if (SessionMath.PaceText(h.Pace) is { } pace) notes.Add(pace);   // "pace −6% vs Oracle, falling"
            return $"{assets.HeroName(h.HeroId)} {Format.Count(h.Matches)} {Format.Pct(h.WinRate)}" + (notes.Count > 0 ? $" ({string.Join(", ", notes)})" : "");
        }));
        Session.Forecast = v.Forecast is { } f ? RankForecasting.Text(f, b => Format.Rank(b)) : "";
        Session.Teammates = v.Teammates is { Count: > 0 } mates ? "With friends: " + string.Join(" · ", mates.Select(SessionMath.TeammateText)) : "";
        TodayTile.Value = t.Games == 0 ? "–" : $"{t.Wins}–{t.Losses}";
        TodayTile.Note = v.Nudge is { Length: > 0 } nudge ? nudge
            : Math.Abs(t.Streak) >= 2 ? (t.Streak > 0 ? $"won {t.Streak} in a row" : $"lost {-t.Streak} in a row")
            : t.Games == 0 ? "no games yet today" : $"{t.Games} {(t.Games == 1 ? "game" : "games")} today";
        TodayTile.Warn = v.Nudge is { Length: > 0 };
        RankTile.Value = t.BadgeNow is { } now ? Format.Rank(now) : "–";
        RankTile.Delta = t.BadgeChange is { } bc && bc != 0 ? bc : null;
        RankTile.Note = string.Join(" · ", new[]
        {
            t.BadgeChange is { } c && c != 0 ? $"{(c > 0 ? "+" : "−")}{Math.Abs(c)} today" : null,
            v.Forecast is { } fc ? RankForecasting.Text(fc, b => Format.Rank(b)).Replace("Rank: ", "") : null,
        }.Where(x => x is not null));
        RankTile.Delta = null; // the rank itself stays gold; its change is in the note
        var paced = v.HeroPool.Where(h => h.Pace is not null).ToList();
        if (paced.Count > 0)
        {
            int games = paced.Sum(h => h.Pace!.Games);
            double vs = paced.Sum(h => h.Pace!.VersusGate * h.Pace.Games) / Math.Max(1, games);
            PaceTile.Label = $"Pace vs {paced[0].Pace!.GateRank}";
            PaceTile.Value = Format.Signed(vs);
            PaceTile.Delta = vs;
            PaceTile.Note = $"your souls against the gate, {games} recent {(games == 1 ? "game" : "games")}";
        }
        else { PaceTile.Label = "Pace vs the gate"; PaceTile.Value = "–"; PaceTile.Delta = null; PaceTile.Note = "no recent games against a gate yet"; }
        Session.HasData = true;
    }

    /// <summary>The weekly summary for the main window; null hides it (no games last week). Held like <see cref="SetSession"/> while the demo shows.</summary>
    public void SetWeekly(WeeklyReport? r, AssetCatalog assets, bool demo = false)
    {
        if (!demo)
        {
            _realWeekly = (r, assets);
            if (_isDemo) return;
        }
        if (r is null) { Weekly.HasData = false; return; }
        var monday = r.Monday.ToDateTime(TimeOnly.MinValue);
        var sunday = monday.AddDays(6);
        string last = sunday.Month == monday.Month ? sunday.ToString("%d") : sunday.ToString("MMM d");
        Weekly.Title = $"LAST WEEK · {monday:MMM d}–{last}".ToUpperInvariant();
        var results = new List<string> { $"{r.Games} {(r.Games == 1 ? "game" : "games")}", $"{r.Wins}–{r.Losses}" };
        if (r.RankEnd is { } end)
            results.Add(r.RankStart is { } start && start != end ? $"{Format.Rank(start)} → {Format.Rank(end)}" : Format.Rank(end));
        Weekly.Results = string.Join(" · ", results);
        WeekTile.Value = $"{r.Wins}–{r.Losses}";
        WeekTile.Note = (r.Spm is { } wspm ? $"{wspm:0} souls/min" + (r.SpmDelta is { } wd ? $", {Format.Signed(wd)}" : "") : $"{r.Games} games")
                        + (r.RankEnd is { } we ? $" · {Format.Rank(we)}" : "");
        var change = new List<string>();
        if (r.Spm is { } spm) change.Add($"{spm:0} souls/min" + (r.SpmDelta is { } d ? $", {Format.Signed(d)} on the week before" : ""));
        if (r.BestPhase is { Delta: { } pd } bp) change.Add($"most improved: {Phases.Name(bp.Phase).ToLowerInvariant()} {Format.Signed(pd)}");
        if (r.BestItem is { } bi) change.Add($"{assets.ItemName(bi.ItemId)} {Format.Clock(-bi.Shift)} earlier");
        Weekly.Change = string.Join(" · ", change);
        Weekly.Focus = "Next week: " + (r.Focus.ItemId is { } id ? r.Focus.Text.Replace("{item}", assets.ItemName(id)) : r.Focus.Text);
        Weekly.HasData = true;
    }

    /// <summary>Formats a finished match's report for the main window. Safe from any thread (scalar bindings only). Held like <see cref="SetSession"/> while the demo shows.</summary>
    public void SetLastMatch(PostMatchReport r, AssetCatalog assets, bool demo = false)
    {
        if (!demo)
        {
            _realLastMatch = (r, assets);
            if (_isDemo) return;
        }
        var hero = assets.HeroName(r.HeroId);
        bool brawl = r.GameMode == GameModes.StreetBrawl;
        LastMatch.Title = $"{(brawl ? "Street Brawl · " : "")}{hero} · {(r.Won ? "Won" : "Lost")} · {Format.Clock(r.Duration)} · {r.Kills}/{r.Deaths}/{r.Assists} · " +
                          $"{r.NetWorth:N0} souls ({r.SoulsPerMinute:0}/min) · {Format.Ordinal(r.TeamNetWorthRank)} of {r.TeamSize} on team";
        LastMatch.Pace = brawl ? "Street Brawl: not compared with the standard games' pace, and kept out of your record and trends"
            : r.Pace.Count == 0 ? "" : r.BenchmarkProvider is null
            ? "Pace: no benchmark for this hero yet"
            : "Pace at " + string.Join(" · ", r.Pace.Select(p =>
                $"{p.Minute}:00 {(p.Delta is { } d ? Format.Signed(d) : "–")}{(p.Percentile is { } pct ? $" ({Format.Ordinal((int)Math.Round(pct))} pct)" : "")}"));
        LastMatch.Lane = r.Lane is { } lane
            ? $"Lane at {lane.Minute}:00: {Format.SignedCount(lane.Difference)} souls against {string.Join(" & ", lane.OpponentHeroIds.Select(assets.HeroName))}"
            : "";
        LastMatch.Phases = PhaseLine(r);
        var chips = (r.Phases ?? Array.Empty<PhaseResult>()).Select(p => new PhaseChipViewModel(p, r.GoalRank)).ToList();
        OnUi(() =>
        {
            LastMatch.Chips.Clear();
            foreach (var c in chips) LastMatch.Chips.Add(c);
        });
        LastMatch.Footer = $"Match {r.MatchId} · {r.StartTime.ToLocalTime():ddd HH:mm}" +
                           (r.BenchmarkProvider is { } prov ? $" · benchmark: {prov} ({r.BenchmarkSampleSize} matches, badges {r.Bracket})" : "");
        LastMatch.Recap = _recaps.TryGetValue(r.MatchId, out var recap) ? "Spending: " + recap : "";
        // The focus this match started with (1.1), judged from its record; none for a match the app did not see start.
        if (_focusByMatch.TryGetValue(r.MatchId, out var focus) && !brawl)
        {
            var result = NextFocusPicker.Judge(focus, NextFocusPicker.Of(r.Mine, r.Duration, assets.ItemCost), r.Duration);
            LastMatch.Focus = NextFocusPicker.ResultLine(focus, result);
            LastMatch.FocusHit = result.Hit switch { true => 1, false => -1, _ => null };
        }
        else { LastMatch.Focus = ""; LastMatch.FocusHit = null; }
        LastMatch.Won = r.Won;
        LastMatch.HasData = true;
    }

    /// <summary>Fills the pace panel's phase slots from the meter and the goal curve; the current phase gets the catch-up hint.</summary>
    private void RefreshPhases()
    {
        var all = GoalCurve is { } goal ? Phases.Live(Meter, goal) : Array.Empty<PhaseResult>();
        var live = ShowPhases ? all : Array.Empty<PhaseResult>();
        var now = Meter.Latest?.GameTime ?? TimeSpan.Zero;
        var current = all.LastOrDefault(p => p.To == now && (Phases.End(p.Phase) is not { } e || now < e));
        Pace.Goals = Meter.Latest is { } latest ? LiveGoals.Line(Targets, now, latest.Souls, MyDeaths, current) ?? "" : "";
        Pace.Unspent = UnspentSouls.Line(LatestSample, UnspentThreshold, HauntedThreshold) ?? "";
        Pace.Loss = LatestSample is { } newest ? Recap.LossLine(newest.GameTime) ?? "" : "";
        if (Pace.Mark.Length > 0 && DateTimeOffset.UtcNow > _markShownUntil) Pace.Mark = "";
        if (Pace.Focus.Length > 0 && DateTimeOffset.UtcNow > _focusShownUntil) Pace.Focus = "";
        foreach (var (slot, i) in Pace.PhaseSlots.Select((s, i) => (s, i)))
        {
            var p = live.FirstOrDefault(r => (int)r.Phase == i);
            slot.Visible = p is not null;
            slot.Value = p?.Delta is { } d ? Format.Signed(d) : "–";
            slot.Delta = p?.Delta;
            slot.Current = p is not null && p.To == now && (Phases.End(p.Phase) is not { } end || now < end);
        }
        Pace.HasPhases = live.Count > 0;
        Pace.CatchUp = live.LastOrDefault() is { } cur && Pace.PhaseSlots[(int)cur.Phase].Current && GoalCurve is { } c
                       && Phases.CatchUpSpm(cur, c) is { } need && Phases.End(cur.Phase) is { } until
            ? $"need {need:0} spm to {Format.Clock(until)} to catch {GoalRank}"
            : "";
    }

    /// <summary>One game's phases against the rank goal, and the phase that cost the most souls; empty without the goal's curve.</summary>
    private static string PhaseLine(PostMatchReport r)
    {
        if (r.Phases is not { Count: > 0 } phases) return "";
        var line = $"Against {r.GoalRank}: " + string.Join(" · ", phases.Select(p =>
            $"{Phases.Name(p.Phase).ToLowerInvariant()} {(p.Delta is { } d ? Format.Signed(d) : "–")}"));
        if (phases.Where(p => p.Gained < p.Expected).OrderBy(p => p.Gained - p.Expected).FirstOrDefault() is { } worst)
            line += $" · most lost in {Phases.Name(worst.Phase).ToLowerInvariant()} ({Format.Count((int)Math.Round(worst.Expected - worst.Gained))} souls)";
        return line;
    }

    /// <summary>The hero's build tables; the ability plan is reduced once here, the item hint at every refresh.</summary>
    public void SetBuild(BuildTables tables)
    {
        _abilityPlan = BuildHints.Plan(tables.Abilities);
        _buildTables = tables;
    }

    public void SetMatchup(uint opponentAccountId, HeroMatchup matchup)
    {
        _matchups[opponentAccountId] = matchup;
        _rosterDirty = true;
    }

    /// <summary>The lobby's last 30 days on their heroes, for the scout list's team lines.</summary>
    public void SetTeamForm(IReadOnlyList<PlayerHeroStats> recent)
    {
        _teamForm = recent;
        _rosterDirty = true;
    }

    /// <summary>An enemy's usual big items on their hero, for the enemy pace board's "next:" line.</summary>
    public void SetTendencies(uint enemyAccountId, IReadOnlyList<TendencyItem> usual)
    {
        if (usual.Count > 0) EnemyHabits[enemyAccountId] = usual;
    }

    /// <summary>A lane opponent's recent form on their hero, the lane card's second line.</summary>
    public void SetForm(uint opponentAccountId, RecentForm form)
    {
        _forms[opponentAccountId] = form;
        _rosterDirty = true;
    }

    /// <summary>An enemy's clearest counter item for your hero, shown as "[!] Inhibitor" on their scout row.</summary>
    public void SetCounter(uint enemyAccountId, CounterItem item)
    {
        _counters[enemyAccountId] = item;
        _rosterDirty = true;
    }

    /// <summary>Likely parties (account → group number), shown as "Team 1" chips next to the names.</summary>
    public void SetParties(IReadOnlyDictionary<uint, int> parties)
    {
        _parties = parties;
        _rosterDirty = true;
    }

    public void UpdateEnemy(NetWorthTick tick, RosterPlayer player, AssetCatalog assets)
    {
        _assets ??= assets;
        EnemyTicks[tick.AccountId] = tick;
        var meter = _enemyMeters.GetOrAdd(tick.AccountId, _ => new SoulRateMeter(Meter.Window, TimeSpan.FromMinutes(20)));
        lock (meter) meter.Add(new SoulSample(tick.GameTime, tick.NetWorth, SampleSource.LiveFeed));
        if (tick.Items is { } items)
            EnemyItems.GetOrAdd(tick.AccountId, _ => new ItemTimeline())
                .Observe(tick.UltimateTrained == true ? items.Append(ItemSpikes.UltimateId) : items, tick.GameTime);
    }

    /// <summary>Called on the UI thread once a second (and on a foreground change): recomputes derived values from samples and curves (never stored).</summary>
    public void Refresh()
    {
        RefreshPace();
        RefreshBuild();
        RefreshObjectives();
        RefreshTimers();
        if (_rosterDirty) { _rosterDirty = false; RebuildScout(); }
        RefreshEnemyPace();
        RefreshCues();
    }

    /// <summary>Hands this second's timers, objectives and pace to the cue tracker and raises what it decides to play.</summary>
    private void RefreshCues()
    {
        if (!InMatch || _isDemo || _cueClock is not { } now) return;
        var cues = _cues.Update(new CueInput(now, _pushNowSpawns, _soonObjectives.ToList(), Pace.GoalDelta), AudioSettings());
        if (cues.Count > 0) CuesFired?.Invoke(cues);
    }

    /// <summary>The timers' rows at the live clock: a countdown to each spawn, gold inside the lead, green once up.</summary>
    private void RefreshTimers()
    {
        var read = DemoClock is { } demo ? (demo, ClockSource.Screen) : Clock.Read(DateTimeOffset.UtcNow, AssumedDelay);
        var rows = read is { } r
            ? SpawnTimers.Merge(SpawnTimers.Rows(r.GameTime, TimerSettings),
                                CampTimers.Rows(r.GameTime, CampTracker.Camps, MyPosition, CampSettings, TimerSettings), TimerSettings.MaxRows)
            : Array.Empty<TimerRow>();
        _cueClock = read?.GameTime;
        _pushNowSpawns = rows.Where(x => x.State == TimerState.PushNow).Select(x => x.At).ToList();
        for (int i = 0; i < Timers.Rows.Length; i++)
        {
            var slot = Timers.Rows[i];
            if (i >= rows.Count) { slot.Visible = false; continue; }
            var row = rows[i];
            slot.Time = Format.Clock(row.At);
            slot.Names = row.Names;
            slot.Note = row.Note;
            slot.Push = row.State == TimerState.PushNow;
            slot.Up = row.State == TimerState.Up;
            slot.Countdown = row.State switch
            {
                TimerState.Up => "up",
                TimerState.PushNow => $"push now · {Format.Clock(row.In)}",
                _ => $"in {Format.Clock(row.In)}",
            };
            slot.Visible = true;
        }
        Timers.ClockLine = read is not { } c ? "" : DemoClock is not null ? "demo clock" : c.Source switch
        {
            ClockSource.Screen => "live clock: HUD (OCR)",
            ClockSource.GameLog => "live clock: game log",
            _ => $"clock: broadcast + {AssumedDelay.TotalSeconds:0} s (approximate; calibrate the OCR timer box for exact)",
        } + (DemoClock is null && Clock.Paused(DateTimeOffset.UtcNow) ? " · game paused, timers held" : "");
        Timers.HasData = rows.Count > 0;
    }

    private void RefreshObjectives()
    {
        var view = ObjectiveTracker.Snapshot();
        int myTeam = Spectating ? 0 : _roster?.Find(_me)?.Team ?? 0;
        var (boss, rejuvs, urn) = view is null ? ("", "", "") : ObjectiveFormat.Lines(view, myTeam);
        Objectives.MidBoss = boss; Objectives.Rejuvs = rejuvs; Objectives.Urn = urn;

        // Countdowns on the live clock; the urn's needs no broadcast, so it shows on the hosted feed too.
        var now = DemoObjectiveClock ?? Clock.Read(DateTimeOffset.UtcNow, AssumedDelay)?.GameTime;
        var lead = TimeSpan.FromSeconds(Math.Max(0, TimerSettings.LeadSeconds));
        var bossIn = now is { } n1 ? ObjectiveCountdowns.MidBoss(view, n1, lead) : null;
        var urnIn = now is { } n2 && (InMatch || DemoObjectiveClock is not null) ? ObjectiveCountdowns.NextUrn(view, n2, UrnFirstSpawn, UrnInterval, lead) : null;
        _soonObjectives.Clear();
        if (bossIn is { Soon: true }) _soonObjectives.Add($"boss@{bossIn.At}");
        if (urnIn is { Soon: true }) _soonObjectives.Add($"urn@{urnIn.At}");
        Objectives.MidBossCountdown = bossIn?.Text ?? "";
        Objectives.MidBossSoon = bossIn?.Soon ?? false;
        Objectives.UrnCountdown = urnIn?.Text ?? "";
        Objectives.UrnSoon = urnIn?.Soon ?? false;
        Objectives.HasData = boss.Length + rejuvs.Length + urn.Length + Objectives.MidBossCountdown.Length + Objectives.UrnCountdown.Length > 0;
    }

    private void RefreshPace()
    {
        var reading = Meter.Read();
        if (reading is null) { Pace.HasData = false; return; }
        var hero = Status.HeroName is { Length: > 0 } h ? h : "You";
        var window = Meter.Window;
        if (Curve is { } curve)
        {
            var e = PaceMath.Evaluate(curve, reading);
            Pace.Line = PaceMath.FormatLine(hero, e, window);
            Pace.Delta = e.Delta;
            Pace.DeltaText = e.Delta is { } d ? Format.Signed(d) : "–";
            Pace.Target = $"pace {e.ExpectedSpm:0}";
            Pace.Percentile = e.Percentile is { } pct ? $"{Format.Ordinal((int)Math.Round(pct))} pct" : "";
            var scale = SparkScale.At(reading.GameTime, Meter.Window);
            Pace.SparkLabel = scale.Label;
            Pace.Sparkline = SparklinePoints(PaceMath.Sparkline(Meter, curve, PaceStripViewModel.SparkSpan, PaceStripViewModel.SparkStep, scale.Window),
                reading.GameTime, scale);
            RefreshRivals(curve, reading.GameTime, scale);
        }
        else
        {
            Pace.Line = $"{hero} · {PaceMath.FormatClock(reading.GameTime)} · {reading.WindowSpm:0} spm ({window.TotalMinutes:0}m) · no benchmark yet";
            Pace.Delta = null;
            Pace.DeltaText = "–";
            Pace.Target = "no benchmark yet";
            Pace.Percentile = "";
            if (Pace.Sparkline.Count > 0) Pace.Sparkline = new PointCollection();
            Pace.SparkLabel = "";
            foreach (var r in Pace.Rivals) { r.Points = new PointCollection(); r.Label = ""; }
        }
        if (PersonalCurve is { } personal && PaceMath.Evaluate(personal, reading).Delta is { } mine)
        {
            Pace.PersonalLine = $"vs your last {personal.SampleSize} on {hero}: {Format.Signed(mine)}";
            Pace.PersonalDelta = mine;
        }
        else
        {
            Pace.PersonalLine = "";
            Pace.PersonalDelta = null;
        }
        if (GoalCurve is { } goal && PaceMath.Evaluate(goal, reading) is { ExpectedSpm: > 0 } g)
        {
            Pace.GoalLine = $"{GoalRank} gate {g.ExpectedSpm:0} spm · you {(g.Delta is { } gd ? Format.Signed(gd) : "–")}";
            Pace.GoalDelta = g.Delta;
        }
        else
        {
            Pace.GoalLine = "";
            Pace.GoalDelta = null;
        }
        RefreshPhases();
        Pace.Hero = hero;
        Pace.Clock = PaceMath.FormatClock(reading.GameTime);
        Pace.Spm = $"{reading.WindowSpm:0} spm ({(window.TotalMinutes >= 1 ? $"{window.TotalMinutes:0}m" : $"{window.TotalSeconds:0}s")})";
        Pace.AsOf = $"as of {PaceMath.FormatClock(reading.GameTime)}";
        Pace.HasData = true;
    }

    /// <summary>
    /// Two enemies' pace on your sparkline, against the same curve as yours so the lines share a scale (a line above
    /// yours is farming faster), each labelled with their souls against yours at their latest broadcast time.
    /// </summary>
    private void RefreshRivals(PaceCurve curve, TimeSpan now, SparkScale scale)
    {
        var picked = _roster is { } roster
            ? Rivals.Pick(roster, _me, EnemyTicks.ToDictionary(kv => kv.Key, kv => kv.Value.NetWorth))
            : Array.Empty<uint>();
        for (int i = 0; i < Pace.Rivals.Length; i++)
        {
            var line = Pace.Rivals[i];
            if (i >= picked.Count || !_enemyMeters.TryGetValue(picked[i], out var meter))
            {
                if (line.Points.Count > 0) line.Points = new PointCollection();
                line.Label = "";
                continue;
            }
            IReadOnlyList<(TimeSpan, double)> points;
            SoulSample? latest;
            lock (meter)
            {
                points = PaceMath.Sparkline(meter, curve, PaceStripViewModel.SparkSpan, PaceStripViewModel.SparkStep, scale.Window);
                latest = meter.Latest;
            }
            line.Points = SparklinePoints(points, now, scale);
            var hero = _roster!.Find(picked[i]) is { } p ? _assets?.HeroName(p.HeroId) ?? p.Name : "Enemy";
            line.Label = latest is { } l ? $"{hero} {Rivals.Gap(l.Souls, Meter.InterpolateAt(l.GameTime))}" : hero;
        }
    }

    /// <summary>
    /// Maps (game time, delta) to the sparkline box: now at the right edge, ten minutes ago at the left, 0% in the middle,
    /// the phase's band (<see cref="SparkScale"/>) filling most of the height and anything past it squeezed into the rest.
    /// </summary>
    private static PointCollection SparklinePoints(IReadOnlyList<(TimeSpan GameTime, double Delta)> points, TimeSpan now, SparkScale scale)
    {
        const double w = PaceStripViewModel.SparkWidth, h = PaceStripViewModel.SparkHeight;
        var span = PaceStripViewModel.SparkSpan.TotalSeconds;
        var pc = new PointCollection(points.Count);
        foreach (var (t, d) in points)
        {
            double x = w - (now - t).TotalSeconds / span * w;
            double y = h / 2 - scale.Position(d) * (h / 2 - 1);
            if (!double.IsFinite(x) || !double.IsFinite(y)) continue; // a point WPF cannot draw breaks the whole window's rendering
            pc.Add(new System.Windows.Point(Math.Max(0, x), y));
        }
        pc.Freeze();
        return pc;
    }

    private void RefreshBuild()
    {
        var tables = _buildTables;
        var reading = Meter.Read();
        RefreshNextItem(reading);
        if (tables is null || reading is null) { Build.HasData = Build.NextItem.Length > 0; return; }
        var hero = Status.HeroName is { Length: > 0 } h ? h : "your hero";

        var buys = BuildHints.CommonBuys(tables.Items, reading.Souls);
        if (buys.Count > 0)
        {
            int bucket = buys[0].Bucket;
            Build.Title = $"Bought at {Format.Count(bucket)}–{Format.Count(bucket + BuildHints.BucketWidth)} souls on {hero}";
            Build.Items = string.Join(" · ", buys.Select(b => $"{ItemName(b.ItemId)} {Format.Pct(b.WinRate)}"));
        }
        else
        {
            Build.Title = $"Build on {hero}";
            Build.Items = "";
        }

        if (_abilityPlan is { } plan)
        {
            var parts = new List<string>();
            if (plan.NextAfter(reading.GameTime) is { } next)
                parts.Add($"Next: {ItemName(next.AbilityId)} {next.Rank} (~{Format.Clock(next.TypicalTime)})");
            if (plan.MaxFirst is { } max) parts.Add($"max {ItemName(max)} first");
            Build.Abilities = string.Join(" · ", parts);
        }
        else Build.Abilities = "";

        Build.HasData = Build.Items.Length > 0 || Build.Abilities.Length > 0 || Build.NextItem.Length > 0;
    }

    /// <summary>
    /// "Next: Headhunter · Oracle has it by 12:07 · in 1:40": your next usual big item against the goal rank's buy time, on
    /// the live clock; gold inside the timers' lead, red once the rank is past it.
    /// </summary>
    private void RefreshNextItem(MeterReading? reading)
    {
        var now = Clock.Read(DateTimeOffset.UtcNow, AssumedDelay)?.GameTime ?? reading?.GameTime;
        Build.NextItemAffordable = false;
        if (UsualBuild is not { } usual || now is not { } t) { Build.NextItem = ""; Build.NextItemState = null; return; }
        var mine = MyItems.Snapshot();
        var owned = mine.Count > 0 ? mine.Keys.ToHashSet() : null;
        var lead = TimeSpan.FromSeconds(Math.Max(0, TimerSettings.LeadSeconds));
        if (NextItem.Next(usual, owned, t, RankItemTimings, lead) is not { } n) { Build.NextItem = ""; Build.NextItemState = null; return; }
        var name = ItemName(n.ItemId);
        Build.NextItem = n.State switch
        {
            NudgeState.NoRank => $"Next: {name} · you usually {Format.Clock(n.Usual.MedianAt)}",
            NudgeState.Late => $"Next: {name} · {NextItemRank} had it by {Format.Clock(n.RankAt!.Value)} ({Format.Clock(-n.In!.Value)} ago)",
            _ => $"Next: {name} · {NextItemRank} has it by {Format.Clock(n.RankAt!.Value)} · in {Format.Clock(n.In!.Value)}",
        };
        // At your current rate, when your souls reach what the rank has when it buys it. Said in place of the clock
        // countdown, so the line stays one line: the overlay's right column is capped and clips what overflows.
        if (n.State is NudgeState.Ahead or NudgeState.Soon && n.RankAt is { } rankAt && reading is { } r && GoalCurve is { } goal
            && NextItem.AtYourPace(r, goal, rankAt) is { } pace)
            Build.NextItem = pace == TimeSpan.Zero
                ? $"Next: {name} · you have {NextItemRank}'s souls for it ({Format.Clock(rankAt)})"
                : $"Next: {name} ~{Format.Clock(pace)} at your pace · {NextItemRank} {Format.Clock(rankAt)}";
        Build.NextItemState = n.State;
        // Your unspent souls already cover it: said in place of the rest, since buying it is the one thing to do.
        int price = _assets?.ItemCost(n.ItemId) ?? 0;
        if (!Spectating && NextItem.Affordable(LatestSample, price) is { } affordable)
        {
            Build.NextItem = $"Next: {name} {price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} · {affordable}";
            Build.NextItemAffordable = true;
        }
    }

    private string ItemName(long id) => _assets?.ItemName(id) ?? $"Item {id}";

    private void RebuildScout()
    {
        Scout.Amber.Clear(); Scout.Sapphire.Clear(); Scout.LaneOpponents.Clear();
        if (_roster is null || _rows is null) return;
        var me = _roster.Find(_me);
        var notes = _demoNotes ?? Notes?.Invoke();
        foreach (var r in _rows)
        {
            var vm = new ScoutRowViewModel
            {
                AccountId = r.Player.AccountId,
                Name = r.Player.Name,
                Hero = _assets?.HeroName(r.Player.HeroId) ?? r.Player.HeroId.ToString(),
                Team = r.Player.Team,
                IsMe = r.Player.AccountId == _me,
                GamesOnHero = r.Flags.HasFlag(ScoutFlags.Private) ? "private" : $"{r.GamesOnHero} on hero / {r.TotalGames}",
                WinRate = r.GamesOnHero > 0 ? Format.Pct(r.WinRateOnHero) : "–",
                Rank = Format.Rank(r.Rank),
                Met = r.MetRecord is { } m ? $"{m.Wins}–{m.Losses}" : "",
                Flag = r.Flag ?? "",
                Lane = r.Player.Lane is { } l ? $"L{l}" : "",
                Matchup = _matchups.TryGetValue(r.Player.AccountId, out var matchup) ? Format.Matchup(matchup) : "",
                Party = _parties.TryGetValue(r.Player.AccountId, out var party) ? party : 0,
                Form = _forms.TryGetValue(r.Player.AccountId, out var form) ? FormLine(form, _assets?.HeroName(r.Player.HeroId) ?? "this hero") : "",
                FormDelta = form?.Delta,
                Counter = _counters.TryGetValue(r.Player.AccountId, out var counter) ? $"[!] {ItemName(counter.ItemId)}" : "",
                CounterTip = counter is { } c
                    ? $"{ItemName(c.ItemId)}: {Status.HeroName} players win {c.Lift * 100:0.0} points more often with it when {_assets?.HeroName(r.Player.HeroId) ?? "this hero"} is on the other team " +
                      $"than they do with it otherwise ({c.Matches:N0} games, every rank, last 30 days)"
                    : "",
                Note = me is not null && r.Player.Team != me.Team ? MatchupNotes.For(notes, r.Player.HeroId) ?? "" : "",
            };
            (r.Player.Team == Teams.Sapphire ? Scout.Sapphire : Scout.Amber).Add(vm);
            if (me is not null && r.Player.Team != me.Team && r.Player.Lane is not null && r.Player.Lane == me.Lane) Scout.LaneOpponents.Add(vm);
        }
        Scout.LaneTitle = me?.Lane is { } lane ? $"Lane {lane} opponents" : "Lane opponents";
        Scout.Teams.Clear();
        foreach (var (team, header) in new[] { (Teams.Amber, TeamHeaders.Amber), (Teams.Sapphire, TeamHeaders.Sapphire) })
        {
            var t = TeamComparison.Summarize(team, _rows, _teamForm);
            Scout.Teams.Add(new TeamLineViewModel(header.Name, header.Brush, TeamLine(t), TeamTip(t)));
        }
    }

    /// <summary>"Emissary 2 – Oracle 1 · 84 games on hero · 30 days 41–29, +4% souls/min".</summary>
    public static string TeamLine(TeamSummary t)
    {
        var parts = new List<string>
        {
            t.LowRank is { } lo && t.HighRank is { } hi ? (lo == hi ? Format.Rank(lo) : $"{Format.Rank(lo)} – {Format.Rank(hi)}") : "ranks –",
        };
        if (t.AverageGamesOnHero is { } g) parts.Add($"{g:0} games on hero");
        if (t.RecentGames > 0)
            parts.Add($"{TeamComparison.RecentDays} days {t.RecentWins}–{t.RecentLosses}" +
                      (t.FormDelta is { } d ? $", {Format.Signed(d)} souls/min" : ""));
        return string.Join(" · ", parts);
    }

    private static string TeamTip(TeamSummary t) =>
        "Rank: the team's lowest and highest. Games on hero: the average over players with public profiles. " +
        $"{TeamComparison.RecentDays} days: their record on the heroes they are playing now, and their souls per minute on them " +
        "against their usual on them over every recorded match (weighted by recent games).";

    /// <summary>"last 10 on Lady Geist: 7–3 · 846/min, +9% on their usual"; "no recent games on Lady Geist".</summary>
    private static string FormLine(RecentForm f, string hero)
    {
        if (f.Games == 0) return $"no recent games on {hero}";
        var line = $"last {f.Games} on {hero}: {f.Wins}–{f.Losses} · {f.SoulsPerMinute:0}/min";
        return f.Delta is { } d ? $"{line}, {Format.Signed(d)} on their usual" : line;
    }

    /// <summary>"next: Boundless Spirit ~34:08": the big item they usually buy next and when, until they have it.</summary>
    private void RefreshTendency(EnemyPaceRowViewModel row, uint accountId, ItemTimeline? timeline, TimeSpan now)
    {
        if (!EnemyHabits.TryGetValue(accountId, out var usual) || usual.Count == 0) { row.NextText = ""; row.NextTip = null; return; }
        var next = EnemyTendencies.Next(usual, timeline?.Snapshot().Keys, now);
        row.NextText = next.Count == 0 ? "" : $"next: {ItemName(next[0].ItemId)} ~{PaceMath.FormatClock(next[0].AvgBuyTime)}";
        row.NextTip = $"Usually buys on this hero (their last {usual[0].Games} games, 90 days):\n" + string.Join("\n",
            usual.Select(u => $"{ItemName(u.ItemId)} · {Math.Round(u.Share * u.Games)} of {u.Games} · ~{PaceMath.FormatClock(u.AvgBuyTime)}"));
    }

    private void RefreshEnemyPace()
    {
        EnemyPace.Title = Spectating ? "Pace vs curve (spectating)" : "Enemy pace";
        int myTeam = Spectating ? 0 : _roster?.Find(_me)?.Team ?? 0;
        EnemyPace.TeamLead = TeamLead?.View(myTeam) is { } lead ? $"Souls: {lead.Text} · {PaceMath.FormatClock(lead.GameTime)}" : "";
        // A reset clears the ticks but not these rows (they belong to the UI thread): drop every row whose player is not
        // in this match, or the board keeps the players of each match watched before.
        for (int i = EnemyPace.Rows.Count - 1; i >= 0; i--)
        {
            var id = EnemyPace.Rows[i].AccountId;
            if (_roster?.Find(id) is null || !EnemyTicks.ContainsKey(id)) EnemyPace.Rows.RemoveAt(i);
        }
        if (_roster is null) return;
        foreach (var (accountId, tick) in EnemyTicks)
        {
            var row = EnemyPace.Rows.FirstOrDefault(r => r.AccountId == accountId);
            if (row is null)
            {
                var p = _roster.Find(accountId);
                if (p is null) continue;
                var hero = _assets?.HeroName(p.HeroId) ?? p.HeroId.ToString();
                if (Spectating) hero = $"{Teams.Name(p.Team)[0]} · {hero}"; // A or S: both teams share the board
                row = new EnemyPaceRowViewModel { AccountId = accountId, Name = p.Name, Hero = hero };
                EnemyPace.Rows.Add(row);
            }
            row.NetWorthText = tick.NetWorth.ToString("N0");
            if (EnemyCurves.TryGetValue(accountId, out var curve) && curve.Points.Count > 1)
            {
                double expected = PaceMath.NetWorthAt(curve, tick.GameTime);
                row.Lead = expected > 0 ? tick.NetWorth / expected - 1 : 0;
                row.Line = $"{row.Hero} · {tick.NetWorth:N0} · {Format.Signed(row.Lead)} vs curve";
                row.DeltaText = Format.Signed(row.Lead);
            }
            else
            {
                row.Lead = 0;
                row.Line = $"{row.Hero} · {tick.NetWorth:N0}";
                row.DeltaText = "";
            }
            var spike = EnemyItems.TryGetValue(accountId, out var timeline) && EnemySpikes.TryGetValue(accountId, out var spikes)
                ? ItemSpikes.Latest(timeline.Snapshot(), spikes, id => _assets?.ItemCost(id) ?? 0, LatestGameTime > tick.GameTime ? LatestGameTime : tick.GameTime)
                : null;
            string name = spike is null ? "" : spike.ItemId == ItemSpikes.UltimateId ? "Ultimate" : ItemName(spike.ItemId);
            row.SpikeFlash = spike?.Flash == true;
            row.SpikeIcon = spike is null || spike.ItemId == ItemSpikes.UltimateId ? null : Icons?.Get(spike.ItemId);
            row.SpikeInitial = name.Length > 0 ? name[..1].ToUpperInvariant() : "";
            string? slot = spike is null ? null : spike.ItemId == ItemSpikes.UltimateId ? "ultimate" : _assets?.Item(spike.ItemId)?.Slot;
            if (slot != row.SpikeSlot)
            {
                row.SpikeSlot = slot;
                row.SpikeColor = Converters.SpikeColor(slot);
                row.SpikeFill = Converters.SpikeFill(slot);
            }
            row.SpikeText = spike is null ? "" : row.SpikeFlash ? $"just got {name}" : name;
            RefreshTendency(row, accountId, timeline, LatestGameTime > tick.GameTime ? LatestGameTime : tick.GameTime);
        }
        // sort by lead, descending
        var sorted = EnemyPace.Rows.OrderByDescending(r => r.Lead).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int current = EnemyPace.Rows.IndexOf(sorted[i]);
            if (current != i) EnemyPace.Rows.Move(current, i);
        }
    }
}
