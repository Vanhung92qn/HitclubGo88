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
/// The C5 chat socket's pings (step C5 of docs/cong/THIET-KE-C5-DOI-B.md, D8): a generation-B page pings every 15 s and reconnects a chat
/// silent for 30 s, so its dialect has each PING answered with a PONG at once, the PONG every 30 s kept; a Sunwin page's PING is dropped,
/// as it always was.
/// </summary>
public sealed class C5ChatSocketPingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_c5_chat_that_answers_pings_tells_a_pong_for_each_at_once_and_its_pong_every_30_s_too()
    {
        var clock = new FakeTimeProvider();
        var (server, client) = SocketPair.Create();
        var chat = new C5ChatSocket(server, new Session(8, 80, "c5ping01", "c5ping1"), new NoRooms(), "xd_77786", clock, NullLogger.Instance, answersPing: true);
        var run = chat.RunAsync(Ct);

        await SendAsync(client, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", await ReceiveAsync(client));

        // Two pings, no time passed: a pong for each.
        await SendAsync(client, """{"type":"PING"}""");
        Assert.Equal("""{"type":"PONG"}""", await ReceiveAsync(client));
        await SendAsync(client, """{"type":"PING"}""");
        Assert.Equal("""{"type":"PONG"}""", await ReceiveAsync(client));

        // Thirty seconds of nothing: the pong of the keep-alive, as before.
        clock.Advance(C5ChatSocket.KeepAlive);
        Assert.Equal("""{"type":"PONG"}""", await ReceiveAsync(client));

        await CloseAsync(chat, client, run);
    }

    [Fact]
    public async Task A_c5_chat_that_does_not_answer_pings_drops_them_its_room_told_first()
    {
        var clock = new FakeTimeProvider();
        var (server, client) = SocketPair.Create();
        var chat = new C5ChatSocket(server, new Session(9, 90, "c5ping02", "c5ping2"), new NoRooms(), "bau_cua_77784", clock, NullLogger.Instance);
        var run = chat.RunAsync(Ct);

        await SendAsync(client, """{"type":"PING"}""");
        await SendAsync(client, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", await ReceiveAsync(client));

        await CloseAsync(chat, client, run);
    }

    private static async Task CloseAsync(C5ChatSocket chat, WebSocket client, Task run)
    {
        chat.LoginEnded();
        var close = await client.ReceiveAsync(new byte[256], Ct);
        Assert.Equal(WebSocketMessageType.Close, close.MessageType);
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

    /// <summary>A chat with no room registered.</summary>
    private sealed class NoRooms : ILivestreamChat
    {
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

        public void Wake()
        {
        }
    }
}
