using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// One C6 socket, speaking the Centrifuge client protocol v2 in JSON (docs/cong/go88/HOP-DONG-AZTEC.md §3). Of that
/// protocol the client uses four things and nothing else, so four things is what this answers:
/// <list type="number">
/// <item><c>connect</c>, whose reply carries the player (<c>uid</c>, <c>avatar</c>, <c>main_balance</c>) — GM:862-876.</item>
/// <item><c>subscribe</c> to the channel named by that <c>uid</c> — AC:259-265, GM:876.</item>
/// <item>a publication on that channel whenever the wallet moves, read for <c>main_balance</c> alone — GM:968-977.</item>
/// <item>the ping: the server sends an empty object every <see cref="PingEvery"/> and the client answers one back.</item>
/// </list>
/// It is NOT a Centrifugo: no history, no presence, no recovery, no token refresh, no client-side subscription tokens.
/// <para>
/// The frames are newline-joined JSON objects in one text message, in both directions (T833/centrifuge.js:2484-2496, the
/// JSON codec: <c>encodeCommands</c> joins with "\n", <c>decodeReplies</c> trims and splits on it).
/// </para>
/// </summary>
internal sealed partial class C6Socket : IDisposable
{
    /// <summary>
    /// What the connect reply advertises and what the pings are actually sent at. The client waits this plus its own slack
    /// (10 s by default) before it calls the transport dead (centrifuge.js <c>_waitServerPing</c>).
    /// </summary>
    public static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(25);

    /// <summary>A socket that has not sent its <c>connect</c> by then is closed: it is the first thing a client sends.</summary>
    public static readonly TimeSpan ConnectWithin = TimeSpan.FromSeconds(15);

    /// <summary>The most bytes one message from the client may carry; its longest is a connect of a few hundred.</summary>
    private const int MostMessageBytes = 8 * 1024;

    /// <summary>Centrifugo's own code for a command that needs a login the server would not give.</summary>
    private const int PermissionDenied = 103;

    /// <summary>Centrifugo's own code for a command this server does not implement.</summary>
    private const int NotAvailable = 108;

    private readonly WebSocket _socket;
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _lock = new();
    private readonly HashSet<string> _channels = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private Session? _player;
    private int _disposed;

    public C6Socket(WebSocket socket, TimeProvider time, ILogger logger)
    {
        _socket = socket;
        _time = time;
        _logger = logger;
    }

    /// <summary>The login that connected, once it has; 0 while the socket has not connected.</summary>
    public long PlayerId => _player?.PlayerId ?? 0;

    /// <summary>The login the token named, for the login sweep.</summary>
    public long LoginId => _player?.LoginId ?? 0;

    /// <summary>Whether this socket has been asked to close, by the drain, by the bus, or by running out.</summary>
    public bool Closing => Volatile.Read(ref _disposed) != 0 || _closing.IsCancellationRequested;

