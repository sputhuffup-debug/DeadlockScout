using System.Net;
using System.Text.Json;
using DeadlockScout.Api.Dto;
using DeadlockScout.Core.Caching;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Tests.Core;

public class MatchHistoryTests
{
    private const uint Me = 42;
    private static readonly DateTimeOffset Now = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

    // Newest first, like the API: match ids fall as games get older.
    private static MatchHistoryEntry Game(long id, int hero, bool won, int k, int d, int a, int? badge = null, int daysAgo = 0)
        => new(id, hero, Now.AddDays(-daysAgo).AddHours(-id % 10), TimeSpan.FromMinutes(30), Teams.Amber, k, d, a, 15000, 0, badge, null,
            WinningTeam: won ? Teams.Amber : Teams.Sapphire);

    [Fact]
    public void The_hero_overview_sums_up_one_heros_games_and_says_whether_its_pace_is_rising()
    {
        // Ten Haze games, newest first: the newest five at 18k souls in 30 minutes (600/min), the rest at 15k (500/min).
        var rows = Enumerable.Range(1, 10).Select(i => Game(i, 13, i % 3 != 0, 6, 3, 9) with { NetWorth = i <= 5 ? 18000 : 15000 })
            .Prepend(Game(99, 7, true, 1, 1, 1)).ToList();
        var o = HeroOverview.Of(13, rows)!;
        Assert.Equal((10, 7, 3), (o.Games, o.Wins, o.Losses));
        Assert.Equal(550, o.SoulsPerMinute, 6);
        Assert.Equal(5.0, o.Kda, 6);
        Assert.Equal(0.2, o.Trend!.Value, 6);                                    // 600 against 500
        Assert.Null(HeroOverview.Of(13, rows.Take(6))!.Trend);                    // too few games to split
        Assert.Null(HeroOverview.Of(1, rows));
    }

    [Fact]
    public void Comparing_two_games_finds_the_gap_and_the_minutes_it_opened()
    {
        static IReadOnlyList<NetWorthPoint> Line(params int[] perMinute)
            => perMinute.Select((v, i) => new NetWorthPoint(TimeSpan.FromMinutes(i + 1), v)).ToList();
        // Level for five minutes, then the other game pulls away from 5:00 to 8:00, and the gap holds to 10:00.
        var mine = Line(500, 1000, 1500, 2000, 2500, 3000, 3500, 4000, 4500, 5000);
        var best = Line(500, 1000, 1500, 2000, 2500, 3500, 4500, 5500, 6000, 6500, 7000, 7500);
        var c = GameComparison.Of(mine, best)!;
        Assert.Equal(TimeSpan.FromMinutes(10), c.Until);                         // the shorter game's end
        Assert.Equal(-1500, c.Gap);
        Assert.Equal((TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(8), -1500), (c.OpenedFrom, c.OpenedTo, c.OpenedBy));
        Assert.Equal(-1500, c.Widest);
        Assert.Null(GameComparison.Of(mine, Line(500)));

        HistoryGame G(long id, int hero, int worth, IReadOnlyList<NetWorthPoint>? souls)
            => new(Game(id, hero, true, 1, 1, 1) with { NetWorth = worth },
                   souls is null ? null : new MatchDetail(id, null, null, null, Array.Empty<long>(), 1, 6, 0, Array.Empty<HistoryPlayer>(), Array.Empty<HistoryPlayer>(), souls));
        var open = G(1, 13, 15000, mine);
        var games = new[] { open, G(2, 13, 18000, best), G(3, 13, 21000, null), G(4, 7, 30000, best) };
        Assert.Equal(2, GameComparison.Best(games, open)!.Entry.MatchId);       // no timeline and another hero don't count
    }

