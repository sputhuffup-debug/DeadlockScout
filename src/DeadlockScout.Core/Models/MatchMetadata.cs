namespace DeadlockScout.Core.Models;

/// <summary>Trimmed match metadata: only what the benchmarks and the post-match report read.</summary>
public sealed record MatchMetadata(
    long MatchId,
    DateTimeOffset StartTime,
    TimeSpan Duration,
    int WinningTeam,
    int AverageBadgeTeamAmber,
    int AverageBadgeTeamSapphire,
    IReadOnlyList<MatchPlayer> Players,
    /// <summary>match_info.game_mode (<see cref="GameModes"/>); null when the response left it out.</summary>
    int? GameMode = null)
{
    /// <summary>The mode to go by: the player count when there are players, else <see cref="GameMode"/> (2.0.1).</summary>
    public int? Mode => GameModes.Effective(GameMode, Players.Count);
    public bool IsStreetBrawl => Mode == GameModes.StreetBrawl;
    /// <summary>The API's mode and the player count disagree (for the log: a sign the API's format changed again).</summary>
    public bool ModeDisagrees => GameMode != Mode && Players.Count > 0;
}

public sealed record MatchPlayer(
    uint AccountId,
    int HeroId,
    int Team,
    int Kills,
    int Deaths,
    int Assists,
    int NetWorth,
    int? PartyId,
    int? AssignedLane,
    // Net worth sampled over the match; game time is the feed's own clock.
    IReadOnlyList<NetWorthPoint> NetWorthSeries,
    // Only from the match history's bulk call (include_player_info, include_player_items); null elsewhere.
    int? LastHits = null,
    int? Denies = null,
    int? Level = null,
    IReadOnlyList<MatchItem>? Items = null,
    // Where their souls came from by the end of the match; null when the call did not ask for the gold columns.
    SoulSources? Sources = null,
    // When they died and for how long; null when the call did not ask for the death columns.
    IReadOnlyList<DeathRecord>? DeathTimes = null,
    // Their fight numbers by the end of the match (1.1); null when the call did not ask for those columns.
    FightStats? Fight = null,
    // Troopers killed and denies by 10:00 (1.1); null when the call did not ask for those columns or the match was shorter.
    LaneCounts? At10 = null);

/// <summary>
/// Troopers killed (the match record's <c>creep_kills</c>, not its end-of-match <c>last_hits</c>, which counts more) and
/// denies by 10:00, read off the per-sample series between the samples either side of it (1.1).
/// </summary>
public sealed record LaneCounts(int TrooperKills, int Denies);

/// <summary>
/// A player's fight numbers at the match's last <c>stats</c> sample (1.1): damage to heroes, damage to objectives
/// (guardians, walkers, the patron, the mid boss), damage taken from heroes, and shots that hit and missed.
/// </summary>
public sealed record FightStats(int PlayerDamage, int ObjectiveDamage, int DamageTaken, int ShotsHit, int ShotsMissed)
{
    public int Shots => ShotsHit + ShotsMissed;
}

/// <summary>One death: its game time and how long the player waited to respawn (the metadata's <c>death_details</c>).</summary>
public sealed record DeathRecord(TimeSpan At, TimeSpan Duration);

/// <summary>
/// A player's souls by source at the end of a match, from the metadata's last <c>stats[]</c> sample (the protobuf's
/// <c>gold_*</c> fields). Assists, team bonuses, crates and items have no column of their own in the bulk call, and
/// part of every player's souls is not itemized at all: <see cref="Other"/> is the rest of the net worth.
/// </summary>
public sealed record SoulSources(int Kills, int Troopers, int Denies, int Jungle, int Bosses, int Treasure, int LostOnDeath)
{
    /// <summary>Souls not in any column here: <paramref name="netWorth"/> less the itemized sources, never negative.</summary>
    public int Other(int netWorth) => Math.Max(0, netWorth - Kills - Troopers - Denies - Jungle - Bosses - Treasure);
}

/// <summary>An item a player bought, and when they sold it (null while they still held it at the end).</summary>
public sealed record MatchItem(long ItemId, TimeSpan BoughtAt, TimeSpan? SoldAt);

public sealed record NetWorthPoint(TimeSpan GameTime, int NetWorth);

/// <summary>Replay salts; the pair the ingest endpoint wants.</summary>
public sealed record MatchSalts(long MatchId, long? ClusterId, long? MetadataSalt, long? ReplaySalt);
