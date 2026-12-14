namespace DeadlockScout.Core.Settings;

public enum SoulSourceMode { Auto, LiveFeed, Ocr }

public enum OcrEngineKind { WindowsMediaOcr, Tesseract }

/// <summary>The lobby scout list on the overlay: never, always, for a while after the roster arrives, or only while the hotkey has it toggled on.</summary>
public enum ScoutPanelMode { Off, On, Auto, Hotkey }

/// <summary>The colours of ahead/behind and good/bad: green and red, or blue and orange for red–green colour blindness.</summary>
public enum OverlayPalette { Normal, ColourBlind }

/// <summary>Bound to %LOCALAPPDATA%\DeadlockScout\settings.json; edits apply without restart through IOptionsMonitor.</summary>
public sealed record ScoutSettings
{
    /// <summary>The settings shape this file was last written with; <see cref="Migrate"/> brings older files up to date.</summary>
    public const int CurrentVersion = 3;

    /// <summary>0 in files written before versioning (the property was added in version 2).</summary>
    public int Version { get; init; }

    public string? SteamPath { get; init; }
    public string? DeadlockPath { get; init; }
    public uint? AccountId { get; init; }
    public ApiSettings Api { get; init; } = new();
    public CacheSettings Cache { get; init; } = new();
    public MeterSettings Meter { get; init; } = new();
    public OcrSettings Ocr { get; init; } = new();
    public OverlaySettings Overlay { get; init; } = new();
    public FlagSettings Flags { get; init; } = new();
    public IngestSettings Ingest { get; init; } = new();
    public LaunchSettings Launch { get; init; } = new();
    public SessionSettings Session { get; init; } = new();
    public ObjectiveSettings Objectives { get; init; } = new();
    public GoalSettings Goal { get; init; } = new();
    public TargetSettings Targets { get; init; } = new();
    public TimerSettings Timers { get; init; } = new();
    public CampTimerSettings Camps { get; init; } = new();
    public AudioSettings Audio { get; init; } = new();
    public UpdateSettings Updates { get; init; } = new();
    public SecuritySettings Security { get; init; } = new();
    public CoachingSettings Coaching { get; init; } = new();
    public DiscordSettings Discord { get; init; } = new();
    /// <summary>The next-game focus as picked (2.0): kept until it is done, so its progress has a start. Local only.</summary>
    public FocusSettings Focus { get; init; } = new();
    /// <summary>Your own note per enemy hero, by hero id (<see cref="Settings.MatchupNotes"/>); shown on the lane card. Local only.</summary>
    public Dictionary<int, string> MatchupNotes { get; init; } = new();
    /// <summary>Your own item order per hero, by hero id (<see cref="Builds.BuildPlans"/>, 0.7); checked against your games. Local only.</summary>
    public Dictionary<int, List<long>> BuildPlans { get; init; } = new();

    /// <summary>
    /// Brings settings written by an older version up to date. Every file gets the defaults of the build that wrote it,
    /// so an old default found in an old file is that default, not a choice.
    /// Version 2: the scout list's default changed from Auto (pops up for a while after the roster arrives) to Hotkey,
    /// because it takes a lot of the screen.
    /// Version 3: the first builds allowed one live/url lookup an hour, so a second match in the same hour (watching two
    /// games back to back) waited up to an hour for its broadcast. Raised to the current default.
    /// </summary>
    public static ScoutSettings Migrate(ScoutSettings s)
    {
        if (s.Version >= CurrentVersion) return s;
        if (s.Version < 2 && s.Overlay.Panels.Scout == ScoutPanelMode.Auto)
            s = s with { Overlay = s.Overlay with { Panels = s.Overlay.Panels with { Scout = ScoutPanelMode.Hotkey } } };
        if (s.Api.Limits.LiveUrlPerHour == FirstLiveUrlPerHour)
            s = s with { Api = s.Api with { Limits = s.Api.Limits with { LiveUrlPerHour = new RateLimitSettings().LiveUrlPerHour } } };
        return s with { Version = CurrentVersion };
    }

