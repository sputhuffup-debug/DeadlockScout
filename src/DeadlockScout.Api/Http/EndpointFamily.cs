namespace DeadlockScout.Api.Http;

/// <summary>Groups of endpoints that share one token bucket, matching the quotas in <see cref="Core.Settings.RateLimitSettings"/>.</summary>
public enum EndpointFamily
{
    Default,
    MatchHistory,
    HeroStats,
    Metadata,
    Analytics,
    LiveUrl,
    LiveQuery,
    /// <summary>One match's metadata (<c>/v1/matches/{id}/metadata</c>): 3 an hour per IP, as it can fetch from Steam.</summary>
    MatchFetch,
    Assets,
}

public static class EndpointFamilies
{
    private static readonly System.Text.RegularExpressions.Regex SingleMatch =
        new(@"/v1/matches/\d+/metadata/?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Classifies a request path. Pure, so it is unit tested.</summary>
    public static EndpointFamily Classify(Uri uri)
    {
        var host = uri.Host;
        var path = uri.AbsolutePath;
        if (host.StartsWith("assets.", StringComparison.OrdinalIgnoreCase) || host.StartsWith("assets-bucket.", StringComparison.OrdinalIgnoreCase))
            return EndpointFamily.Assets;
        if (path.Contains("/match-history", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.MatchHistory;
        if (path.Contains("/players/hero-stats", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.HeroStats;
        if (path.Contains("/live/url", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.LiveUrl;
        if (path.Contains("/demo/live/query", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.LiveQuery;
        if (SingleMatch.IsMatch(path)) return EndpointFamily.MatchFetch;
        if (path.Contains("/metadata", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.Metadata;
        if (path.Contains("/analytics/", StringComparison.OrdinalIgnoreCase)) return EndpointFamily.Analytics;
        return EndpointFamily.Default;
    }
}
