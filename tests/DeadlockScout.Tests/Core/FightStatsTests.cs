using System.Text.Json;
using DeadlockScout.Api.Dto;
using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Tests.Core;

/// <summary>Synthetic matches and made-up numbers; the JSON shape is the bulk call's, trimmed (checked on a real match Dec 11, 2026).</summary>
public class FightStatsTests
{
    private static readonly FightStats Game = new(PlayerDamage: 30_000, ObjectiveDamage: 12_000, DamageTaken: 33_000, ShotsHit: 900, ShotsMissed: 1100);

    private static MatchPlayer P(int hero, FightStats? f, uint id = 1) => new(id, hero, 2, 0, 0, 0, 20_000, null, null, Array.Empty<NetWorthPoint>(), Fight: f);
    private static MatchMetadata M(int minutes, params MatchPlayer[] players) => new(1, DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(minutes), 2, 70, 70, players);

    [Fact]
    public void A_ranks_rates_pool_its_players_on_the_hero_and_a_game_is_set_against_them()
    {
        var sample = new[]
        {
            M(20, P(13, Game), P(7, Game with { PlayerDamage = 90_000 })),            // another hero: left out
            M(30, P(13, Game with { PlayerDamage = 45_000, ShotsHit = 1500, ShotsMissed = 1500 })),
            M(4, P(13, Game)),                                                       // a remake: left out
            M(25, P(13, null)),                                                      // no fight columns: left out
        };
        var rates = FightStatsMath.Rates(13, sample)!;
        Assert.Equal(2, rates.Players);
        Assert.Equal(75_000 / 50.0, rates.Rates[FightStat.Damage], 6);              // pooled over minutes
        Assert.Equal(2400 / 5000.0, rates.Rates[FightStat.Accuracy], 6);           // pooled over shots
        Assert.Null(FightStatsMath.Rates(99, sample));

        var game = FightStatsMath.Of(Game, TimeSpan.FromMinutes(25), rates);
        Assert.Equal(FightStatsMath.All, game.Select(r => r.Stat));
        var damage = game.Single(r => r.Stat == FightStat.Damage);
        Assert.Equal(1200, damage.Rate, 6);
        Assert.Equal(1500, damage.ExpectedRate, 6);
        Assert.Equal(-0.2, damage.Delta!.Value, 6);
        var accuracy = game.Single(r => r.Stat == FightStat.Accuracy);
        Assert.Equal(0.45, accuracy.Rate, 6);
        Assert.Equal(0.48, accuracy.ExpectedRate, 6);
        Assert.Empty(FightStatsMath.Of(null, TimeSpan.FromMinutes(25), rates));
        Assert.Empty(FightStatsMath.Of(Game, TimeSpan.FromMinutes(3), rates));
        // No shots fired: no accuracy, the rest still set against the rank.
        Assert.DoesNotContain(FightStatsMath.Of(Game with { ShotsHit = 0, ShotsMissed = 0 }, TimeSpan.FromMinutes(25), rates), r => r.Stat == FightStat.Accuracy);
    }

    [Fact]
    public void The_weakest_is_the_judged_number_furthest_behind_with_enough_games_and_damage_taken_is_never_it()
    {
        FightResult R(FightStat s, double value, double expected) => new(s, value, 30, expected);
        var games = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<FightResult>)new[]
        {
            R(FightStat.Damage, 27_000, 30_000),          // -10%
            R(FightStat.ObjectiveDamage, 7_500, 10_000),  // -25%: the weakest
            R(FightStat.DamageTaken, 10_000, 40_000),     // -75%, but never judged
        }).ToList();
        var totals = FightStatsMath.Total(games);
        Assert.Equal(new[] { FightStat.Damage, FightStat.ObjectiveDamage, FightStat.DamageTaken }, totals.Select(t => t.Stat));
        Assert.Equal(FightStat.ObjectiveDamage, FightStatsMath.Weakest(totals)!.Stat);
        Assert.Null(FightStatsMath.Weakest(FightStatsMath.Total(games.Take(2))));   // two games are not enough
        var level = new[] { (IReadOnlyList<FightResult>)new[] { R(FightStat.Damage, 29_000, 30_000) } };
        Assert.Null(FightStatsMath.Weakest(FightStatsMath.Total(Enumerable.Repeat(level[0], 3))));   // -3% is level
        Assert.Equal("1,240/min", FightStatsMath.FormatRate(FightStat.Damage, 1240.4));
        Assert.Equal("47%", FightStatsMath.FormatRate(FightStat.Accuracy, 0.471));
    }

    [Fact]
    public void The_parser_reads_the_fight_columns_and_the_detail_keeps_yours()
    {
        using var doc = JsonDocument.Parse("""
            [{"match_id": 123456789, "duration_s": 1760, "winning_team": "Team0", "players": [
              {"account_id": 1000001, "hero_id": 13, "team": "Team0", "net_worth": 38332,
               "stats_player_damage": [12199, 16478, 24652], "stats_boss_damage": [3808, 3808, 12886],
               "stats_player_damage_taken": [15812, 19005, 25934], "stats_shots_hit": [1116, 1442, 1841], "stats_shots_missed": [1007, 1243, 1517]},
              {"account_id": 1000002, "hero_id": 7, "team": "Team1", "net_worth": 30000}]}]
            """);
        var m = MetadataParser.ParseBulk(doc.RootElement).Single();
        Assert.Equal(new FightStats(24652, 12886, 25934, 1841, 1517), m.Players[0].Fight);
        Assert.Null(m.Players[1].Fight); // no fight columns: none rather than zeros
        Assert.Equal(new FightStats(24652, 12886, 25934, 1841, 1517), HistoryMath.Detail(m, 1000001)!.Fight);
        Assert.Contains("stats.player_damage", MetadataParser.Columns);
        Assert.Contains("stats.shots_missed", MetadataParser.Columns);
    }
}
