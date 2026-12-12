using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Lobby;
using Platform.Protocol;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The ticker push (cmd 104) is encoded once per frame type for every lobby (docs/THIET-KE-P4.md §4.8): each lobby encoding
/// it in its turn allocated ~335 MiB a change at 20,000 lobbies (review P4.6 round 1). With each lobby's own bell and news
/// mark (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): once per frame type and badge up to twenty unread, a bell past that encoded
/// for its lobby.
/// </summary>
public sealed class TickerBoardTests
{
    [Fact]
    public void The_push_of_one_set_of_lines_is_encoded_once_per_frame_type_and_shared()
    {
        var board = new TickerBoard(SunwinSocketDialect.Instance);
        board.Set(["Chào mừng", "Tin mới"]);

        var binary = board.Push(WebSocketMessageType.Binary, default);
        var text = board.Push(WebSocketMessageType.Text, default);

        Assert.Same(binary, board.Push(WebSocketMessageType.Binary, default));
        Assert.Same(text, board.Push(WebSocketMessageType.Text, default));
        Assert.NotSame(binary, text);
        // What each lobby was sent before, encoded in its turn.
        var expected = ServerFrames.MessagesAndNews(unread: 0, tickerLines: ["Chào mừng", "Tin mới"], newNews: 0);
        Assert.Equal(WireCodec.EncodeMessagePack(expected), Assert.Single(binary).Bytes);
        Assert.Equal(WireCodec.EncodeJson(expected), Assert.Single(text).Bytes);
    }

    [Fact]
    public void New_lines_get_a_push_of_their_own()
    {
        var board = new TickerBoard(SunwinSocketDialect.Instance);
        board.Set(["một"]);
        var before = board.Push(WebSocketMessageType.Binary, default);

        board.Set(["hai"]);

        var after = board.Push(WebSocketMessageType.Binary, default);
        Assert.NotSame(before, after);
        Assert.Equal(WireCodec.EncodeMessagePack(ServerFrames.MessagesAndNews(unread: 0, tickerLines: ["hai"], newNews: 0)), Assert.Single(after).Bytes);
    }

    [Fact]
    public void Each_bell_up_to_twenty_and_news_mark_gets_one_push_per_frame_type_shared_by_every_lobby_that_shows_it()
    {
        var board = new TickerBoard(SunwinSocketDialect.Instance);
        board.Set(["Chào mừng"]);
        var pushes = new HashSet<SocketConnection.Outgoing[]>(ReferenceEqualityComparer.Instance);

        foreach (var codec in new[] { WebSocketMessageType.Binary, WebSocketMessageType.Text })
        {
            for (var unread = 0; unread <= 20; unread++)
            {
                foreach (var newNews in new[] { false, true })
                {
                    var push = board.Push(codec, new InboxBadge(unread, newNews));

                    Assert.Same(push, board.Push(codec, new InboxBadge(unread, newNews)));
                    Assert.True(pushes.Add(push), $"the push of ({codec}, {unread}, {newNews}) is another badge's");
                    var expected = ServerFrames.MessagesAndNews(unread: unread, tickerLines: ["Chào mừng"], newNews: newNews ? 1 : 0);
                    Assert.Equal(codec == WebSocketMessageType.Binary ? WireCodec.EncodeMessagePack(expected) : WireCodec.EncodeJson(expected), Assert.Single(push).Bytes);
                }
            }
        }

        Assert.Equal(2 * 21 * 2, pushes.Count);
    }

    [Fact]
    public void A_bell_past_twenty_is_encoded_for_its_lobby_at_each_push_and_says_its_own_number()
    {
        var board = new TickerBoard(SunwinSocketDialect.Instance);
        board.Set(["Chào mừng"]);
        var shared = board.Push(WebSocketMessageType.Binary, new InboxBadge(20, NewNews: true));

        var first = board.Push(WebSocketMessageType.Binary, new InboxBadge(21, NewNews: true));
        var again = board.Push(WebSocketMessageType.Binary, new InboxBadge(21, NewNews: true));
        var many = board.Push(WebSocketMessageType.Text, new InboxBadge(1_000, NewNews: false));

        Assert.NotSame(first, again);
        var expected = WireCodec.EncodeMessagePack(ServerFrames.MessagesAndNews(unread: 21, tickerLines: ["Chào mừng"], newNews: 1));
        Assert.Equal(expected, Assert.Single(first).Bytes);
        Assert.Equal(expected, Assert.Single(again).Bytes);
        Assert.Equal(WireCodec.EncodeJson(ServerFrames.MessagesAndNews(unread: 1_000, tickerLines: ["Chào mừng"], newNews: 0)), Assert.Single(many).Bytes);
        // The shared pushes are left as they were.
        Assert.Same(shared, board.Push(WebSocketMessageType.Binary, new InboxBadge(20, NewNews: true)));
    }
}
