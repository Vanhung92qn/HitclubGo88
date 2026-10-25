using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// Two tabs of one player at one seat (docs/THIET-KE-P6.md §5.9 "Hai tab", check V34; seam 3,
/// <see cref="ITableRooms.IsSeatedAt"/>): the newer socket takes the seat and the one before is told nothing; a room
/// command that then comes on the socket that lost the seat closes it (1012) — its page reconnects, is sent back and
/// takes the seat over — instead of vanishing with its player's turn. Nothing closes while nobody presses anything, and
/// a command from a socket whose player holds no seat there (any more), or whose own JoinRoom is still on its way, is
/// only dropped and counted.
/// </summary>
public sealed class RoomTwoTabsTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_tab_that_lost_its_seat_to_another_is_told_nothing_its_first_room_command_closes_it_and_its_join_back_takes_the_seat_over_again(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (first, same) = await host.SitAsync(1002, LowCardPays.Id, json);
        Assert.Equal(tableId, same);
        host.PastQuiet();
        await host.SettleAsync(owner, first);

        // A second tab of the guest: sent back to its seat by lr, it joins and takes the seat over.
        using var second = await host.ConnectAsync(1002, json);
        Assert.Equal(tableId, (long)(await RoomHost.LogInAsync(second))["lr"]!["rid"]!);
        Assert.Equal(tableId, await RoomHost.JoinAsync(second, tableId));
        host.PastQuiet();
        await host.SettleAsync(owner, first, second);

        // The seat is the second tab's: its "ready" is heard, and the first tab reads nothing of the table any more —
        // nor a word that it was replaced (told "you left", two tabs would take the seat from each other for ever).
        var read = first.Seen.Count;
        await second.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, first, second);
        Assert.Equal(second.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);
        Assert.Single(second.Of(TableWire.Ready));
        Assert.Equal(read, first.Seen.Count);
        Assert.Equal(0, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.SeatNotBound));

        // The player looks at the first tab and presses a button there. Dropped in silence, the move would be lost and the
        // turn with it: the socket is closed instead, and the press is the one thing lost.
        var moves = host.Bench.Meter.Sum("tables.moves");
        await first.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        Assert.Equal(((WebSocketCloseStatus)1012, "seat not bound"), await first.ClosedAsync());
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.SeatNotBound));
        Assert.Equal(1, host.Logs.Count(line => line.StartsWith($"Socket closed: a room command for room {tableId} came on a socket that is not bound to the seat its player holds there", StringComparison.Ordinal)));
        await host.SettleAsync(owner, second);
        Assert.Equal(moves, host.Bench.Meter.Sum("tables.moves"));

        // Its page reconnects, is sent back, and its join takes the seat over: now the second tab is the one without it —
        // the table hears the tab that came back, and the second reads nothing more.
        using var back = await host.ConnectAsync(1002, json);
        Assert.Equal(tableId, (long)(await RoomHost.LogInAsync(back))["lr"]!["rid"]!);
        Assert.Equal(tableId, await RoomHost.JoinAsync(back, tableId));
        host.PastQuiet();
        await host.SettleAsync(owner, second, back);
        var (seen, passed) = (second.Seen.Count, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Passed));
        await back.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, second, back);
        Assert.Equal(passed + 1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Passed));
        Assert.Equal(seen, second.Seen.Count);
        Assert.Equal(WebSocketState.Open, second.Socket.State);

        // One seat row and one seat all along: nobody at the table ever saw the guest leave or sit down again.
        Assert.Equal(2, host.Bench.Store.OpenSeats);
        Assert.DoesNotContain(owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2);
        Assert.Empty(owner.OfType(4));
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task While_nobody_presses_anything_the_gateway_does_nothing_about_two_tabs_no_close_no_word_and_nothing_asked_of_the_tables_for_a_minute(bool json)
    {
        // The gateway's half of "two tabs never take the seat from each other on their own" (probe S10): the rule acts on
        // a room command, and on nothing else — not on time, not on a ping. (What a waiting table does with its seats
        // over a minute is its frame's own policy, and has its own tests.)
        var rooms = new ScriptedRooms();
        var asked = 0;
        rooms.OnIsSeatedAt = (_, _) =>
        {
            Interlocked.Increment(ref asked);
            return true;
        };
        await using var host = await RoomHost.StartAsync(rooms);
        var (first, _, firstWatch) = await host.BindAsync(rooms, 1001, 5001, json);
        var (second, _, _) = await host.BindAsync(rooms, 1001, 5001, json);

        // As a table does when a newer socket takes a seat: the binding before is over without a word to its socket.
        firstWatch.Cancel();
        await host.SettleAsync(first, second);
        var (readFirst, readSecond) = (first.Seen.Count, second.Seen.Count);

        // A minute, each page pinging every five seconds as a visible tab does.
        for (var beat = 1; beat <= 12; beat++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(5));
            foreach (var client in new[] { first, second })
            {
                await client.SendAsync(ClientFrames.Ping(beat));
                Assert.Equal($"[6,{beat}]", (await client.NextAsync()).ToJsonString());
            }
        }

        await host.SettleAsync(first, second);
        Assert.All([first, second], client => Assert.Equal(WebSocketState.Open, client.Socket.State));
        Assert.Equal((readFirst + 12, readSecond + 12), (first.Seen.Count, second.Seen.Count));
        Assert.Equal(2, rooms.Joins.Count);
        Assert.Empty(rooms.Leaves);
        Assert.Empty(rooms.DetachedBindings);
        Assert.Equal(0, Volatile.Read(ref asked));

        // Then the player presses a button in the first tab: asked once, closed.
        await first.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        Assert.Equal(((WebSocketCloseStatus)1012, "seat not bound"), await first.ClosedAsync());
        Assert.Equal(1, Volatile.Read(ref asked));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Whether_its_player_holds_a_seat_there_is_asked_when_the_command_is_handled_never_remembered_a_seat_that_is_gone_closes_nothing(bool json)
    {
        var rooms = new ScriptedRooms();
        var asked = new List<(long PlayerId, long TableId)>();
        var seated = false;
        rooms.OnIsSeatedAt = (playerId, tableId) =>
        {
            asked.Add((playerId, tableId));
            return seated;
        };
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await host.BindAsync(rooms, 1001, 5001, json);

        // A bound socket is asked nothing: its command goes to its table.
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(client);
        Assert.Single(rooms.Told);
        Assert.Empty(asked);

        // The table takes the seat away: the page keeps its socket a moment longer, and what its player still taps comes
        // from a socket bound to nothing, of a player who holds no seat there — dropped and counted, never a close: a
        // close would make the page reconnect in the middle of its change of scene (probe S8).
        watch.Seal(binding, ClientFrames.Wire(TableFrames.LeaveAccepted()));
        await host.SettleAsync(client);
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(client);
        Assert.Equal([(1001L, 5001L)], asked);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal(WebSocketState.Open, client.Socket.State);

        // Asked again at the next command, of the room that one names: the answer of a moment ago is not kept.
        seated = true;
        await client.SendAsync(ClientFrames.Room(5002, 900));
        Assert.Equal(((WebSocketCloseStatus)1012, "seat not bound"), await client.ClosedAsync());
        Assert.Equal([(1001L, 5001L), (1001L, 5002L)], asked);
        Assert.Single(rooms.Told);
    }

    [Fact]
    public async Task A_room_command_handled_while_a_join_of_its_own_socket_for_that_room_is_on_its_way_is_dropped_and_closes_nothing()
    {
        // After a reconnect in the result phase the page's old end-of-round timer sends its command on the new socket
        // before the snapshot of its join back (probe S9-c): its player holds the seat, its socket is not bound yet.
        var rooms = new ScriptedRooms { OnIsSeatedAt = (_, _) => true };
        var held = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(held.Task);
        rooms.OnJoin = async (request, _) =>
        {
            await answer.Task;
            return rooms.Accept(request);
        };
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001);

        // The socket's work loop waits for a table (a leave it could not serve at once): what comes meanwhile waits.
        await client.SendAsync(ClientFrames.Leave(5009));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 1, () => "The leave never reached the tables.");

        // The command first, its socket's own join for that room right behind it — and a command for ANOTHER room.
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await client.SendAsync(ClientFrames.Join(5001));
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        held.SetResult(RoomLeave.RefusedWhilePlaying);
        Assert.Equal(4L, (long)(await client.NextAsync())[0]!);

        // The join is with its table by now, and the page sends once more before its answer: read unbound, handled bound.
        await StagedClock.InRealTimeAsync(() => rooms.Joins.Count == 1, () => "The join never reached the tables.");
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await client.SendAsync(ClientFrames.Ping(2));
        Assert.Equal("[6,2]", (await client.NextAsync()).ToJsonString());
        answer.SetResult();
        Assert.Equal("""[3,true,0,5001,""]""", (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(client);

        // Neither was played, neither closed anything: both were sent ahead of the snapshot.
        Assert.Empty(rooms.Told);
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Early));
        Assert.Equal(0, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.SeatNotBound));

        // The next one is its seat's.
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(client);
        Assert.Single(rooms.Told);
    }

    [Fact]
    public async Task A_join_on_its_way_for_another_room_does_not_excuse_a_command_for_the_room_where_the_player_holds_a_seat()
    {
        var rooms = new ScriptedRooms { OnIsSeatedAt = (_, tableId) => tableId == 5001 };
        var held = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(held.Task);
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001);
        await client.SendAsync(ClientFrames.Leave(5009));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 1, () => "The leave never reached the tables.");

        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await client.SendAsync(ClientFrames.Join(TableBench.Pool(91)));
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        held.SetResult(RoomLeave.RefusedWhilePlaying);

        Assert.Equal(4L, (long)(await client.NextAsync())[0]!);
        Assert.Equal(((WebSocketCloseStatus)1012, "seat not bound"), await client.ClosedAsync());
        Assert.Empty(rooms.Joins);
    }

    [Fact]
    public async Task A_command_read_under_a_binding_that_the_sockets_own_join_back_replaced_is_dropped_and_closes_nothing_though_its_player_holds_the_seat()
    {
        var rooms = new ScriptedRooms { OnIsSeatedAt = (_, _) => true };
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, _, _) = await host.BindAsync(rooms, 1001, 5001, json: false);
        rooms.OnJoin = async (request, _) =>
        {
            await second.Task;
            return rooms.Accept(request);
        };

        await client.SendAsync(ClientFrames.Join(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Joins.Count == 2, () => "The second join never reached the tables.");
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        second.SetResult();
        Assert.Equal("""[3,true,0,5001,""]""", (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(client);

        // The socket IS bound to that room by its turn — by a newer binding: its page sent the move before its new snapshot.
        Assert.Empty(rooms.Told);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal(WebSocketState.Open, client.Socket.State);
    }
}
