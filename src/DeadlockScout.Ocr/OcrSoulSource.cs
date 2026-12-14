using System.Runtime.CompilerServices;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Meter;
using DeadlockScout.Core.Models;
using DeadlockScout.Ocr.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeadlockScout.Ocr;

/// <summary>
/// Reads your soul counter and the match clock off the screen once a second. Real time, so it is the source that removes the
/// broadcast delay once an engine is available. Emits nothing while unhealthy, and the composite source then falls
/// back to the live feed.
/// </summary>
public sealed class OcrSoulSource : ISoulSampleSource
{
    private readonly IRegionCapture _capture;
    private readonly IHudRegionMap _regions;
    private readonly IOcrEngine _engine;
    private readonly IClock _clock;
    private readonly OcrHealth _health;
    private readonly ILogger _log;
    private readonly TimeSpan _interval;
    private readonly Func<bool> _enabled;
    private readonly OcrClockGuard _clockGuard = new();
    private DateTimeOffset _clockLogged = DateTimeOffset.MinValue;
    private int _clockLoggedRejected;

    public OcrSoulSource(IRegionCapture capture, IHudRegionMap regions, IOcrEngine engine, IClock clock,
                         double minHealthy = 0.8, TimeSpan? interval = null, ILogger<OcrSoulSource>? log = null, Func<bool>? enabled = null,
                         Func<bool?>? standardMatch = null)
    {
        _standardMatch = standardMatch ?? (() => true);
        _enabled = enabled ?? (() => true);
        _capture = capture;
        _regions = regions;
        _engine = engine;
        _clock = clock;
        _health = new OcrHealth(minHealthy: minHealthy);
        _interval = interval ?? DefaultInterval;
        _log = log ?? NullLogger<OcrSoulSource>.Instance;
    }

    /// <summary>The overlay refreshes once a second, so faster reads would never be seen.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);

    public SampleSource Kind => SampleSource.Ocr;
    public TimeSpan ExpectedLatency => TimeSpan.FromSeconds(1);
    public bool IsHealthy => _engine.IsAvailable && _capture.IsAvailable && _health.IsHealthy;
    public double SuccessRate => _health.SuccessRate;
    /// <summary>The haunted souls in the last reading (0 without that line): already counted in its souls.</summary>
    public int LastHaunted { get; private set; }
    /// <summary>Clock readings this match that were one digit off and put right (<see cref="OcrClockGuard.Correct"/>).</summary>
    public int ClockCorrections => _clockGuard.Corrected;
    /// <summary>Clock readings this match dropped as misreads.</summary>
    public int ClockRejections => _clockGuard.Rejected;

    /// <summary>This match's readings and how many of them each box read (1.1, for Copy check results); reset at match start.</summary>
    public OcrBoxReads BoxReads => new(Volatile.Read(ref _readings), Volatile.Read(ref _soulsRead), Volatile.Read(ref _clockRead));
    private int _readings, _soulsRead, _clockRead;

    private readonly OcrReadWatch _watch = new();
    /// <summary>
    /// Whether the match is a standard one: true, false (Street Brawl), or null while not known yet (2.0.1). Street Brawl's
    /// HUD is not where the boxes were drawn, so OCR does not read it, and the "box not read" warning waits until the mode
    /// is known: it came 45 s into every brawl, before the roster said what the match was.
    /// </summary>
    private readonly Func<bool?> _standardMatch;
    private bool _brawlLogged;
    /// <summary>Raised once a match when a box has gone unread for <see cref="OcrReadWatch.After"/>: the warning to show.</summary>
    public event Action<string>? ReadsFailing;