    /// <summary>The live/url limit the first builds wrote into settings.json.</summary>
    private const int FirstLiveUrlPerHour = 1;

    /// <summary>A copy with only <see cref="GoalSettings.IncludeLowRanks"/> changed; used by the match history's rank list.</summary>
    public ScoutSettings WithLowRanks(bool include)
        => Goal.IncludeLowRanks == include ? this : this with { Goal = Goal with { IncludeLowRanks = include } };

    /// <summary>A copy with only the targets changed; used by the match history's goals card.</summary>
    public ScoutSettings WithTargets(TargetSettings targets) => Targets == targets ? this : this with { Targets = targets };
    public ScoutSettings WithFocus(FocusSettings focus) => Focus == focus ? this : this with { Focus = focus };

    /// <summary>A copy with one hero's matchup note set (empty removes it); used by the match history's notes card.</summary>
    public ScoutSettings WithMatchupNote(int heroId, string? text)
    {
        var notes = Settings.MatchupNotes.With(MatchupNotes, heroId, text);
        return Settings.MatchupNotes.Same(notes, MatchupNotes) ? this : this with { MatchupNotes = notes };
    }

    /// <summary>A copy with one hero's build plan set (empty removes it); used by the match history.</summary>
    public ScoutSettings WithBuildPlan(int heroId, IEnumerable<long>? items)
    {
        var plans = Builds.BuildPlans.With(BuildPlans, heroId, items);
        return Builds.BuildPlans.Same(plans, BuildPlans) ? this : this with { BuildPlans = plans };
    }

    /// <summary>A copy with only the audio cue switches changed; used by the main window's audio row.</summary>
    public ScoutSettings WithAudio(AudioSettings audio) => Audio == audio ? this : this with { Audio = audio };

    /// <summary>A copy with only the live feed source changed; used by the main window's Direct/Hosted switch.</summary>
    public ScoutSettings WithLiveSource(LiveSource source)
        => Api.LiveSource == source ? this : this with { Api = Api with { LiveSource = source } };
}

/// <summary>Where the live match feed comes from.</summary>
public enum LiveSource
{
    /// <summary>api.deadlock-api.com's live SQL query over the broadcast. Nothing to install. The fallback for Direct.</summary>
    Hosted,
    /// <summary>The deadlock-api live-events container you run yourself, at <see cref="ApiSettings.LiveUrl"/>.</summary>
    SelfHosted,
    /// <summary>
    /// The default. The app reads Valve's broadcast itself with the vendored DemoFile parser; only the broadcast URL comes
    /// from the API. Falls back to Hosted for the match if the broadcast cannot be parsed (a game patch the parser does not
    /// handle yet), unless <see cref="ApiSettings.DirectFallbackToHosted"/> is off.
    /// </summary>
    Direct,
}

public sealed record ApiSettings
{
    public string BaseUrl { get; init; } = "https://api.deadlock-api.com";
    public string AssetsUrl { get; init; } = "https://assets.deadlock-api.com";
    /// <summary>Direct (default: the app reads Valve's broadcast, falling back to Hosted), Hosted, or SelfHosted.</summary>
    public LiveSource LiveSource { get; init; } = LiveSource.Direct;
    /// <summary>
    /// Only used when <see cref="LiveSource"/> is SelfHosted: the deadlock-api live-events service, normally the
    /// ghcr.io/deadlock-api/deadlock-live-events container on port 3000.
    /// </summary>
    public string LiveUrl { get; init; } = "http://localhost:3000";
    /// <summary>With LiveSource Direct: switch to the hosted feed for the rest of the match when the broadcast cannot be parsed.</summary>
    public bool DirectFallbackToHosted { get; init; } = true;
    /// <summary>Server ticks per second, for turning broadcast ticks into game time (64 on current builds).</summary>
    public int LiveTickRate { get; init; } = 64;
    /// <summary>
    /// The deadlock-api key, in memory only: on disk it is <see cref="ApiKeyProtected"/>, and a plain value typed into
    /// settings.json is encrypted on the next load (<see cref="SettingsSecrets"/>).
    /// </summary>
    public string? ApiKey { get; init; }
    /// <summary>The key encrypted for this Windows user ("dpapi1:" and base64); unreadable on another PC or account.</summary>
    public string? ApiKeyProtected { get; init; }
    public RateLimitSettings Limits { get; init; } = new();
}