    [Fact]
    public void Summary_counts_results_averages_and_main_heroes()
    {
        var games = new[]
        {
            Game(5, 13, true, 10, 2, 8), Game(4, 13, false, 4, 6, 4), Game(3, 1, true, 8, 4, 12),
            Game(2, 13, true, 6, 0, 6), Game(1, 7, false, 2, 8, 0),
        };
        var s = HistoryMath.Summarize(games);
        Assert.Equal((5, 3, 2), (s.Games, s.Wins, s.Losses));
        Assert.Equal(0.6, s.WinRate, 6);
        Assert.Equal(6, s.AvgKills, 6);
        Assert.Equal(4, s.AvgDeaths, 6);
        Assert.Equal((6 + 6) / 4.0, s.Kda, 6);
        Assert.Equal(13, s.TopHeroes[0].HeroId);
        Assert.Equal((3, 2), (s.TopHeroes[0].Games, s.TopHeroes[0].Wins));
        Assert.Equal(new bool?[] { true, false, true, true, false }, s.LastResults);
    }

    [Fact]
    public void Kda_counts_a_deathless_game_as_one_death()
        => Assert.Equal(12, new HistoryGame(Game(1, 1, true, 6, 0, 6), null).Kda);

    [Fact]
    public void Rank_trend_runs_oldest_first_inside_the_window_and_counts_subranks_across_tiers()
    {
        var history = new[]
        {
            Game(9, 1, true, 0, 0, 0, badge: 71, daysAgo: 1),   // Emissary 1
            Game(8, 1, false, 0, 0, 0, badge: null, daysAgo: 2), // unranked mode: no point
            Game(7, 1, true, 0, 0, 0, badge: 66, daysAgo: 5),   // Ritualist 6
            Game(6, 1, true, 0, 0, 0, badge: 64, daysAgo: 10),  // Ritualist 4
            Game(5, 1, true, 0, 0, 0, badge: 51, daysAgo: 40),  // outside the window
        };
        var r = HistoryMath.Rank(history, Now - MatchHistoryService.RankWindow);
        Assert.Equal(new[] { 64, 66, 71 }, r.Points.Select(p => p.Badge));
        Assert.Equal(71, r.Current);
        Assert.Equal(71, r.Peak);
        Assert.Equal(3, r.NetChange); // Ritualist 4 → 5 → 6 → Emissary 1
    }

    private static MatchMetadata Meta(long id, params (uint Account, int Team, int Hero, int NetWorth)[] players)
        => new(id, Now, TimeSpan.FromMinutes(30), Teams.Amber, 70, 72,
            players.Select(p => new MatchPlayer(p.Account, p.Hero, p.Team, 1, 2, 3, p.NetWorth, null, null, Array.Empty<NetWorthPoint>(),
                LastHits: 180, Denies: 9, Level: 30,
                Items: p.Account == Me
                    ? new[] { new MatchItem(300, TimeSpan.FromMinutes(12), null), new MatchItem(100, TimeSpan.FromMinutes(2), null),
                              new MatchItem(200, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(20)) }
                    : null)).ToList());

    [Fact]
    public void Detail_is_from_your_side_with_held_items_in_buy_order()
    {
        var m = Meta(1, (Me, Teams.Amber, 13, 20000), (7, Teams.Amber, 1, 25000), (8, Teams.Amber, 2, 10000),
                        (9, Teams.Sapphire, 3, 30000), (10, Teams.Sapphire, 4, 5000));
        var d = HistoryMath.Detail(m, Me)!;
        Assert.Equal(new long[] { 100, 300 }, d.FinalItems); // 200 was sold
        Assert.Equal((2, 3), (d.TeamSoulsRank, d.TeamSize));
        Assert.Equal(71, d.AverageBadge);
        Assert.Equal(new[] { 1, 13, 2 }, d.Team.Select(p => p.HeroId));
        Assert.True(d.Team[1].IsMe);
        Assert.Equal(new[] { 3, 4 }, d.Enemies.Select(p => p.HeroId));
        Assert.Equal((180, 30), (d.LastHits!.Value, d.Level!.Value));
        Assert.Equal(new long[] { 100, 200, 300 }, d.Purchases!.Select(p => p.ItemId)); // the timeline keeps sold items
        Assert.Null(HistoryMath.Detail(m, 999));
    }

