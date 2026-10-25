using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// What a PLAYER may spend of room frames (docs/THIET-KE-P6.md §5.9; seam 3, <see cref="RoomCommand.Budget"/>): a room
/// command, a JoinRoom and a LeaveRoom each have a budget kept for the player over every socket it holds on the host —
/// a login may hold sixteen, and a seat taken over on another socket must not earn a new one. Over it a room command is
/// dropped and counted, a pool reads "busy", and a table's own id or a leave closes the socket.
/// </summary>
/// <remarks>
/// The first two are the probes of the review of P6.3a (rw1, M1): without a budget, seats that said "ready" over and
/// over into the quiet of another seat's snapshot had that seat's socket closed (1012 "seat behind") at will.
/// </remarks>
public sealed class RoomBudgetTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Fact]
    public async Task Two_seats_that_say_ready_over_and_over_into_the_quiet_of_a_third_seats_snapshot_are_heard_three_times_each_and_its_socket_stays()
    {
        await using var host = await RoomHost.StartAsync();
        var (victim, tableId) = await host.SitAsync(1001, LowCardPays.Id, json: false, seats: 4);
        var (first, sameA) = await host.SitAsync(1002, LowCardPays.Id, json: false, seats: 4);
        var (second, sameB) = await host.SitAsync(1003, LowCardPays.Id, json: false, seats: 4);
        Assert.Equal(tableId, sameA);
        Assert.Equal(tableId, sameB);
        host.PastQuiet();
        await host.SettleAsync(victim, first, second);

        // The victim's page joins back (a reload, a reconnect in place): a new binding, its snapshot, 600 ms of quiet —
        // and the clock does not move from here: whatever the table tells it now waits in its watch, 64 frames at the most.
        Assert.Equal(tableId, await RoomHost.JoinAsync(victim, tableId));
        var handled = Handled(host);
        var passed = Passed(host);

        // 33 "ready" from each of the two other seats, inside the frame budget of their sockets.
        for (var said = 1; said <= 33; said++)
        {
            await first.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await second.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            if (said % 8 == 0)
            {
                // As a network paces them: never sixteen of a socket waiting at once (that would close the SENDER).
                await HandledAsync(host, handled + (2 * said));
            }
        }

        await HandledAsync(host, handled + 66);
        await host.Bench.QuietAsync();

        // Three each: "ready" is 3 at once, then one a second, a player (TableCommands.ReadyBudget).
        Assert.Equal(6, Passed(host) - passed);
        Assert.Equal(60, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));

        // The quiet ends: the victim reads what the table told of those six — no more than six frames, whatever the
        // table makes of a "ready" said again (it echoes that one to its sender alone) — and is still there, with the
        // two that flooded.
        host.PastQuiet();
        await host.SettleAsync(victim, first, second);
        Assert.InRange(victim.Of(TableWire.Ready).Count, 2, 6);
        Assert.All([victim, first, second], client => Assert.Equal(WebSocketState.Open, client.Socket.State));
    }

    [Fact]
    public async Task A_seat_taken_over_on_a_second_socket_of_its_player_earns_no_new_budget_the_other_seats_socket_stays()
    {
        await using var host = await RoomHost.StartAsync();
        var (victim, tableId) = await host.SitAsync(1001, LowCardPays.Id);
        var (first, same) = await host.SitAsync(1002, LowCardPays.Id);
        Assert.Equal(tableId, same);
        using var second = await host.LogInAsync(1002);
        host.PastQuiet();
        await host.SettleAsync(victim, first, second);

        Assert.Equal(tableId, await RoomHost.JoinAsync(victim, tableId));
        var handled = Handled(host);
        var passed = Passed(host);

        for (var said = 1; said <= 36; said++)
        {
            await first.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            if (said % 8 == 0)
            {
                await HandledAsync(host, handled + said);
            }
        }

        await HandledAsync(host, handled + 36);

        // Its second socket takes its own seat over — a socket with a frame budget of its own — and goes on.
        Assert.Equal(tableId, await RoomHost.JoinAsync(second, tableId));
        for (var said = 1; said <= 34; said++)
        {
            await second.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            if (said % 8 == 0)
            {
                await HandledAsync(host, handled + 36 + said);
            }
        }

        await HandledAsync(host, handled + 70);
        await host.Bench.QuietAsync();

        // Three in all: the budget is the PLAYER's, whichever of its sockets spends it.
        Assert.Equal(3, Passed(host) - passed);
        Assert.Equal(67, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));

        host.PastQuiet();
        await host.SettleAsync(victim, second);
        Assert.InRange(victim.Of(TableWire.Ready).Count, 1, 3);
        Assert.Equal(WebSocketState.Open, victim.Socket.State);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_room_command_over_its_players_budget_is_dropped_and_counted_it_is_never_answered_and_never_a_close_and_time_earns_the_next(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, _) = await host.BindAsync(rooms, 1001, 5001, json);
        var read = client.Seen.Count;

        // A move: four at once, then one every half second (TableCommands.MoveBudget).
        for (var move = 1; move <= 6; move++)
        {
            await client.SendAsync(ClientFrames.Room(5001, 900, new JsonObject { ["n"] = move }));
        }

        await host.SettleAsync(client);
        Assert.Equal([1L, 2L, 3L, 4L], rooms.Told.Select(told => (long)told.Body["n"]!));
        Assert.All(rooms.Told, told => Assert.Same(binding, told.Binding));
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));
        Assert.Equal(2, host.Logs.Count(line => line == "Room command dropped (over-budget): room 5001, cmd 900"));

        // Each command has its budget: "ready" is heard while the moves are spent.
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(client);
        Assert.Equal(TableWire.Ready, rooms.Told.Last().Command);

        // Half a second earns one move, not two.
        host.Clock.Advance(TableCommands.MoveBudget.Interval);
        await client.SendAsync(ClientFrames.Room(5001, 900, new JsonObject { ["n"] = 7 }));
        await client.SendAsync(ClientFrames.Room(5001, 900, new JsonObject { ["n"] = 8 }));
        await host.SettleAsync(client);
        Assert.Equal([1L, 2L, 3L, 4L, 7L], rooms.Told.Where(told => told.Command == 900).Select(told => (long)told.Body["n"]!));

        // A flood is not a move: nothing was said of it to the page, and its socket is where it was.
        Assert.Equal(read, client.Seen.Count);
        Assert.Equal(WebSocketState.Open, client.Socket.State);
    }

    [Fact]
    public async Task A_chat_line_and_a_report_spend_the_budgets_the_frame_declares_for_them_at_a_real_table()
    {
        // The gateway invents no budget for a room command: it spends the one its table's list carries
        // (TableCommands.For — "table.chat": three, then one every two seconds; "table.report": two, then one every five).
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id);
        var (guest, _) = await host.SitAsync(1002, LowCardPays.Id);
        host.PastQuiet();
        await host.SettleAsync(owner, guest);
        Assert.Equal((3, 2), (TableCommands.ChatBudget.Burst, TableCommands.ReportBudget.Burst));
        var passed = Passed(host);

        for (var line = 1; line <= 5; line++)
        {
            await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Chat, new JsonObject { ["mgs"] = $"line {line}" }));
        }

        await host.SettleAsync(owner, guest);
        Assert.Equal(3, Passed(host) - passed);
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));

        for (var report = 1; report <= 3; report++)
        {
            await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Report));
        }

        await host.SettleAsync(owner, guest);
        Assert.Equal(5, Passed(host) - passed);
        Assert.Equal(3, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));

        // The other seat's budgets are its own, and two seconds earn the guest one line more.
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Chat, new JsonObject { ["mgs"] = "mine" }));
        host.Clock.Advance(TableCommands.ChatBudget.Interval);
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Chat, new JsonObject { ["mgs"] = "line 6" }));
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Chat, new JsonObject { ["mgs"] = "line 7" }));
        await host.SettleAsync(owner, guest);
        Assert.Equal(7, Passed(host) - passed);
        Assert.Equal(4, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));
        Assert.All([owner, guest], client => Assert.Equal(WebSocketState.Open, client.Socket.State));
    }

    [Fact]
    public async Task The_budget_of_a_room_command_is_its_players_over_every_socket_it_holds_and_no_other_players()
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (first, _, _) = await host.BindAsync(rooms, 1001, 5001, json: false);
        var (other, others, _) = await host.BindAsync(rooms, 1002, 5001, json: true, seat: 1);

        for (var said = 1; said <= 4; said++)
        {
            await first.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        }

        await host.SettleAsync(first);
        Assert.Equal(3, rooms.Told.Count);

        // The player's second socket takes the seat over: what its first socket spent is spent.
        var (second, _, _) = await host.BindAsync(rooms, 1001, 5001, json: true);
        await second.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(second);
        Assert.Equal(3, rooms.Told.Count);
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.OverBudget));

        // Another player's budget is its own.
        await other.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(other);
        Assert.Same(others, rooms.Told.Last().Binding);
        Assert.Equal(4, rooms.Told.Count);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_join_over_its_players_budget_never_reaches_the_tables_a_pool_reads_busy_and_a_tables_own_id_closes_the_socket(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001, json);
        Assert.Equal((4, TimeSpan.FromSeconds(1), true), (SocketSession.JoinBudget.Burst, SocketSession.JoinBudget.Interval, SocketSession.JoinBudget.PerPlayer));

        for (var join = 1; join <= 4; join++)
        {
            await client.SendAsync(ClientFrames.Join(TableBench.Pool(91)));
            Assert.True((bool)(await client.NextAsync())[1]!);
        }

        // The fifth, a pool: its page is at the table list, which shows the words (d: busy, too fast).
        await client.SendAsync(ClientFrames.Join(TableBench.Pool(91)));
        Assert.Equal("""[3,false,0,0,"Hệ thống đang bận, vui lòng thử lại."]""", (await client.NextAsync()).ToJsonString(Unescaped));
        Assert.Equal(4, rooms.Joins.Count);

        // The budget is the PLAYER's: on another socket of it a table's own id is not refused — its page may be AT that
        // table, where a refusal is a table blank for good — the socket is closed, and the tables never heard of it.
        using var second = await host.LogInAsync(1001, json);
        await second.SendAsync(ClientFrames.Join(5001));
        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await second.ClosedAsync());
        Assert.Equal(4, rooms.Joins.Count);

        // Another player joins as ever; and a second earns this one a join — the join back of the page just closed.
        using var other = await host.LogInAsync(1002, json);
        await other.SendAsync(ClientFrames.Join(5001));
        Assert.True((bool)(await other.NextAsync())[1]!);
        host.Clock.Advance(SocketSession.JoinBudget.Interval);
        using var back = await host.LogInAsync(1001, json);
        await back.SendAsync(ClientFrames.Join(5001));
        Assert.Equal("""[3,true,0,5001,""]""", (await back.NextAsync()).ToJsonString());
        Assert.Equal(6, rooms.Joins.Count);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_over_its_players_budget_closes_the_socket_it_is_never_refused_with_other_words_and_never_reaches_the_tables(bool json)
    {
        var rooms = new ScriptedRooms { OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.RefusedWhilePlaying) };
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, _, _) = await host.BindAsync(rooms, 1001, 5001, json);
        Assert.Equal((4, TimeSpan.FromSeconds(1), true), (SocketSession.LeaveBudget.Burst, SocketSession.LeaveBudget.Interval, SocketSession.LeaveBudget.PerPlayer));

        // A player who presses "leave" in mid-round reads the client's own sentence each time...
        for (var leave = 1; leave <= 4; leave++)
        {
            await client.SendAsync(ClientFrames.Leave(5001));
            Assert.Equal("""[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]""", (await client.NextAsync()).ToJsonString(Unescaped));
        }

        // ...and a flood of them closes the socket: any other refusal makes the page leave a seat it still has.
        await client.SendAsync(ClientFrames.Leave(5001));
        Assert.Equal(((WebSocketCloseStatus)1012, "leave unserved"), await client.ClosedAsync());
        Assert.Equal(4, rooms.Leaves.Count);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Room commands the sockets' work loops have taken in their turn so far, whatever became of them.</summary>
    private static double Handled(RoomHost host) => host.Realtime.Sum("realtime.room.commands");

    private static double Passed(RoomHost host) => host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Passed);

    private static Task HandledAsync(RoomHost host, double count) =>
        StagedClock.InRealTimeAsync(() => Handled(host) >= count, () => $"Only {Handled(host)} room commands of {count} were taken in their turn.");
}
