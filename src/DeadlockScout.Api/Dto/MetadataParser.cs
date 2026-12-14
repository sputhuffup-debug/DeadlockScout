using System.Text.Json;
using DeadlockScout.Core.History;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Api.Dto;

/// <summary>
/// Reads match metadata JSON into the trimmed <see cref="MatchMetadata"/>. Handles both shapes the API emits:
/// the single-match endpoint (protobuf flattened: <c>match_info.players[].stats[]</c> as an array of samples) and the
/// bulk endpoint (one object per match with <c>players[].stats</c> as an object of parallel arrays, one per field).
/// Never throws on a missing field; a match without players is skipped.
/// </summary>
public static class MetadataParser
{
    public static MatchMetadata? ParseSingle(JsonElement root)
    {
        var info = root.TryGetProperty("match_info", out var mi) ? mi : root;
        return ParseMatch(info);
    }

    public static IReadOnlyList<MatchMetadata> ParseBulk(JsonElement root)
    {
        var list = new List<MatchMetadata>();
        if (root.ValueKind != JsonValueKind.Array) return list;
        foreach (var m in root.EnumerateArray())
        {
            var parsed = ParseMatch(m);
            if (parsed is not null) list.Add(parsed);
        }
        return list;
    }

    public static MatchMetadata? ParseMatch(JsonElement m)
    {
        if (m.ValueKind != JsonValueKind.Object) return null;
        long matchId = Long(m, "match_id");
        if (matchId == 0) return null;
        var players = new List<MatchPlayer>();
        if (m.TryGetProperty("players", out var ps) && ps.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in ps.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                players.Add(new MatchPlayer(
                    (uint)Long(p, "account_id"),
                    Int(p, "hero_id"),
                    TeamNumber(p, "team"),
                    Int(p, "kills"), Int(p, "deaths"), Int(p, "assists"), Int(p, "net_worth"),
                    NullableInt(p, "party"),
                    NullableInt(p, "assigned_lane"),
                    ParseSeries(p),
                    NullableInt(p, "last_hits"),
                    NullableInt(p, "denies"),
                    NullableInt(p, "player_level") ?? NullableInt(p, "level"),
                    ParseItems(p),
                    ParseSources(p),
                    ParseDeaths(p),
                    ParseFight(p),
                    ParseAt10(p)));
            }
        }
        return new MatchMetadata(
            matchId,
            StartTime(m),
            TimeSpan.FromSeconds(Int(m, "duration_s")),
            TeamNumber(m, "winning_team"),
            Int(m, "average_badge_team0"),
            Int(m, "average_badge_team1"),
            players,
            Mode(m));
    }

    /// <summary>
    /// stats[] of {time_stamp_s, net_worth} (single match), stats {time_stamp_s: [], net_worth: []} (bulk with
    /// include_player_stats), or flat stats_time_stamp_s / stats_net_worth arrays (bulk with extra_player_columns).
    /// </summary>
    public static IReadOnlyList<NetWorthPoint> ParseSeries(JsonElement player)
    {
        var pts = new List<NetWorthPoint>();
        if (player.ValueKind != JsonValueKind.Object) return pts;
        if (player.TryGetProperty("stats_time_stamp_s", out var flatTimes) && flatTimes.ValueKind == JsonValueKind.Array
            && player.TryGetProperty("stats_net_worth", out var flatWorths) && flatWorths.ValueKind == JsonValueKind.Array)
        {
            var times = flatTimes.EnumerateArray().ToList();
            var worths = flatWorths.EnumerateArray().ToList();
            for (int i = 0; i < Math.Min(times.Count, worths.Count); i++)
                pts.Add(new NetWorthPoint(TimeSpan.FromSeconds(AsLong(times[i])), (int)AsLong(worths[i])));
            pts.Sort((a, b) => a.GameTime.CompareTo(b.GameTime));
            return HistoryMath.FromZero(pts);
        }
        if (!player.TryGetProperty("stats", out var stats)) return pts;
        if (stats.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in stats.EnumerateArray())
                pts.Add(new NetWorthPoint(TimeSpan.FromSeconds(Long(s, "time_stamp_s")), Int(s, "net_worth")));
        }
        else if (stats.ValueKind == JsonValueKind.Object
                 && stats.TryGetProperty("time_stamp_s", out var ts) && ts.ValueKind == JsonValueKind.Array
                 && stats.TryGetProperty("net_worth", out var nw) && nw.ValueKind == JsonValueKind.Array)
        {
            var times = ts.EnumerateArray().ToList();
            var worths = nw.EnumerateArray().ToList();
            for (int i = 0; i < Math.Min(times.Count, worths.Count); i++)
                pts.Add(new NetWorthPoint(TimeSpan.FromSeconds(AsLong(times[i])), (int)AsLong(worths[i])));
        }
        pts.Sort((a, b) => a.GameTime.CompareTo(b.GameTime));
        return HistoryMath.FromZero(pts);
    }

    /// <summary>The <c>stats.gold_*</c> columns <see cref="Columns"/> asks the bulk call for.</summary>
    public static readonly string[] GoldFields =
        { "gold_player", "gold_lane_creep", "gold_denied", "gold_neutral_creep", "gold_boss", "gold_treasure", "gold_death_loss" };

    /// <summary>The <c>stats.*</c> fight columns (1.1), in <see cref="FightStats"/>' order; checked on a real match Dec 11, 2026.</summary>
    public static readonly string[] FightFields = { "player_damage", "boss_damage", "player_damage_taken", "shots_hit", "shots_missed" };

    /// <summary>The bulk call's extra player columns: the soul timeline, the souls by source, deaths and the fight numbers.</summary>
    public static string Columns => "stats.time_stamp_s,stats.net_worth," + string.Join(',', GoldFields.Select(f => "stats." + f)) +
                                    ",death_details.game_time_s,death_details.death_duration_s," +
                                    string.Join(',', FightFields.Select(f => "stats." + f)) + ",stats.creep_kills,stats.denies";

    /// <summary>
    /// Troopers killed and denies by 10:00 from the <c>stats.creep_kills</c> and <c>stats.denies</c> series (samples every
    /// 3 minutes early on, so 10:00 is read between 9:00 and 12:00); null without the series or before 10:00 was reached.
    /// Checked on a real match Dec 11, 2026.
    /// </summary>
    public static LaneCounts? ParseAt10(JsonElement player)
    {
        if (player.ValueKind != JsonValueKind.Object) return null;
        var times = SeriesOf(player, "time_stamp_s");
        var kills = SeriesOf(player, "creep_kills");
        var denies = SeriesOf(player, "denies");
        if (times is null || kills is null || denies is null) return null;
        int? At(List<long> values)
        {
            int n = Math.Min(times.Count, values.Count);
            const long ten = 600;
            for (int i = 0; i < n; i++)
            {
                if (times[i] < ten) continue;
                if (times[i] == ten || i == 0) return times[i] == ten ? (int)values[i] : null;
                double f = (double)(ten - times[i - 1]) / (times[i] - times[i - 1]);
                return (int)Math.Round(values[i - 1] + f * (values[i] - values[i - 1]));
            }
            return null; // the match ended before 10:00
        }
        return At(kills) is { } k && At(denies) is { } d ? new LaneCounts(k, d) : null;
    }

    /// <summary>A stat's whole series, in the flat (stats_x) or object-of-arrays shape; null when absent.</summary>
    private static List<long>? SeriesOf(JsonElement player, string field)
    {
        if (player.TryGetProperty("stats_" + field, out var flat) && flat.ValueKind == JsonValueKind.Array)
            return flat.EnumerateArray().Select(AsLong).ToList();
        if (player.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object
            && stats.TryGetProperty(field, out var arr) && arr.ValueKind == JsonValueKind.Array)
            return arr.EnumerateArray().Select(AsLong).ToList();
        if (player.TryGetProperty("stats", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            var rows = list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).OrderBy(x => Long(x, "time_stamp_s")).ToList();
            return rows.Count > 0 && rows.All(x => x.TryGetProperty(field, out _)) ? rows.Select(x => Long(x, field)).ToList() : null;
        }
        return null;
    }

    /// <summary>The fight numbers at the last sample; null when the player has none of the fight columns.</summary>
    public static FightStats? ParseFight(JsonElement player)
    {
        if (player.ValueKind != JsonValueKind.Object) return null;
        var values = FightFields.Select(f => LastOf(player, f)).ToArray();
        if (values.All(v => v is null)) return null;
        int V(int i) => values[i] ?? 0;
        return new FightStats(V(0), V(1), V(2), V(3), V(4));
    }

    /// <summary>
    /// The deaths, in time order: flat death_details_game_time_s / death_details_death_duration_s arrays (bulk call with
    /// extra_player_columns) or death_details[] of objects (single match, bulk without the columns). Null when the player
    /// has neither (a call without them); empty for a player who never died.
    /// </summary>
    public static IReadOnlyList<DeathRecord>? ParseDeaths(JsonElement player)
    {
        if (player.ValueKind != JsonValueKind.Object) return null;
        var deaths = new List<DeathRecord>();
        if (player.TryGetProperty("death_details_game_time_s", out var times) && times.ValueKind == JsonValueKind.Array)
        {
            var durations = player.TryGetProperty("death_details_death_duration_s", out var d) && d.ValueKind == JsonValueKind.Array
                ? d.EnumerateArray().Select(AsLong).ToList() : new List<long>();
            int i = 0;
            foreach (var t in times.EnumerateArray())
                deaths.Add(new DeathRecord(TimeSpan.FromSeconds(AsLong(t)), TimeSpan.FromSeconds(i < durations.Count ? durations[i++] : 0)));
        }
        else if (player.TryGetProperty("death_details", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
                deaths.Add(new DeathRecord(TimeSpan.FromSeconds(Long(x, "game_time_s")), TimeSpan.FromSeconds(Long(x, "death_duration_s"))));
        }
        else return null;
        deaths.Sort((a, b) => a.At.CompareTo(b.At));
        return deaths;
    }

    /// <summary>
    /// The souls by source at the last <c>stats</c> sample, in any of the three shapes <see cref="ParseSeries"/> reads;
    /// null when the player has none of the gold columns (an older cached answer, or a call without them).
    /// </summary>
    public static SoulSources? ParseSources(JsonElement player)
    {
        if (player.ValueKind != JsonValueKind.Object) return null;
        var values = new int?[GoldFields.Length];
        bool any = false;
        for (int i = 0; i < GoldFields.Length; i++)
        {
            values[i] = LastOf(player, GoldFields[i]);
            any |= values[i] is not null;
        }
        if (!any) return null;
        int V(int i) => values[i] ?? 0;
        return new SoulSources(V(0), V(1), V(2), V(3), V(4), V(5), V(6));
    }

    /// <summary>A stat's value at the last sample: flat stats_x arrays, a stats object of arrays, or a stats array of objects.</summary>
    private static int? LastOf(JsonElement player, string field)
    {
        if (player.TryGetProperty("stats_" + field, out var flat) && flat.ValueKind == JsonValueKind.Array)
            return flat.GetArrayLength() == 0 ? null : (int)AsLong(flat[flat.GetArrayLength() - 1]);
        if (!player.TryGetProperty("stats", out var stats)) return null;
        if (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty(field, out var arr) && arr.ValueKind == JsonValueKind.Array)
            return arr.GetArrayLength() == 0 ? null : (int)AsLong(arr[arr.GetArrayLength() - 1]);
        if (stats.ValueKind == JsonValueKind.Array && stats.GetArrayLength() > 0)
        {
            // The samples come in time order; take the latest anyway.
            var last = stats.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).MaxBy(x => Long(x, "time_stamp_s"));
            return last.ValueKind == JsonValueKind.Object && last.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? (int)AsLong(v) : null;
        }
        return null;
    }

    /// <summary>
    /// items[] of {item_id, game_time_s, sold_time_s} (the protobuf's own names, single match and, UNVERIFIED, the bulk
    /// call with include_player_items), or null when the player has no item list. Abilities share the list in the
    /// protobuf; the reader tells them apart by the assets, not here. sold_time_s 0 means never sold.
    /// </summary>
    public static IReadOnlyList<MatchItem>? ParseItems(JsonElement player)
    {
        if (player.ValueKind != JsonValueKind.Object || !player.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<MatchItem>();
        foreach (var i in items.EnumerateArray())
        {
            long id = Long(i, "item_id");
            if (id == 0) continue;
            long sold = Long(i, "sold_time_s");
            list.Add(new MatchItem(id, TimeSpan.FromSeconds(Long(i, "game_time_s")), sold > 0 ? TimeSpan.FromSeconds(sold) : null));
        }
        return list;
    }

    private static long Long(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? AsLong(v) : 0;
    private static int Int(JsonElement e, string name) => (int)Long(e, name);

    /// <summary>
    /// A team as the game numbers it (2 Amber, 3 Sapphire). The single-match call gives the proto's 0/1, the bulk call
    /// the enum's name ("Team0"/"Team1"); both mean the same two teams.
    /// </summary>
    private static int TeamNumber(JsonElement e, string name)
    {
        int t = e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            && v.GetString() is { } s && s.StartsWith("Team", StringComparison.Ordinal) && int.TryParse(s.AsSpan(4), out var n)
            ? n
            : Int(e, name);
        return t is 0 or 1 ? t + 2 : t;
    }

    /// <summary>Unix seconds in the single-match call, "yyyy-MM-dd HH:mm:ss" (UTC) in the bulk call.</summary>
    private static DateTimeOffset StartTime(JsonElement m)
    {
        if (m.TryGetProperty("start_time", out var v) && v.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(v.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at))
            return at;
        return DateTimeOffset.FromUnixTimeSeconds(Long(m, "start_time"));
    }
    /// <summary>game_mode as a number or, since mid-December 2026 in the bulk call, a name ("StreetBrawl").</summary>
    private static int? Mode(JsonElement m)
        => m.TryGetProperty("game_mode", out var v) ? v.ValueKind switch
        {
            JsonValueKind.Number => (int)AsLong(v),
            JsonValueKind.String => GameModes.Parse(v.GetString()),
            _ => null,
        } : null;

    private static int? NullableInt(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)AsLong(v) : null;

    private static long AsLong(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.TryGetInt64(out var l) ? l : (long)v.GetDouble(),
        JsonValueKind.String => long.TryParse(v.GetString(), out var l) ? l : 0,
        JsonValueKind.True => 1,
        _ => 0,
    };
}