/// <summary>Per-endpoint-family ceilings, kept below the documented per-IP caps.</summary>
public sealed record RateLimitSettings
{
    public int MatchHistoryPerMin { get; init; } = 2;
    public int HeroStatsPerMin { get; init; } = 30;
    public int MetadataPerMin { get; init; } = 10;
    public int AnalyticsPerMin { get; init; } = 60;
    /// <summary>The API allows 6 spectates per hour per IP; a match spectated in the last hour is served from its cache.</summary>
    public int LiveUrlPerHour { get; init; } = 4;
    /// <summary>
    /// One match's metadata (<c>/v1/matches/{id}/metadata</c>) allows 3 an hour per IP (the API's 429 says so, Dec 13);
    /// it is the call that asks deadlock-api to fetch a match from Steam. Processed matches go through the bulk call.
    /// </summary>
    public int MatchFetchPerHour { get; init; } = 2;
    /// <summary>The hosted live query allows 20 per minute per IP; a match needs two long-lived streams.</summary>
    public int LiveQueryPerMin { get; init; } = 10;
    public int DefaultPerMin { get; init; } = 30;
}

public sealed record CacheSettings
{
    public int PlayerStatsTtlHours { get; init; } = 12;
    public int SharedHistoryTtlHours { get; init; } = 24;
    public int BenchmarkTtlDays { get; init; } = 7;
    public int AssetsTtlHours { get; init; } = 24;
    /// <summary>"auto" = date bucket rotated every 7 days (or the client version when the assets API exposes one); anything else is used verbatim.</summary>
    public string PatchKey { get; init; } = "auto";
}

public sealed record MeterSettings
{
    public int WindowSeconds { get; init; } = 120;
    public SoulSourceMode SoulSource { get; init; } = SoulSourceMode.Auto;
    /// <summary>"auto" = your badge ± BracketWidth; or "min-max" badge numbers; or "all".</summary>
    public string BenchmarkBracket { get; init; } = "auto";
    public int BracketWidth { get; init; } = 10;
    /// <summary>Matches sampled by the metadata benchmark per hero and bracket.</summary>
    public int MetadataSampleSize { get; init; } = 40;
    public int PersonalSampleSize { get; init; } = 20;
    /// <summary>
    /// Only games from the last this-many days feed the personal curve: older matches play a different economy, and the
    /// API fetches their metadata through a slow, rate-limited fallback.
    /// </summary>
    public int PersonalMaxAgeDays { get; init; } = 30;
    /// <summary>
    /// Between matches, warm the benchmark curves (instant, accurate and personal) for this many of your most played
    /// recent heroes, so the accurate curve is ready when the match starts. 0 turns prefetching off.
    /// </summary>
    public int PrefetchHeroes { get; init; } = 3;
    /// <summary>Minutes between prefetch passes; a pass of cached curves costs at most the match-history call.</summary>
    public int PrefetchIntervalMinutes { get; init; } = 30;
}

public sealed record OcrSettings
{
    public bool Enabled { get; init; }
    public OcrEngineKind Engine { get; init; } = OcrEngineKind.WindowsMediaOcr;
    public HudRegions Regions { get; init; } = new();
    public double MinHealthy { get; init; } = 0.8;
    /// <summary>
    /// Read the souls count and the clock with the glyphs the calibration tool learned, and ask Windows OCR only for
    /// what they cannot read. Off: Windows OCR reads everything, as before 0.3.
    /// </summary>
    public bool GlyphReader { get; init; } = true;
}