    [Fact]
    public void Souls_at_a_purchase_are_read_between_samples()
    {
        var souls = new[] { new NetWorthPoint(TimeSpan.Zero, 0), new NetWorthPoint(TimeSpan.FromMinutes(10), 6000), new NetWorthPoint(TimeSpan.FromMinutes(20), 14000) };
        Assert.Equal(3000, HistoryMath.SoulsAt(souls, TimeSpan.FromMinutes(5)));
        Assert.Equal(10000, HistoryMath.SoulsAt(souls, TimeSpan.FromMinutes(15)));
        Assert.Equal(14000, HistoryMath.SoulsAt(souls, TimeSpan.FromMinutes(40)));
        Assert.Null(HistoryMath.SoulsAt(Array.Empty<NetWorthPoint>(), TimeSpan.Zero));
    }

    private sealed class Api : ScoutingServiceTests.FakeApiBase
    {
        public List<MatchHistoryEntry> History = new();
        public Dictionary<long, MatchMetadata> Processed = new();
        public readonly List<long[]> Asked = new();
        public bool Fail;
        public override Task<IReadOnlyList<PlayerHeroStats>> HeroStatsAsync(IEnumerable<uint> accountIds, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> EnemyStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> MateStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<MatchHistoryEntry>> MatchHistoryAsync(uint accountId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<MatchHistoryEntry>>(History);
        public override Task<IReadOnlyList<MatchMetadata>> MatchesAsync(IReadOnlyCollection<long> matchIds, CancellationToken ct)
        {
            Asked.Add(matchIds.ToArray());
            if (Fail) throw new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable);
            return Task.FromResult<IReadOnlyList<MatchMetadata>>(matchIds.Where(Processed.ContainsKey).Select(i => Processed[i]).ToList());
        }
    }

    [Fact]
    public async Task Details_are_fetched_once_in_bulk_and_unprocessed_games_are_asked_again()
    {
        var api = new Api { History = { Game(3, 13, true, 5, 1, 5), Game(2, 13, false, 1, 5, 1), Game(1, 1, true, 3, 3, 3) } };
        api.Processed[2] = Meta(2, (Me, Teams.Amber, 13, 9000));
        api.Processed[1] = Meta(1, (Me, Teams.Amber, 1, 8000));
        var cache = new ScoutingServiceTests.MemoryCacheStub();
        var service = new MatchHistoryService(api, cache, new TestClock(Now));

        var page = await service.GetAsync(Me, 20, default);
        Assert.Equal(new long[] { 3, 2, 1 }, api.Asked.Single());
        Assert.Null(page.Games[0].Detail); // match 3 is not processed yet
        Assert.NotNull(page.Games[1].Detail);
        Assert.True(cache.Store.ContainsKey(CacheKeys.MatchDetail(Me, 1)));

        api.Processed[3] = Meta(3, (Me, Teams.Amber, 13, 12000));
        page = await service.GetAsync(Me, 20, default);
        Assert.Equal(new long[] { 3 }, api.Asked[1]); // only the one still missing
        Assert.All(page.Games, g => Assert.NotNull(g.Detail));
    }

    [Fact]
    public async Task The_history_still_shows_when_details_fail()
    {
        var api = new Api { History = { Game(1, 13, true, 5, 1, 5) }, Fail = true };
        var page = await new MatchHistoryService(api, new ScoutingServiceTests.MemoryCacheStub(), new TestClock(Now)).GetAsync(Me, 20, default);
        Assert.Single(page.Games);
        Assert.Null(page.Games[0].Detail);
        Assert.Equal(1, page.Summary.Wins);
    }

    [Fact]
    public void Bulk_metadata_items_last_hits_and_level_are_read()
    {
        var json = """
            [{ "match_id": 7, "start_time": 1761700000, "duration_s": 1800, "winning_team": 0,
               "players": [{ "account_id": 42, "hero_id": 13, "team": 0, "kills": 1, "deaths": 2, "assists": 3, "net_worth": 9000,
                             "last_hits": 150, "denies": 7, "player_level": 28,
                             "items": [{ "item_id": 865846625, "game_time_s": 900, "sold_time_s": 0 },
                                       { "item_id": 1009965641, "game_time_s": 60, "sold_time_s": 700 }] },
                           { "account_id": 43, "hero_id": 1, "team": 1, "net_worth": 8000 }] }]
            """;
        using var doc = JsonDocument.Parse(json);
        var p = MetadataParser.ParseBulk(doc.RootElement).Single().Players;
        Assert.Equal((150, 7, 28), (p[0].LastHits!.Value, p[0].Denies!.Value, p[0].Level!.Value));
        Assert.Equal(2, p[0].Items!.Count);
        Assert.Null(p[0].Items![0].SoldAt);
        Assert.Equal(TimeSpan.FromSeconds(700), p[0].Items![1].SoldAt);
        Assert.Null(p[1].Items); // no item list: unknown, not empty
    }