    /// <summary>
    /// Runs the socket until the client goes, the host drains, or the read fails. <paramref name="connect"/> authenticates
    /// the token the <c>connect</c> command carries and reads what its reply must carry.
    /// </summary>
    public async Task RunAsync(Func<string, CancellationToken, Task<C6Connected?>> connect, CancellationToken hostStopping)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(hostStopping, _closing.Token);
        var cancellationToken = linked.Token;
        var pinging = Task.CompletedTask;
        // A socket that has not connected by then is closed: connect is the first thing a Centrifuge client sends, and one
        // that never does is holding a place of the host's cap for nothing.
        using var unconnected = _time.CreateTimer(_ => { if (_player is null) { Close(); } }, null, ConnectWithin, Timeout.InfiniteTimeSpan);
        try
        {
            var buffer = new byte[MostMessageBytes];
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = await ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                foreach (var line in message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var connected = await AnswerAsync(line, connect, cancellationToken).ConfigureAwait(false);
                    if (connected && pinging.IsCompleted)
                    {
                        pinging = PingAsync(cancellationToken);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The host is stopping, or the socket was closed from the other side of this class.
        }
        catch (WebSocketException)
        {
            // The client went without a closing handshake; nothing to say back.
        }
        catch (Exception ex)
        {
            Log.SocketFailed(_logger, ex);
        }
        finally
        {
            await _closing.CancelAsync().ConfigureAwait(false);
            try
            {
                await pinging.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The ping loop stops with the socket.
            }
        }
    }

    /// <summary>The channels this socket has subscribed to: what a publication reaches it by.</summary>
    public bool Listening(string channel)
    {
        lock (_lock)
        {
            return _channels.Contains(channel);
        }
    }

    /// <summary>
    /// A wallet pushed on the player's own channel. Fire and forget: a socket that cannot take it is closed.
    /// <para>
    /// 🔴 <paramref name="gold"/> is what the player is to be SHOWN, which is not always what the ledger holds:
    /// <see cref="C6Sockets.Stepped"/> holds the win of a step back until the client has played it out. The figure a
    /// decision is made on is never this one -- every spin is decided in its own ledger transaction.
    /// </para>
    /// </summary>
    public void BalanceChanged(long playerId, long gold)
    {
        var channel = ChannelOf(playerId);
        if (!Listening(channel))
        {
            return;
        }

        var push = new JsonObject
        {
            ["push"] = new JsonObject
            {
                ["channel"] = channel,
                ["pub"] = new JsonObject { ["data"] = new JsonObject { ["main_balance"] = gold } },
            },
        };
        _ = SendQuietlyAsync(push);
    }

    /// <summary>
    /// The socket closed from this side: the client reconnects by itself unless its login ended.
    /// <para>
    /// 🔴 Harmless once the socket has run out. The drain takes a list of the sockets and closes them up to ten seconds
    /// later, and the bus closes one from its own thread, so by the time either calls this the socket may have finished and
    /// disposed; cancelling a disposed source throws, and one throw there failed the WHOLE drain of a deploy because one
    /// player had just left (the portal lead's reading of the door, 28/12). The same reaches here from
    /// <see cref="SendQuietlyAsync"/>, which catches that very exception and then calls this.
    /// </para>
    /// </summary>
    public void Close()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _closing.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It ran out between that read and this line; the socket is closed either way.
        }
    }

    /// <summary>The channel a player's publications go on: the <c>uid</c> the connect reply gave, which is what the client subscribes to.</summary>
    public static string ChannelOf(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _closing.Cancel();
        _closing.Dispose();
        _sending.Dispose();
    }

    /// <summary>One command answered. Returns whether the socket is now connected (its first <c>connect</c> was taken).</summary>
    private async Task<bool> AnswerAsync(
        string line,
        Func<string, CancellationToken, Task<C6Connected?>> connect,
        CancellationToken cancellationToken)
    {
        JsonObject? command;
        try
        {
            command = JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            command = null;
        }

        if (command is null)
        {
            Close();
            return false;
        }

        // The client's own pong: an empty object, nothing to answer.
        if (command.Count == 0)
        {
            return false;
        }

        var id = command["id"] is JsonValue value && value.TryGetValue<int>(out var asked) ? asked : 0;
        if (command["connect"] is JsonObject asking)
        {
            if (_player is not null)
            {
                await ReplyAsync(Error(id, NotAvailable, "already connected"), cancellationToken).ConfigureAwait(false);
                return false;
            }

            // A token that is not a string is no token: read it without throwing, rather than logging a warning and
            // answering the same 103 by a longer road.
            var token = asking["token"] is JsonValue given && given.TryGetValue<string>(out var sent) ? sent : string.Empty;
            var connected = token.Length == 0 ? null : await connect(token, cancellationToken).ConfigureAwait(false);
            if (connected is null)
            {
                await ReplyAsync(Error(id, PermissionDenied, "permission denied"), cancellationToken).ConfigureAwait(false);
                Close();
                return false;
            }

            _player = connected.Player;
            await ReplyAsync(
                new JsonObject
                {
                    ["id"] = id,
                    ["connect"] = new JsonObject
                    {
                        ["client"] = Guid.NewGuid().ToString(),
                        ["ping"] = (int)PingEvery.TotalSeconds,
                        ["pong"] = true,
                        ["data"] = new JsonObject
                        {
                            ["uid"] = ChannelOf(connected.Player.PlayerId),
                            ["avatar"] = connected.Avatar,
                            ["main_balance"] = connected.Balance,
                        },
                    },
                },
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (command["subscribe"] is JsonObject subscribing)
        {
            var channel = subscribing["channel"] is JsonValue named && named.TryGetValue<string>(out var asOne) ? asOne : string.Empty;
            // 🔴 A socket subscribes to ITS OWN channel and no other: the wallet of one player never reaches another's.
            if (_player is null || !string.Equals(channel, ChannelOf(_player.PlayerId), StringComparison.Ordinal))
            {
                await ReplyAsync(Error(id, PermissionDenied, "permission denied"), cancellationToken).ConfigureAwait(false);
                return false;
            }

            lock (_lock)
            {
                _channels.Add(channel);
            }

            await ReplyAsync(new JsonObject { ["id"] = id, ["subscribe"] = new JsonObject() }, cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (id > 0)
        {
            await ReplyAsync(Error(id, NotAvailable, "not available"), cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>The server ping: an empty reply, every <see cref="PingEvery"/>, from the moment the socket connects.</summary>
    private async Task PingAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(PingEvery, _time);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await ReplyAsync([], cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The socket is going.
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException)
        {
            Close();
        }
    }

    private static JsonObject Error(int id, int code, string message) => new()
    {
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message, ["temporary"] = false },
    };

    private async Task SendQuietlyAsync(JsonObject reply)
    {
        try
        {
            await ReplyAsync(reply, _closing.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            Close();
        }
    }

    private async Task ReplyAsync(JsonObject reply, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(reply.ToJsonString(C6Wire.Json));
        await _sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>One whole message, however many frames it came in; null when the client closed or sent one too long.</summary>
    private async Task<string?> ReadAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (true)
        {
            var part = await _socket.ReceiveAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            read += part.Count;
            if (part.EndOfMessage)
            {
                return Encoding.UTF8.GetString(buffer.AsSpan(0, read));
            }

            if (read >= buffer.Length)
            {
                return null;
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C6 socket ended on an error")]
        public static partial void SocketFailed(ILogger logger, Exception exception);
    }
}

/// <summary>What a <c>connect</c> was answered with: the login it named, and what its reply tells the client about them.</summary>
internal sealed record C6Connected(Session Player, string Avatar, long Balance);
