using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.Builds;

/// <summary>
/// Your ability order in one game against your rank's (1.1): the ability you maxed first, and the one whose players win
/// most when they max it first. <see cref="Yours"/> is null when the rank's table has too few games for your choice.
/// </summary>
public sealed record AbilityOrderVerdict(long MaxedFirst, long BestFirst, MaxFirstRecord Best, MaxFirstRecord? Yours)
{
    /// <summary>The win-rate gap in points; against 50% when your choice has too few games to compare.</summary>
    public double Gap => Best.WinRate - (Yours?.WinRate ?? 0.5);
}

/// <summary>How the rank's players do when they max one ability first: games and wins over every complete order that does.</summary>
public sealed record MaxFirstRecord(long AbilityId, int Matches, int Wins)
{
    public double WinRate => Matches == 0 ? 0 : (double)Wins / Matches;
}

/// <summary>
/// Sets the order you took your ability points in against the rank's ability-order table, by the ability maxed first:
/// a whole order rarely repeats, but which ability gets its fourth point first decides most of it. Speaks only when the
/// best-winning choice beats yours by <see cref="MinGap"/> or more. Pure, so it is unit tested.
/// </summary>
public static class AbilityOrderCheck
{
    /// <summary>Win-rate points the rank's best choice must beat yours by before the game says so.</summary>
    public const double MinGap = 0.03;
    /// <summary>Games a max-first choice needs in the rank's table to be compared.</summary>
    public const int MinMatches = 100;

    /// <summary>The ability given its fourth point first, or null when none was maxed (a short game).</summary>
    public static long? MaxedFirst(IEnumerable<long> abilityPoints)
    {
        var points = new Dictionary<long, int>();
        foreach (var id in abilityPoints)
            if ((points[id] = points.GetValueOrDefault(id) + 1) == BuildHints.MaxRank) return id;
        return null;
    }

    /// <summary>The rank's games and wins per max-first ability, most played first; orders that max nothing are left out.</summary>
    public static IReadOnlyList<MaxFirstRecord> ByMaxedFirst(IEnumerable<AbilityOrderStat> orders)
        => orders.Select(o => (First: MaxedFirst(o.Abilities), o.Matches, o.Wins))
            .Where(o => o.First is not null)
            .GroupBy(o => o.First!.Value)
            .Select(g => new MaxFirstRecord(g.Key, g.Sum(o => o.Matches), g.Sum(o => o.Wins)))
            .OrderByDescending(r => r.Matches)
            .ToList();

    /// <summary>
    /// Your game against the rank: null when you maxed nothing, the table is too thin, you already took the best-winning
    /// choice, or it beats yours by less than <see cref="MinGap"/>.
    /// </summary>
    public static AbilityOrderVerdict? Check(IEnumerable<long> abilityPoints, IEnumerable<AbilityOrderStat> orders)
    {
        if (MaxedFirst(abilityPoints) is not { } mine) return null;
        var records = ByMaxedFirst(orders).Where(r => r.Matches >= MinMatches).ToList();
        var best = records.OrderByDescending(r => r.WinRate).FirstOrDefault();
        if (best is null || best.AbilityId == mine) return null;
        var verdict = new AbilityOrderVerdict(mine, best.AbilityId, best, records.FirstOrDefault(r => r.AbilityId == mine));
        return verdict.Gap >= MinGap ? verdict : null;
    }
}
