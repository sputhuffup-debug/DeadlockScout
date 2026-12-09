using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.History;

/// <summary>Which game modes the match history counts (1.0.7): standard games by default, Street Brawl, or both.</summary>
public enum ModeFilter { Standard, StreetBrawl, All }

/// <summary>
/// What the match history shows: standard games (the default), Street Brawl games or both, and of those only one hero's,
/// ranked games, or the games with one friend (the match ids the teammate record has for them). A view over the page
/// already loaded; nothing is fetched again.
/// </summary>
public sealed record HistoryFilter(int? HeroId = null, bool RankedOnly = false, IReadOnlySet<long>? WithMatches = null, ModeFilter Mode = ModeFilter.Standard)
{
    /// <summary>Every game of every mode: no filter at all.</summary>
    public static readonly HistoryFilter All = new(Mode: ModeFilter.All);
    public bool IsAll => !Narrowed && Mode == ModeFilter.All;
    /// <summary>A hero, ranked or friend filter (the mode alone is not: games still processing have no mode yet).</summary>
    private bool Narrowed => HeroId is not null || RankedOnly || WithMatches is not null;

    public bool Keeps(MatchHistoryEntry e)
        => (HeroId is not { } hero || e.HeroId == hero)
           && (!RankedOnly || e.RankedBadge is > 0)
           && (WithMatches is not { } ids || ids.Contains(e.MatchId))
           && Mode switch { ModeFilter.Standard => e.IsStandard, ModeFilter.StreetBrawl => e.IsStreetBrawl, _ => true };

    /// <summary>
    /// The page with only the kept games: its cards, the summary over them (win rate, KDA, main heroes, last results)
    /// and the trend rows. The rank line stays the account's (a filter does not change your rank); games still being
    /// processed show only without a hero, ranked or friend filter, since the API has not said which they had.
    /// </summary>
    public MatchHistoryPage Apply(MatchHistoryPage page)
    {
        if (IsAll) return page;
        var games = page.Games.Where(g => Keeps(g.Entry)).ToList();
        return page with
        {
            Summary = HistoryMath.Summarize(games.Select(g => g.Entry).ToList()),
            Games = games,
            History = page.History?.Where(Keeps).ToList(),
            Processing = Narrowed ? Array.Empty<PlayedMatch>() : page.Processing,
        };
    }
}