    public async IAsyncEnumerable<SoulSample> ReadAsync(MatchContext ctx, [EnumeratorCancellation] CancellationToken ct)
    {
        // Only a missing engine ends the source. Capture comes and goes (the game not in front, minimized, not started yet)
        // and is checked on every pass, so being alt-tabbed when the match starts does not switch OCR off for the match.
        if (!_engine.IsAvailable)
        {
            _log.LogInformation("OCR source idle: engine {Engine} is not available", _engine.Name);
            yield break;
        }
        _clockGuard.Reset(); // a new match: its clock starts again at 0:00
        _watch.Reset();
        Interlocked.Exchange(ref _readings, 0);
        Interlocked.Exchange(ref _soulsRead, 0);
        Interlocked.Exchange(ref _clockRead, 0);
        _lastTaught = null;
        _clockLoggedRejected = 0;
        _passFailedLogged = false;
        _brawlLogged = false;
        while (!ct.IsCancellationRequested)
        {
            // Nothing is captured while OCR is switched off, or while the game is not on screen (the capture reports
            // unavailable then): those passes neither read nor count against health.
            if (_standardMatch() == false)
            {
                if (!_brawlLogged) _log.LogInformation("OCR: off for this match (Street Brawl); your pace comes from the broadcast");
                _brawlLogged = true;
            }
            else if (_enabled() && _capture.IsAvailable && await SafeReadOnceAsync(ct).ConfigureAwait(false) is { } sample) yield return sample;
            await Task.Delay(_interval, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One pass that never ends the source (2.0.1): a frame the reader cannot take is a failed reading, logged once a
    /// match, and the next pass reads again. Before, one such frame ended OCR for the rest of the match.
    /// </summary>
    private async Task<SoulSample?> SafeReadOnceAsync(CancellationToken ct)
    {
        try { return await TryReadOnceAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _health.Record(_clock.UtcNow, false);
            if (!_passFailedLogged) _log.LogWarning(ex, "OCR: a reading failed; OCR keeps reading (said once a match)");
            _passFailedLogged = true;
            return null;
        }
    }
    private bool _passFailedLogged;

    /// <summary>Captures just the two regions and reads them; records health. Exposed for tests with fake engines.</summary>
    public async Task<SoulSample?> TryReadOnceAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        if (_regions.Souls is not { } soulsBox || _regions.Timer is not { } timerBox) { _health.Record(now, false); return null; }
        var soulsCrop = await _capture.CaptureAsync(soulsBox, ct).ConfigureAwait(false);
        var timerCrop = await _capture.CaptureAsync(timerBox, ct).ConfigureAwait(false);
        if (soulsCrop is null || timerCrop is null) { _health.Record(now, false); return null; }

        // The souls number alone (not the "SOULS" label beside it), and the haunted souls line under it when there is one:
        // haunted souls are spendable until a death takes them, so they are unspent souls too.
        var (number, below) = SoulsLine.Split(soulsCrop);
        // Each box with its own font: the clock and the souls count are drawn differently.
        var soulsText = await _engine.RecognizeAsync(number, OcrField.Souls, ct).ConfigureAwait(false);
        var clockText = await _engine.RecognizeAsync(timerCrop, OcrField.Clock, ct).ConfigureAwait(false);
        int haunted = below is null ? 0 : HudParser.ParseHaunted(await _engine.RecognizeWordsAsync(below, ct).ConfigureAwait(false)) ?? 0;
        if (haunted > 0 && LastHaunted == 0)
            _log.LogInformation("OCR: reading haunted souls as well ({Haunted:N0}), counted with your unspent souls", haunted);
        LastHaunted = haunted;
        int? mainSouls = HudParser.ParseSouls(soulsText);
        var souls = mainSouls is { } main ? main + haunted : (int?)null;
        var clock = HudParser.ParseClock(clockText);
        Interlocked.Increment(ref _readings);
        if (souls.HasValue) Interlocked.Increment(ref _soulsRead);
        if (clock.HasValue) Interlocked.Increment(ref _clockRead);
        if (_standardMatch() == true && _watch.Record(souls.HasValue, clock.HasValue, now) is { } warning)
        {
            _log.LogWarning("OCR: {Warning}", warning);
            ReadsFailing?.Invoke(warning);
        }
        bool ok = souls.HasValue && clock.HasValue;
        // A misread clock would put the reading at the wrong game time everywhere downstream, so it is dropped, souls and all.
        // Until a first clock is confirmed (a few readings in a row) nothing is used, and that does not count against health.
        if (ok)
        {
            bool confirming = _clockGuard.Last is null;
            if (!_clockGuard.Accept(clock!.Value, now))
            {
                if (confirming) return null;
                // One misread digit ("20:01" for 29:01) is put right instead of costing the whole reading.
                if (_clockGuard.Correct(clock.Value, now) is { } fixedClock && _clockGuard.Accept(fixedClock, now))
                {
                    if (_clockGuard.Corrected == 1)
                        _log.LogInformation("OCR: put right a clock read as {Read} to {Fixed} (one digit off); the log counts them at the match's end",
                            PaceMath.FormatClock(clock.Value), PaceMath.FormatClock(fixedClock));
                    clock = fixedClock;
                    clockText = null; // the text read was wrong: nothing to teach the glyph reader from it
                }
                else
                {
                    ok = false;
                    LogRejectedClock(clock.Value, now);
                }
            }
        }
        _health.Record(now, ok);
        if (ok) Teach(number, soulsText, mainSouls!.Value, timerCrop, clockText, clock!.Value);
        return ok ? new SoulSample(clock!.Value, souls!.Value, SampleSource.Ocr, Haunted: haunted > 0 ? haunted : null) : null;
    }

    private (TimeSpan Clock, int Souls)? _lastTaught;

    /// <summary>
    /// A checked reading teaches the glyph reader the characters it does not know yet: the clock passed the clock guard;
    /// the souls count only when it moved plausibly from the reading before (not a purchase, a death or a teammate's
    /// counter), since a misread would teach the wrong shape.
    /// </summary>
    private void Teach(CapturedFrame number, string? soulsText, int souls, CapturedFrame timer, string? clockText, TimeSpan clock)
    {
        if (_engine is not GlyphOcrEngine glyphs) return;
        glyphs.LearnFromReading(OcrField.Clock, timer, clockText);
        if (_lastTaught is { } prev && OcrJumpGuard.Plausible(prev.Souls, souls, (clock - prev.Clock).TotalSeconds) && souls != prev.Souls)
            glyphs.LearnFromReading(OcrField.Souls, number, soulsText);
        _lastTaught = (clock, souls);
    }

    /// <summary>At most a line every 30 s, so a run of bad frames does not flood the log.</summary>
    private void LogRejectedClock(TimeSpan read, DateTimeOffset now)
    {
        if (now - _clockLogged < TimeSpan.FromSeconds(30)) return;
        int since = _clockGuard.Rejected - _clockLoggedRejected;
        _clockLogged = now;
        _clockLoggedRejected = _clockGuard.Rejected;
        _log.LogInformation("OCR: ignored {Count} clock readings that did not follow the game clock (read {Read}, {Expected} was due)",
            since, PaceMath.FormatClock(read), _clockGuard.Expected(now) is { } due ? PaceMath.FormatClock(due) : "no clock yet");
    }
}

/// <summary>Placeholders until M6: nothing is available, so the composite source always uses the live feed.</summary>
public sealed class NullRegionCapture : IRegionCapture
{
    public bool IsAvailable => false;
    public Task<CapturedFrame?> CaptureAsync(HudRegion region, CancellationToken ct) => Task.FromResult<CapturedFrame?>(null);
}

public sealed class NullOcrEngine : IOcrEngine
{
    public string Name => "none";
    public bool IsAvailable => false;
    public Task<string?> RecognizeAsync(CapturedFrame region, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>
/// The calibrated regions from settings, read live so a new calibration applies at once, and carried to the game
/// window's current shape when it differs from the one they were drawn on (<see cref="HudCarry"/>).
/// </summary>
public sealed class SettingsHudRegionMap : IHudRegionMap
{
    private readonly Func<Core.Settings.HudRegions> _regions;
    private readonly Func<(int Width, int Height)?> _window;
    private (int, int)? _announced;

    /// <param name="window">The game window's client size now, null when unknown (the boxes are then used as saved).</param>
    public SettingsHudRegionMap(Func<Core.Settings.HudRegions> regions, Func<(int Width, int Height)?>? window = null)
    {
        _regions = regions;
        _window = window ?? (() => null);
    }

    /// <summary>Raised once for each new window shape the boxes are carried to, with its size, so the tray can say so.</summary>
    public event Action<int, int>? Carried;

    public HudRegion? Souls => RegionCalibration.FromRect(Current().Souls);
    public HudRegion? Timer => RegionCalibration.FromRect(Current().Timer);

    private Core.Settings.HudRegions Current()
    {
        var saved = _regions();
        if (_window() is not { } size || !HudCarry.Moves(saved, size.Width, size.Height)) return saved;
        if (_announced != (size.Width, size.Height))
        {
            _announced = (size.Width, size.Height);
            Carried?.Invoke(size.Width, size.Height);
        }
        return HudCarry.For(saved, size.Width, size.Height);
    }
}

/// <summary>One match's OCR readings (both boxes captured) and how many read each box; a box's rate is null before any reading.</summary>
public sealed record OcrBoxReads(int Readings, int SoulsRead, int ClockRead)
{
    public double? SoulsRate => Readings == 0 ? null : (double)SoulsRead / Readings;
    public double? ClockRate => Readings == 0 ? null : (double)ClockRead / Readings;
}
