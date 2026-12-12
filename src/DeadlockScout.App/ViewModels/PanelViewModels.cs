using System.Collections.ObjectModel;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Builds;
using DeadlockScout.Core.Models;

namespace DeadlockScout.App.ViewModels;

public sealed class StatusViewModel : ObservableObject
{
    private string _phase = "Waiting for a match";
    private long _matchId;
    private string _heroName = "";
    private string _detection = "";
    private string _warning = "";
    private string _demoButton = "Show demo lobby";
    public string Phase { get => _phase; set => Set(ref _phase, value); }
    public long MatchId { get => _matchId; set => Set(ref _matchId, value); }
    public string HeroName { get => _heroName; set => Set(ref _heroName, value); }
    /// <summary>Paths found, condebug state, feed URL: shown in the main window.</summary>
    public string Detection { get => _detection; set => Set(ref _detection, value); }
    public string Warning { get => _warning; set => Set(ref _warning, value); }
    /// <summary>The main window's demo button: it toggles, and a match start ends the demo from another thread.</summary>
    public string DemoButton { get => _demoButton; set => Set(ref _demoButton, value); }
}

/// <summary>The pace strip: <c>Haze · 14:20 · 612 spm (2m) · pace 580 · +5% · 58th pct</c>.</summary>
public sealed class PaceStripViewModel : ObservableObject
{
    private string _line = "";
    private string _asOf = "";
    private string _provider = "";
    private int _sampleSize;
    private string _bracket = "";
    private string _sourceLabel = "broadcast";
    private double? _delta;
    private bool _hasData;
    private PointCollection _sparkline = new();
    private string _sparkLabel = "";
    private string _personalLine = "";
    private string _goalLine = "";
    private string _catchUp = "";
    private bool _hasPhases;
    private double? _goalDelta;
    private double? _personalDelta;
    public string Line { get => _line; set => Set(ref _line, value); }

    // The same reading in pieces, for the scoreboard layout: a big delta with the numbers beside it.
    private string _hero = "", _clock = "", _deltaText = "", _spm = "", _target = "", _percentile = "";
    public string Hero { get => _hero; set => Set(ref _hero, value); }
    /// <summary>Game clock of the reading, "14:20".</summary>
    public string Clock { get => _clock; set => Set(ref _clock, value); }
    /// <summary>"+11%", or "–" without a benchmark.</summary>
    public string DeltaText { get => _deltaText; set => Set(ref _deltaText, value); }
    /// <summary>"643 spm (2m)".</summary>
    public string Spm { get => _spm; set => Set(ref _spm, value); }
    /// <summary>"pace 580", or "no benchmark yet".</summary>
    public string Target { get => _target; set => Set(ref _target, value); }
    /// <summary>"73rd pct", or empty.</summary>
    public string Percentile { get => _percentile; set => Set(ref _percentile, value); }