/// <summary>
/// Screen regions the OCR source reads, set with the app's calibration tool. Each is a rectangle in fractions (0..1) of the
/// game window's client area, so one calibration works at any resolution. Only these rectangles are ever captured.
/// Null until calibrated.
/// </summary>
public sealed record HudRegions
{
    /// <summary>Your soul count.</summary>
    public HudRect? Souls { get; init; }
    /// <summary>The match clock.</summary>
    public HudRect? Timer { get; init; }
    /// <summary>
    /// The game window's client area the boxes were drawn on (0.5), so they can be carried to a window of another shape;
    /// null for boxes saved before that, which are then used as they are.
    /// </summary>
    public HudSize? DrawnOn { get; init; }
    // Enemy scoreboard rows (enemySouls) were dropped in 0.4.0: an older settings.json that still has them loads fine,
    // the field is ignored and goes on the next save.
}

/// <summary>A window size in pixels.</summary>
public sealed record HudSize(int Width, int Height);

/// <summary>A rectangle in fractions (0..1) of the game window's client area.</summary>
public sealed record HudRect(double X, double Y, double Width, double Height);

public sealed record OverlaySettings
{
    public bool Enabled { get; init; } = true;
    public string HotkeyToggle { get; init; } = "Ctrl+Shift+O";
    /// <summary>Green/red or blue/orange for ahead/behind and good/bad, in the overlay and the windows; applies at the next start.</summary>
    public OverlayPalette Palette { get; init; } = OverlayPalette.Normal;
    /// <summary>Shows or hides the lobby scout list (the name predates that being all it does).</summary>
    public string HotkeyLayout { get; init; } = "Ctrl+Shift+L";
    /// <summary>Opens the main window (it is released while closed to the tray, so this builds it again).</summary>
    public string HotkeyMain { get; init; } = "Ctrl+Shift+D";
    /// <summary>Turns the overlay preview (the layout editor) on or off, like the main window's Preview overlay button.</summary>
    public string HotkeyPreview { get; init; } = "Ctrl+Shift+P";
    /// <summary>Marks the current game time during a match (0.6); the match history's soul timeline shows the mark.</summary>
    public string HotkeyMark { get; init; } = "Ctrl+Shift+M";
    /// <summary>
    /// A key that hides or shows the whole overlay when tapped twice quickly, like <see cref="HotkeyToggle"/>, while the
    /// game is in front; "" turns it off. The key is only read, never taken: the game still gets both taps.
    /// </summary>
    public string DoubleTapKey { get; init; } = "`";
    /// <summary>How quickly the second tap must follow the first, in milliseconds (150–1000).</summary>
    public int DoubleTapMs { get; init; } = 350;
    public bool ExcludeFromCapture { get; init; } = true;
    public PanelSettings Panels { get; init; } = new();
    /// <summary>Panel positions keyed by "{panel}@{width}x{height}".</summary>
    public Dictionary<string, PanelPosition> Positions { get; init; } = new();
    /// <summary>Seconds the scout list stays up after the roster arrives when Panels.Scout is Auto.</summary>
    public int ScoutAutoSeconds { get; init; } = 90;
    /// <summary>
    /// The panels' size on top of the HUD scaling (which already follows the game window's height, 1080p = 1.0):
    /// 0.6–1.6, 1 = as designed. Positions do not change with it.
    /// </summary>
    public double PanelScale { get; init; } = 1.0;
    /// <summary>How solid the panels' backgrounds are (0.6): 0.2–1, 0.85 as before; the text stays solid.</summary>
    public double PanelOpacity { get; init; } = OverlayPresets.DefaultOpacity;
    /// <summary>
    /// Each panel's own size on top of <see cref="PanelScale"/>, by panel name ("PacePanel"), 0.5–2 (0.5); a panel not
    /// listed is 1. Set with the mouse wheel over a panel in the preview. Not per screen shape: a size suits any.
    /// </summary>
    public Dictionary<string, double> PanelScales { get; init; } = new();
    /// <summary>Layouts saved by name: which panels show, where, and their size. See <see cref="OverlayPresets"/>.</summary>
    public Dictionary<string, LayoutPreset> Presets { get; init; } = new();
}

