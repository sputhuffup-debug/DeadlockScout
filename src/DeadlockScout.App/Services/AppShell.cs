using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Windows.Threading;
using DeadlockScout.Api.Benchmarks;
using DeadlockScout.App.Calibration;
using DeadlockScout.App.Diagnostics;
using DeadlockScout.App.History;
using DeadlockScout.App.Interop;
using DeadlockScout.App.Overlay;
using DeadlockScout.App.Settings;
using DeadlockScout.App.Setup;
using DeadlockScout.App.ViewModels;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Diagnostics;
using DeadlockScout.Core.Meter;
using DeadlockScout.Core.Builds;
using DeadlockScout.Core.History;
using DeadlockScout.Core.PostMatch;
using DeadlockScout.Core.Scouting;
using DeadlockScout.Core.Session;
using DeadlockScout.Core.Settings;
using DeadlockScout.Ocr;
using DeadlockScout.Ocr.Abstractions;
using DeadlockScout.Steam;
using Microsoft.Extensions.Logging;

namespace DeadlockScout.App.Services;

/// <summary>
/// What the tray, the hotkeys and the main window's buttons do, kept out of the main window so that window can be
/// released when it is closed to the tray and built again when it is opened: a hidden window kept its whole visual
/// tree (the lobby table, the cards, the sparklines) alive and laid out through every match, which is most of what put
/// the match of Oct 31 over the memory budget. Owns the other windows (one of each at a time), the demo lobby, and the
/// detection lines Diagnostics shows. Lives on the UI thread.
/// </summary>
public sealed class AppShell
{
    private readonly OverlayState _state;
    private readonly OverlayWindow _overlay;
    private readonly JsonSettingsMonitor _settings;
    private readonly GamePaths _paths;
    private readonly AssetCatalog _assets;
    private readonly IOcrEngine _ocr;
    private readonly GlyphStore _glyphStore;
    private readonly MatchSession _session;
    private readonly CompositeBenchmark _benchmark;
    private readonly BuildHintService _builds;
    private readonly AudioCuePlayer _audio;
    private readonly DiagnosticsLog _diagnostics;
    private readonly OcrSoulSource _ocrSource;
    private readonly OcrJumpGuard _guard;
    private readonly CounterItemService _counters;
    private readonly SoulSourceService _sources;
    private readonly MatchHistoryService _historyService;
    private readonly SaltIngest _ingest;
    private readonly PostMatchCoordinator _coordinator;
    private readonly PlayedMatches _played;
    private readonly UpdateService _updates;
    private readonly ItemIcons _icons;
    private readonly ILogger<AppShell> _log;
    private readonly Dispatcher _dispatcher;
    private readonly GameWindowTracker _gameWindow = new();
    private readonly DispatcherTimer _releaseTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private MainWindow? _main;
    private SettingsViewModel? _settingsVm;
    private SetupWindow? _setupWindow;
    private CalibrationWindow? _calibration;
    private bool _previewDemo; // the preview loaded the demo lobby, so stopping the preview takes it down again
    private bool _exiting, _hiddenOnce;
    private long _releasedFrom;

    /// <summary>The Exit button; the composition root owns shutdown.</summary>
    public event Action? ExitRequested;
    /// <summary>The first time closing the main window sends it to the tray instead of quitting.</summary>
    public event Action? FirstHiddenToTray;
    /// <summary>The overlay preview went on (true) or off, on the UI thread.</summary>
    public event Action<bool>? PreviewChanged;