    /// <summary>"as of 12:40" because the broadcast is delayed.</summary>
    public string AsOf { get => _asOf; set => Set(ref _asOf, value); }
    public string Provider { get => _provider; set => Set(ref _provider, value); }
    public int SampleSize { get => _sampleSize; set => Set(ref _sampleSize, value); }
    public string Bracket { get => _bracket; set => Set(ref _bracket, value); }
    public string SourceLabel { get => _sourceLabel; set => Set(ref _sourceLabel, value); }
    public double? Delta { get => _delta; set => Set(ref _delta, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
    /// <summary>
    /// The sparkline: pace delta over the last ten minutes in a <see cref="SparkWidth"/> × <see cref="SparkHeight"/> box,
    /// measured and scaled by the phase (<see cref="SparkScale"/>). Empty until there are a few points.
    /// </summary>
    public PointCollection Sparkline { get => _sparkline; set { if (Set(ref _sparkline, value)) Raise(nameof(HasSparkline)); } }
    public bool HasSparkline => _sparkline.Count >= 3;
    /// <summary>"±40% · 4m": the band's edge and the window the line is measured over, which widen with the phase.</summary>
    public string SparkLabel { get => _sparkLabel; set => Set(ref _sparkLabel, value); }
    /// <summary>Two enemies' pace on the same sparkline scale (lane opponents first); they end where the broadcast does.</summary>
    public RivalLine[] Rivals { get; } = { new(0), new(1) };
    public const double SparkWidth = 240, SparkHeight = 26;
    public static readonly TimeSpan SparkSpan = TimeSpan.FromMinutes(10), SparkStep = TimeSpan.FromSeconds(30);
    /// <summary>"vs your last 12 on Haze: +4%", or empty without a personal curve.</summary>
    public string PersonalLine { get => _personalLine; set => Set(ref _personalLine, value); }
    public double? PersonalDelta { get => _personalDelta; set => Set(ref _personalDelta, value); }
    /// <summary>"Oracle gate 640 spm · you +5%": the next rank's average pace on your hero, or empty without its curve.</summary>
    public string GoalLine { get => _goalLine; set => Set(ref _goalLine, value); }
    public double? GoalDelta { get => _goalDelta; set => Set(ref _goalDelta, value); }
    /// <summary>Laning, mid and late game against the goal so far; a slot hides until its phase has data.</summary>
    public LivePhaseSlot[] PhaseSlots { get; } = { new("LANING"), new("MID GAME"), new("LATE GAME") };
    /// <summary>"need 640 spm to 20:00 to catch Oracle", while behind in a phase that has an end; else empty.</summary>
    public string CatchUp { get => _catchUp; set => Set(ref _catchUp, value); }
    private string _goals = "";
    private string _loss = "";
    /// <summary>"Died at 14:20: lost 1,051 haunted souls" for half a minute after a death took them, or empty.</summary>
    public string Loss { get => _loss; set => Set(ref _loss, value); }
    private string _mark = "";
    /// <summary>"Marked 14:20" for a few seconds after the mark hotkey, or empty.</summary>
    public string Mark { get => _mark; set => Set(ref _mark, value); }
    private string _focus = "";
    /// <summary>"Focus: one laning death at most" for the first minute of a match (1.1), or empty.</summary>
    public string Focus { get => _focus; set => Set(ref _focus, value); }
    /// <summary>"Goals: on track for 420 spm by 10:00 · one laning death left", or empty.</summary>
    public string Goals { get => _goals; set => Set(ref _goals, value); }
    private string _unspent = "";
    /// <summary>"3.4k unspent: spend before you fight", or empty below the threshold.</summary>
    public string Unspent { get => _unspent; set => Set(ref _unspent, value); }
    public bool HasPhases { get => _hasPhases; set => Set(ref _hasPhases, value); }
    public string Tooltip => $"Benchmark: {Provider} ({SampleSize} matches, badges {Bracket}) · source: {SourceLabel}";
}

/// <summary>One phase on the pace panel: "MID GAME −4%", the current one marked.</summary>
public sealed class LivePhaseSlot : ObservableObject
{
    private string _value = "";
    private double? _delta;
    private bool _visible, _current;
    public LivePhaseSlot(string label) => Label = label;
    public string Label { get; }
    public string Value { get => _value; set => Set(ref _value, value); }
    public double? Delta { get => _delta; set => Set(ref _delta, value); }
    public bool Visible { get => _visible; set => Set(ref _visible, value); }
    /// <summary>The phase the match is in now: its label is gold.</summary>
    public bool Current { get => _current; set => Set(ref _current, value); }
}

/// <summary>One enemy's line on the pace sparkline and its legend entry, "Lady Geist +1.2k".</summary>
public sealed class RivalLine : ObservableObject
{
    private PointCollection _points = new();
    private string _label = "";
    public RivalLine(int index) => Index = index;
    /// <summary>0 or 1: picks the line's colour.</summary>
    public int Index { get; }
    public PointCollection Points { get => _points; set { if (Set(ref _points, value)) Raise(nameof(Visible)); } }
    public string Label { get => _label; set => Set(ref _label, value); }
    public bool Visible => _points.Count >= 2;
}

public sealed class ScoutRowViewModel
{
    public required uint AccountId { get; init; }
    public required string Name { get; init; }
    public required string Hero { get; init; }
    public required int Team { get; init; }
    public required bool IsMe { get; init; }
    public required string GamesOnHero { get; init; }
    public required string WinRate { get; init; }
    public required string Rank { get; init; }
    public required string Met { get; init; }
    public required string Flag { get; init; }
    public string Lane { get; init; } = "";
    /// <summary>Lane opponents only: your hero's lane win rate against theirs, "you 53% · 2.6k".</summary>
    public string Matchup { get; init; } = "";
    /// <summary>Likely party number (1..6), 0 for none; the chip reads "Team 1" in that party's colour.</summary>
    public int Party { get; init; }
    public string PartyLabel => Party > 0 ? $"Team {Party}" : "";
    /// <summary>Enemies only: "[!] Inhibitor", the item that wins most for your hero against theirs; empty when none is clear.</summary>
    public string Counter { get; init; } = "";
    public string CounterTip { get; init; } = "";
    /// <summary>Lane opponents: "last 10 on Lady Geist: 7–3 · 846/min, +9% on their usual"; empty for everyone else.</summary>
    public string Form { get; init; } = "";
    /// <summary>Their recent pace against their usual on the hero; ahead is bad news for you.</summary>
    public double? FormDelta { get; init; }
    /// <summary>Enemies: your own matchup note on their hero ("✎ poke her early"), from the match history; empty when none.</summary>
    public string Note { get; init; } = "";
    public string NoteLine => Note.Length == 0 ? "" : "✎ " + Note;
}

/// <summary>The scout list, two columns by team, and the lane card (your lane opponents).</summary>
public sealed class ScoutListViewModel : ObservableObject
{
    public ObservableCollection<ScoutRowViewModel> Amber { get; } = new();
    public ObservableCollection<ScoutRowViewModel> Sapphire { get; } = new();
    public ObservableCollection<ScoutRowViewModel> LaneOpponents { get; } = new();
    /// <summary>One line per team: rank spread, average games on hero, last 30 days on their heroes.</summary>
    public ObservableCollection<TeamLineViewModel> Teams { get; } = new();
    private string _laneTitle = "Lane";
    public string LaneTitle { get => _laneTitle; set => Set(ref _laneTitle, value); }
}

/// <summary>"Amber  Emissary 2 – Oracle 1 · 84 games on hero · 30 days 41–29, +4% souls/min".</summary>
public sealed record TeamLineViewModel(string Name, Brush Brush, string Text, string Tip);

/// <summary>The session view: today's results and rank, the loss-streak nudge, and the hero pool against the meta.</summary>
public sealed class SessionViewModel : ObservableObject
{
    private string _today = "";
    private string _nudge = "";
    private string _heroPool = "";
    private bool _hasData;
    /// <summary>"Today 4–2 · won 2 in a row · Emissary 3 (+1)".</summary>
    public string Today { get => _today; set => Set(ref _today, value); }
    public string Nudge { get => _nudge; set => Set(ref _nudge, value); }
    /// <summary>"Haze 120 · 54% (meta 51%) · Infernus 60 · 48% (meta 52%) ...".</summary>
    public string HeroPool { get => _heroPool; set => Set(ref _heroPool, value); }
    /// <summary>"With friends: Ava 14–9 · 612 spm (+4% on your usual) · ...", or empty.</summary>
    public string Teammates { get => _teammates; set => Set(ref _teammates, value); }
    /// <summary>"Rank: at this rate, Emissary 4 in about 9 games", or empty without enough ranked games.</summary>
    public string Forecast { get => _forecast; set => Set(ref _forecast, value); }
    private string _forecast = "";
    private string _teammates = "";
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>The weekly summary, in the main window: the last full week against the one before.</summary>
public sealed class WeeklyViewModel : ObservableObject
{
    private string _title = "", _results = "", _change = "", _focus = "";
    private bool _hasData;
    /// <summary>"LAST WEEK · OCT 20–26".</summary>
    public string Title { get => _title; set => Set(ref _title, value); }
    /// <summary>"12 games · 7–5 · Emissary 3 → Emissary 4".</summary>
    public string Results { get => _results; set => Set(ref _results, value); }
    /// <summary>"812 souls/min, +4% on the week before · most improved: laning +9% · Headhunter 0:48 earlier".</summary>
    public string Change { get => _change; set => Set(ref _change, value); }
    /// <summary>"Next week: ...".</summary>
    public string Focus { get => _focus; set => Set(ref _focus, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>One of Home's four tiles (2.0): a label, one value and a line under it; <see cref="Delta"/> colours the value.</summary>
public sealed class TileViewModel : ObservableObject
{
    private string _label, _value = "–", _note = "", _tooltip = "";
    private double? _delta;
    private bool _warn;
    public TileViewModel(string label) => _label = label;
    public string Label { get => _label; set => Set(ref _label, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    /// <summary>Colours the value green or red; null leaves it plain.</summary>
    public double? Delta { get => _delta; set => Set(ref _delta, value); }
    /// <summary>The note in amber (a nudge) instead of muted.</summary>
    public bool Warn { get => _warn; set => Set(ref _warn, value); }
    public string Tooltip { get => _tooltip; set => Set(ref _tooltip, value); }
}

/// <summary>One of Home's newest games (2.0): a row that opens the game in Games.</summary>
public sealed record RecentGameViewModel(long MatchId, string Hero, string Result, double Won, string Kda, string Souls, string When);

/// <summary>The next game's focus (1.1), in the main window's Overview and over the match history.</summary>
public sealed class FocusViewModel : ObservableObject
{
    private string _goal = "", _why = "";
    private bool _hasData;
    /// <summary>"One laning death at most".</summary>
    public string Goal { get => _goal; set => Set(ref _goal, value); }
    /// <summary>"You died 1.8 times a game before 10:00 over 20 games."</summary>
    public string Why { get => _why; set => Set(ref _why, value); }
    private string _progress = "", _finished = "";
    /// <summary>"Laning deaths a game: 1.8 → 1.1 over 6 games · hit 4 of 6" (2.0).</summary>
    public string Progress { get => _progress; set => Set(ref _progress, value); }
    /// <summary>"Done: one laning death at most. …" when the last focus was just done (2.0).</summary>
    public string Finished { get => _finished; set => Set(ref _finished, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>Last month on one card (2.0), on Home in a month's first week.</summary>
public sealed class MonthlyRecapViewModel : ObservableObject
{
    private string _caption = "", _headline = "";
    private bool _hasData;
    private long _bestMatchId;
    private IReadOnlyList<string> _shareLines = Array.Empty<string>();
    /// <summary>"NOVEMBER RECAP".</summary>
    public string Caption { get => _caption; set => Set(ref _caption, value); }
    /// <summary>"38 games · 21 won, 17 lost (55%)".</summary>
    public string Headline { get => _headline; set => Set(ref _headline, value); }
    public TileViewModel Rank { get; } = new("Rank");
    public TileViewModel Score { get; } = new("Average score");
    public TileViewModel Improved { get; } = new("Most improved");
    public TileViewModel Best { get; } = new("Best game");
    /// <summary>The best game's match id, 0 when no game was scored.</summary>
    public long BestMatchId { get => _bestMatchId; set { Set(ref _bestMatchId, value); Raise(nameof(HasBest)); } }
    public bool HasBest => _bestMatchId > 0;
    /// <summary>The card's lines as text, for Copy as image: your own numbers only.</summary>
    public IReadOnlyList<string> ShareLines { get => _shareLines; set => Set(ref _shareLines, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>The post-match report, in the main window.</summary>
public sealed class PostMatchViewModel : ObservableObject
{
    private string _title = "";
    private string _pace = "";
    private string _lane = "";
    private string _phases = "";
    private string _footer = "";
    private bool _won;
    private bool _hasData;
    /// <summary>"Haze · Won · 34:12 · 8/3/11 · 31,240 souls (913/min) · 2nd of 6 on team".</summary>
    public string Title { get => _title; set => Set(ref _title, value); }
    private string _recap = "";
    /// <summary>"Spending: 3k+ unspent for 6:20, longest 2:10 from 18:40 · lost 2.3k haunted souls in 3 deaths", or empty.</summary>
    public string Recap { get => _recap; set => Set(ref _recap, value); }
    private string _focus = "";
    private double? _focusHit;
    /// <summary>The phases against the gate as chips (2.0's Home), from the same report as <see cref="Phases"/>.</summary>
    public System.Collections.ObjectModel.ObservableCollection<PhaseChipViewModel> Chips { get; } = new();
    /// <summary>"Focus hit: 1 death before 10:00 (one laning death at most)" (1.1), or empty without a focus at its start.</summary>
    public string Focus { get => _focus; set => Set(ref _focus, value); }
    /// <summary>For the focus line's colour: 1 hit, −1 missed, null not judged (plain).</summary>
    public double? FocusHit { get => _focusHit; set => Set(ref _focusHit, value); }
    /// <summary>"Pace at 10:00 +6% (64th pct) · 20:00 +3% · 30:00 −2%".</summary>
    public string Pace { get => _pace; set => Set(ref _pace, value); }
    /// <summary>"Lane at 10:00: +1,240 souls against Lady Geist".</summary>
    public string Lane { get => _lane; set => Set(ref _lane, value); }
    /// <summary>"Against Oracle: laning +6% · mid game −9% · late game +4% · most lost in mid game (1.1k souls)".</summary>
    public string Phases { get => _phases; set => Set(ref _phases, value); }
    public string Footer { get => _footer; set => Set(ref _footer, value); }
    public bool Won { get => _won; set => Set(ref _won, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>The build hint: what players buy at your souls and your next usual ability point.</summary>
/// <summary>The objectives panel: mid boss, Rejuvenators, urn, one line each (empty lines hide).</summary>
public sealed class ObjectivesViewModel : ObservableObject
{
    private string _midBoss = "";
    private string _rejuvs = "";
    private string _urn = "";
    private bool _hasData;
    /// <summary>"Mid boss down 23:10 · back ~30:10 · Rejuv to enemy".</summary>
    public string MidBoss { get => _midBoss; set => Set(ref _midBoss, value); }
    public string Rejuvs { get => _rejuvs; set => Set(ref _rejuvs, value); }
    public string Urn { get => _urn; set => Set(ref _urn, value); }
    /// <summary>"Mid boss back in 1:40" on the live clock; gold inside the lead.</summary>
    public string MidBossCountdown { get => _bossCountdown; set => Set(ref _bossCountdown, value); }
    public bool MidBossSoon { get => _bossSoon; set => Set(ref _bossSoon, value); }
    /// <summary>"Next urn 15:00 · in 2:10"; gold inside the lead.</summary>
    public string UrnCountdown { get => _urnCountdown; set => Set(ref _urnCountdown, value); }
    public bool UrnSoon { get => _urnSoon; set => Set(ref _urnSoon, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
    private string _bossCountdown = "", _urnCountdown = "";
    private bool _bossSoon, _urnSoon;
}

/// <summary>The laning timers panel: up to three rows, and where its clock comes from.</summary>
public sealed class TimersViewModel : ObservableObject
{
    private string _clockLine = "";
    private bool _hasData;
    public TimerSlot[] Rows { get; } = { new(), new(), new() };
    /// <summary>"live clock: HUD" / "game log" / "broadcast + 45 s (approximate)".</summary>
    public string ClockLine { get => _clockLine; set => Set(ref _clockLine, value); }
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
}

/// <summary>One timers row: "5:00  Medium camps · Midtown crates  PUSH NOW 0:24".</summary>
public sealed class TimerSlot : ObservableObject
{
    private string _time = "", _names = "", _countdown = "", _note = "";
    private bool _visible, _push, _up;
    public string Time { get => _time; set => Set(ref _time, value); }
    public string Names { get => _names; set => Set(ref _names, value); }
    /// <summary>"in 1:24", "push now · 0:24", "up".</summary>
    public string Countdown { get => _countdown; set => Set(ref _countdown, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
    public bool Visible { get => _visible; set => Set(ref _visible, value); }
    /// <summary>Inside the lead: the row is gold.</summary>
    public bool Push { get => _push; set => Set(ref _push, value); }
    /// <summary>Just spawned: the row is green.</summary>
    public bool Up { get => _up; set => Set(ref _up, value); }
}

public sealed class BuildHintViewModel : ObservableObject
{
    private string _title = "";
    private string _items = "";
    private string _abilities = "";
    private bool _hasData;
    /// <summary>"Bought at 8k–10k souls on Haze".</summary>
    public string Title { get => _title; set => Set(ref _title, value); }
    /// <summary>"Item A 54% · Item B 51% · Item C 49%": most bought first, with the buyers' win rate.</summary>
    public string Items { get => _items; set => Set(ref _items, value); }
    /// <summary>"Next: Sleep Dagger 3 (~13:20) · max Sleep Dagger first".</summary>
    public string Abilities { get => _abilities; set => Set(ref _abilities, value); }
    /// <summary>"Next: Headhunter · Oracle has it by 12:07 · in 1:40", or empty.</summary>
    public string NextItem { get => _nextItem; set => Set(ref _nextItem, value); }
    /// <summary>Colours the nudge: gold inside the lead, red once late, plain otherwise.</summary>
    public NudgeState? NextItemState { get => _nextItemState; set => Set(ref _nextItemState, value); }
    /// <summary>Your unspent souls cover the next item: the nudge says "affordable now" and turns green.</summary>
    public bool NextItemAffordable { get => _nextItemAffordable; set => Set(ref _nextItemAffordable, value); }
    private bool _nextItemAffordable;
    public bool HasData { get => _hasData; set => Set(ref _hasData, value); }
    private string _nextItem = "";
    private NudgeState? _nextItemState;
}

public sealed class EnemyPaceRowViewModel : ObservableObject
{
    private string _line = "";
    private double _lead;
    public required uint AccountId { get; init; }
    public required string Name { get; init; }
    public required string Hero { get; init; }
    public string Line { get => _line; set => Set(ref _line, value); }
    /// <summary>Net worth relative to the hero's curve, as a fraction; sorted descending.</summary>
    public double Lead { get => _lead; set => Set(ref _lead, value); }
    private string _netWorth = "", _deltaText = "";
    /// <summary>"9,800".</summary>
    public string NetWorthText { get => _netWorth; set => Set(ref _netWorth, value); }
    /// <summary>"+18%", or empty without a curve.</summary>
    public string DeltaText { get => _deltaText; set => Set(ref _deltaText, value); }
    private string _spikeText = "";
    private bool _spikeFlash;
    /// <summary>Their latest power-spike item ("Leech", "Ultimate"), "just got Leech" while it flashes, or empty.</summary>
    public string SpikeText { get => _spikeText; set => Set(ref _spikeText, value); }
    /// <summary>True for <see cref="Core.Builds.ItemSpikes.FlashFor"/> after the purchase shows up.</summary>
    public bool SpikeFlash { get => _spikeFlash; set => Set(ref _spikeFlash, value); }
    private System.Windows.Media.ImageSource? _spikeIcon;
    private string _spikeInitial = "";
    /// <summary>The item's icon once it has loaded; null until then, for the ultimate, and in screenshots.</summary>
    public System.Windows.Media.ImageSource? SpikeIcon { get => _spikeIcon; set => Set(ref _spikeIcon, value); }
    /// <summary>The item name's first letter, drawn in the icon's place while there is no icon.</summary>
    public string SpikeInitial { get => _spikeInitial; set => Set(ref _spikeInitial, value); }
    /// <summary>"ultimate", or the item's shop slot ("weapon", "spirit", "vitality"); picks the chip's colour.</summary>
    public string? SpikeSlot { get; set; }
    private System.Windows.Media.Brush _spikeColor = Converters.SpikeColor(null), _spikeFill = Converters.SpikeFill(null);
    /// <summary>The chip's colour (<see cref="Converters.SpikeColor"/>): its text and outline, or its fill while it flashes.</summary>
    public System.Windows.Media.Brush SpikeColor { get => _spikeColor; set => Set(ref _spikeColor, value); }
    /// <summary>The quiet chip's faint fill in the same colour.</summary>
    public System.Windows.Media.Brush SpikeFill { get => _spikeFill; set => Set(ref _spikeFill, value); }
    private string _nextText = "";
    private string? _nextTip;
    /// <summary>"next: Boundless Spirit ~34:08", the big item they usually buy next on this hero; empty without their history.</summary>
    public string NextText { get => _nextText; set => Set(ref _nextText, value); }
    /// <summary>Their whole usual order with how often and when, for the tooltip.</summary>
    public string? NextTip { get => _nextTip; set => Set(ref _nextTip, value); }
}

public sealed class EnemyPaceViewModel : ObservableObject
{
    private string _title = "Enemy pace";
    private string _teamLead = "";
    public ObservableCollection<EnemyPaceRowViewModel> Rows { get; } = new();
    /// <summary>"Souls: Enemy +4.2k, growing · 14:20", or empty until every player has been seen.</summary>
    public string TeamLead { get => _teamLead; set => Set(ref _teamLead, value); }
    /// <summary>"Enemy pace" in your own match; every player's pace while spectating.</summary>
    public string Title { get => _title; set => Set(ref _title, value); }
}

/// <summary>Helpers shared by overlay and main window.</summary>
public static class Format
{
    public static string Rank(int? badge)
    {
        if (badge is null or <= 0) return "–";
        int tier = badge.Value / 10, sub = badge.Value % 10;
        string name = RankGoal.Name(tier) is { Length: > 0 } n ? n : $"Badge {badge}";
        return sub > 0 ? $"{name} {sub}" : name;
    }

    public static string Pct(double v) => (v * 100).ToString("0") + "%";
    /// <summary>1,234 → "1.2k", 950 → "950".</summary>
    public static string Count(int n) => n >= 1000 ? (n / 1000.0).ToString("0.#") + "k" : n.ToString();
    public static string Matchup(HeroMatchup m) => $"you {Pct(m.WinRate)} · {Count(m.Matches)}";
    public static string Signed(double v) => (v >= 0 ? "+" : "") + (v * 100).ToString("0") + "%";
    public static string Clock(TimeSpan t) => PaceMath.FormatClock(t);
    /// <summary>A gap as "+1:42" or "−0:35".</summary>
    public static string SignedClock(TimeSpan t) => (t < TimeSpan.Zero ? "−" : "+") + PaceMath.FormatClock(t.Duration());
    public static string Ordinal(int n) => PaceMath.Ordinal(n);
    /// <summary>+1,240 / −830 (a real minus sign).</summary>
    public static string SignedCount(int n) => (n >= 0 ? "+" : "−") + Math.Abs(n).ToString("N0");
}

/// <summary>The two team headings of the scout list: a name and its colour.</summary>
public sealed record TeamHeader(string Name, Brush Brush);

public static class TeamHeaders
{
    public static readonly TeamHeader Amber = new("Amber", Frozen(Color.FromRgb(0xF2, 0xB1, 0x34)));
    public static readonly TeamHeader Sapphire = new("Sapphire", Frozen(Color.FromRgb(0x5F, 0xA8, 0xF5)));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
