namespace DeadlockScout.Core.Models;

/// <summary>Valve-reported rank from players/rank. Badge = rank*10 + subrank; 0 = unranked or in placement.</summary>
public sealed record PlayerRank(uint AccountId, int Badge, int Rank, int Subrank)
{
    public bool IsRanked => Badge > 0;
}

/// <summary>One row of your match history (players/{id}/match-history), newest first.</summary>
public sealed record MatchHistoryEntry(
    long MatchId,
    int HeroId,
    DateTimeOffset StartTime,
    TimeSpan Duration,
    int Team,
    int Kills,
    int Deaths,
    int Assists,
    int NetWorth,
    /// <summary>
    /// How the game scored it: 1 win, 2 loss, 3 penalized (you left), 4 penalized party, 5 not scored, 0 unset. 0 for
    /// most games before late 2026, so wins and losses come from <see cref="WinningTeam"/> instead.
    /// </summary>
    int Outcome,
    int? RankedBadge,
    int? RankedDelta,
    /// <summary>The winning team (2 Amber, 3 Sapphire), from match_result; the API's own win test compares it with your team.</summary>
    int? WinningTeam = null,
    /// <summary>When you left the match, if you did.</summary>
    TimeSpan? AbandonedAt = null,
    /// <summary>The game mode (<see cref="GameModes"/>): 1 standard, 4 Street Brawl; null in rows saved before 1.0.7.</summary>
    int? GameMode = null)
{
    /// <summary>A Street Brawl game (4v4), kept apart from your standard games' numbers.</summary>
    public bool IsStreetBrawl => GameMode == GameModes.StreetBrawl;
    /// <summary>A standard 6v6 game; a row without a mode (saved before 1.0.7) counts as one.</summary>
    public bool IsStandard => GameMode is null or GameModes.Normal;
    /// <summary>Your team won. Games the game did not score (outcome 5) are neither won nor lost.</summary>
    public bool IsWin => Outcome != 5 && (WinningTeam is { } w ? w == Team : Outcome == 1);
    /// <summary>Your team lost, including games you left.</summary>
    public bool IsLoss => Outcome != 5 && (WinningTeam is { } w ? w != Team : Outcome is 2 or 3 or 4);
    public bool Abandoned => AbandonedAt is not null;
}

/// <summary>
/// deadlock-api's game modes (match_info.game_mode, the match history's game_mode): checked Dec 9, 2026 on a standard
/// match (1, 12 players) and a Street Brawl one (4, 8 players). The analytics endpoints default to normal games. On
/// Dec 14 the bulk metadata call wrote them as names ("Normal", "StreetBrawl") while the match history kept the numbers:
/// <see cref="Parse"/> takes both, and <see cref="Effective"/> lets the player count settle it.
/// </summary>
public static class GameModes
{
    public const int Normal = 1;
    public const int StreetBrawl = 4;

    public static string Name(int? mode) => mode switch { StreetBrawl => "Street Brawl", null or Normal => "Standard", _ => $"mode {mode}" };

    /// <summary>
    /// A mode as the API writes it: a number, or (bulk metadata since mid-December 2026) its name, "Normal" or
    /// "StreetBrawl". Null for anything else.
    /// </summary>
    public static int? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (int.TryParse(text, out var n)) return n;
        var name = text.Replace(" ", "").Replace("_", "");
        return name.Equals("StreetBrawl", StringComparison.OrdinalIgnoreCase) ? StreetBrawl
             : name.Equals("Normal", StringComparison.OrdinalIgnoreCase) ? Normal
             : null;
    }

    /// <summary>Street Brawl is 4v4: 8 players; a standard match has 12.</summary>
    public const int StreetBrawlPlayers = 8;

    /// <summary>
    /// The mode to go by: the player count when it settles it (8 is Street Brawl, 10 or more standard), since it cannot be misread (the API's mode came back as a
    /// name the parser did not know, Dec 13, and a Street Brawl game was scored as a standard one); else the API's mode.
    /// </summary>
    public static int? Effective(int? apiMode, int players)
        => players == StreetBrawlPlayers ? StreetBrawl
         : players >= 10 && apiMode is null or StreetBrawl ? Normal
         : apiMode; // a record missing players (a team cut short) says nothing either way
}

/// <summary>A match from matches/active (the in-game watch tab): a free roster source when ours is listed.</summary>
public sealed record ActiveMatch(long MatchId, long? LobbyId, DateTimeOffset StartTime, TimeSpan Duration, IReadOnlyList<ActiveMatchPlayer> Players);

public sealed record ActiveMatchPlayer(uint AccountId, int Team, int HeroId);

/// <summary>Current client build from assets/steam-info; the preferred patch key.</summary>
public sealed record SteamInfo(long ClientVersion, long ServerVersion, string? VersionDate);
