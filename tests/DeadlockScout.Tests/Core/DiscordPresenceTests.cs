using System.Text;
using System.Text.Json;
using DeadlockScout.Core.Social;

namespace DeadlockScout.Tests.Core;

public class DiscordPresenceTests
{
    [Fact]
    public void A_frame_is_opcode_length_then_json()
    {
        var frame = DiscordPresence.Encode(DiscordPresence.OpHandshake, DiscordPresence.Handshake("123"));
        Assert.Equal((0, frame.Length - 8), DiscordPresence.Header(frame.AsSpan(0, 8)));
        Assert.Equal("{\"v\":1,\"client_id\":\"123\"}", Encoding.UTF8.GetString(frame, 8, frame.Length - 8));
        // A length out of bounds is not Discord's.
        Assert.Null(DiscordPresence.Header(new byte[] { 1, 0, 0, 0, 255, 255, 255, 127 }));
    }

    [Fact]
    public void The_status_says_the_match_the_hero_and_the_time()
    {
        var start = new DateTimeOffset(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);
        using var set = JsonDocument.Parse(DiscordPresence.SetActivity(42, DiscordPresence.InMatch("Haze", start, start.AddMinutes(-2)), "n1"));
        var args = set.RootElement.GetProperty("args");
        Assert.Equal("SET_ACTIVITY", set.RootElement.GetProperty("cmd").GetString());
        Assert.Equal(42, args.GetProperty("pid").GetInt32());
        var activity = args.GetProperty("activity");
        Assert.Equal("In a match", activity.GetProperty("details").GetString());
        Assert.Equal("Haze", activity.GetProperty("state").GetString());
        Assert.Equal(start.ToUnixTimeSeconds(), activity.GetProperty("timestamps").GetProperty("start").GetInt64());

        // No hero yet: no state line; no clock yet: the time from when the match was seen.
        var early = DiscordPresence.InMatch(null, null, start);
        Assert.Equal((null, (DateTimeOffset?)start), (early.State, early.Start));

        // Clearing sends a null activity.
        using var clear = JsonDocument.Parse(DiscordPresence.SetActivity(42, null, "n2"));
        Assert.Equal(JsonValueKind.Null, clear.RootElement.GetProperty("args").GetProperty("activity").ValueKind);

        Assert.True(DiscordPresence.IsReady("{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{}}"));
        Assert.False(DiscordPresence.IsReady("{\"code\":4000,\"message\":\"Invalid Client ID\"}"));
    }
}