    public AppShell(OverlayState state, OverlayWindow overlay, JsonSettingsMonitor settings, GamePaths paths, AssetCatalog assets, IOcrEngine ocr,
                    MatchHistoryService historyService, ItemIcons icons, MatchSession session, CompositeBenchmark benchmark, BuildHintService builds,
                    AudioCuePlayer audio, DiagnosticsLog diagnostics, OcrSoulSource ocrSource, OcrJumpGuard guard, CounterItemService counters,
                    SoulSourceService sources, SaltIngest ingest, UpdateService updates, GlyphStore glyphStore, ILogger<AppShell> log, MarkStore marks,
                    PostMatchCoordinator coordinator, PlayedMatches played, DeadlockScout.Core.Abstractions.ICache? cache = null)
    {
        _cache = cache;
        _marks = marks;
        _coordinator = coordinator;
        _played = played;
        _state = state; _overlay = overlay; _settings = settings; _paths = paths; _assets = assets; _ocr = ocr;
        _historyService = historyService; _icons = icons; _session = session; _benchmark = benchmark; _builds = builds; _audio = audio;
        _diagnostics = diagnostics; _ocrSource = ocrSource; _guard = guard; _counters = counters; _sources = sources;
        _ingest = ingest; _updates = updates; _log = log; _glyphStore = glyphStore;
        _dispatcher = Dispatcher.CurrentDispatcher;
        overlay.PreviewChanged += on => _dispatcher.BeginInvoke(() =>
        {
            // A demo the preview brought up goes with it, so its stats never linger; a match start has already ended it.
            if (!on && _previewDemo) { _previewDemo = false; EndDemo(); }
            PreviewChanged?.Invoke(on);
        });
        _releaseTimer.Tick += (_, _) => { _releaseTimer.Stop(); Trim(); };
        _settings.OnChange((_, _) => _dispatcher.BeginInvoke(() => { RefreshDetection(); _state.RefreshNotes(); })); // settings.json edited by hand or from the settings window
        RefreshDetection();
    }

    /// <summary>Whether the overlay preview is on, for the main window's button.</summary>
    public bool PreviewOn => _overlay.Preview;

    // ---- the main window ----

    /// <summary>Opens the main window, building it again if it was released to the tray.</summary>
    public void ShowMain()
    {
        if (_exiting) return;
        _releaseTimer.Stop();
        if (_main is null)
        {
            _main = new MainWindow(this, _state);
            _main.Closed += (_, _) => MainClosed();
        }
        if (_main.WindowState == System.Windows.WindowState.Minimized) _main.WindowState = System.Windows.WindowState.Normal;
        _main.Show();
        _main.Activate();
        RefreshDetection();
    }

    /// <summary>Opens the main window on Games with one game open (Home's newest games).</summary>
    public void OpenGame(long matchId)
    {
        ShowMain();
        _main?.OpenGame(matchId);
    }

    /// <summary>Opens the main window (building it if it was released to the tray) on <paramref name="page"/>.</summary>
    public void ShowPage(AppPage page)
    {
        ShowMain();
        _main?.ShowPage(page);
    }

    private bool _rebuilding;
    private DateTimeOffset _lastRebuild = DateTimeOffset.MinValue;

    /// <summary>
    /// Builds the main window again where it was, after an error on the UI thread (1.0.1). The app catches such an
    /// error and keeps running, but a window whose layout threw can stop redrawing: on Nov 18 the status kept saying
    /// "Live" while every card under it stayed empty until a restart. At most once every 30 s, so an error that repeats
    /// does not rebuild it in a loop; nothing happens while the window is released to the tray.
    /// </summary>
    public void RecoverMain()
    {
        if (_exiting || _main is not { IsVisible: true } old || DateTimeOffset.UtcNow - _lastRebuild < TimeSpan.FromSeconds(30)) return;
        _lastRebuild = DateTimeOffset.UtcNow;
        var state = old.WindowState;
        var bounds = old.RestoreBounds;
        _rebuilding = true;
        try { old.Close(); }
        finally { _rebuilding = false; }
        ShowMain();
        if (_main is { } fresh && !bounds.IsEmpty)
        {
            fresh.Left = bounds.Left; fresh.Top = bounds.Top; fresh.Width = bounds.Width; fresh.Height = bounds.Height;
            fresh.WindowState = state == System.Windows.WindowState.Maximized ? state : System.Windows.WindowState.Normal;
        }
    }

    private void MainClosed()
    {
        _main = null;
        if (_exiting || _rebuilding) return;
        if (!_hiddenOnce) { _hiddenOnce = true; FirstHiddenToTray?.Invoke(); }
        using (var self = Process.GetCurrentProcess()) _releasedFrom = self.WorkingSet64;
        _releaseTimer.Start(); // once the window's last frame and its HWND are gone
    }

