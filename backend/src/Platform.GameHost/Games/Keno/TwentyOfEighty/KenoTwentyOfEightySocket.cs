using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// One Keno page's socket (<c>kenoSocket</c>; docs/cong/go88/HOP-DONG-KENO.md §5): a channel every page is told the same frames on —
/// <c>created_game</c>, <c>game_result</c> — none of a player's own, so it asks no login and trusts no <c>member_id</c>. The page's
/// <c>{"connect": …}</c> is read and left; its <c>{"disconnect": …}</c> (it leaves the screen, never closing the socket itself: KC:1010-1017)
/// closes the socket, or every visit would leave one open. Kept alive by the protocol's pings (the accept's keep-alive): no text frame is sent
/// to keep it, the page parses every one as JSON (KC:365). One writer, a bounded queue: a page too slow to take its frames is cut off.
/// </summary>
internal sealed partial class KenoTwentyOfEightySocket(WebSocket socket, TimeProvider time, ILogger logger)
{
    /// <summary>The largest frame a page sends (<c>{"connect":"123"}</c>, a few bytes).</summary>
    public const int MostFrameBytes = 4096;

    private const int Queued = 64;

    private readonly Channel<(byte[]? Message, Closing? Close)> _outbox =
        Channel.CreateBounded<(byte[]? Message, Closing? Close)>(new BoundedChannelOptions(Queued) { SingleReader = true });

    private int _closing;

    /// <summary>Serves the socket until the page goes, says it leaves, or a close is sent; then lets the writer finish within the grace.</summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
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
        }
    }

    /// <summary>A text frame for the page, behind what is queued. Any thread; the bytes are not copied, nor changed after.</summary>
    public void Send(byte[] text)
    {
        if (Volatile.Read(ref _closing) != 0)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite((text, null)) && Interlocked.Exchange(ref _closing, 1) == 0)
        {
            Log.TooSlow(logger);
            _outbox.Writer.TryComplete();
            socket.Abort();
        }
    }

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

    /// <summary>Whether a page's text says it leaves: a JSON object with a <c>disconnect</c> member (KC:1083-1085).</summary>
    public static bool SaysItLeaves(ReadOnlySpan<byte> text)
    {
        try
        {
            var reader = new Utf8JsonReader(text);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("disconnect"u8))
                {
                    return true;
                }

                // On a member's name: moves past its value, whatever it holds.
                reader.Skip();
            }
        }
        catch (JsonException)
        {
        }

        return false;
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

            if (received.MessageType == WebSocketMessageType.Text && SaysItLeaves(buffer.AsSpan(0, length)))
            {
                Close(Closing.Normal);
                return;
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno 2415 socket: too slow to take its frames; cut off")]
        public static partial void TooSlow(ILogger logger);
    }
}
