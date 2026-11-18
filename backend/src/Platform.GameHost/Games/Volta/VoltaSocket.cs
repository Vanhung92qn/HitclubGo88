using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// One Volta page's socket (docs/THIET-KE-VOLTA.md §B.5.6–§B.5.7): once a second the page is told what is due — its phases move only when a
/// frame comes (313: r006/VoltaPopup.ts:1190-1193; 325: r001/JVoltaController.ts:309-311) — and its text is answered (a ping its pong, a 325
/// bet its answer, one at a time in the order sent). Text frames (both pages read text: r004/VoltaBaseWebSocket.ts:147-153,
/// r003/JVoltaBaseWebSocket.ts:211-239). One writer, a bounded queue: a page too slow to take its frames is cut off. In the core's registry
/// of live sockets (<see cref="C5LiveSockets"/>): drained with 1012, closed when its login ends.
/// </summary>
/// <param name="frames">What is due this second (the 325 page's several types, a payout read from the database); null: nothing is told.</param>
/// <param name="answer">The answer to a text the page sent, or null for none.</param>
internal sealed partial class VoltaSocket(
    WebSocket socket, Session player, short gameId, Func<CancellationToken, ValueTask<IReadOnlyList<string>>>? frames,
    Func<string, CancellationToken, ValueTask<string?>> answer, TimeProvider time, ILogger logger)
    : IC5Socket
{
    /// <summary>A socket told one frame a second (or none) and answering at once — the 313 page's.</summary>
    public VoltaSocket(WebSocket socket, Session player, short gameId, Func<string?> frame, Func<string, string?> answer, TimeProvider time, ILogger logger)
        : this(socket, player, gameId, _ => ValueTask.FromResult<IReadOnlyList<string>>(frame() is { } text ? [text] : []),
            (text, _) => ValueTask.FromResult(answer(text)), time, logger)
    {
    }

    /// <summary>How often the page is told the board.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    /// <summary>The largest frame a page sends (a ping, a few bytes).</summary>
    public const int MostFrameBytes = 4096;

    private const int Queued = 64;

    private readonly Channel<(byte[]? Message, Closing? Close)> _outbox =
        Channel.CreateBounded<(byte[]? Message, Closing? Close)>(new BoundedChannelOptions(Queued) { SingleReader = true });

    private int _closing;

    public long PlayerId => player.PlayerId;

    public long LoginId => player.LoginId;

    /// <summary>Serves the socket until the page goes or a close is sent; then lets the writer finish within the grace.</summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
        var teller = TellLoopAsync(stop.Token);
        try
        {
            await ReadLoopAsync(stop.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            // The page went, or was cut off.
        }
        finally
        {
            Close(Closing.Normal);
            try
            {
                await writer.WaitAsync(SocketConnection.CloseGrace, time, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                socket.Abort();
            }

            await stop.CancelAsync().ConfigureAwait(false);
            await teller.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>A text frame for the page, behind what is queued. Any thread.</summary>
    public void Send(string text)
    {
        if (Volatile.Read(ref _closing) != 0)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite((Encoding.UTF8.GetBytes(text), null)) && Volatile.Read(ref _closing) == 0)
        {
            Log.TooSlow(logger, gameId, PlayerId);
            Interlocked.Exchange(ref _closing, 1);
            _outbox.Writer.TryComplete();
            socket.Abort();
        }
    }

    /// <summary>The socket's login ended (the bus): closed with 1008 — the page reconnects, its login's end takes it back to the lobby.</summary>
    public void LoginEnded() => Close(Closing.LoginEnded);

    /// <summary>Closes the socket once, after what is queued. Any thread.</summary>
    public void Close(Closing closing)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite((null, closing)))
        {
            socket.Abort();
        }

        _outbox.Writer.TryComplete();
    }

    private async Task TellLoopAsync(CancellationToken stop)
    {
        if (frames is null)
        {
            return;
        }

        using var timer = new PeriodicTimer(Every, time);
        do
        {
            foreach (var text in await frames(stop).ConfigureAwait(false))
            {
                Send(text);
            }
        }
        while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
    }

    private async Task ReadLoopAsync(CancellationToken stop)
    {
        var buffer = new byte[MostFrameBytes];
        while (socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                if (length == buffer.Length)
                {
                    Close(Closing.FrameTooBig);
                    return;
                }

                received = await socket.ReceiveAsync(buffer.AsMemory(length), stop).ConfigureAwait(false);
                length += received.Count;
            }
            while (!received.EndOfMessage && received.MessageType != WebSocketMessageType.Close);

            if (received.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            if (received.MessageType == WebSocketMessageType.Text
                && await answer(Encoding.UTF8.GetString(buffer, 0, length), stop).ConfigureAwait(false) is { } reply)
            {
                Send(reply);
            }
        }
    }

    private async Task WriteLoopAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var (message, close) in _outbox.Reader.ReadAllAsync(stop).ConfigureAwait(false))
            {
                if (close is { } closing)
                {
                    await socket.CloseOutputAsync(closing.Status, closing.Reason, stop).ConfigureAwait(false);
                    return;
                }

                await socket.SendAsync(message!, WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            socket.Abort();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta socket (game {GameId}, player {PlayerId}): too slow to take its frames; cut off")]
        public static partial void TooSlow(ILogger logger, short gameId, long playerId);
    }
}