    /// <summary>
    /// A closed window's visuals are garbage only until the next collection, which an idle tray app may not run for a
    /// long while: collect once (compacting, the large object heap too) and log what the release gave back.
    /// </summary>
    private void Trim()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var self = Process.GetCurrentProcess();
        _log.LogInformation("Main window closed to the tray: memory {Before} MB -> {After} MB (.NET heap {Heap} MB)",
            _releasedFrom / (1024 * 1024), self.WorkingSet64 / (1024 * 1024), GC.GetTotalMemory(false) / (1024 * 1024));
    }

    /// <summary>Shutdown: the windows close for real and nothing is rebuilt.</summary>
    public void CloseAll()
    {
        _exiting = true;
        _releaseTimer.Stop();
        foreach (var w in new System.Windows.Window?[] { _main, _setupWindow, _calibration })
            try { w?.Close(); } catch { }
    }

    /// <summary>The Exit button.</summary>
    public void Exit() => ExitRequested?.Invoke();

    // ---- detection lines (Diagnostics) ----

    private string GameWindowStatus()
    {
        var game = _gameWindow.Poll();
        return game.Found ? $"found ({_gameWindow.FoundIn}){(game.Foreground ? ", in front" : "")}" : "not running (the overlay shows only over the game)";
    }

    /// <summary>
    /// "248 MB (private 210 MB, .NET heap 41 MB) · main window open · OCR engine not loaded": this process right now, so
    /// a player can see what a window, OCR or a match costs by switching it on and off with Diagnostics open (the 1.0
    /// budget is 400 MB).
    /// </summary>
    private readonly DeadlockScout.Core.Abstractions.ICache? _cache;

    private string MemoryNow()
    {
        using var self = Process.GetCurrentProcess();
        static string Mb(long bytes) => $"{bytes / (1024 * 1024)} MB";
        string main = _main is null ? " · main window released" : " · main window open";
        string ocr = WindowsOcr is WindowsMediaOcrEngine w ? (w.Loaded ? " · OCR engine loaded" : " · OCR engine not loaded") : "";
        string cache = _cache?.MemoryUse is { } c ? $" · {c}" : "";
        return $"{Mb(self.WorkingSet64)} (private {Mb(self.PrivateMemorySize64)}, .NET heap {Mb(GC.GetTotalMemory(false))}){main}{ocr}{cache}";
    }

    /// <summary>"0.1.4 (installed) · update check 14:02: up to date": what runs, and what the updater last found.</summary>
    private string VersionLine()
    {
        string where = UpdateService.IsInstalled ? "installed" : "run from a build folder, so no updates";
        string check = !UpdateService.IsInstalled ? ""
            : _updates.LastCheck is { } c ? $" · update check {c.At.ToLocalTime():HH:mm}: {c.Result}" : " · no update check yet";
        return $"{UpdateService.Running.ToString(3)} ({where}){check}";
    }

    public void RefreshDetection()
    {
        var steam = _paths.SteamPath ?? "not found";
        var game = _paths.DeadlockPath ?? "not found";
        var log = _paths.ConsoleLogPath;
        string condebug = _paths.HasCondebug ? "yes" : "NO (match detection needs the -condebug launch option)";
        _state.Status.Detection = $"Version: {VersionLine()}\nSteam: {steam}\nDeadlock: {game}\nconsole.log: {(log is not null && File.Exists(log) ? "present" : "missing")}\nGame window: {GameWindowStatus()}\nDisplay mode: {(_state.DisplaySeen is { Length: > 0 } seen ? seen : "not seen yet (Windows tells once the game is in front)")}\n-condebug: {condebug}\nAccount: {_paths.AccountId}\nLive feed: {_settings.CurrentValue.Api.LiveSource switch { LiveSource.SelfHosted => "self-hosted at " + _settings.CurrentValue.Api.LiveUrl, LiveSource.Direct => "direct from Valve's broadcast", _ => "hosted (api.deadlock-api.com)" }}\nOCR regions: {OcrRegionSummary()}\nMemory now: {MemoryNow()}\nProcess hardening: {Interop.ProcessHardening.Status}\nMatch ingest: {SaltIngest.Summary(_ingest.LastRun)}\nCatch-up at start: {CatchUpRun.Summary(PostMatchCoordinator.LastCatchUp)}\nSettings: {_settings.Path}";
        if (_settings.LastError is { } err) _state.Status.Warning = err;
    }

    /// <summary>The Windows OCR engine, behind the glyph reader when it is in front.</summary>
    private IOcrEngine WindowsOcr => _ocr is GlyphOcrEngine g ? g.Fallback : _ocr;

    private string OcrRegionSummary()
    {
        int set = new RegionCalibration(_settings.CurrentValue.Ocr.Regions).Count;
        var regions = set == 0 ? "not calibrated" : $"{set} of {RegionCalibration.Slots.Count} set";
        var state = !_ocr.IsAvailable ? _ocr.Name : _settings.CurrentValue.Ocr.Enabled ? $"on, {_ocr.Name}" : "off";
        string glyphs = _ocr is GlyphOcrEngine g ? $"\nGlyph reader: {g.Status}" : "";
        return $"{regions} · OCR {state}{glyphs}";
    }

    // ---- the tray's and the main window's actions ----

    public void ToggleOverlay() => _overlay.ToggleVisible();

    /// <summary>Turns the overlay preview on or off. Fills in the demo lobby when no match is live.</summary>
    private readonly MarkStore _marks;

    /// <summary>
    /// The mark hotkey: in a match you play (not spectate) with a known match id and a game clock, saves the game time
    /// and says "Marked 14:20" in the pace strip; anything else does nothing.
    /// </summary>
    public void MarkMoment()
    {
        if (!_state.InMatch || _state.CurrentMatchId <= 0) return;
        if (_state.Clock.Read(DateTimeOffset.UtcNow, _state.AssumedDelay)?.GameTime is not { } at) return;
        if (_marks.Add(_state.CurrentMatchId, at)) _state.ShowMark(at);
    }

    public void TogglePreview()
    {
        bool on = !_overlay.Preview;
        if (on && !_state.InMatch && !_state.Pace.HasData) { LoadDemo(); _previewDemo = true; }
        _overlay.SetPreview(on);
    }

    /// <summary>Opens the main window on its Games page (the match history before 2.0, its own window then).</summary>
    public void OpenMatchHistory() => ShowPage(AppPage.Games);

    /// <summary>The Games page, built when the main window first shows it.</summary>
    public GamesPage CreateGamesPage() => CreateHistoryPage(heroes: false);

    /// <summary>The Heroes page (2.0): the same history with your heroes listed instead of your games.</summary>
    public GamesPage CreateHeroesPage() => CreateHistoryPage(heroes: true);

    private GamesPage CreateHistoryPage(bool heroes)
        => new GamesPage(_historyService, _assets, _icons, _paths.AccountId,
                (hero, tier, ct) => RankCurves.GetAsync(hero, RankGoal.Bracket(tier), ct), _settings.CurrentValue.Goal,
                include => _settings.Save(_settings.CurrentValue.WithLowRanks(include)),
                (hero, tier, ct) => _builds.GetItemTimingsAsync(hero, RankGoal.Bracket(tier), ct),
                (mine, enemy, ct) => _counters.GetAsync(mine, enemy, ct),
                (hero, tier, ct) => _sources.GetAsync(hero, RankGoal.Bracket(tier), ct),
                _settings.CurrentValue.Targets, targets => _settings.Save(_settings.CurrentValue.WithTargets(targets)),
                async ct => SaltIngest.Describe(await _ingest.RunNowAsync(ct)),
                () => _state.Friends,
                _marks.For,
                _settings.CurrentValue.MatchupNotes, (hero, text) => _settings.Save(_settings.CurrentValue.WithMatchupNote(hero, text)),
                AddMatchAsync,
                (hero, tier, ct) => _builds.GetItemStatsAsync(hero, RankGoal.Bracket(tier), ct),
                _settings.CurrentValue.BuildPlans, (hero, items) => _settings.Save(_settings.CurrentValue.WithBuildPlan(hero, items)),
                (hero, tier, ct) => _sources.GetFightAsync(hero, RankGoal.Bracket(tier), ct),
                (hero, tier, ct) => _sources.GetAt10Async(hero, RankGoal.Bracket(tier), ct),
                (hero, tier, ct) => _builds.GetAbilityOrdersAsync(hero, RankGoal.Bracket(tier), ct),
                () => _state.NextFocus, heroes, () => (_state.Session.HeroPool, _state.Session.Teammates));

    /// <summary>
    /// A match added by id in the match history (0.7): kept with the matches the app saw you play, so it shows as a
    /// processing card, and asked for from Steam through deadlock-api now and an hour later.
    /// </summary>
    private async Task AddMatchAsync(long matchId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await _played.RecordAsync(_paths.AccountId, new PlayedMatch(matchId, now, now, null, Added: true), ct);
        _coordinator.Request(matchId);
        _log.LogInformation("Match added by id; asking deadlock-api to fetch it");
    }

    /// <summary>Opens the OCR region tool over the game window (one at a time).</summary>
    public void OpenCalibration()
    {
        if (_calibration is not null) { _calibration.Activate(); return; }
        // The tool reads with Windows OCR itself, so the glyphs it learns are labelled by Windows OCR, never by themselves.
        var glyphs = _ocr as GlyphOcrEngine;
        _calibration = new CalibrationWindow(_settings, _gameWindow.ClientBounds, WindowsOcr, glyphs?.Glyphs, _glyphStore.Save);
        _calibration.Closed += (_, _) => { _calibration = null; RefreshDetection(); };
        _calibration.Show();
    }

    /// <summary>Opens the main window on Settings' Diagnostics tab: setup, the last match, API calls.</summary>
    public void OpenDiagnosticsWindow() => ShowPage(AppPage.Diagnostics);

    /// <summary>The Diagnostics tab, built when the main window first shows it.</summary>
    public DiagnosticsPage CreateDiagnosticsPage()
        => new(new DiagnosticsViewModel(_diagnostics, _state, _settings, () => _paths.AccountId, _ocrSource, _guard), RefreshDetection);

    /// <summary>Opens the main window on its Settings page.</summary>
    public void OpenSettingsWindow() => ShowPage(AppPage.Settings);

    /// <summary>The Settings page, built when the main window first shows it; its view model outlives the window.</summary>
    public SettingsPage CreateSettingsPage()
    {
        _settingsVm ??= new SettingsViewModel(_settings);
        return new SettingsPage(_settingsVm, _audio, OpenCalibration, OpenSettingsFile);
    }

    /// <summary>
    /// The provider for rank gate curves: the analytics buckets, which answer every hero of a rank from one cached set of
    /// foreground calls. Not the composite: its fallback samples 40 matches per hero as background work, which waits while
    /// a match is live and is far too slow for a drop-down.
    /// </summary>
    private IPaceBenchmark RankCurves => _benchmark.Providers.FirstOrDefault(p => p.Name == AnalyticsBucketBenchmark.ProviderName) ?? _benchmark;

    /// <summary>The first-run wizard, one at a time: at start-up until it is finished or skipped, and from the tray.</summary>
    public void OpenSetupWizard()
    {
        if (_setupWindow is not null) { _setupWindow.Activate(); return; }
        _setupWindow = new SetupWindow(new SetupViewModel(_paths, _settings), OpenCalibration, TogglePreview);
        _setupWindow.Closed += (_, _) => { _setupWindow = null; RefreshDetection(); };
        _setupWindow.Show();
    }

    /// <summary>settings.json in the default editor, for anything the settings window does not show.</summary>
    private void OpenSettingsFile()
    {
        try { Process.Start(new ProcessStartInfo(_settings.Path) { UseShellExecute = true }); } catch { }
    }

    public void AddCondebug()
    {
        var steam = _paths.SteamPath; var acc = _paths.AccountId;
        if (steam is null || acc == 0) { _state.Status.Warning = "Steam or account not found; set steamPath/accountId in settings.json."; return; }
        var result = LaunchOptions.EnsureCondebug(steam, acc);
        _state.Status.Warning = result switch
        {
            LaunchOptions.Result.AlreadySet => "-condebug is already set.",
            LaunchOptions.Result.Written => "-condebug added. Start Steam and Deadlock again.",
            LaunchOptions.Result.SteamRunning => "Close Steam first, or add -condebug yourself: Steam → Deadlock → Properties → Launch options.",
            _ => "localconfig.vdf not found; add -condebug in Steam → Deadlock → Properties → Launch options.",
        };
        RefreshDetection();
    }

    // ---- the demo lobby ----

    /// <summary>The main window's demo button: shows the demo lobby, or takes it down.</summary>
    public void ToggleDemo()
    {
        if (_state.IsDemo) { _previewDemo = false; EndDemo(); }
        else LoadDemo();
    }

    /// <summary>Takes the demo lobby down; during a match the session then fills the panels again from the live feed.</summary>
    private void EndDemo()
    {
        bool wasDemo = _state.IsDemo;
        _state.EndDemo();
        if (wasDemo && _state.InMatch) _session.Resync();
        _state.Refresh();
    }

    /// <summary>
    /// Fills the panels with the demo lobby (<see cref="DemoLobby"/>). During a match the session pauses so live data
    /// never mixes in, and hiding the demo resyncs it.
    /// </summary>
    public void LoadDemo()
    {
        if (_state.InMatch) _session.Pause();
        _state.BeginDemo();
        DemoLobby.Fill(_state, _assets);
    }
}
