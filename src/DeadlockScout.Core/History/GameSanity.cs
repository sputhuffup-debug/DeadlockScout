using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.History;

/// <summary>
/// Whether a game can be measured against a standard game's rank gate at all (2.0.1). A Street Brawl game (Dec 13,
/// 2,189 souls a minute over 15:32) was scored 80, judged against the focus and called +211% in mid game, because the
/// API's mode came back in a form the app did not read. These checks stand on the game's own numbers, so a mode read
/// wrong, or a record broken some other way, never reaches the score, the focus, the phases or the summaries. Pure.
/// </summary>
public static class GameSanity
{
    /// <summary>Souls a minute over a whole match that no standard game reaches (the best run about 1,300–1,500).</summary>
    public const double MaxStandardSpm = 1700;
    /// <summary>A phase this far ahead of the gate (+150%) means the gate does not fit the game, not a great game.</summary>
    public const double MaxPhaseGap = 1.5;

    /// <summary>Why the game cannot be measured against a standard gate ("Street Brawl", …), or null when it can.</summary>
    public static string? NotComparable(int? mode, MatchDetail? detail, TimeSpan duration, int netWorth)
    {
        if (mode == GameModes.StreetBrawl) return "Street Brawl";
        if (detail is not null && detail.Team.Count + detail.Enemies.Count == GameModes.StreetBrawlPlayers) return "Street Brawl (8 players)";
        if (duration.TotalMinutes >= 5 && netWorth / duration.TotalMinutes > MaxStandardSpm)
            return $"{netWorth / duration.TotalMinutes:0} souls a minute, more than any standard game";
        return null;
    }

    /// <summary>Whether a phase's gap to the gate is past what a standard game can be (<see cref="MaxPhaseGap"/>).</summary>
    public static bool Implausible(double? phaseGap) => phaseGap is > MaxPhaseGap;
}
