using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// How a socket session closes when the client does not play along: it stops reading (its sends never complete) or it
/// sends on after the close was decided. A scripted socket stands for the client, so a send can take as long as the test
/// says — what the in-memory transport of SocketProtocolTests cannot do.
/// </summary>
public sealed class SocketCloseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_close_the_client_never_takes_is_cut_off_5_s_after_it_was_decided_while_frames_keep_coming()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = Timeout.InfiniteTimeSpan };
        var run = NewSession(socket, clock).RunAsync(Ct);

        // It stopped reading: the pong stays in the send for good.
        socket.Receive(Ping(1));
        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromSeconds(60));
        // "No login": the close is decided now, and waits behind the pong.
        await Task.Delay(200, Ct);

        // Frames keep coming — which postpones the WebSocket keep-alive for good (review round 4).
        for (var i = 0; i < 49; i++)
        {
            socket.Receive(Ping(i + 2));
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(2, Ct);
        }

        Assert.False(run.IsCompleted, "Cut off before the 5 s of grace had passed.");
        clock.Advance(TimeSpan.FromMilliseconds(100));

        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(socket.Aborted);
    }

    [Fact]
    public async Task Replies_queued_before_a_close_reach_the_client_ahead_of_the_close_frame_although_it_keeps_sending()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = TimeSpan.FromSeconds(1) };
        var session = NewSession(socket, clock);
        var run = session.RunAsync(Ct);

        // A slow reader: three pongs queued, the first in the send.
        for (var i = 1; i <= 3; i++)
        {
            socket.Receive(Ping(i));
        }

        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await Task.Delay(100, Ct);
        session.Evict();
        await Task.Delay(200, Ct);

        // Frames after the close was decided: round 3 kept reading on (and dropping) them — returning instead ended the
        // session and cancelled the writer in the middle of the last replies.
        for (var i = 4; i <= 6; i++)
        {
            socket.Receive(Ping(i));
            await Task.Delay(20, Ct);
        }

        for (var step = 0; step < 20 && socket.CloseSent is null; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(20, Ct);
        }

        Assert.Equal(["[6,1]", "[6,2]", "[6,3]"], socket.Sent.Select(frame => WireCodec.DecodeMessagePack(frame)!.ToJsonString()));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), socket.CloseSent);

        // The client answers the close: the session ends.
        socket.ReceiveClose();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(socket.Aborted);
    }

    [Theory]
    [InlineData("close")]       // the client's own close frame
    [InlineData("oversized")]   // a frame over 8 KB
    public async Task Replies_queued_before_a_close_reach_the_client_ahead_of_the_close_frame_whatever_ends_the_reading(string clientSends)
    {
        // Review P4.6 round 2 (E2): these end the read loop, and with it the session — under a close decided elsewhere
        // they ended it at once, and the writer was cancelled in the middle of the replies queued before that close.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = TimeSpan.FromSeconds(1) };
        var session = NewSession(socket, clock);
        var run = session.RunAsync(Ct);

        // A slow reader: three pongs queued, the first in the send.
        for (var i = 1; i <= 3; i++)
        {
            socket.Receive(Ping(i));
        }

        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await Task.Delay(100, Ct);
        session.Evict();
        await Task.Delay(200, Ct);
        if (clientSends == "close")
        {
            socket.ReceiveClose();
        }
        else
        {
            socket.ReceiveOversized();
        }

        await Task.Delay(200, Ct);
        for (var step = 0; step < 20 && socket.CloseSent is null; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(20, Ct);
        }

        Assert.Equal(["[6,1]", "[6,2]", "[6,3]"], socket.Sent.Select(frame => WireCodec.DecodeMessagePack(frame)!.ToJsonString()));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), socket.CloseSent);
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(socket.Aborted);
    }

    [Fact]
    public async Task A_close_decided_elsewhere_while_a_frame_is_read_lets_the_replies_queued_before_it_go_out()
    {
        // Review P4.6 round 1 (A2): between its closing check and the reply to the frame it read, the read loop found the
        // queue completed by a close decided elsewhere (the supervisor, a drain, an eviction). Its own close then decided
        // nothing, and it returned: the session's end cancelled the writer still sending the replies queued before.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = TimeSpan.FromSeconds(1) };
        var connection = new SocketConnection(socket, clock, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);
        var protocol = new ClosingElsewhereProtocol(connection);
        var run = connection.RunAsync(protocol, Ct);

        // A slow reader: three pongs queued, the first in the send. Then a frame whose turn closes elsewhere first.
        for (var i = 1; i <= 3; i++)
        {
            socket.Receive(Ping(i));
        }

        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        socket.Receive([6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 300 }]);
        await protocol.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await Task.Delay(200, Ct);

        for (var step = 0; step < 20 && socket.CloseSent is null; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(20, Ct);
        }

        Assert.Equal(["[6,1]", "[6,2]", "[6,3]"], socket.Sent.Select(frame => WireCodec.DecodeMessagePack(frame)!.ToJsonString()));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "replaced"), socket.CloseSent);
        socket.ReceiveClose();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(socket.Aborted);
    }

    [Theory]
    [InlineData("close")]       // the client's own close frame
    [InlineData("oversized")]   // a frame over 8 KB
    public async Task A_close_frame_stuck_in_the_send_is_cut_off_5_s_after_the_decision_whatever_the_client_sends(string clientSends)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        // Replies go out; the close frame never does (the client stopped reading right at the back-pressure boundary).
        using var socket = new ScriptedWebSocket(clock) { CloseTime = Timeout.InfiniteTimeSpan };
        var session = NewSession(socket, clock);
        var run = session.RunAsync(Ct);
        socket.Receive(Ping(1));
        await Task.Delay(100, Ct);
        session.Evict();
        await socket.CloseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // These end the read loop, and with it the session: round 4 then disarmed the cut-off, and the stuck send held the
        // session until the keep-alive (~50 s on Kestrel; for good on this socket) - review round 5.
        if (clientSends == "close")
        {
            socket.ReceiveClose();
        }
        else
        {
            socket.ReceiveOversized();
        }

        await Task.Delay(200, Ct);
        for (var i = 0; i < 49; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(2, Ct);
        }

        Assert.False(run.IsCompleted, "Cut off before the 5 s of grace had passed.");
        clock.Advance(TimeSpan.FromMilliseconds(100));

        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(socket.Aborted);
    }

    [Fact]
    public async Task A_close_the_read_loop_decides_is_cut_off_5_s_later_when_the_client_stopped_reading()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = Timeout.InfiniteTimeSpan };
        var run = NewSession(socket, clock).RunAsync(Ct);

        // The pong stays in the send; then a frame the client cannot have sent ({}): the read loop closes with 1007.
        socket.Receive(Ping(1));
        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        socket.ReceiveRaw([0x80]);
        await Task.Delay(200, Ct);
        for (var i = 0; i < 49; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(2, Ct);
        }

        Assert.False(run.IsCompleted, "Cut off before the 5 s of grace had passed.");
        clock.Advance(TimeSpan.FromMilliseconds(100));

        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(socket.Aborted);
    }

    [Fact]
    public async Task A_close_both_sides_completed_is_never_cut_off_while_the_session_is_slow_to_wind_down()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock);
        var identity = new BlockingCancelIdentity();
        var logs = new ListLogger();
        var session = new SocketSession(socket, identity, new NoLedger(), new SocketRegistry(), clock, logs, SunwinSocketDialect.Instance);
        var run = session.RunAsync(Ct);

        // A LogIn waits on a database whose cancellation blocks for 2 s (Npgsql's cancel request to a host that does not
        // answer), then the server closes and the client answers at once.
        socket.Receive([1, "MiniGame", "", "", new JsonObject { ["signature"] = "sg_any" }]);
        await identity.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        session.Evict();
        await socket.CloseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await Task.Delay(100, Ct);
        socket.ReceiveClose();

        // The session winds down slowly (the blocking callback) while the grace runs out.
        await Task.Delay(200, Ct);
        clock.Advance(TimeSpan.FromSeconds(6));
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // Round 5 kept the cut-off armed through the wind-down: it fired on a socket whose close had gone through, and
        // logged that the client never took it (review round 6).
        Assert.DoesNotContain("Socket cut off: the client did not take its close within the grace", logs.Lines);
        Assert.False(socket.Aborted);
    }

    [Fact]
    public async Task A_stuck_close_whose_cut_off_line_throws_is_still_aborted()
    {
        // Review P4.6 round 9 (A9-2): the cut-off's order — cancel, abort, then its line — was held by no test; with the line
        // between the cancel and the abort, a stuck close outlived a line that threw.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { CloseTime = Timeout.InfiniteTimeSpan };
        var session = new SocketSession(socket, new NoIdentity(), new NoLedger(), new SocketRegistry(), clock,
            new ThrowingLogger("Socket cut off: the client did not take its close within the grace"), SunwinSocketDialect.Instance);
        var run = session.RunAsync(Ct);
        socket.Receive(Ping(1));
        await Task.Delay(100, Ct);
        session.Evict();
        await socket.CloseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // The client's close: the read loop now waits for ours, no receive pending — only the abort ends the stuck send.
        socket.ReceiveClose();
        await Task.Delay(200, Ct);
        clock.Advance(TimeSpan.FromSeconds(6));

        await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.True(socket.Aborted);
    }

    [Fact]
    public async Task A_stuck_close_is_aborted_even_when_a_cancellation_callback_throws()
    {
        // Review P4.6 round 9 (A9-1): the cut-off cancelled, then aborted — a callback of the token that threw (another
        // thread's code) skipped the abort, and the stuck close lived on.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { CloseTime = Timeout.InfiniteTimeSpan };
        var handler = new ThrowingOnCancelHandler();
        var metrics = RealtimeMetrics.Unread;
        var database = new DatabaseWork(new NoLedger(), clock, new DatabaseGate(metrics, clock));
        var commands = new ZoneCommands([new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, null, false, handler)]);
        var balances = new BalanceReader(new NoLedger(), database, metrics, clock, NullLogger<BalanceReader>.Instance);
        var services = new SocketServices(SunwinSocketDialect.Instance, database, balances, commands, RetryJitter.None, metrics, new LobbyDirectory(), new TickerBoard(SunwinSocketDialect.Instance), new PlayerBudgets(clock),
            new BadgeQueue(metrics, clock, NullLogger<BadgeQueue>.Instance));
        var session = new SocketSession(socket, new NoIdentity(), new SocketRegistry(), clock, NullLogger.Instance, services);
        var run = session.RunAsync(Ct);
        socket.Receive([6, "Simms", "testPlugin", new JsonObject { ["cmd"] = 9001 }]);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        session.Evict();
        await socket.CloseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        socket.ReceiveClose();
        await Task.Delay(200, Ct);
        clock.Advance(TimeSpan.FromSeconds(6));

        var ended = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10), Ct));
        Assert.True(socket.Aborted, "the close frame stuck in the send was never aborted");
        Assert.Same(run, ended);
        // Its fault goes on after the release: never awaited, it was lost unobserved (review P4.6 round 10, A10-2).
        var fault = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.IsType<InvalidOperationException>(Assert.Single(fault.InnerExceptions));
    }

    [Fact]
    public async Task A_cancellation_callback_that_throws_at_the_teardown_has_its_fault_go_on_after_the_release()
    {
        // Review P4.6 round 10 (A10-2): the teardown's cancel, never awaited, lost a callback's fault unobserved — nothing
        // held "its fault goes on after the release" (round 9, A9-1).
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock);
        var handler = new ThrowingOnCancelHandler();
        var metrics = RealtimeMetrics.Unread;
        var database = new DatabaseWork(new NoLedger(), clock, new DatabaseGate(metrics, clock));
        var commands = new ZoneCommands([new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, null, false, handler)]);
        var balances = new BalanceReader(new NoLedger(), database, metrics, clock, NullLogger<BalanceReader>.Instance);
        var services = new SocketServices(SunwinSocketDialect.Instance, database, balances, commands, RetryJitter.None, metrics, new LobbyDirectory(), new TickerBoard(SunwinSocketDialect.Instance), new PlayerBudgets(clock),
            new BadgeQueue(metrics, clock, NullLogger<BadgeQueue>.Instance));
        var session = new SocketSession(socket, new NoIdentity(), new SocketRegistry(), clock, NullLogger.Instance, services);
        var run = session.RunAsync(Ct);
        socket.Receive([6, "Simms", "testPlugin", new JsonObject { ["cmd"] = 9001 }]);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // The client's close: the session ends, and its teardown cancels the token.
        socket.ReceiveClose();

        var fault = await Assert.ThrowsAsync<AggregateException>(() => run.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.IsType<InvalidOperationException>(Assert.Single(fault.InnerExceptions));
        Assert.False(socket.Aborted);
    }

    [Fact]
    public async Task The_cut_off_cancels_the_session_s_token_before_it_aborts()
    {
        // Review P4.6 round 10 (A10-2): the cancel first, so the loops see a cancellation they expect rather than the abort's
        // failure — held by no test: the cut-off almost always won the race either way.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { SendTime = Timeout.InfiniteTimeSpan };
        var run = NewSession(socket, clock).RunAsync(Ct);
        socket.Receive(Ping(1));
        await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromSeconds(60));
        await Task.Delay(200, Ct);
        // The read loop reads on, a receive pending, when the grace runs out.
        clock.Advance(TimeSpan.FromSeconds(6));

        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True(socket.Aborted);
        Assert.True(socket.ReceiveTokenCancelledAtAbort, "aborted while the session's token was not cancelled yet");
    }

    [Fact]
    public async Task An_eviction_meeting_a_close_already_on_its_way_is_not_told_as_replaced()
    {
        // Review P4.6 round 9 (A9-2): the reason is told only for the close this socket's supervisor sent; no test held it.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var socket = new ScriptedWebSocket(clock) { CloseTime = Timeout.InfiniteTimeSpan };
        var logs = new ListLogger();
        var session = new SocketSession(socket, new NoIdentity(), new NoLedger(), new SocketRegistry(), clock, logs, SunwinSocketDialect.Instance);
        var run = session.RunAsync(Ct);
        // {} is no frame: the read loop closes with 1007, its close frame stuck in the send.
        socket.ReceiveRaw([0x80]);
        await socket.CloseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // Another path asks for a close: not the one on its way.
        session.Evict();
        await Task.Delay(200, Ct);
        clock.Advance(TimeSpan.FromSeconds(6));
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Contains("Socket closed: a frame is not [type, zone, ...]", logs.Lines);
        Assert.DoesNotContain("Socket closed: a newer session of the same login took its place", logs.Lines);
    }

    /// <summary>A logger that throws on one line: the fault no path expects.</summary>
    private sealed class ThrowingLogger(string throwOn) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception) == throwOn)
            {
                throw new InvalidOperationException("The logger failed.");
            }
        }
    }

    /// <summary>A zone command whose work registers a cancellation callback that throws (P5: a game handler's bug).</summary>
    private sealed class ThrowingOnCancelHandler : IZoneCommandHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            _ = cancellationToken.Register(static () => throw new InvalidOperationException("a cancellation callback that throws"));
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    private static SocketSession NewSession(WebSocket socket, TimeProvider clock) =>
        new(socket, new NoIdentity(), new NoLedger(), new SocketRegistry(), clock, NullLogger.Instance, SunwinSocketDialect.Instance);

    /// <summary>
    /// On a zone frame: a close decided by another part of the host, as the supervisor's — not awaited, it runs up to its
    /// wait for the writer, the queue completed — then the frame's reply, into that queue.
    /// </summary>
    private sealed class ClosingElsewhereProtocol(SocketConnection connection) : ISocketProtocol
    {
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Closing? OnFrame(long type, string zone, JsonArray items, WebSocketMessageType codec)
        {
            _ = connection.CloseAsync(Closing.Replaced);
            Closed.TrySetResult();
            return connection.Reply(codec, [5, new JsonObject { ["cmd"] = 300 }]);
        }

        public async Task RunAsync(CancellationTokenSource stop)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token);
            }
            catch (OperationCanceledException)
            {
                // The session ended.
            }
        }

        public void InputEnded()
        {
        }

        public void Released()
        {
        }
    }

    /// <summary>A socket LogIn that waits for good, with a cancellation that blocks the canceller for 2 s.</summary>
    private sealed class BlockingCancelIdentity : IIdentityService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken)
        {
            await using var blocking = cancellationToken.Register(() => Thread.Sleep(2_000));
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The session's log lines.</summary>
    private sealed class ListLogger : ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception));
    }

    private static JsonArray Ping(long id) => [7, "Simms", id, 0];

    /// <summary>
    /// The client side, scripted: frames the test hands in are received in order; each send takes <see cref="SendTime"/>
    /// on the clock (<see cref="Timeout.InfiniteTimeSpan"/>: a client that stopped reading) unless cancelled or aborted.
    /// </summary>
    private sealed class ScriptedWebSocket(TimeProvider clock) : WebSocket
    {
        private readonly Channel<(WebSocketMessageType Type, byte[] Bytes, bool End)> _incoming = Channel.CreateUnbounded<(WebSocketMessageType, byte[], bool)>();
        private readonly ConcurrentQueue<byte[]> _sent = new();
        private readonly CancellationTokenSource _aborted = new();
        private WebSocketState _state = WebSocketState.Open;
        private WebSocketCloseStatus? _closeStatus;
        private CancellationToken _receiveToken;

        public TimeSpan SendTime { get; init; }

        /// <summary>How long the close frame's send takes; null: as long as any send (<see cref="SendTime"/>).</summary>
        public TimeSpan? CloseTime { get; init; }

        public TaskCompletionSource SendStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CloseStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<byte[]> Sent => [.. _sent];

        public (WebSocketCloseStatus Status, string? Reason)? CloseSent { get; private set; }

        public bool Aborted => _aborted.IsCancellationRequested;

        public override WebSocketCloseStatus? CloseStatus => _closeStatus;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => _state;

        public override string? SubProtocol => null;

        public void Receive(JsonArray frame) => _incoming.Writer.TryWrite((WebSocketMessageType.Binary, WireCodec.EncodeMessagePack(frame), true));

        public void ReceiveRaw(byte[] bytes) => _incoming.Writer.TryWrite((WebSocketMessageType.Binary, bytes, true));

        /// <summary>8 KB without the end of the message, then more: one frame over the limit.</summary>
        public void ReceiveOversized()
        {
            _incoming.Writer.TryWrite((WebSocketMessageType.Binary, new byte[SocketSession.MaxMessageBytes], false));
            _incoming.Writer.TryWrite((WebSocketMessageType.Binary, new byte[100], true));
        }

        public void ReceiveClose() => _incoming.Writer.TryWrite((WebSocketMessageType.Close, [], true));

        /// <summary>Whether the token of the receive pending was cancelled when the socket was first aborted.</summary>
        public bool? ReceiveTokenCancelledAtAbort { get; private set; }

        public override void Abort()
        {
            ReceiveTokenCancelledAtAbort ??= _receiveToken.IsCancellationRequested;
            _state = WebSocketState.Aborted;
            _aborted.Cancel();
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

        public override async Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            CloseStarted.TrySetResult();
            await TakeAsync(CloseTime ?? SendTime, cancellationToken);
            CloseSent = (closeStatus, statusDescription);
            _state = _state == WebSocketState.CloseReceived ? WebSocketState.Closed : WebSocketState.CloseSent;
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            _receiveToken = cancellationToken;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _aborted.Token);
            var (type, bytes, end) = await _incoming.Reader.ReadAsync(linked.Token);
            if (type == WebSocketMessageType.Close)
            {
                _closeStatus = WebSocketCloseStatus.NormalClosure;
                _state = _state == WebSocketState.CloseSent ? WebSocketState.Closed : WebSocketState.CloseReceived;
                return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true, WebSocketCloseStatus.NormalClosure, null);
            }

            bytes.CopyTo(buffer.AsSpan());
            return new WebSocketReceiveResult(bytes.Length, type, end);
        }

        public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            SendStarted.TrySetResult();
            await TakeAsync(SendTime, cancellationToken);
            _sent.Enqueue(buffer.ToArray());
        }

        public override void Dispose() => _aborted.Dispose();

        private async Task TakeAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _aborted.Token);
            await Task.Delay(duration, clock, linked.Token);
        }
    }

    /// <summary>These sessions never log in.</summary>
    private sealed class NoIdentity : IIdentityService
    {
        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
