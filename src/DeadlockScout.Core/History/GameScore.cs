using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.History;

/// <summary>One part of a game's score: its name, its own 0–100 and its weight (the weights of the parts present add to 1).</summary>
public sealed record ScorePart(string Name, int Score, double Weight, string Detail);

/// <summary>A game's 0–100 against the rank gate on its hero (2.0), and the parts it is made of.</summary>
public sealed record GameScoreResult(int Score, IReadOnlyList<ScorePart> Parts)
{
    /// <summary>"Strong" from 65, "even" from 45, "behind" under it.</summary>
    public string Word => Score >= 65 ? "strong" : Score >= 45 ? "even" : "behind";
}

/// <summary>
/// Scores a finished game from 0 to 100 against the rank gate on its hero (2.0), from what the app already measures:
/// souls in laning, mid and late game against the gate's curve, trooper kills by 10:00, damage and objective damage,
/// the deaths that came with souls unspent, and item timing. Each part is 50 when level with the gate and moves 2.5
/// points per 1% ahead or behind (100 at 20% ahead, 0 at 20% behind); the score is the parts' weighted mean, over the
/// parts the game can say. Without a gate there is no score: never a guess. Derived when shown, never stored. Pure.
/// </summary>
public static class GameScore
{
    /// <summary>The parts and their weights before the ones a game cannot say are left out.</summary>
    public static readonly IReadOnlyList<(string Name, double Weight)> Weights = new[]
    {
        ("Laning", 0.20), ("Mid game", 0.15), ("Late game", 0.10), ("Troopers by 10:00", 0.10),
        ("Damage", 0.15), ("Objective damage", 0.10), ("Spending", 0.10), ("Item timing", 0.10),
    };

    /// <summary>Points a part moves per 1.0 of relative gap (2.5 per percent).</summary>
    private const double Slope = 250;

    /// <summary>
    /// The game's score, or null without a gate curve (nothing to measure the parts against) or for a remake.
    /// <paramref name="itemTimingGap"/> is your average buy time against the rank's in seconds (positive: later).
    /// </summary>
    public static GameScoreResult? Of(MatchDetail? detail, TimeSpan duration, PaceCurve? gate, Func<long, int> cost,
                                      FightRates? fight = null, LaneRates? at10 = null, double? itemTimingGap = null)
    {
        if (detail is null || gate is not { Points.Count: > 1 } || duration < SoulSourceStats.MinDuration) return null;
        var souls = HistoryMath.FromZero(detail.Souls ?? Array.Empty<NetWorthPoint>());
        // Never a score for a game a standard gate does not fit (2.0.1): Street Brawl, or numbers no standard game has.
        if (GameSanity.NotComparable(null, detail, duration, souls.Count > 0 ? souls[^1].NetWorth : 0) is not null) return null;
        var parts = new List<(string Name, double Delta, string Detail)>();
        if (souls.Count >= 2)
            foreach (var p in Phases.Of(souls, duration, gate))
            {
                if (GameSanity.Implausible(p.Delta)) return null;
                if (p.Delta is { } d) parts.Add((Phases.Name(p.Phase), d, $"{p.Spm:0}/min against {p.ExpectedSpm:0}/min"));
            }
        if (duration >= Targets.LaningEnd && detail.At10 is { } c && at10 is { TrooperKills: > 0 } r)
            parts.Add(("Troopers by 10:00", c.TrooperKills / r.TrooperKills - 1, $"{c.TrooperKills} against {r.TrooperKills:0}"));
        foreach (var f in FightStatsMath.Of(detail.Fight, duration, fight))
        {
            if (f.Delta is not { } d) continue;
            if (f.Stat == FightStat.Damage) parts.Add(("Damage", d, $"{FightStatsMath.FormatRate(f.Stat, f.Rate)} against {FightStatsMath.FormatRate(f.Stat, f.ExpectedRate)}"));
            else if (f.Stat == FightStat.ObjectiveDamage) parts.Add(("Objective damage", d, $"{FightStatsMath.FormatRate(f.Stat, f.Rate)} against {FightStatsMath.FormatRate(f.Stat, f.ExpectedRate)}"));
        }
        if (detail.DeathTimes is { Count: > 0 } times && souls.Count >= 2)
        {
            var deaths = DeathReview.Of(times, souls, detail.Purchases ?? Array.Empty<MatchItem>(), cost, null);
            int big = deaths.Count(x => x.Unspent >= DeathReview.BigStash);
            // Every death with a big stash costs the part 10% of a gap; none is a little ahead.
            parts.Add(("Spending", big == 0 ? 0.04 : -0.10 * big, big == 0 ? "no death with 3k+ unspent" : $"{big} {(big == 1 ? "death" : "deaths")} with 3k+ unspent"));
        }
        if (itemTimingGap is { } gap)
            // Two minutes later than the rank on average is 20% behind; two minutes earlier, 20% ahead.
            parts.Add(("Item timing", -gap / 600, gap >= 0 ? $"{gap / 60:0.0} min later than the rank" : $"{-gap / 60:0.0} min earlier than the rank"));

        var present = Weights.Where(w => parts.Any(p => p.Name == w.Name)).ToList();
        double total = present.Sum(w => w.Weight);
        if (present.Count == 0 || total <= 0) return null;
        var scored = present.Select(w =>
        {
            var p = parts.First(x => x.Name == w.Name);
            return new ScorePart(w.Name, Sub(p.Delta), w.Weight / total, p.Detail);
        }).ToList();
        int score = (int)Math.Round(scored.Sum(s => s.Score * s.Weight));
        return new GameScoreResult(Math.Clamp(score, 0, 100), scored);
    }

    /// <summary>A part's own 0–100: 50 level, 2.5 points per 1%.</summary>
    public static int Sub(double delta) => (int)Math.Round(Math.Clamp(50 + delta * Slope, 0, 100));

    /// <summary>The average of the newest half against the older half of <paramref name="newestFirst"/>; null under 4 scores.</summary>
    public static (double Average, double? Trend)? Trend(IReadOnlyList<int> newestFirst)
    {
        if (newestFirst.Count == 0) return null;
        double avg = newestFirst.Average();
        if (newestFirst.Count < 4) return (avg, null);
        int half = newestFirst.Count / 2;
        return (avg, newestFirst.Take(half).Average() - newestFirst.Skip(half).Average());
    }
}
