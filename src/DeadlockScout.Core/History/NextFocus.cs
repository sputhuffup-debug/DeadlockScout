using System.Globalization;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;

namespace DeadlockScout.Core.History;

/// <summary>The areas the next-game focus chooses between (1.1).</summary>
public enum FocusArea { LaningPace, LaningDeaths, Unspent, Damage, TrooperKills }

/// <summary>
/// One finished game, reduced to what the focus weighs: each figure null when the game cannot say (no timeline, no rank
/// gate for its hero, a detail from before 1.1). Rank figures are the gate's on that game's hero.
/// </summary>
public sealed record FocusGame(
    double? SoulsAt10, double? GateSoulsAt10,
    int? LaningDeaths,
    int? Deaths, int? BigStashDeaths,
    double? DamagePerMinute, double? GateDamagePerMinute,
    int? TrooperKills, double? GateTrooperKills);

/// <summary>
/// The one thing to work on next game: the area, the target (souls a minute, deaths, trooper kills or damage a minute;
/// 0 for "no death with 3k+ unspent"), the line shown everywhere and why it was picked.
/// </summary>
public sealed record NextFocus(FocusArea Area, int Target, string Goal, string Why, int Games)
{
    /// <summary>"Focus: one laning death at most", for the overlay and the post-match report.</summary>
    public string Line => "Focus: " + Goal;
}

/// <summary>
/// How a focus has gone since it was set (2.0): its measure then and since ("1.8 → 1.1 laning deaths a game"), the games
/// since and how many hit it, and whether it is done (hit in <see cref="NextFocusPicker.DoneHits"/> of the last
/// <see cref="NextFocusPicker.DoneWindow"/>).
/// </summary>
public sealed record FocusProgress(double? Before, double? Since, int Games, int Hits, bool Done, string Text);

/// <summary>Whether a game met the focus: hit, missed, or null when it cannot say; <see cref="Value"/> is what it measured.</summary>
public sealed record FocusResult(bool? Hit, string Value);

/// <summary>
/// Picks the next game's focus from your last games against the rank gate (1.1): the area furthest past its own
/// threshold (laning pace and damage 5% and 10% behind the gate, trooper kills 10% behind, a laning death a game, a quarter
/// of deaths with 3k or more unspent), each needing <see cref="MinGames"/> games that can say. Then judges a finished game
/// against it. Derived whenever it is shown, never stored. Pure, so it is unit tested.
/// </summary>
public static class NextFocusPicker
{
    /// <summary>The games looked at: the newest standard ones.</summary>
    public const int Window = 20;
    /// <summary>Games an area needs before it can be picked.</summary>
    public const int MinGames = 6;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// The focus, or null when no area is past its threshold or none has enough games; areas in
    /// <paramref name="skip"/> (done lately) are passed over.
    /// </summary>
    public static NextFocus? Pick(IReadOnlyList<FocusGame> games, string rank, IReadOnlyCollection<FocusArea>? skip = null)
        => Candidates(games, rank).Where(c => c.Past && (skip is null || !skip.Contains(c.Focus.Area)))
            .OrderByDescending(c => c.Severity).Select(c => c.Focus).FirstOrDefault();

    /// <summary>The focus for one area from the same games, past its threshold or not; null without enough games.</summary>
    public static NextFocus? For(FocusArea area, IReadOnlyList<FocusGame> games, string rank)
        => Candidates(games, rank).Where(c => c.Focus.Area == area).Select(c => c.Focus).FirstOrDefault();

