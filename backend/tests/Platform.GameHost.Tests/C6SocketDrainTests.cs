using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C6 door's drain, and the one way it used to break: <see cref="C6Socket.Close"/> is called long after the drain took
/// its list of sockets — up to ten seconds later, each socket at its own drawn moment — and from the bus's thread besides, so
/// by then a socket may have finished and disposed. Cancelling a disposed source throws, and one throw there failed the
/// WHOLE drain of a deploy because one player had just left (the portal lead's reading of the door, 28/12).
/// </summary>
public sealed class C6SocketDrainTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>🔴 A socket that runs out INSIDE the drain's window leaves the drain to finish, every other socket closed.</summary>
    [Fact]
    public async Task A_socket_that_runs_out_inside_the_drain_window_still_lets_the_drain_finish()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var sockets = new C6Sockets(clock, NullLogger<C6Sockets>.Instance);
        var leaving = new C6Socket(new SpentSocket(), clock, NullLogger.Instance);
        var staying = new C6Socket(new SpentSocket(), clock, NullLogger.Instance);
        var leavingHere = sockets.Join(leaving);
        using var stayingHere = sockets.Join(staying);
        Assert.Equal(2, sockets.Count);

        // The drain takes its list and waits; the player leaves while it waits, and their socket runs out.
        var drain = sockets.DrainAsync(Ct);
        leavingHere.Dispose();
        leaving.Dispose();
        Assert.Equal(1, sockets.Count);

        clock.Advance(SocketDrain.Window + TimeSpan.FromSeconds(1));
        await drain;                                    // and it finishes rather than throwing
        Assert.True(staying.Closing, "the socket that stayed was not closed by the drain");
    }

    /// <summary>A socket admitted once the host drains is closed at once, disposed or not.</summary>
    [Fact]
    public async Task A_socket_that_joins_while_the_host_drains_is_closed_at_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var sockets = new C6Sockets(clock, NullLogger<C6Sockets>.Instance);
        var drain = sockets.DrainAsync(Ct);
        clock.Advance(SocketDrain.Window + TimeSpan.FromSeconds(1));
        await drain;

        using var late = new C6Socket(new SpentSocket(), clock, NullLogger.Instance);
        using var here = sockets.Join(late);
        Assert.True(late.Closing, "a socket admitted during the drain was left open");
    }

    /// <summary>
    /// And the bus's own reasons to close a socket — a login ended, a player locked, a wallet told — are harmless on one
    /// that has run out: they all reach <see cref="C6Socket.Close"/> from a thread of their own.
    /// </summary>
    [Fact]
    public void The_bus_closing_a_socket_that_has_run_out_is_harmless()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var sockets = new C6Sockets(clock, NullLogger<C6Sockets>.Instance);
        var socket = new C6Socket(new SpentSocket(), clock, NullLogger.Instance);
        var here = sockets.Join(socket);
        here.Dispose();
        socket.Dispose();

        socket.Close();                                                 // twice over, as two reasons would
        socket.Close();
        sockets.EndLogins(new HashSet<long> { socket.LoginId, 7 });
        sockets.EndPlayer(socket.PlayerId);
        Assert.Equal(0, sockets.Count);
    }

    /// <summary>A socket that was never connected and never written to: enough to stand in a book and be closed.</summary>
    private sealed class SpentSocket : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => WebSocketState.Open;

        public override string? SubProtocol => null;

        public override void Abort()
        {
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override void Dispose()
        {
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) =>
            Task.FromCanceled<WebSocketReceiveResult>(new CancellationToken(canceled: true));

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
