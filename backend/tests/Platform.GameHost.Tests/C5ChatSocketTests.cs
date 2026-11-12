using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 live pages' chat socket (docs/THIET-KE-LIVE.md §6.2, C3b step 4), open and mute (Q7): the room it is asked for is empty, a
/// line of the page goes nowhere, a pong every 30 s keeps Bầu Cua from reconnecting a silent chat, and a login that ends closes it.
/// </summary>
public sealed class C5ChatSocketTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_room_is_empty_a_line_goes_nowhere_a_pong_comes_every_30_s_and_a_login_that_ends_closes_it()
    {
        var clock = new FakeTimeProvider();
        var (server, client) = SocketPair.Create();
        var chat = new C5ChatSocket(server, new Session(7, 70, "c5chat01", "c5chat1"), new NoRooms(), "bau_cua_77784", clock, NullLogger.Instance);
        var run = chat.RunAsync(Ct);

        await SendAsync(client, """{"type":"FRONT_MESSAGE","body":{"message":"xin chào","senderUserId":7,"type":"MESSAGE"}}""");
        await SendAsync(client, """{"type":"FRONT_ROOM_DATA"}""");
        // The line is dropped: the first thing told is the room, and it is empty.
        Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", await ReceiveAsync(client));

        // Thirty seconds of nothing: a pong, and another thirty after it.
        clock.Advance(C5ChatSocket.KeepAlive);
        Assert.Equal("""{"type":"PONG"}""", await ReceiveAsync(client));
        clock.Advance(C5ChatSocket.KeepAlive);
        Assert.Equal("""{"type":"PONG"}""", await ReceiveAsync(client));

        // Its login ends: closed with 1008, the page told why by its game socket.
        chat.LoginEnded();
        var close = await client.ReceiveAsync(new byte[256], Ct);
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.PolicyViolation), (close.MessageType, close.CloseStatus));
        await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    private static Task SendAsync(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, Ct);

    private static async Task<string> ReceiveAsync(WebSocket socket)
    {
        var buffer = new byte[4096];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var received = await socket.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal(WebSocketMessageType.Text, received.MessageType);
        return Encoding.UTF8.GetString(buffer, 0, received.Count);
    }

    /// <summary>A chat with no room registered: what a host serves before any lane registers its room.</summary>
    private sealed class NoRooms : ILivestreamChat
    {
        public int Wakes { get; private set; }

        public LivestreamChatRoom? RoomOf(short gameId) => null;

        public LivestreamChatRoom? RoomOfC5(string roomId) => null;

        public Task<LivestreamChatRefusal?> SayAsync(short gameId, Session session, string? written, CancellationToken cancellationToken) =>
            Task.FromResult<LivestreamChatRefusal?>(LivestreamChatRefusal.NoRoom);

        public void Tell(short gameId, string senderName, string text)
        {
        }

        public Task<IReadOnlyList<LivestreamChatLine>> RecentAsync(short gameId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LivestreamChatLine>>([]);

        public IDisposable Listen(short gameId, ILivestreamChatListener listener) => throw new InvalidOperationException("No room to listen to.");

        public void Wake() => Wakes++;
    }
}
