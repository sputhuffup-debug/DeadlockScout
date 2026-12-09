using System.Text;
using DeadlockScout.Api.Http;
using DeadlockScout.Api.Live;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Models;
using DeadlockScout.Tests.Core;

namespace DeadlockScout.Tests.Api;

public class LiveFeedTests
{
    private sealed class FixtureStream : ILiveEventStream
    {
        public async IAsyncEnumerable<LiveEventDto> ReadAsync(long matchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(Fixtures.Read("api", "live-events.sse")));
            await foreach (var sse in SseReader.ReadAsync(ms, ct))
            {
                var dto = LiveEventDto.TryParse(sse.Data, sse.Event);
                if (dto is not null) yield return dto;
            }
        }
    }

    private sealed class RankApi : ScoutingServiceTests.FakeApiBase
    {
        public int ActiveCalls;
        public override Task<IReadOnlyList<PlayerHeroStats>> HeroStatsAsync(IEnumerable<uint> accountIds, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> EnemyStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> MateStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<PlayerRank>> RanksAsync(IEnumerable<uint> accountIds, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PlayerRank>>(accountIds.Select(id => new PlayerRank(id, id == 101 ? 73 : 0, 7, 3)).ToList());
        public override Task<ActiveMatch?> ActiveMatchAsync(long matchId, CancellationToken ct)
        {
            ActiveCalls++;
            var players = Enumerable.Range(103, 10).Select(i => new ActiveMatchPlayer((uint)i, i % 2 == 0 ? Teams.Amber : Teams.Sapphire, i)).ToList();
            return Task.FromResult<ActiveMatch?>(new ActiveMatch(matchId, 99, DateTimeOffset.UtcNow, TimeSpan.Zero, players));
        }
    }

    private static readonly MatchContext Ctx = new(42, 99, 101, DateTimeOffset.UtcNow);

    [Fact]
    public void Event_parsing_tolerates_connection_banner_and_end()
    {
        Assert.Null(LiveEventDto.TryParse("not json", "message"));
        Assert.True(LiveEventDto.TryParse("end", "end")!.IsEnd);
        var e = LiveEventDto.TryParse("{\"tick\":1,\"game_time\":2.5,\"event_type\":\"entity_update\",\"entity_type\":\"player_controller\",\"entity_index\":5,\"steam_id\":\"101\",\"net_worth\":10,\"future_field\":[1]}", "player_controller_entity_updated")!;
        Assert.True(e.IsPlayerController);
        Assert.Equal(101u, e.SteamId);
        Assert.Equal(2.5, e.GameTime);
        Assert.NotNull(e.Extra);
    }

    [Fact]
    public async Task Ticks_are_emitted_per_tick_end_for_changed_net_worth_and_the_stream_ends()
    {
        var feed = new LiveMatchFeed(new FixtureStream(), new RankApi(), new ScoutingServiceTests.MemoryCacheStub(), rosterTimeout: TimeSpan.FromSeconds(1));
        var ticks = new List<NetWorthTick>();
        await foreach (var t in feed.TicksAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token)) ticks.Add(t);
        // first tick_end (game_time -5 → clamped 0 since negative is ignored): both players at 0; second: 1200/900; third tick_end: no change; fourth: 2600
        Assert.Contains(ticks, t => t.AccountId == 101 && t.NetWorth == 1200 && t.GameTime == TimeSpan.FromSeconds(100) && t.Kills == 1);
        Assert.Contains(ticks, t => t.AccountId == 102 && t.NetWorth == 900);
        Assert.Contains(ticks, t => t.AccountId == 101 && t.NetWorth == 2600 && t.GameTime == TimeSpan.FromSeconds(220));
        Assert.DoesNotContain(ticks, t => t.GameTime == TimeSpan.FromSeconds(101)); // unchanged values are not re-emitted
        Assert.True(ticks.Select(t => t.GameTime).Zip(ticks.Skip(1).Select(t => t.GameTime)).All(p => p.First <= p.Second));
    }

    /// <summary>A stream whose first read dies of a timeout (as live/url did on Nov 18) and whose next one works.</summary>
    private sealed class TimeoutThenFixtureStream : ILiveEventStream
    {
        public int Reads;
        public async IAsyncEnumerable<LiveEventDto> ReadAsync(long matchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            if (++Reads == 1) throw new TaskCanceledException("HttpClient.Timeout", new TimeoutException());
            await foreach (var e in new FixtureStream().ReadAsync(matchId, ct)) yield return e;
        }
    }

    private sealed class NotListedApi : ScoutingServiceTests.FakeApiBase
    {
        public override Task<IReadOnlyList<PlayerHeroStats>> HeroStatsAsync(IEnumerable<uint> accountIds, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> EnemyStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<SharedHistory>> MateStatsAsync(uint accountId, CancellationToken ct) => throw new NotSupportedException();
        public override Task<IReadOnlyList<PlayerRank>> RanksAsync(IEnumerable<uint> accountIds, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PlayerRank>>(Array.Empty<PlayerRank>());
        public override Task<ActiveMatch?> ActiveMatchAsync(long matchId, CancellationToken ct) => Task.FromResult<ActiveMatch?>(null);
    }

    [Fact]
    public async Task A_feed_that_died_of_a_timeout_starts_again_after_Stop()
    {
        var stream = new TimeoutThenFixtureStream();
        var feed = new LiveMatchFeed(stream, new NotListedApi(), new ScoutingServiceTests.MemoryCacheStub(), rosterTimeout: TimeSpan.FromMilliseconds(300));
        var first = await feed.WaitForRosterAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.Empty(first.Players);                                       // nothing reached, and not listed in matches/active
        feed.Stop(Ctx.MatchId);                                            // what the match session does before asking again
        var second = await feed.WaitForRosterAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.NotEmpty(second.Players);
        Assert.Equal(2, stream.Reads);
    }

    /// <summary>A stream that stays open and sends nothing: the test feeds the events itself.</summary>
    private sealed class SilentStream : ILiveEventStream
    {
        public async IAsyncEnumerable<LiveEventDto> ReadAsync(long matchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            yield break;
        }
    }

    [Fact]
    public async Task An_eight_player_street_brawl_roster_completes_once_it_holds_steady()
    {
        // 4v4: twelve players never come, so the roster used to wait out the whole roster timeout.
        var feed = new LiveMatchFeed(new SilentStream(), new NotListedApi(), new ScoutingServiceTests.MemoryCacheStub(), rosterTimeout: TimeSpan.FromMinutes(10));
        var wait = feed.WaitForRosterAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        for (int i = 0; i < 8; i++)
            feed.Handle(new LiveEventDto { EventType = "entity_update", EntityType = "player_controller", EntityIndex = i + 1, SteamId = 500u + (uint)i,
                                           HeroId = i + 1, Team = i < 4 ? Teams.Amber : Teams.Sapphire });
        for (int t = 0; t < LiveMatchFeed.StableTicks; t++) feed.Handle(new LiveEventDto { EventType = "tick_end", GameTime = t });
        Assert.False(wait.IsCompleted);                                                     // not yet steady long enough
        feed.Handle(new LiveEventDto { EventType = "tick_end", GameTime = LiveMatchFeed.StableTicks });
        var roster = await wait;
        Assert.Equal(8, roster.Players.Count);
    }

    [Fact]
    public async Task Roster_falls_back_to_active_matches_and_takes_ranks_from_the_rank_endpoint()
    {
        var api = new RankApi();
        var feed = new LiveMatchFeed(new FixtureStream(), api, new ScoutingServiceTests.MemoryCacheStub(), rosterTimeout: TimeSpan.FromMilliseconds(500));
        var roster = await feed.WaitForRosterAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.Equal(12, roster.Players.Count); // 2 from the feed + 10 from matches/active
        Assert.Equal(1, api.ActiveCalls);
        var me = roster.Find(101)!;
        Assert.Equal("Me", me.Name);
        Assert.Equal(1, me.HeroId);
        Assert.Equal(Teams.Amber, me.Team);
        Assert.Equal(1, me.Lane);
        Assert.Equal(73, me.Rank);
        Assert.Null(roster.Find(102)!.Rank); // badge 0 = unranked → null
    }

    [Fact]
    public async Task Soul_source_filters_my_ticks()
    {
        var feed = new LiveMatchFeed(new FixtureStream(), new RankApi(), new ScoutingServiceTests.MemoryCacheStub());
        var src = new LiveFeedSoulSource(feed);
        var samples = new List<SoulSample>();
        await foreach (var s in src.ReadAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token)) samples.Add(s);
        Assert.All(samples, s => Assert.Equal(SampleSource.LiveFeed, s.Source));
        Assert.Equal(new[] { 0, 1200, 2600 }, samples.Select(s => s.Souls));
        Assert.Equal(SampleSource.LiveFeed, src.Kind);
        Assert.True(src.ExpectedLatency > TimeSpan.FromSeconds(30));
        Assert.All(samples, s => Assert.Null(s.Unspent)); // no prices given

        // With the items' cost known, each sample also carries the souls not spent.
        var priced = new LiveFeedSoulSource(new LiveMatchFeed(new FixtureStream(), new RankApi(), new ScoutingServiceTests.MemoryCacheStub()), _ => 500);
        var withItems = new List<SoulSample>();
        await foreach (var s in priced.ReadAsync(Ctx, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token)) withItems.Add(s);
        Assert.Equal(new int?[] { -500, 700, 2100 }, withItems.Select(s => s.Unspent));
    }

    [Fact]
    public async Task A_subscriber_that_joins_after_the_end_event_completes_instead_of_waiting()
    {
        var feed = new LiveMatchFeed(new FixtureStream(), new RankApi(), new ScoutingServiceTests.MemoryCacheStub());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await foreach (var _ in feed.TicksAsync(Ctx, timeout.Token)) { } // drains to the fixture's end event
        var late = new List<NetWorthTick>();
        await foreach (var t in feed.TicksAsync(Ctx, timeout.Token)) late.Add(t);
        Assert.Empty(late);
        Assert.False(timeout.IsCancellationRequested);
    }

    [Fact]
    public void Events_url_is_the_live_events_service_shape()
    {
        Assert.Equal("http://localhost:3000/v1/matches/42/live/demo/events?subscribed_entities=player_controller", SseLiveEventStream.EventsUrl("http://localhost:3000/", 42));
    }

    /// <summary>
    /// Like the Direct stream, which only checks for cancellation while waiting for the next fragment: match 1 keeps
    /// handing out snapshots (twelve players each) after its pump is cancelled; match 2 has twelve other players.
    /// </summary>
    private sealed class LingeringStream : ILiveEventStream
    {
        public readonly TaskCompletionSource Match2Started = new();

        private static LiveEventDto Player(uint id, int slot) => new()
        {
            EventType = "entity_update", EntityType = "player_controller", EntityIndex = slot, SteamId = id, SteamName = $"P{id}",
            Team = slot < 6 ? Teams.Amber : Teams.Sapphire, HeroId = 1 + slot, PlayerSlot = slot, NetWorth = 1000,
        };

        public async IAsyncEnumerable<LiveEventDto> ReadAsync(long matchId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            uint first = matchId == 1 ? 1000u : 2000u;
            if (matchId == 2) Match2Started.TrySetResult();
            for (int round = 0; round < 200; round++)
            {
                // Match 2 waits for match 1's next snapshot to arrive first, so the stale events race the new roster.
                if (matchId == 2 && round == 0) await Task.Delay(50, CancellationToken.None);
                for (int slot = 0; slot < 12; slot++) yield return Player(first + (uint)slot, slot);
                yield return new LiveEventDto { EventType = "tick_end", GameTime = round };
                await Task.Delay(20, CancellationToken.None); // ignores the token, as a snapshot batch does
                if (matchId == 2) yield break;
            }
        }
    }

    [Fact]
    public async Task A_new_match_never_takes_players_from_the_one_before()
    {
        var stream = new LingeringStream();
        var feed = new LiveMatchFeed(stream, new RankApi(), new ScoutingServiceTests.MemoryCacheStub(), rosterTimeout: TimeSpan.FromSeconds(5));
        var first = await feed.WaitForRosterAsync(new MatchContext(1, 0, 0, DateTimeOffset.UtcNow, Spectating: true), CancellationToken.None);
        Assert.All(first.Players, p => Assert.InRange(p.AccountId, 1000u, 1011u));

        // Straight into the next match, without an end in between (spectating one game, then another).
        var second = await feed.WaitForRosterAsync(new MatchContext(2, 0, 0, DateTimeOffset.UtcNow, Spectating: true), CancellationToken.None);
        Assert.Equal(12, second.Players.Count);
        Assert.All(second.Players, p => Assert.InRange(p.AccountId, 2000u, 2011u));
        feed.Stop(0);
    }
}