public sealed record PanelSettings
{
    public bool Pace { get; init; } = true;
    public bool Lane { get; init; } = true;
    public ScoutPanelMode Scout { get; init; } = ScoutPanelMode.Hotkey;
    public bool EnemyPace { get; init; } = true;
    /// <summary>On the enemy pace board: both teams' souls and how the gap moved over the last three minutes.</summary>
    public bool TeamLead { get; init; } = true;
    /// <summary>In the pace strip: your match-history goals checked during the match (<see cref="Benchmarks.LiveGoals"/>).</summary>
    public bool LiveGoals { get; init; } = true;
    /// <summary>A small line under the pace strip: your pace delta over the last ten minutes. Off by default since 0.9.</summary>
    public bool Sparkline { get; init; }
    /// <summary>On the sparkline: your lane opponents' pace (else the richest enemies) beside yours, with their souls against yours.</summary>
    public bool SparklineEnemies { get; init; } = true;
    /// <summary>The lane card shows and hides with the scout list (Ctrl+Shift+L) instead of staying up all match.</summary>
    public bool LaneWithScout { get; init; } = true;
    /// <summary>On the scout list: "[!] Inhibitor" on each enemy, the item that wins most for your hero against theirs (when one is clear).</summary>
    public bool CounterItems { get; init; } = true;
    /// <summary>On the lane card: each opponent's last ten games on their hero, record and souls/min against their usual.</summary>
    public bool LaneForm { get; init; } = true;
    /// <summary>The scout list's team lines add each team's last 30 days on their heroes (one bulk players/hero-stats call a match).</summary>
    public bool TeamForm { get; init; } = true;
    /// <summary>On the enemy pace board: "next: Boundless Spirit ~34:08", the big item an enemy usually buys next on their hero. Off by default since 0.9.</summary>
    public bool EnemyTendencies { get; init; }
    /// <summary>A second pace line under the pace strip: you against your own recent games on the hero. Off by default since 0.9.</summary>
    public bool Personal { get; init; }
    public bool Build { get; init; } = true;
    /// <summary>On the enemy pace board: flag an enemy's power-spike item (and their ultimate) when they get it.</summary>
    public bool Spikes { get; init; } = true;
    /// <summary>The session card (today's games and rank). Off by default since 0.9.</summary>
    public bool Session { get; init; }
    /// <summary>Mid boss, Rejuvenators and urn, from the Direct feed.</summary>
    public bool Objectives { get; init; } = true;
    /// <summary>The laning timers: the jungle's first spawns, with a "push now" warning before each.</summary>
    public bool Timers { get; init; } = true;
    /// <summary>On the build hint: your next usual big item and when the goal rank's players have it. Off by default since 0.9.</summary>
    public bool NextItem { get; init; }

    /// <summary>
    /// Every panel on: the Full layout. The defaults (0.9) are calmer: the sparkline, the personal pace line, the
    /// session card, the next-item line and the enemies' next items start off. Settings saved before keep their own.
    /// </summary>
    public static PanelSettings All => new() { Sparkline = true, EnemyTendencies = true, Personal = true, Session = true, NextItem = true };
}

public sealed record PanelPosition(double X, double Y);

public sealed record FlagSettings
{
    public int NewOnHeroMaxGames { get; init; } = 5;
    public int SmurfMaxTotalGames { get; init; } = 50;
    public double SmurfMinWinRate { get; init; } = 0.7;
    public int SmurfMinGamesForWinRate { get; init; } = 10;
    public int UnknownBelowGames { get; init; } = 3;
    /// <summary>Tag likely parties on the scout list ("Team 1".."Team 6"): one cached mate-stats call per player.</summary>
    public bool PartyTags { get; init; } = true;
    /// <summary>Party matches together, in either player's public history, that link two teammates.</summary>
    public int PartyMinMatches { get; init; } = 1;
}

public sealed record IngestSettings
{
    public bool AutoSubmitSalts { get; init; } = true;
}