    /// <summary>Every area with enough games, how far past its line it is, and whether it is past it.</summary>
    private static List<(double Severity, NextFocus Focus, bool Past)> Candidates(IReadOnlyList<FocusGame> games, string rank)
    {
        var candidates = new List<(double Severity, NextFocus Focus, bool Past)>();
        string vs = rank.Length > 0 ? rank : "the rank gate";

        var pace = games.Where(g => g.SoulsAt10 is not null && g.GateSoulsAt10 is > 0).ToList();
        if (pace.Count >= MinGames)
        {
            double mine = pace.Average(g => g.SoulsAt10!.Value), gate = pace.Average(g => g.GateSoulsAt10!.Value);
            double delta = mine / gate - 1;
            int target = (int)Math.Round(gate / 10 / 10) * 10; // souls a minute by 10:00, to the nearest 10
            candidates.Add((-delta / 0.05, new(FocusArea.LaningPace, target, $"{target} souls a minute by 10:00",
                    $"Your laning pace was {Pct(delta)} against {vs} over {pace.Count} games ({mine / 10:0}/min against {gate / 10:0}/min).", pace.Count), delta < -0.05));
        }

        var deaths = games.Where(g => g.LaningDeaths is not null).ToList();
        if (deaths.Count >= MinGames)
        {
            double avg = deaths.Average(g => g.LaningDeaths!.Value);
            int target = avg >= 2 ? 1 : 0;
            candidates.Add((avg / 1.0, new(FocusArea.LaningDeaths, target, target == 0 ? "no deaths before 10:00" : "one laning death at most",
                    $"You died {avg.ToString("0.0", Inv)} times a game before 10:00 over {deaths.Count} games.", deaths.Count), avg >= 1));
        }

        var stash = games.Where(g => g.Deaths is > 0 && g.BigStashDeaths is not null).ToList();
        if (stash.Count >= MinGames)
        {
            int all = stash.Sum(g => g.Deaths!.Value), big = stash.Sum(g => g.BigStashDeaths!.Value);
            double share = (double)big / all;
            candidates.Add((share / DeathReview.BigStashCallout, new(FocusArea.Unspent, 0,
                    $"spend before you fight: no death with {DeathReview.BigStash / 1000}k+ souls unspent",
                    $"{big} of your {all} deaths in {stash.Count} games came with {DeathReview.BigStash:N0} or more souls unspent.", stash.Count), share >= DeathReview.BigStashCallout));
        }

        var damage = games.Where(g => g.DamagePerMinute is not null && g.GateDamagePerMinute is > 0).ToList();
        if (damage.Count >= MinGames)
        {
            double mine = damage.Average(g => g.DamagePerMinute!.Value), gate = damage.Average(g => g.GateDamagePerMinute!.Value);
            double delta = mine / gate - 1;
            int target = (int)Math.Round(gate / 50) * 50;
            candidates.Add((-delta / 0.10, new(FocusArea.Damage, target, $"{target.ToString("N0", Inv)} damage a minute to heroes",
                    $"Your damage to heroes was {Pct(delta)} against {vs} over {damage.Count} games ({mine.ToString("N0", Inv)}/min against {gate.ToString("N0", Inv)}/min).", damage.Count), delta < -0.10));
        }

        var troopers = games.Where(g => g.TrooperKills is not null && g.GateTrooperKills is > 0).ToList();
        if (troopers.Count >= MinGames)
        {
            double mine = troopers.Average(g => g.TrooperKills!.Value), gate = troopers.Average(g => g.GateTrooperKills!.Value);
            double delta = mine / gate - 1;
            int target = (int)Math.Round(gate);
            candidates.Add((-delta / 0.10, new(FocusArea.TrooperKills, target, $"{target} trooper kills by 10:00",
                    $"You killed {mine:0} troopers by 10:00 against {vs}'s {gate:0} over {troopers.Count} games ({Pct(delta)}).", troopers.Count), delta < -0.10));
        }

        return candidates;
    }

    /// <summary>One game against <paramref name="focus"/>; a game shorter than 10:00 cannot say for the laning areas.</summary>
    public static FocusResult Judge(NextFocus focus, FocusGame game, TimeSpan duration)
    {
        bool reachedTen = duration >= Targets.LaningEnd;
        return focus.Area switch
        {
            FocusArea.LaningPace => reachedTen && game.SoulsAt10 is { } s
                ? new(s / 10 >= focus.Target, $"{s / 10:0}/min by 10:00") : new(null, "–"),
            FocusArea.LaningDeaths => reachedTen && game.LaningDeaths is { } d
                ? new(d <= focus.Target, $"{d} {(d == 1 ? "death" : "deaths")} before 10:00") : new(null, "–"),
            FocusArea.Unspent => game.BigStashDeaths is { } b
                ? new(b == 0, b == 0 ? "no death with a big stash" : $"{b} {(b == 1 ? "death" : "deaths")} with {DeathReview.BigStash / 1000}k+ unspent") : new(null, "–"),
            FocusArea.Damage => game.DamagePerMinute is { } dpm
                ? new(dpm >= focus.Target, $"{dpm.ToString("N0", Inv)} damage a minute") : new(null, "–"),
            _ => reachedTen && game.TrooperKills is { } k
                ? new(k >= focus.Target, $"{k} trooper kills by 10:00") : new(null, "–"),
        };
    }