    [Fact]
    public async Task A_played_match_the_history_does_not_list_is_processing_until_its_metadata_comes()
    {
        // The API's history ends at match 2; the app saw you play 4 (newest) and 2 (already listed).
        var api = new Api { History = { Game(2, 13, true, 5, 1, 5) } };
        api.Processed[2] = Meta(2, (Me, Teams.Amber, 13, 15000));
        var cache = new ScoutingServiceTests.MemoryCacheStub();
        var clock = new TestClock(Now.AddHours(2));
        var played = new PlayedMatches(cache, clock);
        await played.RecordAsync(Me, new PlayedMatch(2, Now.AddHours(-3), Now.AddHours(-2.5), 13), default);
        await played.RecordAsync(Me, new PlayedMatch(4, Now.AddMinutes(-5), Now.AddMinutes(30), 1), default);
        var service = new MatchHistoryService(api, cache, clock, played: played);

        var page = await service.GetAsync(Me, 20, default);
        Assert.Equal(new long[] { 4 }, page.Processing!.Select(p => p.MatchId));    // 2 is listed: no second card
        Assert.Equal(new long[] { 2 }, page.Games.Select(g => g.Entry.MatchId)); // and nothing counts the pending one
        Assert.Equal(1, page.Summary.Games);
        Assert.Contains(4L, api.Asked[0]);                                          // asked for in the same bulk call

        // Its metadata comes before the history lists it: a full card from the metadata, kept for next time.
        api.Processed[4] = Meta(4, (Me, Teams.Amber, 1, 21000), (8, Teams.Sapphire, 3, 20000));
        page = await service.GetAsync(Me, 20, default);
        Assert.Empty(page.Processing!);
        var game = page.Games[0];
        Assert.Equal((4L, 1, 21000), (game.Entry.MatchId, game.Entry.HeroId, game.Entry.NetWorth));
        Assert.True(game.Entry.IsWin);                                             // Amber won, from the winning team
        Assert.NotNull(game.Detail);
        Assert.Equal(2, page.Summary.Games);

        int asked = api.Asked.Count;
        page = await service.GetAsync(Me, 20, default);
        Assert.Equal(asked, api.Asked.Count);                                       // the row and detail come from the cache
        Assert.Equal(4L, page.Games[0].Entry.MatchId);
    }

    [Fact]
    public async Task Played_matches_keep_three_days_newest_first_one_row_each()
    {
        var cache = new ScoutingServiceTests.MemoryCacheStub();
        var clock = new TestClock(Now);
        var played = new PlayedMatches(cache, clock);
        await played.RecordAsync(Me, new PlayedMatch(1, Now.AddDays(-4), Now.AddDays(-4).AddMinutes(30), 13), default); // too old
        await played.RecordAsync(Me, new PlayedMatch(2, Now.AddHours(-5), Now.AddHours(-4.5), 13), default);
        await played.RecordAsync(Me, new PlayedMatch(3, Now.AddHours(-1), Now.AddMinutes(-25), null), default);
        await played.RecordAsync(Me, new PlayedMatch(2, Now.AddHours(-5), Now.AddHours(-4.4), 13), default);   // the same match again
        await played.RecordAsync(0, new PlayedMatch(9, Now, Now, 1), default);                                  // no account: ignored
        var kept = await played.RecentAsync(Me, default);
        Assert.Equal(new long[] { 3, 2 }, kept.Select(p => p.MatchId));
        Assert.Equal(Now.AddHours(-4.4), kept[1].EndedAt);
    }