/// <summary>The session view: today's results, rank change, a loss-streak nudge and your hero pool against the meta.</summary>
public sealed record SessionSettings
{
    /// <summary>A day starts at this local hour, so a late-night session counts with the evening it began in.</summary>
    public int DayStartsAtHour { get; init; } = 5;
    /// <summary>Losses in a row that bring up the nudge; 0 turns it off.</summary>
    public int LossStreakNudge { get; init; } = 3;
    /// <summary>Games running today under the rank gate's pace that bring up the same nudge; 0 turns it off.</summary>
    public int PaceSlideNudge { get; init; } = 3;
    /// <summary>The nudge is also said once a session in the tray, between matches only.</summary>
    public bool NudgeInTray { get; init; } = true;
    /// <summary>Friends shown in the teammate record (the ones you queued with most); 0 turns it off.</summary>
    public int Teammates { get; init; } = 3;
    /// <summary>Heroes shown in the hero pool, most played first.</summary>
    public int HeroPoolSize { get; init; } = 5;
    /// <summary>Hours between refreshes while idle; the view also refreshes after each match.</summary>
    public int RefreshHours { get; init; } = 1;
}

public sealed record LaunchSettings
{
    public bool EnsureCondebug { get; init; } = true;
    /// <summary>The first-run wizard was finished or skipped; until then it opens at start-up. The tray can open it again.</summary>
    public bool SetupDone { get; init; }
}

/// <summary>The objectives panel. The broadcast has no respawn timers, only whether the mid boss and the urn are there.</summary>
public sealed record ObjectiveSettings
{
    /// <summary>
    /// The mid boss's respawn delay used until one has been observed in the match (then the observed one is used).
    /// UNVERIFIED default (see <c>ObjectiveTracker.DefaultMidBossRespawn</c>); the log records each delay the app sees.
    /// </summary>
    public int MidBossRespawnSeconds { get; init; } = 420;
    /// <summary>
    /// The urn's schedule by the game clock: first at this time, then every <see cref="UrnIntervalSeconds"/>. 10:00, then
    /// every 5:00, as a real match showed (verification note 23). The session logs each urn the broadcast shows, to catch
    /// a patch that moves it. 0 turns the urn countdown off.
    /// </summary>
    public int UrnFirstSpawnSeconds { get; init; } = 600;
    public int UrnIntervalSeconds { get; init; } = 300;
}

/// <summary>The rank gate: the average souls of a rank tier on your hero, drawn on the soul timeline and shown on the overlay.</summary>
public sealed record GoalSettings
{
    /// <summary>"next" (the default): the tier above your rank. Or a tier name such as "Oracle" to aim at it whatever your rank.</summary>
    public string Rank { get; init; } = "next";
    /// <summary>Initiate and Seeker join the rank lists and can be the goal. Off by default, so Acolyte is the lowest.</summary>
    public bool IncludeLowRanks { get; init; }
    /// <summary>The goal line on the overlay's pace panel.</summary>
    public bool Overlay { get; init; } = true;
    /// <summary>The live phase chips under the goal line: laning, mid and late game against the goal so far.</summary>
    public bool Phases { get; init; } = true;
}

/// <summary>
/// Your own targets, checked against every finished game in the match history (hit, missed, or unknown when the game
/// lacks what a target needs). Each is off until set; the goals card in the match history edits them.
/// </summary>
public sealed record TargetSettings
{
    /// <summary>Souls a minute over the first ten minutes (your souls at 10:00 / 10); 0 is off.</summary>
    public int LaningSpm { get; init; }
    /// <summary>The most deaths before 10:00; null is off.</summary>
    public int? MaxLaningDeaths { get; init; }
    /// <summary>The phase to fix: hit when you match the rank gate in it; null is off.</summary>
    public Benchmarks.GamePhase? FixPhase { get; init; }
    /// <summary>The fewest troopers killed by 10:00 (1.1; the match record's creep kills); 0 is off.</summary>
    public int MinTrooperKills { get; init; }

    public bool Any => LaningSpm > 0 || MaxLaningDeaths is not null || FixPhase is not null || MinTrooperKills > 0;
}

/// <summary>A jungle spawn the laning timers count down to: its name, first spawn by the game clock, and how it comes back.</summary>
public sealed record SpawnRule(string Name, int FirstSpawnSeconds, string Note = "");

