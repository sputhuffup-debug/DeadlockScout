using System.IO;
using System.IO.Pipes;
using System.Text;
using DeadlockScout.Core.Abstractions;
using DeadlockScout.Core.Settings;
using DeadlockScout.Core.Social;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeadlockScout.App.Services;

/// <summary>
/// The Discord status (2.0), off by default (<c>discord.status</c>): "In a match · Haze" with the time since the match
/// clock started, through the Discord app's local pipe on this PC, and cleared when the match ends. Only your own matches
/// (never a spectated one) and only the hero you play; nothing is sent anywhere but the Discord app. When Discord is not
/// running it tries again every minute while there is a status to show.
/// </summary>
public sealed class DiscordStatusService : BackgroundService
{
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);

    private readonly AssetCatalog _assets;
    private readonly IOptionsMonitor<ScoutSettings> _settings;
    private readonly ILogger<DiscordStatusService> _log;
    private readonly SemaphoreSlim _changed = new(0);
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly object _gate = new();
    private bool _inMatch;
    private string? _hero;
    private DateTimeOffset? _clock;
    private DateTimeOffset _seen;

    private NamedPipeClientStream? _pipe;
    private DiscordActivity? _sent;
    private bool _cleared = true;
    private string? _refusedId;

    public DiscordStatusService(IMatchDetector detector, AssetCatalog assets, IOptionsMonitor<ScoutSettings> settings, ILogger<DiscordStatusService> log)
    {
        _assets = assets;
        _settings = settings;
        _log = log;
        detector.MatchStarted += c =>
        {
            if (c.Spectating) return;
            lock (_gate) { _inMatch = true; _seen = c.DetectedAt; _clock = null; }
            Kick();
        };
        detector.HeroLocked += h =>
        {
            lock (_gate) _hero = _assets.HeroIdByClassName(h) is { } id ? _assets.HeroName(id) : null;
            Kick();
        };
        detector.ClockStarted += t => { lock (_gate) _clock = t; Kick(); };
        detector.MatchEnded += _ => { lock (_gate) { _inMatch = false; _hero = null; _clock = null; } Kick(); };
        settings.OnChange(_ => Kick());
    }

    private void Kick()
    {
        if (_changed.CurrentCount == 0) _changed.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await _changed.WaitAsync(Retry, ct).ConfigureAwait(false);
                var s = _settings.CurrentValue.Discord;
                if (!s.Status || string.IsNullOrWhiteSpace(s.ApplicationId))
                {
                    await ClearAndCloseAsync().ConfigureAwait(false);
                    continue;
                }
                DiscordActivity? want;
                lock (_gate) want = _inMatch ? DiscordPresence.InMatch(_hero, _clock, _seen) : null;
                if (want is null ? _cleared : want == _sent && _pipe is { IsConnected: true }) continue;
                if (want is null && _pipe is not { IsConnected: true }) { _cleared = true; _sent = null; continue; } // nothing on Discord to clear
                if (!await EnsureConnectedAsync(s.ApplicationId.Trim(), ct).ConfigureAwait(false)) continue;
                if (await SendAsync(DiscordPresence.OpFrame, DiscordPresence.SetActivity(Environment.ProcessId, want, Guid.NewGuid().ToString("N")), ct).ConfigureAwait(false))
                {
                    _sent = want;
                    _cleared = want is null;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { Close(); }
    }

    /// <summary>Connects to the first Discord pipe that answers and says hello; false when Discord is not running or refused.</summary>
    private async Task<bool> EnsureConnectedAsync(string applicationId, CancellationToken ct)
    {
        if (_pipe is { IsConnected: true }) return true;
        Close();
        if (_refusedId == applicationId) return false; // Discord said no to this id: not again until it changes
        foreach (var name in DiscordPresence.PipeNames)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(ConnectTimeout);
                    await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
                }
                _pipe = pipe;
                if (!await SendAsync(DiscordPresence.OpHandshake, DiscordPresence.Handshake(applicationId), ct).ConfigureAwait(false)) return false;
                (int Opcode, string Json)? reply;
                using (var answer = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    answer.CancelAfter(HandshakeTimeout);
                    reply = await ReadFrameAsync(pipe, answer.Token).ConfigureAwait(false);
                }
                if (reply is { Opcode: DiscordPresence.OpFrame } r && DiscordPresence.IsReady(r.Json))
                {
                    _log.LogInformation("Discord status connected ({Pipe})", name);
                    _ = Task.Run(() => ReadLoopAsync(pipe, ct), ct);
                    return true;
                }
                if (reply is { Opcode: DiscordPresence.OpClose }) _refusedId = applicationId;
                _log.LogWarning("Discord refused the status: {Reply}", reply?.Json ?? "no answer");
                Close();
                return false;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) // nothing on this pipe, or no answer to the hello
            {
                if (_pipe == pipe) { Close(); return false; }
                pipe.Dispose();
            }
            catch (IOException) { pipe.Dispose(); if (_pipe == pipe) _pipe = null; }
        }
        _log.LogDebug("Discord is not running; the status waits for it");
        return false;
    }

    /// <summary>Reads what Discord sends after the hello: answers pings, and lets go when it closes.</summary>
    private async Task ReadLoopAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && await ReadFrameAsync(pipe, ct).ConfigureAwait(false) is { } frame)
            {
                if (frame.Opcode == DiscordPresence.OpPing) await SendAsync(DiscordPresence.OpPong, frame.Json, ct).ConfigureAwait(false);
                else if (frame.Opcode == DiscordPresence.OpClose) break;
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        if (_pipe == pipe)
        {
            _log.LogInformation("Discord status disconnected");
            Close();
            Kick(); // reconnect when there is a status to show
        }
    }

    private static async Task<(int Opcode, string Json)?> ReadFrameAsync(Stream pipe, CancellationToken ct)
    {
        var header = new byte[8];
        await pipe.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        if (DiscordPresence.Header(header) is not { } h) return null;
        var body = new byte[h.Length];
        await pipe.ReadExactlyAsync(body, ct).ConfigureAwait(false);
        return (h.Opcode, Encoding.UTF8.GetString(body));
    }

    private async Task<bool> SendAsync(int opcode, string json, CancellationToken ct)
    {
        if (_pipe is not { } pipe) return false;
        await _write.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await pipe.WriteAsync(DiscordPresence.Encode(opcode, json), ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Close();
            return false;
        }
        finally { _write.Release(); }
    }

    private async Task ClearAndCloseAsync()
    {
        if (_pipe is { IsConnected: true } && !_cleared)
            await SendAsync(DiscordPresence.OpFrame, DiscordPresence.SetActivity(Environment.ProcessId, null, Guid.NewGuid().ToString("N")), CancellationToken.None).ConfigureAwait(false);
        Close();
        _refusedId = null;
    }

    private void Close()
    {
        var pipe = _pipe;
        _pipe = null;
        _sent = null;
        _cleared = true; // Discord drops a status when its pipe closes
        pipe?.Dispose();
    }

    public override void Dispose()
    {
        Close();
        _changed.Dispose();
        _write.Dispose();
        base.Dispose();
    }
}
