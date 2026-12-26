using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Platform.Core.Identity;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// One Siêu Tốc MD5 socket (<c>urlSocketLodeSTMd5 + token</c>; docs/cong/go88/HOP-DONG-LO-DE.md §6): its player read from the URL before
/// the upgrade, it is told frame 100 of stream 1 at once, then the 200s and 201s of the stream it follows (<see cref="LoDeMd5Narrator"/>);
/// a 202 <c>{c, gid}</c> moves it to that stream and is answered with its 100. Every other text — the base's empty <c>cm_login</c>
/// (WSM:83-87), anything without a known <c>c</c> — is ignored. The client closes a socket it heard nothing on for 35 s (WSM:47, 123-127):
/// <c>{"c":0}</c> is sent after <see cref="KeepAlive"/> without a frame. Frames go out in order through one queue; a socket that does not
/// keep up with it is closed — the client opens another.
/// </summary>
internal sealed partial class LoDeMd5Socket(
    WebSocket socket, Session player, LoDeMd5Narrator narrator, LoDeMd5Options options, TimeProvider time, ILogger logger)
{
    /// <summary>Within the client's 35 s, with room for a slow line (§6.1).</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(15);

    /// <summary>How long a first 100 may wait for the board's first read, on a host just started.</summary>
    private static readonly TimeSpan WelcomeWait = TimeSpan.FromSeconds(5);

    private const int QueueLength = 64;

    private const int MostReceived = 4 * 1024;

    private const string KeepAliveFrame = """{"c":0}""";

    private readonly Channel<string> _out = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueLength) { SingleReader = true });
    private LoDeMd5Stream _stream = options.Streams[0];

    /// <summary>The stream it follows: the first (§6.2: 100 is for stream 1), then each 202's.</summary>
    public LoDeMd5Stream Stream => Volatile.Read(ref _stream);

    public Session Player => player;

    /// <summary>Queues a frame; a socket whose queue is full is closed (it would only fall further behind).</summary>
    public void Send(string frame)
    {
        if (!_out.Writer.TryWrite(frame) && _out.Writer.TryComplete())
        {
            Log.Behind(logger, player.PlayerId, QueueLength);
        }
    }

    /// <summary>The socket told to go: what was queued is sent first, then the close (the host drains).</summary>
    public Task CloseAsync(CancellationToken cancellationToken)
    {
        Close();
        return Task.CompletedTask;
    }

    /// <summary>The same, told by the login sweep: its login ended.</summary>
    public void Close() => _out.Writer.TryComplete();

    /// <summary>Runs the socket until it closes, the client goes, or the host aborts it.</summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        using var closing = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, closing.Token);
        var stop = linked.Token;
        if (await WelcomeAsync(Stream, stop) is { } first)
        {
            Send(first);
        }

        var sending = SendLoopAsync(closing, stop);
        try
        {
            await ReceiveLoopAsync(stop);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
        }
        finally
        {
            _out.Writer.TryComplete();
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Frame 100 of <paramref name="stream"/>, waiting for the board's first read on a host just started.</summary>
    private async Task<string?> WelcomeAsync(LoDeMd5Stream stream, CancellationToken stop)
    {
        var began = time.GetTimestamp();
        while (true)
        {
            if (narrator.WelcomeOf(stream) is { } welcome)
            {
                return welcome;
            }

            if (time.GetElapsedTime(began) >= WelcomeWait)
            {
                return null;
            }

            await Task.Delay(LoDeMd5Narrator.Poll, time, stop);
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken stop)
    {
        var buffer = new byte[MostReceived];
        while (socket.State == WebSocketState.Open && !stop.IsCancellationRequested)
        {
            var received = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (received == buffer.Length)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, "too big", stop);
                    return;
                }

                result = await socket.ReceiveAsync(buffer.AsMemory(received), stop);
                received += result.Count;
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            if (result.MessageType == WebSocketMessageType.Text && GameOf(buffer.AsSpan(0, received)) is { } gid
                && options.StreamOf(gid) is { } stream)
            {
                Volatile.Write(ref _stream, stream);
                if (await WelcomeAsync(stream, stop) is { } welcome)
                {
                    Send(welcome);
                }
            }
        }
    }

    /// <summary>The queue sent in order, <c>{"c":0}</c> after <see cref="KeepAlive"/> without a frame; the queue completed, the socket closed.</summary>
    private async Task SendLoopAsync(CancellationTokenSource closing, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                string frame;
                using (var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    quiet.CancelAfter(KeepAlive);
                    try
                    {
                        if (!await _out.Reader.WaitToReadAsync(quiet.Token))
                        {
                            break;
                        }

                        frame = await _out.Reader.ReadAsync(quiet.Token);
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    {
                        frame = KeepAliveFrame;
                    }
                }

                await socket.SendAsync(Encoding.UTF8.GetBytes(frame), WebSocketMessageType.Text, endOfMessage: true, stop);
            }

            if (socket.State == WebSocketState.Open)
            {
                using var left = new CancellationTokenSource(TimeSpan.FromSeconds(2), time);
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", left.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
        }
        finally
        {
            // The receive loop ends with it: a socket that cannot be written to is no socket.
            await closing.CancelAsync();
        }
    }

    /// <summary>The <c>gid</c> of a 202 <c>{c: 202, gid}</c> (SCH:60-66); null for any other text — the empty login, a frame of no known <c>c</c>.</summary>
    internal static int? GameOf(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
        {
            return null;
        }

        try
        {
            var reader = new Utf8JsonReader(text);
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("c", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var command) && command == 202
                && root.TryGetProperty("gid", out var gid) && gid.ValueKind == JsonValueKind.Number && gid.TryGetInt32(out var id)
                ? id
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Lô Đề MD5: player {PlayerId}'s socket fell {Frames} frames behind; it is closed, the client opens another")]
        public static partial void Behind(ILogger logger, long playerId, int frames);
    }
}
