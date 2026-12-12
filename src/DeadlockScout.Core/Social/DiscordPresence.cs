using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeadlockScout.Core.Social;

/// <summary>What the Discord status says (2.0): "In a match", the hero, and the elapsed time from the match clock's start.</summary>
public sealed record DiscordActivity(string Details, string? State, DateTimeOffset? Start);

/// <summary>
/// The Discord app's local connection (2.0): the frames its named pipe (<c>discord-ipc-0</c> to <c>-9</c>) takes and
/// the status payloads. Only the Discord app on this PC sees them; nothing is sent anywhere else. Pure.
/// </summary>
/// <remarks>
/// A frame is a little-endian opcode, a little-endian length, then that many bytes of UTF-8 JSON. The client says hello
/// with a handshake (<see cref="Handshake"/>), and Discord answers READY, or closes with an error (an unknown application
/// id is code 4000). A ping is answered with a pong carrying the same payload.
/// </remarks>
public static class DiscordPresence
{
    public const int OpHandshake = 0, OpFrame = 1, OpClose = 2, OpPing = 3, OpPong = 4;
    /// <summary>Discord listens on the first free of these pipe names.</summary>
    public static IEnumerable<string> PipeNames => Enumerable.Range(0, 10).Select(i => $"discord-ipc-{i}");
    /// <summary>A frame larger than this is not Discord's: the connection is dropped.</summary>
    public const int MaxFrame = 64 * 1024;

    public static byte[] Encode(int opcode, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), body.Length);
        body.CopyTo(frame, 8);
        return frame;
    }

    /// <summary>A frame's header: its opcode and body length; null when the length is out of bounds.</summary>
    public static (int Opcode, int Length)? Header(ReadOnlySpan<byte> header)
    {
        if (header.Length < 8) return null;
        int op = BinaryPrimitives.ReadInt32LittleEndian(header[..4]), length = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(4, 4));
        return length is < 0 or > MaxFrame ? null : (op, length);
    }

    public static string Handshake(string applicationId) => new JsonObject { ["v"] = 1, ["client_id"] = applicationId }.ToJsonString();

    /// <summary>The SET_ACTIVITY command; a null <paramref name="activity"/> clears the status.</summary>
    public static string SetActivity(int pid, DiscordActivity? activity, string nonce)
    {
        JsonObject? a = null;
        if (activity is not null)
        {
            a = new JsonObject { ["details"] = Trim(activity.Details) };
            if (!string.IsNullOrWhiteSpace(activity.State)) a["state"] = Trim(activity.State);
            if (activity.Start is { } start) a["timestamps"] = new JsonObject { ["start"] = start.ToUnixTimeSeconds() };
        }
        return new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject { ["pid"] = pid, ["activity"] = a },
            ["nonce"] = nonce,
        }.ToJsonString();
    }

    /// <summary>Discord takes 2 to 128 characters in a status line.</summary>
    private static string Trim(string s) => s.Length > 128 ? s[..128] : s.Length < 2 ? s.PadRight(2) : s;

    /// <summary>Whether a frame from Discord is its READY dispatch (the handshake was accepted).</summary>
    public static bool IsReady(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("evt", out var evt) && evt.ValueKind == JsonValueKind.String && evt.GetString() == "READY";
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The status for a match of yours: "In a match", the hero when known, the time from the clock's start (or from when it was seen).</summary>
    public static DiscordActivity InMatch(string? hero, DateTimeOffset? clockStart, DateTimeOffset detectedAt)
        => new("In a match", string.IsNullOrWhiteSpace(hero) ? null : hero, clockStart ?? detectedAt);
}