    [Fact]
    public async Task The_cached_page_comes_from_the_cache_alone_and_is_null_before_any_fetch()
    {
        var api = new Api { History = { Game(1, 13, true, 5, 1, 5), Game(2, 7, false, 1, 4, 2) } };
        api.Processed[1] = Meta(1, (Me, Teams.Amber, 13, 15000));
        var cache = new ScoutingServiceTests.MemoryCacheStub();
        var service = new MatchHistoryService(api, cache, new TestClock(Now));
        Assert.Null(await service.GetCachedAsync(Me, 20, default));             // nothing cached yet

        await service.GetAsync(Me, 20, default);                                 // the first open fetches
        int asked = api.Asked.Count;
        var cached = await service.GetCachedAsync(Me, 20, default);
        Assert.Equal(new long[] { 1, 2 }, cached!.Games.Select(g => g.Entry.MatchId));
        Assert.NotNull(cached.Games[0].Detail);                                   // its detail was cached
        Assert.Null(cached.Games[1].Detail);                                      // not processed: no detail, and no call for it
        Assert.Equal(asked, api.Asked.Count);
    }

    [Fact]
    public async Task A_match_still_processing_after_48_hours_is_taken_out_for_one_last_ask()
    {
        var cache = new ScoutingServiceTests.MemoryCacheStub();
        var clock = new TestClock(Now);
        var played = new PlayedMatches(cache, clock);
        await played.RecordAsync(Me, new PlayedMatch(5, Now.AddHours(-50), Now.AddHours(-49.5), 13), default);  // past 48 h
        await played.RecordAsync(Me, new PlayedMatch(6, Now.AddHours(-10), Now.AddHours(-9.5), 13), default);
        Assert.Equal(new long[] { 6 }, (await played.RecentAsync(Me, default)).Select(p => p.MatchId));   // no longer shown

        var expired = await played.TakeExpiredAsync(Me, default);
        Assert.Equal(new long[] { 5 }, expired.Select(p => p.MatchId));
        Assert.Empty(await played.TakeExpiredAsync(Me, default));                                           // taken once
        Assert.Equal(new long[] { 6 }, (await played.RecentAsync(Me, default)).Select(p => p.MatchId));
    }

    [Fact]
    public void A_filter_keeps_one_heros_ranked_or_a_friends_games_and_sums_them_up_again()
    {
        var entries = new[]
        {
            Game(1, 13, true, 10, 2, 5, badge: 73), Game(2, 13, false, 2, 8, 3), Game(3, 1, true, 6, 1, 9, badge: 73),
            Game(4, 13, true, 8, 4, 4, badge: 74), Game(5, 7, false, 1, 9, 2, badge: 73),
        };
        var page = new MatchHistoryPage(HistoryMath.Summarize(entries), HistoryMath.Rank(entries, DateTimeOffset.UtcNow.AddDays(-30)),
            entries.Select(e => new HistoryGame(e, null)).ToList(), entries, new[] { new PlayedMatch(9, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 13) });

        Assert.Same(page, HistoryFilter.All.Apply(page));

        var haze = new HistoryFilter(HeroId: 13).Apply(page);
        Assert.Equal(new long[] { 1, 2, 4 }, haze.Games.Select(g => g.Entry.MatchId));
        Assert.Equal((3, 2, 1), (haze.Summary.Games, haze.Summary.Wins, haze.Summary.Losses));
        Assert.Equal(3, haze.History!.Count);
        Assert.Empty(haze.Processing!);                       // games still processing have no hero yet
        Assert.Equal(page.Rank, haze.Rank);                   // a filter does not change your rank

        var rankedHaze = new HistoryFilter(HeroId: 13, RankedOnly: true).Apply(page);
        Assert.Equal(new long[] { 1, 4 }, rankedHaze.Games.Select(g => g.Entry.MatchId));

        var withAva = new HistoryFilter(WithMatches: new HashSet<long> { 3, 5, 99 }).Apply(page);
        Assert.Equal(new long[] { 3, 5 }, withAva.Games.Select(g => g.Entry.MatchId));
        Assert.Equal(0.5, withAva.Summary.WinRate, 6);
    }

