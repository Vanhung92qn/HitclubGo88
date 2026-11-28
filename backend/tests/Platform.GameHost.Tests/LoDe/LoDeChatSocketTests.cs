using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// The Lô Đề chat socket's queue, alone (part B3b): a warning the client may go without waits behind what is queued, and is dropped — the
/// socket kept — when the queue is full; a message of the room in its place cuts the socket off.
/// </summary>
public sealed class LoDeChatSocketTests
{
    [Fact]
    public void A_warning_is_dropped_when_the_queue_is_full_and_the_socket_is_kept_where_a_line_of_the_room_cuts_it_off()
    {
        // Never run: nothing takes from the queue, so it fills.
        using var socket = WebSocket.CreateFromStream(new MemoryStream(), isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.Zero);
        var chat = new LoDeChatSocket(socket, null!, null!, null!, null!, TimeProvider.System, NullLogger.Instance);
        var frame = "{}"u8.ToArray();

        for (var i = 0; i < LoDeChatSocket.SendQueueCapacity; i++)
        {
            Assert.True(chat.Offer(frame));
        }

        Assert.False(chat.Offer(frame));
        Assert.Equal(WebSocketState.Open, socket.State);

        chat.Send(frame);
        Assert.Equal(WebSocketState.Aborted, socket.State);
        Assert.False(chat.Offer(frame));
    }
}
