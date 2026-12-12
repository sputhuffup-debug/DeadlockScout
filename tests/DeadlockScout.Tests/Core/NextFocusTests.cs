using DeadlockScout.Core.Benchmarks;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;
using DeadlockScout.Core.Settings;

namespace DeadlockScout.Tests.Core;

/// <summary>Made-up games and rank figures.</summary>
public class NextFocusTests
{
    private static FocusGame G(double? souls10 = null, double? gate10 = null, int? laningDeaths = null, int? deaths = null, int? big = null,
                               double? dpm = null, double? gateDpm = null, int? kills = null, double? gateKills = null)
        => new(souls10, gate10, laningDeaths, deaths, big, dpm, gateDpm, kills, gateKills);

    private static List<FocusGame> Many(int n, Func<int, FocusGame> make) => Enumerable.Range(0, n).Select(make).ToList();

    [Fact]
    public void The_area_furthest_past_its_threshold_is_picked()
    {
        // Laning pace 8% behind (1.6× its 5% threshold), 1.2 laning deaths a game (1.2×), damage 25% behind (2.5×).
        var games = Many(10, i => G(souls10: 4600, gate10: 5000, laningDeaths: i < 2 ? 2 : 1, dpm: 900, gateDpm: 1200));
        var focus = NextFocusPicker.Pick(games, "Oracle")!;
        Assert.Equal(FocusArea.Damage, focus.Area);
        Assert.Equal(1200, focus.Target);
        Assert.Equal("1,200 damage a minute to heroes", focus.Goal);
        Assert.Equal("Focus: 1,200 damage a minute to heroes", focus.Line);
        Assert.Contains("against Oracle over 10 games", focus.Why);

        // Without the damage figures, the pace is furthest past its line.
        var pace = NextFocusPicker.Pick(Many(10, i => G(souls10: 4600, gate10: 5000, laningDeaths: i < 2 ? 2 : 1)), "Oracle")!;
        Assert.Equal(FocusArea.LaningPace, pace.Area);
        Assert.Equal(500, pace.Target); // 5,000 souls by 10:00 is 500 a minute
    }

    [Fact]
    public void Each_area_has_its_own_line_and_target()
    {
        var deaths = NextFocusPicker.Pick(Many(8, i => G(laningDeaths: i % 2 == 0 ? 3 : 2)), "Oracle")!;
        Assert.Equal((FocusArea.LaningDeaths, 1, "one laning death at most"), (deaths.Area, deaths.Target, deaths.Goal));
        Assert.Equal("no deaths before 10:00", NextFocusPicker.Pick(Many(8, _ => G(laningDeaths: 1)), "Oracle")!.Goal);

        var stash = NextFocusPicker.Pick(Many(8, _ => G(deaths: 4, big: 2)), "Oracle")!;
        Assert.Equal(FocusArea.Unspent, stash.Area);
        Assert.Contains("16 of your 32 deaths", stash.Why);

        var troopers = NextFocusPicker.Pick(Many(8, _ => G(kills: 30, gateKills: 40)), "Oracle")!;
        Assert.Equal((FocusArea.TrooperKills, 40, "40 trooper kills by 10:00"), (troopers.Area, troopers.Target, troopers.Goal));
    }

    [Fact]
    public void Nothing_is_picked_without_enough_games_or_when_nothing_is_past_its_line()
    {
        Assert.Null(NextFocusPicker.Pick(Many(NextFocusPicker.MinGames - 1, _ => G(laningDeaths: 3)), "Oracle"));
        Assert.Null(NextFocusPicker.Pick(Many(10, _ => G(souls10: 4900, gate10: 5000, laningDeaths: 0, deaths: 4, big: 0, dpm: 1150, gateDpm: 1200)), "Oracle"));
        Assert.Null(NextFocusPicker.Pick(Array.Empty<FocusGame>(), ""));
    }

    [Fact]
    public void A_game_is_judged_against_the_focus()
    {
        var focus = new NextFocus(FocusArea.LaningDeaths, 1, "one laning death at most", "", 20);
        var thirty = TimeSpan.FromMinutes(30);
        Assert.Equal(new FocusResult(true, "1 death before 10:00"), NextFocusPicker.Judge(focus, G(laningDeaths: 1), thirty));
        Assert.False(NextFocusPicker.Judge(focus, G(laningDeaths: 2), thirty).Hit);
        Assert.Null(NextFocusPicker.Judge(focus, G(laningDeaths: 0), TimeSpan.FromMinutes(8)).Hit); // a remake
        Assert.Null(NextFocusPicker.Judge(focus, G(), thirty).Hit);
        Assert.Equal("Focus hit: 1 death before 10:00 (one laning death at most)",
            NextFocusPicker.ResultLine(focus, NextFocusPicker.Judge(focus, G(laningDeaths: 1), thirty)));

        Assert.True(NextFocusPicker.Judge(new NextFocus(FocusArea.LaningPace, 500, "", "", 20), G(souls10: 5100), thirty).Hit);
        Assert.False(NextFocusPicker.Judge(new NextFocus(FocusArea.Unspent, 0, "", "", 20), G(big: 1), thirty).Hit);
        Assert.True(NextFocusPicker.Judge(new NextFocus(FocusArea.Damage, 1200, "", "", 20), G(dpm: 1250), thirty).Hit);
        Assert.False(NextFocusPicker.Judge(new NextFocus(FocusArea.TrooperKills, 40, "", "", 20), G(kills: 38), thirty).Hit);
    }