    [Fact]
    public void Street_brawl_games_are_kept_apart_from_the_standard_games_by_default()
    {
        // Dec 9: 4v4 Street Brawl games came into the history, the record and the trends with the 6v6 ones.
        var entries = new[]
        {
            Game(1, 13, true, 10, 2, 5) with { GameMode = GameModes.StreetBrawl }, Game(2, 13, false, 2, 8, 3) with { GameMode = GameModes.Normal },
            Game(3, 1, true, 6, 1, 9), // a row saved before 1.0.7: no mode, counted as standard
            Game(4, 7, true, 8, 4, 4) with { GameMode = GameModes.StreetBrawl },
        };
        var page = new MatchHistoryPage(HistoryMath.Summarize(entries), HistoryMath.Rank(entries, DateTimeOffset.UtcNow.AddDays(-30)),
            entries.Select(e => new HistoryGame(e, null)).ToList(), entries, new[] { new PlayedMatch(9, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 13) });

        var standard = new HistoryFilter().Apply(page);
        Assert.Equal(new long[] { 2, 3 }, standard.Games.Select(g => g.Entry.MatchId));
        Assert.Equal((2, 1, 1), (standard.Summary.Games, standard.Summary.Wins, standard.Summary.Losses));
        Assert.Single(standard.Processing!);                  // a game still processing has no mode yet: still shown
        var brawl = new HistoryFilter(Mode: ModeFilter.StreetBrawl).Apply(page);
        Assert.Equal(new long[] { 1, 4 }, brawl.Games.Select(g => g.Entry.MatchId));
        Assert.Same(page, HistoryFilter.All.Apply(page));
        Assert.Equal("Street Brawl", GameModes.Name(4));
        // The page takes the newest 20 of each mode, so 6 Street Brawl games among the newest do not leave the standard view with 14.
        var mixed = Enumerable.Range(1, 40).Select(i => Game(100 - i, 13, true, 1, 1, 1) with { GameMode = i % 3 == 0 ? GameModes.StreetBrawl : GameModes.Normal }).ToList();
        var kept = MatchHistoryService.PerMode(mixed, 20);
        Assert.Equal(20, kept.Count(g => g.IsStandard));
        Assert.Equal(13, kept.Count(g => g.IsStreetBrawl));                    // all of the 13 there are
        Assert.Equal(kept.OrderByDescending(g => g.MatchId), kept);             // still newest first
        Assert.Equal("Standard", GameModes.Name(null));
    }

    [Fact]
    public void The_lane_duel_sets_your_souls_against_your_lane_opponents_average_to_10_00()
    {
        static IReadOnlyList<NetWorthPoint> Line(params (int Min, int Nw)[] pts) => pts.Select(p => new NetWorthPoint(TimeSpan.FromMinutes(p.Min), p.Nw)).ToList();
        var me = new HistoryPlayer(1, 13, 0, 0, 0, 30000, true, Lane: 4);
        var mate = new HistoryPlayer(2, 1, 0, 0, 0, 30000, false, Line((30, 30000)), Lane: 4);
        var foeA = new HistoryPlayer(3, 2, 0, 0, 0, 30000, false, Line((10, 8000), (30, 30000)), Lane: 4);
        var foeB = new HistoryPlayer(4, 3, 0, 0, 0, 30000, false, Line((10, 6000), (30, 30000)), Lane: 4);
        var other = new HistoryPlayer(5, 7, 0, 0, 0, 30000, false, Line((10, 20000), (30, 30000)), Lane: 1); // another lane: not counted
        var d = new MatchDetail(9, null, null, null, Array.Empty<long>(), 1, 2, 70, new[] { me, mate }, new[] { foeA, foeB, other },
            Line((5, 4000), (10, 9000), (30, 30000)));

        var lane = HistoryMath.Lane(d, TimeSpan.FromMinutes(30))!;
        Assert.Equal(new[] { 2, 3 }, lane.OpponentHeroes);
        Assert.Equal(21, lane.Mine.Count);                                    // 0:00 to 10:00 every 30 s
        Assert.Equal(TimeSpan.FromMinutes(10), lane.Mine[^1].GameTime);
        Assert.Equal(4000 - 3500, lane.DiffAt(TimeSpan.FromMinutes(5)));      // their average is 7k at 10:00, 3.5k at 5:00
        Assert.Equal(9000 - 7000, lane.DiffAt(TimeSpan.FromMinutes(10)));
        Assert.True(lane.Won);

        // No lane (cached before 0.7), nobody in it, or a game over before 10:00: no duel or no verdict.
        Assert.Null(HistoryMath.Lane(d with { Team = new[] { me with { Lane = null }, mate } }, TimeSpan.FromMinutes(30)));
        Assert.Null(HistoryMath.Lane(d with { Enemies = new[] { other } }, TimeSpan.FromMinutes(30)));
        var shortGame = HistoryMath.Lane(d, TimeSpan.FromMinutes(8))!;
        Assert.Null(shortGame.Won);
        Assert.Null(shortGame.DiffAt(TimeSpan.FromMinutes(10)));

        var records = HistoryMath.LaneRecords(new[] { (13, (LaneDuel?)lane), (13, lane with { Mine = lane.Opponents, Opponents = lane.Mine }), (13, shortGame), (7, (LaneDuel?)null) });
        var haze = Assert.Single(records);
        Assert.Equal((13, 1, 1, 0.0), (haze.HeroId, haze.Won, haze.Lost, haze.AverageDiff));
    }

