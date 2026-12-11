using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.Benchmarks;

/// <summary>A rank's average troopers killed and denies by 10:00 on one hero, from a sample of its matches (1.1).</summary>
public sealed record LaneRates(int HeroId, double TrooperKills, double Denies, int Players);

/// <summary>Your troopers killed and denies by 10:00 against a rank's on the same hero, in one game or averaged over many.</summary>
public sealed record LaneAt10Result(double TrooperKills, double Denies, double RankTrooperKills, double RankDenies, int Games)
{
    public double? TrooperDelta => RankTrooperKills > 0 ? TrooperKills / RankTrooperKills - 1 : null;
    public double? DenyDelta => RankDenies > 0 ? Denies / RankDenies - 1 : null;
}

/// <summary>
/// Troopers killed and denies by 10:00 against a rank, from the same match sample as the soul sources. Troopers killed is
/// the match record's <c>creep_kills</c>, which counts fewer than its end-of-match <c>last_hits</c>; the two are never mixed.
/// Pure, so it is unit tested.
/// </summary>
public static class LaneAt10
{
    /// <summary>The rank's averages: every player on <paramref name="heroId"/> with counts at 10:00. Null without any.</summary>
    public static LaneRates? Rates(int heroId, IReadOnlyList<MatchMetadata> sample)
    {
        var counts = sample.SelectMany(m => m.Players).Where(p => p.HeroId == heroId && p.At10 is not null).Select(p => p.At10!).ToList();
        return counts.Count == 0 ? null
            : new LaneRates(heroId, counts.Average(c => c.TrooperKills), counts.Average(c => c.Denies), counts.Count);
    }

    /// <summary>One game against the rank; null without its counts or without rates.</summary>
    public static LaneAt10Result? Of(LaneCounts? mine, LaneRates? rates)
        => mine is null || rates is null ? null : new(mine.TrooperKills, mine.Denies, rates.TrooperKills, rates.Denies, 1);

    /// <summary>Games averaged (each against its own hero's rank); null without any.</summary>
    public static LaneAt10Result? Average(IEnumerable<LaneAt10Result> games)
    {
        var list = games.ToList();
        return list.Count == 0 ? null : new(list.Average(g => g.TrooperKills), list.Average(g => g.Denies),
            list.Average(g => g.RankTrooperKills), list.Average(g => g.RankDenies), list.Count);
    }
}