    /// <summary>A focus is done when it is hit in this many of the last <see cref="DoneWindow"/> games since it was set.</summary>
    public const int DoneHits = 4;
    public const int DoneWindow = 5;

    /// <summary>One game's measure for <paramref name="area"/>: souls a minute by 10:00, laning deaths, deaths with 3k+ unspent, damage a minute, trooper kills by 10:00.</summary>
    public static double? Measure(FocusArea area, FocusGame g) => area switch
    {
        FocusArea.LaningPace => g.SoulsAt10 / 10,
        FocusArea.LaningDeaths => g.LaningDeaths,
        FocusArea.Unspent => g.BigStashDeaths,
        FocusArea.Damage => g.DamagePerMinute,
        _ => g.TrooperKills,
    };

    /// <summary>The measure's words: "souls a minute by 10:00", "laning deaths a game".</summary>
    public static string Unit(FocusArea area) => area switch
    {
        FocusArea.LaningPace => "souls a minute by 10:00",
        FocusArea.LaningDeaths => "laning deaths a game",
        FocusArea.Unspent => "deaths with 3k+ unspent a game",
        FocusArea.Damage => "damage a minute",
        _ => "trooper kills by 10:00",
    };

    /// <summary>The average measure over <paramref name="games"/>; null without any that can say.</summary>
    public static double? Average(FocusArea area, IEnumerable<FocusGame> games)
    {
        var values = games.Select(g => Measure(area, g)).OfType<double>().ToList();
        return values.Count == 0 ? null : values.Average();
    }

    /// <summary>
    /// The focus since it was set: <paramref name="since"/> holds the games played after it, newest first, each with its
    /// length; <paramref name="before"/> is the measure when it was set.
    /// </summary>
    public static FocusProgress Progress(NextFocus focus, double? before, IReadOnlyList<(FocusGame Game, TimeSpan Duration)> since)
    {
        var results = since.Select(x => Judge(focus, x.Game, x.Duration).Hit).ToList();
        int judged = results.Count(r => r is not null), hits = results.Count(r => r == true);
        var lastFive = results.Where(r => r is not null).Take(DoneWindow).ToList();
        bool done = lastFive.Count == DoneWindow && lastFive.Count(r => r == true) >= DoneHits;
        double? now = Average(focus.Area, since.Select(x => x.Game));
        string F(double v) => focus.Area is FocusArea.Damage ? v.ToString("N0", Inv) : v.ToString(focus.Area is FocusArea.LaningPace or FocusArea.TrooperKills ? "0" : "0.0", Inv);
        string text = judged == 0 ? "No game since you set it yet."
            : (before is { } b && now is { } n ? $"{char.ToUpperInvariant(Unit(focus.Area)[0])}{Unit(focus.Area)[1..]}: {F(b)} → {F(n)} over {judged} {(judged == 1 ? "game" : "games")} · " : "")
              + $"hit {hits} of {judged}" + (done ? " · done" : "");
        return new FocusProgress(before, now, judged, hits, done, text);
    }

    /// <summary>"Focus hit: 1 death before 10:00 (one laning death at most)".</summary>
    public static string ResultLine(NextFocus focus, FocusResult r) => r.Hit switch
    {
        true => $"Focus hit: {r.Value} ({focus.Goal})",
        false => $"Focus missed: {r.Value} ({focus.Goal})",
        _ => $"Focus not judged: this game cannot say ({focus.Goal})",
    };