    [Fact]
    public void Team_worth_sums_both_teams_every_30_seconds_and_names_the_biggest_swing()
    {
        static IReadOnlyList<NetWorthPoint> Line(params (int Min, int Nw)[] pts) => pts.Select(p => new NetWorthPoint(TimeSpan.FromMinutes(p.Min), p.Nw)).ToList();
        // Your team makes 2k a minute; the enemy 1k a minute, then 6k a minute from 12:00 to 15:00, then 1k again.
        var me = new HistoryPlayer(1, 13, 0, 0, 0, 20000, true);                         // your own series is the timeline's
        var mate = new HistoryPlayer(2, 1, 0, 0, 0, 20000, false, Line((20, 20000)));
        var foe = new HistoryPlayer(3, 2, 0, 0, 0, 35000, false, Line((12, 12000), (15, 30000), (20, 35000)));
        var d = new MatchDetail(9, null, null, null, Array.Empty<long>(), 1, 2, 70, new[] { me, mate }, new[] { foe },
            Line((20, 20000)));

        var pts = HistoryMath.TeamWorth(d, TimeSpan.FromMinutes(20));
        Assert.Equal(41, pts.Count);                                                       // 0:00 to 20:00 every 30 s
        Assert.Equal(new TeamWorthPoint(TimeSpan.FromMinutes(10), 20000, 10000), pts[20]);
        Assert.Equal(10000, pts[20].Gap);
        // From 12:00 to 15:00 the enemy made 18k and your team 6k: the gap fell by 12k in three minutes.
        var swing = HistoryMath.BiggestSwing(pts, TimeSpan.FromMinutes(3))!;
        Assert.Equal((TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(15), -12000), (swing.From, swing.To, swing.Change));

        // A player without a series (cached before 0.6): no graph rather than a wrong one.
        var old = d with { Enemies = new[] { foe with { Series = null } } };
        Assert.Empty(HistoryMath.TeamWorth(old, TimeSpan.FromMinutes(20)));
        // A flat game: no swing worth naming.
        Assert.Null(HistoryMath.BiggestSwing(new[] { new TeamWorthPoint(TimeSpan.Zero, 0, 0), new TeamWorthPoint(TimeSpan.FromMinutes(1), 500, 0) }, TimeSpan.FromMinutes(3)));
    }

