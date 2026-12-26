using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// One Number Game page's socket (<c>numbergame.socket</c>; docs/cong/go88/HOP-DONG-NUMBER-GAME.md §5). Unlike Keno's, which only
/// broadcasts, this one is REQUEST and RESPONSE per connection: every frame the page sends is an object with exactly one command member
/// plus <c>key</c> (a constant of the client the server does not read), and every answer is an object with exactly one member, which the
/// page reads by <c>Object.keys(e)[0]</c> (NGC:523). A frame the game does not serve is passed over in silence — the socket is NOT closed
/// (§5): the page never opens another by itself while it is on the screen. Kept alive by the protocol's pings: no text frame is sent to
/// keep it, the page parses every one as JSON (NGC:521). Frames are answered one at a time, in the order they came.
/// 🔴 A frame's body is never logged: it carries the session (§2.3). Only the command's name and the ids it names may be said.
/// </summary>
internal sealed partial class NumberGameSocket(WebSocket socket, TimeProvider time, ILogger logger)
{
    /// <summary>The largest frame a page sends: a bet, the longest, is a few hundred bytes.</summary>
    public const int MostFrameBytes = 4096;

    private const int Queued = 32;

    private readonly Channel<(byte[]? Message, Closing? Close)> _outbox =
        Channel.CreateBounded<(byte[]? Message, Closing? Close)>(new BoundedChannelOptions(Queued) { SingleReader = true });

    private int _closing;

    /// <summary>Answers a page's frame, or returns null to pass it over in silence.</summary>
    internal delegate Task<JsonObject?> Answer(string command, JsonElement body, CancellationToken cancellationToken);

    /// <summary>Serves the socket until the page goes or a close is sent; then lets the writer finish within the grace.</summary>
    public async Task RunAsync(Answer answer, CancellationToken aborted)
    {
        ArgumentNullException.ThrowIfNull(answer);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
        try
        {
            await ReadLoopAsync(answer, stop.Token).ConfigureAwait(false);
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

    /// <summary>
    /// The one command a frame carries, and its body: the first member that is an object and is not <c>key</c> (NGC:370-431). Null when
    /// the frame is not an object, or carries no such member — those are passed over.
    /// </summary>
    public static (string Command, JsonElement Body)? CommandOf(JsonElement frame)
    {
        if (frame.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var member in frame.EnumerateObject())
        {
            if (member.Value.ValueKind == JsonValueKind.Object && !string.Equals(member.Name, "key", StringComparison.Ordinal))
            {
                return (member.Name, member.Value);
            }
        }

        return null;
    }

    private async Task ReadLoopAsync(Answer answer, CancellationToken stop)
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

            if (received.MessageType != WebSocketMessageType.Text)
            {
                continue;
            }

            if (await AnsweredAsync(answer, buffer.AsMemory(0, length), stop).ConfigureAwait(false) is { } reply)
            {
                Send(Encoding.UTF8.GetBytes(reply.ToJsonString()));
            }
        }
    }

    private static async Task<JsonObject?> AnsweredAsync(Answer answer, ReadOnlyMemory<byte> text, CancellationToken stop)
    {
        string command;
        JsonElement body;
        try
        {
            using var frame = JsonDocument.Parse(text);
            if (CommandOf(frame.RootElement) is not var (name, given))
            {
                return null;
            }

            (command, body) = (name, given.Clone());
        }
        catch (JsonException)
        {
            return null;
        }

        return await answer(command, body, stop).ConfigureAwait(false);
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Number game 609 socket: too slow to take its frames; cut off")]
        public static partial void TooSlow(ILogger logger);
    }
}
