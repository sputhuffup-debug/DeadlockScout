using System.Text.Json;
using DeadlockScout.Api.Dto;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;

namespace DeadlockScout.Tests.Core;

/// <summary>Made-up numbers in the bulk call's shapes (checked on a real match Dec 11, 2026: samples at 3:00, 6:00, 9:00, 12:00...).</summary>
public class LaneAt10Tests
{
    [Fact]
    public void Ten_minutes_is_read_between_the_samples_either_side_of_it()
    {
        using var flat = JsonDocument.Parse("""
            {"stats_time_stamp_s": [180, 360, 540, 720, 900], "stats_creep_kills": [5, 13, 25, 35, 40], "stats_denies": [1, 5, 8, 11, 11]}
            """);
        // 9:00 → 12:00 is 25 → 35, so 10:00 is a third of the way: 28.3; denies 8 → 11: 9.
        Assert.Equal(new LaneCounts(28, 9), MetadataParser.ParseAt10(flat.RootElement));
        using var exact = JsonDocument.Parse("""{"stats": {"time_stamp_s": [300, 600], "creep_kills": [10, 30], "denies": [1, 4]}}""");
        Assert.Equal(new LaneCounts(30, 4), MetadataParser.ParseAt10(exact.RootElement));
        using var rows = JsonDocument.Parse("""
            {"stats": [{"time_stamp_s": 720, "creep_kills": 35, "denies": 11}, {"time_stamp_s": 540, "creep_kills": 25, "denies": 8}]}
            """);
        Assert.Equal(new LaneCounts(28, 9), MetadataParser.ParseAt10(rows.RootElement)); // out of order: sorted by time
        // A match over before 10:00, or no series at all: nothing rather than a guess.
        using var short_ = JsonDocument.Parse("""{"stats_time_stamp_s": [180, 360, 500], "stats_creep_kills": [5, 13, 20], "stats_denies": [1, 2, 3]}""");
        Assert.Null(MetadataParser.ParseAt10(short_.RootElement));
        using var none = JsonDocument.Parse("""{"stats_time_stamp_s": [180, 720], "stats_net_worth": [1000, 5000]}""");
        Assert.Null(MetadataParser.ParseAt10(none.RootElement));
        Assert.Contains("stats.creep_kills", MetadataParser.Columns);
    }

    private static MatchPlayer P(int hero, LaneCounts? c) => new(1, hero, 2, 0, 0, 0, 20_000, null, null, Array.Empty<NetWorthPoint>(), At10: c);

    [Fact]
    public void A_ranks_average_and_your_games_against_it()
    {
        var sample = new[]
        {
            new MatchMetadata(1, DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(30), 2, 70, 70, new[] { P(13, new(40, 6)), P(7, new(90, 20)), P(13, null) }),
            new MatchMetadata(2, DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(30), 2, 70, 70, new[] { P(13, new(30, 4)) }),
        };
        var rates = LaneAt10.Rates(13, sample)!;
        Assert.Equal((35.0, 5.0, 2), (rates.TrooperKills, rates.Denies, rates.Players));
        Assert.Null(LaneAt10.Rates(99, sample));

        var game = LaneAt10.Of(new LaneCounts(28, 6), rates)!;
        Assert.Equal(-0.2, game.TrooperDelta!.Value, 6);
        Assert.Equal(0.2, game.DenyDelta!.Value, 6);
        Assert.Null(LaneAt10.Of(null, rates));
        var avg = LaneAt10.Average(new[] { game, LaneAt10.Of(new LaneCounts(42, 4), rates)! })!;
        Assert.Equal((35.0, 5.0, 2), (avg.TrooperKills, avg.Denies, avg.Games));
        Assert.Null(LaneAt10.Average(Array.Empty<LaneAt10Result>()));
    }

    [Fact]
    public void The_trooper_goal_is_hit_missed_or_unknown()
    {
        var t = new TargetSettings { MinTrooperKills = 30 };
        Assert.True(t.Any);
        TargetCheck Check(LaneCounts? c, int minutes = 30) =>
            Targets.Check(t, Array.Empty<NetWorthPoint>(), TimeSpan.FromMinutes(minutes), null, Array.Empty<PhaseResult>(), c).Single();
        Assert.Equal(new TargetCheck(TargetKind.LaningTroopers, true, "32 by 10:00"), Check(new(32, 3)));
        Assert.False(Check(new(29, 3)).Hit);
        Assert.Null(Check(null).Hit);                 // no counts (a detail from before 1.1)
        Assert.Null(Check(new(32, 3), minutes: 8).Hit); // a remake
        Assert.Equal("At least 30 trooper kills by 10:00", Targets.Describe(TargetKind.LaningTroopers, t));
        Assert.False(new TargetSettings().Any);
    }
}