    [Fact]
    public void A_games_figures_come_from_its_detail_and_the_gate()
    {
        var souls = Enumerable.Range(0, 31).Select(m => new NetWorthPoint(TimeSpan.FromMinutes(m), m * 500)).ToList();
        var deaths = new[] { new DeathRecord(TimeSpan.FromMinutes(6), TimeSpan.FromSeconds(15)), new DeathRecord(TimeSpan.FromMinutes(20), TimeSpan.FromSeconds(30)) };
        var detail = new MatchDetail(1, 150, 9, 25, Array.Empty<long>(), 2, 6, 74, Array.Empty<HistoryPlayer>(), Array.Empty<HistoryPlayer>(), souls,
            Array.Empty<MatchItem>(), DeathTimes: deaths, Fight: new FightStats(30_000, 9_000, 33_000, 900, 1100), At10: new LaneCounts(38, 5));
        var gate = new PaceCurve(13, new RankBracket(80, 89), "p", Enumerable.Range(0, 31).Select(m => new PacePoint(m, null, null, null, m * 520)).ToList(), 40, "analytics");
        var fight = new FightRates(13, new Dictionary<FightStat, double> { [FightStat.Damage] = 1100 }, 40);
        var g = NextFocusPicker.Of(detail, TimeSpan.FromMinutes(30), _ => 0, gate, fight, new LaneRates(13, 41, 5, 40));
        Assert.Equal(5000, g.SoulsAt10!.Value, 6);
        Assert.Equal(5200, g.GateSoulsAt10!.Value, 6);
        Assert.Equal(1, g.LaningDeaths);
        Assert.Equal((2, 2), (g.Deaths, g.BigStashDeaths)); // nothing bought: all souls unspent, 3k at 6:00 and 10k at 20:00
        Assert.Equal(1000, g.DamagePerMinute!.Value, 6);
        Assert.Equal(1100, g.GateDamagePerMinute!.Value, 6);
        Assert.Equal((38, 41.0), (g.TrooperKills, g.GateTrooperKills));
        // Without a detail, every figure of the game is unknown.
        Assert.Equal(G(), NextFocusPicker.Of(null, TimeSpan.FromMinutes(30), _ => 0));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);

    /// <summary>Twenty games, newest first, an hour apart; <paramref name="deaths"/> gives each one's laning deaths.</summary>
    private static List<(FocusGame, TimeSpan, DateTimeOffset)> Played(Func<int, int> deaths)
        => Enumerable.Range(0, 20).Select(i => (G(laningDeaths: deaths(i)), TimeSpan.FromMinutes(30), Now.AddHours(-1 - i))).ToList();

    [Fact]
    public void A_new_focus_is_kept_with_when_and_where_it_started()
    {
        var d = FocusKeeper.Decide(new FocusSettings(), Played(_ => 2), "Oracle", Now);
        Assert.Equal(FocusArea.LaningDeaths, d.Focus!.Area);
        Assert.Equal(("LaningDeaths", (DateTimeOffset?)Now, (double?)2.0), (d.Settings.Area, d.Settings.Since, d.Settings.Before));
        Assert.Equal("No game since you set it yet.", d.Progress!.Text);
        Assert.Null(d.Finished);
    }

    [Fact]
    public void The_focus_stays_until_four_of_the_last_five_hit_it_then_the_next_is_picked()
    {
        var since = Now.AddHours(-5.5); // the five newest games came after it
        var stored = new FocusSettings { Area = "LaningDeaths", Target = 1, Goal = "one laning death at most", Since = since, Before = 2.0 };
        // Three of five hit (at most one laning death): kept, with its progress.
        var kept = FocusKeeper.Decide(stored, Played(i => i < 5 ? (i < 3 ? 1 : 2) : 2), "Oracle", Now);
        Assert.Equal(FocusArea.LaningDeaths, kept.Focus!.Area);
        Assert.False(kept.Progress!.Done);
        Assert.Equal("Laning deaths a game: 2.0 → 1.4 over 5 games · hit 3 of 5", kept.Progress.Text);
        Assert.Equal(since, kept.Settings.Since);

        // Four of five: done, skipped from now on, and with nothing else past its line there is no new focus.
        var done = FocusKeeper.Decide(stored, Played(i => i < 5 ? (i < 4 ? 1 : 2) : 2), "Oracle", Now);
        Assert.StartsWith("Done: one laning death at most.", done.Finished);
        Assert.True(done.Settings.Done.ContainsKey("LaningDeaths"));
        Assert.Null(done.Settings.Area);

        // Two weeks on, the area can come back.
        var later = FocusKeeper.Decide(done.Settings, Played(_ => 2), "Oracle", Now.AddDays(FocusSettings.DoneDays + 1));
        Assert.Equal(FocusArea.LaningDeaths, later.Focus!.Area);
    }
}
