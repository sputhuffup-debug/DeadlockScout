using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.Benchmarks;

/// <summary>The fight numbers the match history sets against a rank (1.1).</summary>
public enum FightStat { Damage, ObjectiveDamage, DamageTaken, Accuracy }

/// <summary>
/// A rank's fight rates on one hero, from a sample of its matches: damage, objective damage and damage taken a minute, and
/// hits a shot for <see cref="FightStat.Accuracy"/>. <see cref="Players"/> is the sample.
/// </summary>
public sealed record FightRates(int HeroId, IReadOnlyDictionary<FightStat, double> Rates, int Players);

/// <summary>
/// One fight number in one game against the rank. <see cref="Value"/> is yours over <see cref="Base"/> (minutes, or shots
/// for accuracy) and <see cref="Expected"/> the rank's rate over the same base, so games pool by adding up.
/// </summary>
public sealed record FightResult(FightStat Stat, double Value, double Base, double Expected)
{
    public double Rate => Base > 0 ? Value / Base : 0;
    public double ExpectedRate => Base > 0 ? Expected / Base : 0;
    public double? Delta => Expected > 0 ? Value / Expected - 1 : null;
}

/// <summary>A fight number over many games, pooled: totals against totals, so long games (or more shots) weigh more.</summary>
public sealed record FightTotal(FightStat Stat, int Games, double Value, double Base, double Expected)
{
    public double Rate => Base > 0 ? Value / Base : 0;
    public double ExpectedRate => Base > 0 ? Expected / Base : 0;
    public double? Delta => Expected > 0 ? Value / Expected - 1 : null;
}

/// <summary>
/// Sets a game's fight numbers (damage to heroes and to objectives, damage taken, accuracy) against a rank's on the same
/// hero, from the same match sample as the soul sources. Damage taken is shown, never judged: a frontliner is meant to take
/// it. Pure, so it is unit tested.
/// </summary>
public static class FightStatsMath
{
    /// <summary>Games a number needs before the summary names it the weakest.</summary>
    public const int MinGamesForWeakest = 3;
    /// <summary>A gap smaller than this is "level".</summary>
    public const double Level = 0.05;

    public static readonly FightStat[] All = { FightStat.Damage, FightStat.ObjectiveDamage, FightStat.DamageTaken, FightStat.Accuracy };

    /// <summary>Whether more is better; damage taken is neither.</summary>
    public static bool Judged(FightStat stat) => stat != FightStat.DamageTaken;

    public static string Name(FightStat stat) => stat switch
    {
        FightStat.Damage => "Damage",
        FightStat.ObjectiveDamage => "Objective damage",
        FightStat.DamageTaken => "Damage taken",
        _ => "Accuracy",
    };

    public static string Holds(FightStat stat) => stat switch
    {
        FightStat.Damage => "damage to enemy heroes",
        FightStat.ObjectiveDamage => "damage to guardians, walkers, the patron and the mid boss",
        FightStat.DamageTaken => "damage taken from enemy heroes; shown, not judged",
        _ => "shots that hit, of all shots fired",
    };

    /// <summary>"1,240/min" or "47%".</summary>
    public static string FormatRate(FightStat stat, double rate) => stat == FightStat.Accuracy
        ? $"{rate * 100:0}%"
        : $"{Math.Round(rate):N0}/min";

    private static (double Value, double Base)? Of(FightStats f, FightStat stat, double minutes) => stat switch
    {
        FightStat.Damage => (f.PlayerDamage, minutes),
        FightStat.ObjectiveDamage => (f.ObjectiveDamage, minutes),
        FightStat.DamageTaken => (f.DamageTaken, minutes),
        _ => f.Shots > 0 ? (f.ShotsHit, f.Shots) : null,
    };

    /// <summary>
    /// The rank's rates from a sample of its matches: every player on <paramref name="heroId"/> with fight numbers in a game
    /// of at least <see cref="SoulSourceStats.MinDuration"/>, pooled. Null without any.
    /// </summary>
    public static FightRates? Rates(int heroId, IReadOnlyList<MatchMetadata> sample)
    {
        var values = All.ToDictionary(s => s, _ => 0.0);
        var bases = All.ToDictionary(s => s, _ => 0.0);
        int players = 0;
        foreach (var m in sample)
        {
            if (m.Duration < SoulSourceStats.MinDuration) continue;
            foreach (var p in m.Players)
            {
                if (p.HeroId != heroId || p.Fight is not { } f) continue;
                players++;
                foreach (var stat in All)
                    if (Of(f, stat, m.Duration.TotalMinutes) is { } x) { values[stat] += x.Value; bases[stat] += x.Base; }
            }
        }
        if (players == 0) return null;
        return new FightRates(heroId, All.Where(s => bases[s] > 0).ToDictionary(s => s, s => values[s] / bases[s]), players);
    }

    /// <summary>One game's fight numbers against the rank; empty without numbers, without rates, or for a remake.</summary>
    public static IReadOnlyList<FightResult> Of(FightStats? fight, TimeSpan duration, FightRates? rates)
    {
        if (fight is null || rates is null || duration < SoulSourceStats.MinDuration) return Array.Empty<FightResult>();
        var results = new List<FightResult>();
        foreach (var stat in All)
            if (rates.Rates.TryGetValue(stat, out var rate) && Of(fight, stat, duration.TotalMinutes) is { } x)
                results.Add(new FightResult(stat, x.Value, x.Base, rate * x.Base));
        return results;
    }

    /// <summary>Each number pooled over <paramref name="games"/>, in <see cref="All"/>'s order.</summary>
    public static IReadOnlyList<FightTotal> Total(IEnumerable<IReadOnlyList<FightResult>> games)
        => games.SelectMany(g => g)
            .GroupBy(r => r.Stat)
            .OrderBy(g => Array.IndexOf(All, g.Key))
            .Select(g => new FightTotal(g.Key, g.Count(), g.Sum(r => r.Value), g.Sum(r => r.Base), g.Sum(r => r.Expected)))
            .ToList();

    /// <summary>
    /// The judged number furthest behind the rank, among those with enough games and more than <see cref="Level"/> behind;
    /// null when none is.
    /// </summary>
    public static FightTotal? Weakest(IReadOnlyList<FightTotal> totals)
        => totals.Where(t => Judged(t.Stat) && t.Games >= MinGamesForWeakest && t.Delta < -Level).OrderBy(t => t.Delta).FirstOrDefault();
}