/// <summary>The laning timers panel: the jungle's first spawns, with a warning before each so you can push your wave.</summary>
public sealed record TimerSettings
{
    /// <summary>How long before a spawn the row turns to "push now".</summary>
    public int LeadSeconds { get; init; } = 30;
    /// <summary>How long a row stays, marked up, after its spawn.</summary>
    public int ShowUpSeconds { get; init; } = 20;
    public int MaxRows { get; init; } = 3;
    /// <summary>
    /// How far the broadcast runs behind the game, used only when neither OCR of the HUD clock nor the console log's
    /// game-start line gives the live clock. Measured 34.1 s and 54.9 s on real matches (verification notes 23 and 30;
    /// Diagnostics shows each match's), so the default sits between them.
    /// </summary>
    public int BroadcastDelaySeconds { get; init; } = 45;
    /// <summary>
    /// First spawns verified from a replay's jungle (verification note 38, build 6819): small camps by 2:15, crates by
    /// 3:15, medium camps and Midtown crates by 5:15, large camps and Sinner's Sacrifice by 8:15, in 15-second samples.
    /// The respawn intervals in the notes are still UNVERIFIED community values (deadlock.wiki, senseos.gg,
    /// deadlockhandbook.com); small camps came back about 1:15–1:30 after clears, which fits 1:25. Check again after a
    /// patch with PatchCheck --replay.
    /// </summary>
    public List<SpawnRule> Spawns { get; init; } = new()
    {
        new("Small camps", 120, "back 1:25 after a clear"),
        new("Crates", 180, "back 3:00 after broken"),
        new("Medium camps", 300, "back 4:50 after a clear"),
        new("Midtown crates", 300, "back 5:00 after broken"),
        new("Large camps", 480, "back 5:35 after a clear"),
        new("Sinner's Sacrifice", 480, "back 5:00 after a clear"),
    };
}

/// <summary>
/// Camp respawn timers in the laning timers panel (Direct feed only): a neutral camp seen cleared in the broadcast
/// counts down to its return, for the cleared camps nearest you. The intervals are UNVERIFIED community values
/// (deadlock.wiki, senseos.gg, deadlockhandbook.com); every respawn the app sees is logged with the time it actually
/// took ("Camp respawn observed"), and ReplayCheck prints them for a replay, so they can be checked and corrected here.
/// </summary>
public sealed record CampTimerSettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>How many camp rows the panel may show at most (it shares the panel's rows with the first spawns).</summary>
    public int MaxRows { get; init; } = 2;
    public int SmallRespawnSeconds { get; init; } = 85;
    public int MediumRespawnSeconds { get; init; } = 290;
    public int LargeRespawnSeconds { get; init; } = 335;
    public int SinnersRespawnSeconds { get; init; } = 300;
    /// <summary>
    /// How far, in map units, a newly spawned neutral may stand from a camp's centre and still belong to that camp.
    /// UNVERIFIED: a camp's creatures spawn a few hundred units apart; check against a replay's camp list.
    /// </summary>
    public int CampRadius { get; init; } = 900;
    /// <summary>Respawn rows for crate spots too (Direct feed), next to the camps'.</summary>
    public bool Crates { get; init; } = true;
    /// <summary>UNVERIFIED: the crates' respawn after a spot is broken, from the spawn list's note ("back 3:00 after broken").</summary>
    public int CrateRespawnSeconds { get; init; } = 180;
    /// <summary>UNVERIFIED: Midtown's crates, from the spawn list's note ("back 5:00 after broken").</summary>
    public int MidtownCrateRespawnSeconds { get; init; } = 300;
    /// <summary>
    /// How far, in map units, a crate may stand from a crate spot's centre and still belong to it. UNVERIFIED: crates
    /// stand in small piles; check the spot count against a replay's crate list.
    /// </summary>
    public int CrateRadius { get; init; } = 600;
}

