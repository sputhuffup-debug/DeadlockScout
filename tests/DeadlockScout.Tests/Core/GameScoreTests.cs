using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Tests.Core;

/// <summary>Made-up games against a made-up gate.</summary>
public class GameScoreTests
{
    private static PaceCurve Gate(int perMinute) => new(13, new RankBracket(80, 89), "p",
        Enumerable.Range(0, 41).Select(m => new PacePoint(m, null, null, null, m * perMinute)).ToList(), 40, "analytics");

    private static MatchDetail Detail(int perMinute, IReadOnlyList<DeathRecord>? deaths = null, FightStats? fight = null, LaneCounts? at10 = null)
        => new(1, 150, 9, 25, Array.Empty<long>(), 2, 6, 74, Array.Empty<HistoryPlayer>(), Array.Empty<HistoryPlayer>(),
            Enumerable.Range(0, 31).Select(m => new NetWorthPoint(TimeSpan.FromMinutes(m), m * perMinute)).ToList(),
            Array.Empty<MatchItem>(), DeathTimes: deaths, Fight: fight, At10: at10);

    private static readonly TimeSpan Thirty = TimeSpan.FromMinutes(30);

    [Fact]
    public void Level_with_the_gate_everywhere_is_fifty_and_ahead_or_behind_moves_it()
    {
        var level = GameScore.Of(Detail(600), Thirty, Gate(600), _ => 0)!;
        Assert.Equal(50, level.Score);
        Assert.Equal(new[] { "Laning", "Mid game", "Late game" }, level.Parts.Select(p => p.Name));
        Assert.Equal(1.0, level.Parts.Sum(p => p.Weight), 6); // the weights of the parts present are scaled to 1
        Assert.Equal("even", level.Word);

        Assert.Equal(75, GameScore.Of(Detail(660), Thirty, Gate(600), _ => 0)!.Score);   // 10% ahead
        Assert.Equal(25, GameScore.Of(Detail(540), Thirty, Gate(600), _ => 0)!.Score);   // 10% behind
        Assert.Equal(100, GameScore.Sub(0.4));                                            // held at 100
        Assert.Equal(0, GameScore.Sub(-0.4));
    }

    [Fact]
    public void Every_part_the_game_can_say_counts_with_its_weight()
    {
        var detail = Detail(600,
            deaths: new[] { new DeathRecord(TimeSpan.FromMinutes(20), TimeSpan.FromSeconds(30)) }, // 12k unspent: nothing bought
            fight: new FightStats(PlayerDamage: 36_000, ObjectiveDamage: 9_000, DamageTaken: 30_000, ShotsHit: 400, ShotsMissed: 600),
            at10: new LaneCounts(40, 5));
        var fight = new FightRates(13, new Dictionary<FightStat, double> { [FightStat.Damage] = 1000, [FightStat.ObjectiveDamage] = 300 }, 40);
        var score = GameScore.Of(detail, Thirty, Gate(600), _ => 0, fight, new LaneRates(13, 40, 5, 40), itemTimingGap: 60)!;
        Assert.Equal(GameScore.Weights.Select(w => w.Name), score.Parts.Select(p => p.Name));
        Assert.Equal(GameScore.Sub(0.2), score.Parts.Single(p => p.Name == "Damage").Score);          // 1,200/min against 1,000
        Assert.Equal(50, score.Parts.Single(p => p.Name == "Objective damage").Score);                 // 300 against 300
        Assert.Equal(GameScore.Sub(-0.1), score.Parts.Single(p => p.Name == "Spending").Score);        // one death with a big stash
        Assert.Equal(GameScore.Sub(-0.1), score.Parts.Single(p => p.Name == "Item timing").Score);     // a minute later
        Assert.Equal((int)Math.Round(score.Parts.Sum(p => p.Score * p.Weight)), score.Score);
    }

    [Fact]
    public void No_gate_no_detail_or_a_remake_gives_no_score()
    {
        Assert.Null(GameScore.Of(Detail(600), Thirty, null, _ => 0));
        Assert.Null(GameScore.Of(null, Thirty, Gate(600), _ => 0));
        Assert.Null(GameScore.Of(Detail(600), TimeSpan.FromMinutes(4), Gate(600), _ => 0));
    }

    [Fact]
    public void The_trend_sets_the_newer_half_against_the_older()
    {
        Assert.Null(GameScore.Trend(Array.Empty<int>()));
        Assert.Equal((60.0, (double?)null), GameScore.Trend(new[] { 60, 60, 60 }));
        var t = GameScore.Trend(new[] { 70, 60, 50, 40 })!.Value;
        Assert.Equal(55, t.Average, 6);
        Assert.Equal(20, t.Trend!.Value, 6);
    }
}
