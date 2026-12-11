using DeadlockScout.Core.Models;

namespace DeadlockScout.Core.Caching;

/// <summary>Every cache key in one place so TTL policy and invalidation are visible together.</summary>
public static class CacheKeys
{
    public const string HeroAssets = "assets:v2:heroes";
    public const string ItemAssets = "assets:v2:items";
    /// <summary>An item icon's bytes, by its URL (the URL changes when the art does).</summary>
    public static string Image(string url) => $"img:{url}";

    public static string PlayerHeroStats(uint accountId) => $"phs:{accountId}";
    public static string EnemyStats(uint me) => $"enemy:{me}";
    public static string MateStats(uint me) => $"mate:{me}";
    /// <summary>Who an account has partied with (mate-stats, same_party), for the lobby's party tags.</summary>
    public static string PartyMates(uint accountId) => $"party:{accountId}";
    /// <summary>Your party mates with the matches you played together, for the session view's teammate record.</summary>
    public static string PartyMateGames(uint me) => $"partygames:{me}";
    /// <summary>An account's display name (players/steam), for the teammate record only.</summary>
    public static string PlayerName(uint accountId) => $"name:{accountId}";
    public static string LiveUrl(long matchId) => $"live:{matchId}";
    public static string MatchMetadata(long matchId) => $"meta:{matchId}";
    public static string AnalyticsCurve(int hero, RankBracket b, string patch) => $"pace:a:{hero}:{b}:{patch}";
    public static string MetadataCurve(int hero, RankBracket b, string patch) => $"pace:m:{hero}:{b}:{patch}";
    /// <summary>
    /// A rank's souls a minute by source and its fight rates on a hero (1.1: one entry for both, replacing <c>src:</c>),
    /// from the same sample as the metadata curve.
    /// </summary>
    public static string RankRates(int hero, RankBracket b, string patch) => $"rates:{hero}:{b}:{patch}";
    public static string PersonalCurve(int hero, uint me) => $"pace:p:{hero}:{me}";
    public static string ItemStats(int hero, RankBracket b, string patch) => $"items:{hero}:{b}:{patch}";
    public static string ItemTimings(int hero, RankBracket b, string patch) => $"itime:{hero}:{b}:{patch}";
    /// <summary>A hero's item win rates at every rank, the baseline of the counter items.</summary>
    public static string CounterBase(int hero, string patch) => $"ctrb:{hero}:{patch}";
    /// <summary>A hero's item win rates in matches with the enemy hero on the other team.</summary>
    public static string CounterItems(int hero, int enemy, string patch) => $"ctr:{hero}:{enemy}:{patch}";
    public static string AbilityOrder(int hero, RankBracket b, string patch) => $"abil:{hero}:{b}:{patch}";
    /// <summary>The whole hero-versus-hero lane table for a bracket (analytics/hero-counter-stats).</summary>
    public static string Counters(RankBracket b, string patch) => $"counters:{b}:{patch}";
    public static string Ranks(IEnumerable<uint> accountIds) => $"ranks:{string.Join(',', accountIds.OrderBy(i => i))}";
    public static string MatchHistory(uint me) => $"mh:{me}";
    /// <summary>A lobby's last 30 days on their current heroes (one bulk call), for the scout list's team lines.</summary>
    public static string TeamForm(long matchId) => $"teamform:{matchId}";
    /// <summary>One player's item counts and buy times on one hero (90 days), for their build tendencies.</summary>
    public static string PlayerItems(uint accountId, int hero) => $"pitems:{accountId}:{hero}";
    /// <summary>A lane opponent's last games on one hero (raw history rows), for their recent form.</summary>
    public static string RecentForm(uint accountId, int hero) => $"form:{accountId}:{hero}";
    /// <summary>One finished match as the match history shows it, for you; a processed match never changes.</summary>
    // md5 (0.6): every player's net worth series kept for "net worth at any moment"; md6 (0.7): every player's assigned
    // lane kept for the lane graph; md7 (1.1): your fight numbers (damage, objective damage, damage taken, shots). Older
    // entries are fetched again once.
    public static string MatchDetail(uint me, long matchId) => $"md7:{me}:{matchId}";
    /// <summary>The matches the app saw you play in the last few days (console log ids), for the history's processing cards.</summary>
    public static string Played(uint me) => $"played:{me}";
    /// <summary>A played match's history row built from its metadata, while the API's history does not list it yet.</summary>
    public static string PlayedEntry(uint me, long matchId) => $"pe:{me}:{matchId}";
    /// <summary>Match ids whose salts were sent to the ingest endpoint (newest first, capped), and when the Steam cache was last scanned.</summary>
    public const string IngestSubmitted = "ingest:submitted";
    public const string IngestLastScan = "ingest:last-scan";
    /// <summary>Every hero's meta (analytics/hero-stats, no duration filter) for a bracket, for the hero pool view.</summary>
    public static string MetaHeroes(RankBracket b, string patch) => $"meta:heroes:{b}:{patch}";
    public static string SampleMatches(int hero, RankBracket b, string patch) => $"sample:{hero}:{b}:{patch}";
}
