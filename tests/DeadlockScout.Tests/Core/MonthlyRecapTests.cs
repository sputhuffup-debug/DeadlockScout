using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Tests.Core;

/// <summary>A made-up November in UTC.</summary>
public class MonthlyRecapTests
{
    private static readonly DateTimeOffset Nov = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private static (MatchHistoryEntry, GameScoreResult?) Game(int day, bool won, int? score, int? badge = null, int laning = 50)
    {
        var entry = new MatchHistoryEntry(day, 13, Nov.AddDays(day - 1).AddHours(20), TimeSpan.FromMinutes(30), Teams.Amber, 5, 3, 7, 20_000,
            won ? 1 : 2, badge, null);
        var result = score is { } s ? new GameScoreResult(s, new[] { new ScorePart("Laning", laning, 0.5, ""), new ScorePart("Damage", 50, 0.5, "") }) : null;
        return (entry, result);
    }

    [Fact]
    public void The_month_on_one_card()
    {
        var games = new[]
        {
            Game(2, false, 40, badge: 73, laning: 40), Game(5, true, 45, laning: 42), Game(9, false, 50, badge: 74),
            Game(15, true, null),                                                      // no gate: counts, not scored
            Game(20, true, 60, laning: 60), Game(24, true, 70, badge: 75, laning: 64), Game(28, true, 82, laning: 70),
            Game(31, true, 90),                                                         // Dec 1: not November
        };
        var recap = MonthlyRecaps.Build(games, Nov, TimeZoneInfo.Utc)!;
        Assert.Equal(7, recap.Games);
        Assert.Equal((5, 2), (recap.Wins, recap.Losses));
        Assert.Equal((73, 75), (recap.BadgeStart, recap.BadgeEnd));
        Assert.Equal(2, recap.RankChange);
        Assert.Equal(57.8, recap.AverageScore!.Value, 1);
        Assert.Equal((60 + 70 + 82) / 3.0 - (40 + 45 + 50) / 3.0, recap.ScoreTrend!.Value, 6);
        Assert.Equal("Laning", recap.Improved!.Name);  // 44 to 64.7; Damage stayed at 50
        Assert.Equal((28L, 82), (recap.Best!.MatchId, recap.Best.Score));
    }

    [Fact]
    public void Too_few_games_make_no_recap_and_it_shows_in_the_first_week()
    {
        Assert.Null(MonthlyRecaps.Build(new[] { Game(3, true, 60), Game(4, false, 50) }, Nov, TimeZoneInfo.Utc));
        Assert.Equal(Nov, MonthlyRecaps.LastMonthStart(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
        Assert.Equal(new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero),
            MonthlyRecaps.LastMonthStart(new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
        Assert.True(MonthlyRecaps.Showing(new DateTimeOffset(2026, 12, 7, 23, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
        Assert.False(MonthlyRecaps.Showing(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
    }
}
