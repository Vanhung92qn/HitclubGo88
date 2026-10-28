using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Cluster;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.LoDe;

/// <summary>
/// One Lô Đề chat room of this host (docs/HOP-DONG-LO-DE.md §2.11, §3.10): its sockets, the lines it keeps for a
/// <c>fetchChatBox</c>, and what reaches the sockets from outside —
/// <list type="bullet">
/// <item><b>The drain</b> (a participant of <see cref="SocketDrain"/>): a socket admitted from then on is closed at once, and every
///   open one is closed with 1012 at a moment drawn within <see cref="SocketDrain.Window"/>; the client reconnects on its own
///   (LDSTWebSocketHandler.ts:101-108: three tries, five seconds apart), to the other colour.</item>
/// <item><b>login.ended</b>, <b>player.locked</b>: the sockets of those logins closed. Chat moves no money: the bus, fast and never
///   sure, is enough.</item>
/// </list>
/// The room and its lines are this host's, as Sicbo's table chat is (SicboRoom): a line reaches the sockets of the host it was
/// told on, and a restart begins with none. Not game.chat_message (V007): its lines are at most 50 characters, and the client
/// takes 150 (its EditBox, lodesieutoc.scene).
/// </summary>
internal sealed partial class LoDeChatRoom(string name, TimeProvider time, IClusterBus bus, ILogger<LoDeChatRoom> logger)
    : IHostedService, IDrainParticipant, IClusterSubscriber
{
    /// <summary>The lines a <c>fetchChatBox</c> is answered with, oldest first.</summary>
    public const int Kept = 30;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    private readonly Lock _lock = new();
    private readonly HashSet<LoDeChatSocket> _sockets = [];
    private readonly Queue<LoDeChatLine> _lines = new(Kept);
    private bool _draining;
    private IDisposable? _subscription;

    /// <summary>The room's name on the wire (LDSTWebSocketHandler.ts:28: "lodesieutoc_new").</summary>
    public string Name => name;

    public bool IsDraining
    {
        get
        {
            lock (_lock)
            {
                return _draining;
            }
        }
    }

    /// <summary>A socket of the room until disposed; one that joins while the host drains is closed at once.</summary>
    public IDisposable Join(LoDeChatSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        bool draining;
        lock (_lock)
        {
            _sockets.Add(socket);
            draining = _draining;
        }

        if (draining)
        {
            socket.Close(Closing.ServiceRestart);
        }

        return new Membership(this, socket);
    }

    /// <summary>A line told to the room: kept, and sent to every socket of the room that has logged in — its writer's own too.</summary>
    public void Tell(string fromUser, string text)
    {
        var line = new LoDeChatLine(fromUser, LoDeChatLine.MessageOf(text));
        var frame = JsonSerializer.SerializeToUtf8Bytes(new ChatFrame("chat", name, line.FromUser, line.Message), Json);
        LoDeChatSocket[] hearing;
        lock (_lock)
        {
            if (_lines.Count == Kept)
            {
                _lines.Dequeue();
            }

            _lines.Enqueue(line);
            hearing = [.. _sockets.Where(socket => socket.IsLoggedIn)];
        }

        foreach (var socket in hearing)
        {
            socket.Send(frame);
        }
    }

    /// <summary>The answer of a <c>fetchChatBox</c>: the kept lines, oldest first (LDSTChatController.ts:39-53).</summary>
    public byte[] HistoryFrame()
    {
        LoDeChatLine[] lines;
        lock (_lock)
        {
            lines = [.. _lines];
        }

        return JsonSerializer.SerializeToUtf8Bytes(new HistoryFrameBody("fetchChatBox", name, lines), Json);
    }

    /// <summary>Subscribed HERE, before the host serves.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = bus.Subscribe(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        LoDeChatSocket[] sockets;
        lock (_lock)
        {
            _draining = true;
            sockets = [.. _sockets];
        }

        Log.Draining(logger, name, sockets.Length, SocketDrain.Window.TotalSeconds);
        await Task.WhenAll(sockets.Select(async socket =>
        {
            // No money decision depends on it: System.Random is right here.
            await Task.Delay(SocketDrain.Window * Random.Shared.NextDouble(), time, cancellationToken);
            socket.Close(Closing.ServiceRestart);
        }));
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case LoginsEnded ended:
                var logins = ended.LoginIds.ToHashSet();
                foreach (var socket in Of(s => s.IsLoggedIn && logins.Contains(s.LoginId)))
                {
                    socket.Close(Closing.LoginEnded);
                }

                break;

            case PlayerLocked locked:
                foreach (var socket in Of(s => s.IsLoggedIn && s.PlayerId == locked.PlayerId))
                {
                    socket.Close(Closing.LoginEnded);
                }

                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: a socket whose login ended unseen only chats on, and moves no money.</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private LoDeChatSocket[] Of(Func<LoDeChatSocket, bool> match)
    {
        lock (_lock)
        {
            return [.. _sockets.Where(match)];
        }
    }

    private void Leave(LoDeChatSocket socket)
    {
        lock (_lock)
        {
            _sockets.Remove(socket);
        }
    }

    private sealed class Membership(LoDeChatRoom room, LoDeChatSocket socket) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                room.Leave(socket);
            }
        }
    }

    /// <summary>LDSTChatController.ts:56-60: <c>{command: "chat", roomName, fromUser, message}</c>.</summary>
    private sealed record ChatFrame(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("roomName")] string RoomName,
        [property: JsonPropertyName("fromUser")] string FromUser,
        [property: JsonPropertyName("message")] string Message);

    /// <summary>LDSTWebSocketHandler.ts:78-80 checks <c>roomName</c>; LDSTChatController.ts:39-53 reads <c>messages[]</c>.</summary>
    private sealed record HistoryFrameBody(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("roomName")] string RoomName,
        [property: JsonPropertyName("messages")] IReadOnlyList<LoDeChatLine> Messages);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining Lô Đề chat room {Room}: {Count} socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, string room, int count, double windowSeconds);
    }
}

/// <summary>
/// One line of a room as the client reads it: <c>{fromUser, message}</c>, the message a JSON text <c>{"chatContent": …}</c>
/// that the client parses again (LDSTChatController.ts:43-49, 57-58). Written by the host, never the client's text passed on.
/// </summary>
internal sealed record LoDeChatLine(
    [property: JsonPropertyName("fromUser")] string FromUser,
    [property: JsonPropertyName("message")] string Message)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    public static string MessageOf(string text) => JsonSerializer.Serialize(new Content(text), Json);

    private sealed record Content([property: JsonPropertyName("chatContent")] string ChatContent);
}
