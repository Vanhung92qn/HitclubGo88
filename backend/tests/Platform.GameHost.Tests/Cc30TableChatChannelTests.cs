using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Bots;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// A cc30 table may keep its chat in a group — and so on a channel — of its own. Most bundles chat on the table's own
/// channel under the table's id, and those tables pass no group and change in no way. Rồng Hổ 3919 does not:
/// gameState3919.js:145-148 turns the language filter on, so BTGameStateTable3919.js:160-162 opens
/// presence-&lt;tableId&gt;-vi and BTGameState3919.js:1886-1918 sends and expects <c>groupId</c> "&lt;tableId&gt;-vi". A
/// line in the bare table group reaches nobody there, and the client says nothing about it.
/// </summary>
public sealed class Cc30TableChatChannelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 3, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A table that passes no group chats exactly where it did before: its own id, its own channel — and its seats need no
    /// line of their own, because <see cref="ICc30Member.SendChat"/> has a default body that sends down
    /// <see cref="ICc30Member.SendTable"/>. That default is what leaves Sicbo 407, Sicbo Dragon 2407 and Baccarat 420 alone.
    /// </summary>
    [Fact]
    public void A_table_without_a_group_of_its_own_chats_on_its_own_channel()
    {
        var table = new TestRoom("3998000001");
        Assert.Equal("3998000001", table.ChatGroup);
        Assert.Equal(table.TableNamespace, table.ChatNamespace);
        Assert.Equal("/p-3998000001", table.ChatNamespace);

        var member = new PlainSeat();
        Seat(table, member);
        table.Tell(994_158, "Người chơi", "xin chào");

        var line = Assert.Single(member.Table);
        Assert.Contains("/p-3998000001", line, StringComparison.Ordinal);
        Assert.Equal("3998000001", GroupOf(table.ChatHistory()[0]!));
    }

    /// <summary>A table with a group of its own names it, and rides the channel of THAT group, not of the table.</summary>
    [Fact]
    public void A_group_of_its_own_moves_the_line_and_the_channel_together()
    {
        var table = new TestRoom("3919-1", chatGroup: "3919-1-vi");
        Assert.Equal("3919-1-vi", table.ChatGroup);
        Assert.Equal("/p-3919-1", table.TableNamespace);
        Assert.Equal("/p-3919-1-vi", table.ChatNamespace);

        var member = new ChatChannelSeat();
        Seat(table, member);
        table.Tell(994_158, "Người chơi", "xin chào");

        // The seat overrides SendChat, as the Rồng Hổ 3919 session does: the line goes out on the chat channel alone.
        Assert.Empty(member.Table);
        var line = Assert.Single(member.ChatOnly);
        Assert.Contains("/p-3919-1-vi,", line, StringComparison.Ordinal);
        Assert.DoesNotContain("/p-3919-1,", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 The group is on the <c>get-chat-history</c> too: the client asks with it and reads it back on every line. A line
    /// whose group is not the one it asked for is dropped where the chat is filtered by language, so every line the history
    /// gives carries the table's group as it is now.
    /// </summary>
    [Fact]
    public void Every_line_of_the_history_names_the_group_the_client_asked_for()
    {
        var table = new TestRoom("3919-1", chatGroup: "3919-1-vi");
        Seat(table, new ChatChannelSeat());
        table.Tell(994_158, "Người chơi", "một");
        table.Tell(778_001, "Khách", "hai");

        var history = table.ChatHistory();
        Assert.Equal(2, history.Count);
        Assert.All(history, line => Assert.Equal(table.ChatGroup, GroupOf(line!)));
    }

    /// <summary>
    /// 🔴 And on the lines read back from the room's tail after a restart: those were written under whatever group the host
    /// of the day used, and a stale one would be dropped without a word. The stamp on the way out is what makes them land —
    /// what the tail keeps is left as it was said.
    /// </summary>
    [Fact]
    public async Task A_line_kept_across_a_restart_is_given_the_group_the_table_uses_now()
    {
        var clock = new FakeTimeProvider(T0);
        var store = new Store
        {
            // What a host before this change wrote: the bare table id, which this bundle's client would now drop.
            Kept =
            [
                new ChatTailLine("old:1", T0.AddSeconds(-60), Line("3919-1", "cũ")),
                new ChatTailLine("old:2", T0.AddSeconds(-30), Line("3919-1", "cũ nữa")),
            ],
        };
        var tails = new BotChatTails(store, clock, NullLogger<BotChatTails>.Instance, "host");
        var table = new TestRoom("3919-1", chatGroup: "3919-1-vi", tails: tails, clock: clock);
        Seat(table, new ChatChannelSeat());
        table.Tell(994_158, "Người chơi", "mới");

        await table.RestoreChatAsync(Ct);

        var history = table.ChatHistory();
        Assert.Equal(["cũ", "cũ nữa", "mới"], history.Select(line => Text(line!)));
        Assert.All(history, line => Assert.Equal("3919-1-vi", GroupOf(line!)));

        // The tail keeps what was said: only what goes out to a client is stamped.
        await tails.WriteAsync(Ct);
        var written = Assert.Single(store.Merges);
        Assert.Equal(["3919-1", "3919-1", "3919-1-vi"], written.Select(line => GroupOf(line.Body)));
    }

    private static void Seat(TestRoom table, ICc30Member member) =>
        table.Join(member, new PlayerBalances(member.PlayerId, 500_000_000, 1, 0, 1));

    private static JsonObject Line(string group, string text) => new()
    {
        ["senderName"] = "Khách cũ",
        ["content"] = "1" + Cc30Wire.ChatIdSeparator + text,
        ["groupId"] = group,
        ["av"] = "Avatar1",
    };

    private static string? GroupOf(JsonNode line) => (string?)line["groupId"];

    private static string Text(JsonNode line)
    {
        var content = (string)line["content"]!;
        return content[(content.IndexOf(Cc30Wire.ChatIdSeparator, StringComparison.Ordinal) + Cc30Wire.ChatIdSeparator.Length)..];
    }

    // The namespace rides the first packet of a group in the clear (Cc30CodecTests).
    private static string TextOf(Cc30WireMessage[] group) => Encoding.UTF8.GetString(group[0].Payload.Span);

    /// <summary>A table of no game: what every cc30 table shares, with a chat group when its bundle wants one.</summary>
    private sealed class TestRoom(string tableId, string? chatGroup = null, BotChatTails? tails = null, FakeTimeProvider? clock = null)
        : Cc30Table(new Cc30Clock(clock ?? new FakeTimeProvider(T0)), 2_507, "3919", tableId, 5, tails, null, chatGroup);

    /// <summary>A seat of a table whose chat is the table's: it writes no <c>SendChat</c>, so the default body carries it.</summary>
    private sealed class PlainSeat : ICc30Member
    {
        public List<string> Table { get; } = [];

        public long PlayerId => 994_158;

        public string DisplayName => "Người chơi";

        public string Avatar => "Avatar3";

        public void SendTable(Cc30WireMessage[] group) => Table.Add(TextOf(group));

        public void SendPrivate(string eventName, JsonNode data, string serviceId)
        {
        }

        public void SendVersioned(string eventName, Func<long, JsonNode> build)
        {
        }
    }

    /// <summary>A seat of a table whose chat has a channel of its own: it writes <c>SendChat</c> and queues it there.</summary>
    private sealed class ChatChannelSeat : ICc30Member
    {
        public List<string> Table { get; } = [];

        public List<string> ChatOnly { get; } = [];

        public long PlayerId => 994_158;

        public string DisplayName => "Người chơi";

        public string Avatar => "Avatar3";

        public void SendTable(Cc30WireMessage[] group) => Table.Add(TextOf(group));

        public void SendChat(Cc30WireMessage[] group) => ChatOnly.Add(TextOf(group));

        public void SendPrivate(string eventName, JsonNode data, string serviceId)
        {
        }

        public void SendVersioned(string eventName, Func<long, JsonNode> build)
        {
        }
    }

    private sealed class Store : IChatTailStore
    {
        public List<IReadOnlyList<ChatTailLine>> Merges { get; } = [];

        public IReadOnlyList<ChatTailLine> Kept { get; init; } = [];

        public Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken) =>
            Task.FromResult(Kept);

        public Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken)
        {
            Merges.Add(lines);
            return Task.CompletedTask;
        }
    }
}