/// <summary>
/// Short sounds the app plays itself (never the game's): opt-in, off until switched on, each cue on its own switch, from
/// the main window's audio row or here.
/// </summary>
public sealed record AudioSettings
{
    /// <summary>The master switch; off by default.</summary>
    public bool Enabled { get; init; }
    /// <summary>0–1.</summary>
    public double Volume { get; init; } = 0.6;
    /// <summary>A laning timer reached "push now".</summary>
    public bool PushNow { get; init; } = true;
    /// <summary>The mid boss's return or the next urn is inside the lead.</summary>
    public bool Objectives { get; init; } = true;
    /// <summary>Your pace has been more than <see cref="PaceBehindPercent"/> under the rank gate for <see cref="PaceBehindSeconds"/>.</summary>
    public bool PaceBehind { get; init; } = true;
    public int PaceBehindPercent { get; init; } = 5;
    public int PaceBehindSeconds { get; init; } = 60;
    /// <summary>The least game time between two pace cues.</summary>
    public int PaceCooldownSeconds { get; init; } = 180;
}

/// <summary>
/// The in-app updater (docs/release.md). It checks GitHub's latest release now and then, never during a match, and
/// offers it in the tray only when its manifest is signed by a key built into the app; nothing installs without a
/// click. Only an installed copy updates itself; one run from a build folder never does.
/// </summary>
public sealed record UpdateSettings
{
    /// <summary>Look for updates (a few small requests to api.github.com about every 6 hours).</summary>
    public bool Check { get; init; } = true;
    /// <summary>The version that ran last, for the one "what's new" notice after an update (<see cref="Updates.WhatsNew"/>).</summary>
    public string? LastRunVersion { get; init; }
}

/// <summary>
/// The Discord status (2.0), off by default: "In a match · Haze" with the time, through the Discord app on this PC (its
/// local connection; nothing is sent anywhere else).
/// </summary>
public sealed record DiscordSettings
{
    public bool Status { get; init; }
    /// <summary>DeadlockScout's application id on Discord (public, not a secret); Discord shows its name as the game.</summary>
    public string ApplicationId { get; init; } = DefaultApplicationId;
    /// <summary>Empty until DeadlockScout's Discord application is registered; the switch then says it needs one.</summary>
    public const string DefaultApplicationId = "";
}

/// <summary>How the app protects its own process (never the game's).</summary>
public sealed record SecuritySettings
{
    /// <summary>
    /// At start-up: DLLs only from the app's folder and System32, Windows' image-load and extension-point mitigations,
    /// and an access list that keeps other programs out of the process's memory. Off only for a tool that must attach
    /// (a debugger, a profiler); takes effect from the next start.
    /// </summary>
    public bool HardenProcess { get; init; } = true;
}

/// <summary>The coaching lines shown during a match.</summary>
/// <summary>
/// The next-game focus the app picked (2.0): its area (a <c>FocusArea</c> name), when, and its measure then, so "since you
/// set it" has a start; and the areas done lately, skipped by the next picks for <see cref="DoneDays"/>.
/// </summary>
public sealed record FocusSettings
{
    public string? Area { get; init; }
    /// <summary>The target and its words as set ("one laning death at most"): kept, so improving does not move the bar.</summary>
    public int Target { get; init; }
    public string? Goal { get; init; }
    public DateTimeOffset? Since { get; init; }
    public double? Before { get; init; }
    public Dictionary<string, DateTimeOffset> Done { get; init; } = new();
    public const int DoneDays = 14;

    public bool Equals(FocusSettings? other) => other is not null && Area == other.Area && Target == other.Target && Goal == other.Goal && Since == other.Since
        && Before == other.Before && Done.Count == other.Done.Count && Done.All(kv => other.Done.TryGetValue(kv.Key, out var v) && v == kv.Value);
    public override int GetHashCode() => HashCode.Combine(Area, Since, Before, Done.Count);
}

public sealed record CoachingSettings
{
    /// <summary>The pace strip says "3.4k unspent: spend before you fight" from this many unspent souls; 0 turns it off.</summary>
    public int UnspentSouls { get; init; } = Meter.UnspentSouls.DefaultThreshold;
    /// <summary>The same line warns from this many haunted souls (lost at a death; read by OCR); 0 turns it off.</summary>
    public int HauntedSouls { get; init; } = Meter.UnspentSouls.DefaultHauntedThreshold;
}