    [Fact]
    public void A_moment_reads_every_players_net_worth_between_samples_richest_first()
    {
        static IReadOnlyList<NetWorthPoint> Line(params (int Min, int Nw)[] pts) => pts.Select(p => new NetWorthPoint(TimeSpan.FromMinutes(p.Min), p.Nw)).ToList();
        var me = new HistoryPlayer(1, 13, 0, 0, 0, 20000, true);                        // no series of its own: the timeline's
        var mate = new HistoryPlayer(2, 1, 0, 0, 0, 21000, false, Line((2, 1000), (10, 9000), (20, 21000)));
        var foe = new HistoryPlayer(3, 2, 0, 0, 0, 30000, false, Line((10, 12000), (20, 30000)));
        var old = new HistoryPlayer(4, 3, 0, 0, 0, 25000, false);                       // cached before 0.6
        var d = new MatchDetail(9, null, null, null, Array.Empty<long>(), 1, 2, 70, new[] { me, mate }, new[] { foe, old },
            Line((10, 8000), (20, 20000)));

        var m = HistoryMath.Moment(d, TimeSpan.FromMinutes(15));
        Assert.Equal(new[] { 15000, 14000 }, m.Team.Select(p => p.NetWorth));           // the mate passed you by 15:00
        Assert.True(m.Team[1].IsMe);
        Assert.Equal(21000, m.Enemies.Single().NetWorth);
        Assert.Equal((29000, 21000, 1), (m.TeamTotal, m.EnemyTotal, m.Missing));

        var early = HistoryMath.Moment(d, TimeSpan.FromMinutes(5));                       // before a series' first sample: from 0 at 0:00
        Assert.Equal(6000, early.Enemies.Single().NetWorth);
        Assert.Equal(20000, HistoryMath.Moment(d, TimeSpan.FromMinutes(40)).Team.Single(p => p.IsMe).NetWorth); // flat after the end
    }

    [Fact]
    public void Marks_are_kept_per_match_in_order_without_doubles_and_survive_json()
    {
        var m = new MomentMarks().With(42, TimeSpan.FromSeconds(860)).With(42, TimeSpan.FromSeconds(300))
            .With(42, TimeSpan.FromSeconds(862))                                   // a double press: one mark
            .With(0, TimeSpan.FromSeconds(100));                                    // no match id: ignored
        Assert.Equal(new[] { TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(860) }, m.For(42));
        Assert.Empty(m.For(7));

        var full = Enumerable.Range(0, MomentMarks.MaxMatches + 3).Aggregate(new MomentMarks(), (acc, i) => acc.With(1000 + i, TimeSpan.FromMinutes(5)));
        Assert.Equal(MomentMarks.MaxMatches, full.Matches.Count);
        Assert.Empty(full.For(1000));                                               // the oldest went first
        Assert.Single(full.For(1000 + MomentMarks.MaxMatches + 2));

        var json = System.Text.Json.JsonSerializer.Serialize(m);
        Assert.Equal(m.For(42), System.Text.Json.JsonSerializer.Deserialize<MomentMarks>(json)!.For(42));
    }

    [Fact]
    public void The_csv_has_one_row_per_game_in_invariant_numbers_with_quoted_text()
    {
        var utc = TimeZoneInfo.Utc;
        var win = Game(1, 13, true, 10, 2, 5, badge: 73) with { StartTime = new DateTimeOffset(2026, 11, 6, 20, 5, 0, TimeSpan.Zero), Duration = TimeSpan.FromMinutes(32), NetWorth = 28800 };
        var left = Game(2, 1, false, 1, 3, 0) with { AbandonedAt = TimeSpan.FromMinutes(9), Duration = TimeSpan.FromMinutes(30) };
        var text = HistoryCsv.Format(new[]
        {
            new CsvGame(win, "Haze", 0.0612, "Oracle", "Emissary 3"),
            new CsvGame(left, "Grey \"Talon\", Jr", null, null, "–"),
        }, utc);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(HistoryCsv.Header, lines[0]);
        Assert.Equal("2026-11-06 20:05,1,Haze,win,10,2,5,28800,32.0,900,0.061,Oracle,Emissary 3", lines[1]);
        Assert.StartsWith(lines[2].Split(',')[0] + ",2,\"Grey \"\"Talon\"\", Jr\",left,1,3,0,", lines[2]);
        Assert.EndsWith(",,,–", lines[2]);                                    // no gate pace, no gate
        Assert.Equal(3, lines.Length);
    }
}