    /// <summary>
    /// A game's figures: souls and laning deaths from its timeline, unspent souls at its deaths, damage and trooper kills
    /// from its detail, and the gate's on its hero where given.
    /// </summary>
    public static FocusGame Of(MatchDetail? d, TimeSpan duration, Func<long, int> cost,
                               PaceCurve? gate = null, FightRates? fight = null, LaneRates? at10 = null)
    {
        bool ten = duration >= Targets.LaningEnd;
        var souls = HistoryMath.FromZero(d?.Souls ?? Array.Empty<NetWorthPoint>());
        double? soulsAt10 = ten && souls.Count >= 2 && souls[^1].GameTime >= Targets.LaningEnd ? HistoryMath.SoulsAt(souls, Targets.LaningEnd) : null;
        double? gateAt10 = gate is { Points.Count: > 1 } ? PaceMath.NetWorthAt(gate, Targets.LaningEnd) : null;
        int? laningDeaths = ten && d?.DeathTimes is { } times ? times.Count(t => t.At < Targets.LaningEnd) : null;
        int? deaths = null, big = null;
        if (d?.DeathTimes is { } dt && souls.Count >= 2)
        {
            var review = DeathReview.Of(dt, souls, d.Purchases ?? Array.Empty<MatchItem>(), cost, null);
            deaths = review.Count;
            big = review.Count(r => r.Unspent >= DeathReview.BigStash);
        }
        double? dpm = d?.Fight is { } f && duration >= SoulSourceStats.MinDuration ? f.PlayerDamage / duration.TotalMinutes : null;
        double? gateDpm = fight?.Rates.TryGetValue(FightStat.Damage, out var r) == true ? r : null;
        int? kills = ten ? d?.At10?.TrooperKills : null;
        return new FocusGame(soulsAt10, gateAt10, laningDeaths, deaths, big, dpm, gateDpm, kills, at10?.TrooperKills);
    }

    private static string Pct(double d) => $"{(d >= 0 ? "+" : "−")}{Math.Abs(d) * 100:0}%";
}

/// <summary>What the focus is now, how it has gone, the settings to keep, and the line for a focus just done.</summary>
public sealed record FocusDecision(NextFocus? Focus, FocusProgress? Progress, FocusSettings Settings, string? Finished);

/// <summary>
/// Keeps the next-game focus across refreshes (2.0): the one picked stays until it is hit in four of the last five games
/// since it was set, then it is marked done (skipped for <see cref="FocusSettings.DoneDays"/> days) and the next area
/// is picked. Pure, so it is unit tested; the caller saves the settings it returns.
/// </summary>
public static class FocusKeeper
{
    /// <param name="games">The newest standard games, newest first, with their length and start.</param>
    public static FocusDecision Decide(FocusSettings stored, IReadOnlyList<(FocusGame Game, TimeSpan Duration, DateTimeOffset Start)> games,
                                       string rank, DateTimeOffset now)
    {
        var inputs = games.Select(g => g.Game).ToList();
        var done = stored.Done.Where(kv => now - kv.Value < TimeSpan.FromDays(FocusSettings.DoneDays)).ToDictionary(kv => kv.Key, kv => kv.Value);
        string? finished = null;
        if (Enum.TryParse<FocusArea>(stored.Area, out var area) && stored.Since is { } since && NextFocusPicker.For(area, inputs, rank) is { } fresh)
        {
            var current = stored.Goal is { } goal ? fresh with { Target = stored.Target, Goal = goal } : fresh;
            var after = games.Where(g => g.Start >= since).Select(g => (g.Game, g.Duration)).ToList();
            var progress = NextFocusPicker.Progress(current, stored.Before, after);
            if (!progress.Done) return new(current, progress, stored with { Done = done }, null);
            finished = $"Done: {current.Goal}. {progress.Text}";
            done[area.ToString()] = now;
        }
        var skip = done.Keys.Select(k => Enum.TryParse<FocusArea>(k, out var a) ? a : (FocusArea?)null).OfType<FocusArea>().ToList();
        if (NextFocusPicker.Pick(inputs, rank, skip) is not { } pick) return new(null, null, new FocusSettings { Done = done }, finished);
        double? before = NextFocusPicker.Average(pick.Area, inputs);
        return new(pick, NextFocusPicker.Progress(pick, before, Array.Empty<(FocusGame, TimeSpan)>()),
            new FocusSettings { Area = pick.Area.ToString(), Target = pick.Target, Goal = pick.Goal, Since = now, Before = before, Done = done }, finished);
    }
}
