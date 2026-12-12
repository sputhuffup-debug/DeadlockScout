using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.History;

/// <summary>An area of the score that rose over the month: its average part score in the month's first half and in its second.</summary>
public sealed record RecapArea(string Name, double Before, double After)
{
    public double Gain => After - Before;
}

/// <summary>The month's best game by score.</summary>
public sealed record RecapGame(long MatchId, int HeroId, DateTimeOffset Start, bool Won, int Score);

/// <summary>
/// Last month on one card (2.0): games and record, the rank from its first ranked game to its last, the average score
/// and how it moved from the first half of the month to the second, the area that rose the most, and the best game.
/// </summary>
public sealed record MonthlyRecap(
    DateTimeOffset MonthStart,
    int Games,
    int Wins,
    int Losses,
    int? BadgeStart,
    int? BadgeEnd,
    double? AverageScore,
    double? ScoreTrend,
    RecapArea? Improved,
    RecapGame? Best)
{
    /// <summary>Subranks gained (or lost) over the month; null without two ranked games.</summary>
    public int? RankChange => BadgeStart is { } a && BadgeEnd is { } b ? HistoryMath.BadgeIndex(b) - HistoryMath.BadgeIndex(a) : null;
}

/// <summary>Builds <see cref="MonthlyRecap"/> from the month's games and their scores. Derived when shown, never stored. Pure.</summary>
public static class MonthlyRecaps
{
    /// <summary>The recap shows on Home in the first week of a month.</summary>
    public const int ShowDays = 7;
    /// <summary>Fewer games than this make no recap.</summary>
    public const int MinGames = 3;
    /// <summary>An area must rise by at least this many points to be named; each half needs this many games with it.</summary>
    public const double MinGain = 3;
    public const int MinAreaGames = 2;

    /// <summary>Whether the recap is shown at <paramref name="now"/>: the first <see cref="ShowDays"/> days of a month, local time.</summary>
    public static bool Showing(DateTimeOffset now, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(now, zone).Day <= ShowDays;

    /// <summary>The start of the month before the one <paramref name="now"/> falls in, local midnight.</summary>
    public static DateTimeOffset LastMonthStart(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var first = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
        return new DateTimeOffset(first, zone.GetUtcOffset(first));
    }

    /// <summary>The start of the month after <paramref name="monthStart"/>, local midnight.</summary>
    public static DateTimeOffset NextMonthStart(DateTimeOffset monthStart, TimeZoneInfo zone)
    {
        var next = monthStart.DateTime.AddMonths(1);
        return new DateTimeOffset(next, zone.GetUtcOffset(next));
    }

    /// <summary>
    /// The recap of the month starting at <paramref name="monthStart"/> from <paramref name="games"/> (any order; games
    /// outside the month are left out) with each game's score, or null under <see cref="MinGames"/> games.
    /// </summary>
    public static MonthlyRecap? Build(IEnumerable<(MatchHistoryEntry Entry, GameScoreResult? Score)> games, DateTimeOffset monthStart, TimeZoneInfo zone)
    {
        var end = NextMonthStart(monthStart, zone);
        var month = games.Where(g => g.Entry.StartTime >= monthStart && g.Entry.StartTime < end).OrderBy(g => g.Entry.StartTime).ToList();
        if (month.Count < MinGames) return null;

        var ranked = month.Where(g => g.Entry.RankedBadge is > 0).ToList();
        int? badgeStart = ranked.Count > 1 ? ranked[0].Entry.RankedBadge : null;
        int? badgeEnd = ranked.Count > 0 ? ranked[^1].Entry.RankedBadge : null;

        var scored = month.Where(g => g.Score is not null).ToList();
        double? average = scored.Count > 0 ? scored.Average(g => g.Score!.Score) : null;
        int half = scored.Count / 2;
        var first = scored.Take(half).ToList();
        var second = scored.Skip(scored.Count - half).ToList(); // an odd middle game counts in neither half
        double? trend = half >= 2 ? second.Average(g => g.Score!.Score) - first.Average(g => g.Score!.Score) : null;

        RecapArea? improved = null;
        if (half >= MinAreaGames)
            foreach (var (name, _) in GameScore.Weights)
            {
                var before = first.SelectMany(g => g.Score!.Parts).Where(p => p.Name == name).Select(p => (double)p.Score).ToList();
                var after = second.SelectMany(g => g.Score!.Parts).Where(p => p.Name == name).Select(p => (double)p.Score).ToList();
                if (before.Count < MinAreaGames || after.Count < MinAreaGames) continue;
                var area = new RecapArea(name, before.Average(), after.Average());
                if (area.Gain >= MinGain && (improved is null || area.Gain > improved.Gain)) improved = area;
            }

        var best = scored.OrderByDescending(g => g.Score!.Score).ThenByDescending(g => g.Entry.IsWin).ThenByDescending(g => g.Entry.StartTime)
            .Select(g => new RecapGame(g.Entry.MatchId, g.Entry.HeroId, g.Entry.StartTime, g.Entry.IsWin, g.Score!.Score)).FirstOrDefault();

        return new MonthlyRecap(monthStart, month.Count, month.Count(g => g.Entry.IsWin), month.Count(g => g.Entry.IsLoss),
            badgeStart, badgeEnd, average, trend, improved, best);
    }
}
