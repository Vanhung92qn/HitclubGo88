using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The binding of a socket to a seat as the gateway keeps it (seam 3, docs/THIET-KE-P6.md §5.4, §5.9): the recipient
/// check, the end of a binding and what its table is told, how long ago its socket pinged — through the host's real
/// endpoint and its sockets' real loops, against tables a test scripts so that it can do what no table of the frame would:
/// tell a frame through the wrong watch, answer a join after its socket is gone, hold a socket's work loop.
/// </summary>
public sealed class RoomBindingTests
{
    private const long Secret = 911;
    private const long Open = 913;
    private static readonly TimeSpan Quiet = TablePolicy.Default.SnapshotQuiet;

    public static TheoryData<bool> Codecs => [false, true];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The recipient check.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_frame_told_through_a_sockets_watch_for_a_binding_that_is_not_that_sockets_own_is_never_sent(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (first, firstBinding, firstWatch) = await BindAsync(host, rooms, 1001, 5001, json);
        var (second, secondBinding, _) = await BindAsync(host, rooms, 1002, 5001, json, seat: 1);

        // The routing mistake no table of the frame can make: the second seat's frame, handed to the first seat's socket.
        Assert.True(firstWatch.Tell(secondBinding, ClientFrames.Told(Secret, 2)));
        // And a binding that only LOOKS like the socket's: the same table, seat and player, another sitting.
        Assert.True(firstWatch.Tell(new RoomBinding(firstBinding.TableId, firstBinding.Seat, firstBinding.PlayerId), ClientFrames.Told(Secret, 3)));
        Assert.True(firstWatch.Tell(firstBinding, ClientFrames.Told(Open, 1)));
        await host.SettleAsync(first, second);

        Assert.Equal(1L, (long)Assert.Single(first.Of(Open))["n"]!);
        Assert.Empty(first.Of(Secret));
        Assert.Empty(second.Of(Secret));
        Assert.Equal(2, host.Realtime.Sum("tables.private.misdirected"));

        // Never normal: told where an operator reads — a line for each turn of the work loop that met one — without a
        // word of what the frames carried.
        Assert.InRange(host.Logs.Errors.Count, 1, 2);
        Assert.StartsWith(" frame(s) a table told for its table 5001, seat 1, player 1002 were NOT sent", host.Logs.Errors[0][1..], StringComparison.Ordinal);
        Assert.All(host.Logs.Errors, line => Assert.Contains("were NOT sent: this socket is not bound by that binding, or that player is not logged in on it.", line, StringComparison.Ordinal));
        Assert.All(host.Logs.Errors, line => Assert.DoesNotContain("911", line, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_frame_for_a_binding_whose_player_is_not_the_one_logged_in_on_the_socket_is_never_sent(bool json)
    {
        // A table that answered a join with a binding of ANOTHER player: the socket holds that very binding, and still no
        // frame told for it goes out — the player logged in to the socket is not the player the frame is for.
        var rooms = new ScriptedRooms();
        rooms.OnJoin = (request, _) => ValueTask.FromResult<RoomJoin>(rooms.Accept(request, playerId: 4444));
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);
        Assert.Equal(4444, binding.PlayerId);

        Assert.True(watch.Tell(binding, ClientFrames.Told(Secret, 9)));
        await host.SettleAsync(client);

        Assert.Empty(client.Of(Secret));
        Assert.Equal(1, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Single(host.Logs.Errors);
    }

    // ---- The end of a binding: its watch dies at once, and its table is told, once.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_zone_that_logs_out_and_in_as_another_account_never_reads_what_waited_for_the_account_before(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        host.Fund(1002);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);

        // A snapshot, and a private frame told in its quiet: it waits in the watch.
        Assert.True(watch.TellSnapshot(binding, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
        Assert.True(watch.Tell(binding, ClientFrames.Told(Secret, 7)));
        await host.SettleAsync(client);
        Assert.Single(client.Of(TableWire.Snapshot));

        await client.SendAsync(ClientFrames.LogOut(TableWire.Zone));
        Assert.Equal("[2,true,0]", (await client.NextAsync()).ToJsonString());

        // Dead at once — before any "detached" could have reached a table — and its table told, once.
        Assert.False(watch.Tell(binding, ClientFrames.Told(Secret, 8)));
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);
        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));

        // Another account on the same socket, and the quiet over: nothing of the first account's reaches it.
        await RoomHost.LogInAsync(client, playerId: 1002);
        host.PastQuiet();
        await host.SettleAsync(client);
        Assert.Empty(client.Of(Secret));

        // A binding that died with its login is no misdirection: nothing was counted, nothing told as an error.
        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Empty(host.Logs.Errors);
        client.Dispose();
        await StagedClock.InRealTimeAsync(() => host.Realtime.Sum("realtime.sockets") == 0, () => "The socket never ended.");
        Assert.Single(rooms.DetachedBindings);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_zone_that_logs_in_as_another_login_without_logging_out_has_lost_its_binding_before_it_is_answered(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        host.Fund(1002);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);
        Assert.True(watch.TellSnapshot(binding, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
        Assert.True(watch.Tell(binding, ClientFrames.Told(Secret, 7)));
        await host.SettleAsync(client);

        await RoomHost.LogInAsync(client, playerId: 1002);

        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));
        Assert.False(watch.Tell(binding, ClientFrames.Told(Secret, 8)));
        host.PastQuiet();
        await host.SettleAsync(client);
        Assert.Empty(client.Of(Secret));
        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_zone_that_logs_in_again_as_the_login_it_has_keeps_its_binding(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);

        await RoomHost.LogInAsync(client);

        Assert.Empty(rooms.DetachedBindings);
        Assert.True(watch.Tell(binding, ClientFrames.Told(Open, 4)));
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Single(client.Of(Open));
        Assert.Same(binding, Assert.Single(rooms.Told).Binding);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_kicked_zone_has_lost_its_binding_with_what_waited_in_it_and_its_table_is_told_once(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);
        Assert.True(watch.TellSnapshot(binding, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
        Assert.True(watch.Tell(binding, ClientFrames.Told(Secret, 7)));
        await host.SettleAsync(client);

        await host.KickAsync(1001);

        // The kick's own frame is queued before the rest of its turn: what that turn did is looked at once it is over.
        Assert.Equal("[2,true,0]", (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(client);
        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));
        Assert.False(watch.Tell(binding, ClientFrames.Told(Secret, 8)));
        host.PastQuiet();
        await host.SettleAsync(client);
        Assert.Empty(client.Of(Secret));

        // A room frame of the kicked page is answered as for any zone that is not logged in.
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Empty(rooms.Told);
        Assert.Single(rooms.DetachedBindings);
    }

    [Fact]
    public async Task A_socket_that_ends_tells_its_table_once_and_its_watch_is_dead()
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json: false);

        client.Dispose();

        await StagedClock.InRealTimeAsync(() => !rooms.DetachedBindings.IsEmpty, () => "The table was never told that the binding's socket ended.");
        await StagedClock.InRealTimeAsync(() => host.Realtime.Sum("realtime.sockets") == 0, () => "The socket never ended.");
        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));
        Assert.False(watch.Tell(binding, ClientFrames.Told(Open, 1)));
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);
    }

    [Fact]
    public async Task A_joined_that_reaches_a_socket_already_gone_is_told_to_its_table_as_detached()
    {
        // The table answered, and the seat is bound to that watch: nobody else would ever tell it that nobody is there.
        var rooms = new ScriptedRooms();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnJoin = async (request, _) =>
        {
            await answer.Task;
            return rooms.Accept(request);
        };
        await using var host = await RoomHost.StartAsync(rooms);
        var client = await host.LogInAsync(1001);
        await client.SendAsync(ClientFrames.Join(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Joins.Count == 1, () => "The join never reached the tables.");

        client.Dispose();
        await StagedClock.InRealTimeAsync(() => host.Logs.Count(line => line == "Socket dropped") == 1, () => "The socket's end was never seen.");
        answer.SetResult();

        await StagedClock.InRealTimeAsync(() => !rooms.DetachedBindings.IsEmpty, () => "A binding of a socket that was gone was never told as detached.");
        Assert.Same(Assert.Single(rooms.Bound), Assert.Single(rooms.DetachedBindings));
        Assert.False(rooms.Joins.Single().Watch.Tell(rooms.Bound.Single(), ClientFrames.Told(Open, 1)));
    }

    public static TheoryData<string> FailedJoins => ["refused", "closed", "threw"];

    [Theory]
    [MemberData(nameof(FailedJoins))]
    public async Task The_watch_of_a_join_that_was_not_joined_is_dead_not_merely_forgotten(string how)
    {
        // Its table may have bound it, and told it a frame, before the join failed.
        var rooms = new ScriptedRooms();
        RoomBinding? bound = null;
        rooms.OnJoin = (request, _) =>
        {
            bound = new RoomBinding(5001, 0, request.Session.PlayerId);
            Assert.True(request.Watch.TellSnapshot(bound, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
            return how switch
            {
                "refused" => ValueTask.FromResult<RoomJoin>(new RoomJoin.Refused("Hệ thống đang bận, vui lòng thử lại.")),
                "closed" => ValueTask.FromResult<RoomJoin>(new RoomJoin.Close()),
                _ => throw new InvalidOperationException("The tables failed (scripted by the test)."),
            };
        };
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001);

        await client.SendAsync(ClientFrames.Join(TableBench.Pool(91)));

        if (how == "refused")
        {
            Assert.Equal("""[3,false,0,0,"Hệ thống đang bận, vui lòng thử lại."]""", (await client.NextAsync()).ToJsonString(Unescaped));
            Assert.Empty(await client.FlushAsync());
        }
        else
        {
            Assert.Equal(how == "closed" ? ((WebSocketCloseStatus)1012, "join unserved") : (WebSocketCloseStatus.InternalServerError, "server error"), await client.ClosedAsync());
        }

        var watch = Assert.Single(rooms.Joins).Watch;
        Assert.False(watch.Tell(bound!, ClientFrames.Told(Secret, 7)));
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);
        Assert.Empty(client.Of(TableWire.Snapshot));
        Assert.Empty(rooms.DetachedBindings);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_refusal_with_words_for_a_tables_own_id_closes_the_socket_and_is_never_sent(bool json)
    {
        // The seam says a table never answers so; if one did, its words must not reach a page that may be AT that table.
        var rooms = new ScriptedRooms { OnJoin = (_, _) => ValueTask.FromResult<RoomJoin>(new RoomJoin.Refused("Bàn đã đóng.")) };
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001, json);

        await client.SendAsync(ClientFrames.Join(5001));

        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await client.ClosedAsync());
        Assert.Empty(client.OfType(3));
    }

    // ---- Leaving.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_is_answered_left_refused_with_the_clients_own_sentence_or_by_closing_and_never_otherwise(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);

        // Refused in mid-round: the six elements and the one sentence the client compares, byte for byte.
        rooms.OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.RefusedWhilePlaying);
        await client.SendAsync(ClientFrames.Leave(5001));
        var refused = await client.NextAsync();
        Assert.Equal("""[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]""", refused.ToJsonString(Unescaped));
        var expected = TableFrames.LeaveRefusedWhilePlaying();
        Assert.Equal(json ? WireCodec.EncodeJson(expected) : WireCodec.EncodeMessagePack(expected), client.SeenBytes[^1]);

        // The request named the socket's own binding and the room as sent; the binding lives on.
        var asked = Assert.Single(rooms.Leaves);
        Assert.Same(binding, asked.Binding);
        Assert.Equal((5001L, 1001L), (asked.RoomId, asked.Session.PlayerId));
        Assert.True(watch.IsLive);
        Assert.Empty(rooms.DetachedBindings);

        // Left: the binding is over, and what its watch still held is not sent behind the answer.
        rooms.OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.Left);
        Assert.True(watch.Tell(binding, ClientFrames.Told(Open, 1)));
        await host.SettleAsync(client);
        Assert.True(watch.TellSnapshot(binding, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
        Assert.True(watch.Tell(binding, ClientFrames.Told(Open, 2)));
        await host.SettleAsync(client);
        await client.SendAsync(ClientFrames.Leave(5001));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        Assert.False(watch.Tell(binding, ClientFrames.Told(Open, 3)));
        host.PastQuiet();
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Equal([1L], client.Of(Open).Select(body => (long)body["n"]!));
        Assert.Empty(rooms.Told);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));

        // A leave of a socket that is bound to nothing carries no binding, and is answered all the same.
        await client.SendAsync(ClientFrames.Leave(5001));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        Assert.Null(rooms.Leaves.Last().Binding);
        Assert.All(client.OfType(4), frame => Assert.True(frame.Count == 6 && frame[5]!.GetValueKind() == System.Text.Json.JsonValueKind.String));

        // A table that did not answer in time: the socket is closed, never refused in other words.
        rooms.OnLeave = (_, _) => ValueTask.FromResult(RoomLeave.Close);
        await client.SendAsync(ClientFrames.Leave(5001));
        Assert.Equal(((WebSocketCloseStatus)1012, "leave unserved"), await client.ClosedAsync());
        Assert.Equal(3, client.OfType(4).Count);
    }

    // ---- A seat its table takes away.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_sealed_binding_sends_what_waited_then_its_last_frame_binds_its_socket_to_nothing_from_that_moment_and_is_told_detached_once_at_the_sockets_end(bool json)
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json);
        Assert.True(watch.TellSnapshot(binding, ClientFrames.Told(TableWire.Snapshot, 0), Quiet));
        Assert.True(watch.Tell(binding, ClientFrames.Told(Open, 1)));

        watch.Seal(binding, ClientFrames.Wire(TableFrames.SeatTaken("Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác.")));

        // No binding from that moment: a move the page still sends is nobody's, and closes nothing.
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Empty(rooms.Told);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal([TableWire.Snapshot], client.Seen.Skip(4).Select(frame => RoomClient.CommandOf(frame)!.Value));

        // The quiet over: what waited, in order, the leave frame last — once — and nothing ever again.
        host.PastQuiet();
        await host.SettleAsync(client);
        Assert.False(watch.Tell(binding, ClientFrames.Told(Open, 2)));
        await host.SettleAsync(client);
        Assert.Equal("202 913 [4]", string.Join(' ', client.Trail.Split(' ').Skip(4)));
        Assert.Equal("""[4,true,0,0,0,"Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác."]""", client.Seen[^1].ToJsonString(Unescaped));
        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Empty(rooms.DetachedBindings);

        // Its table dropped it long ago and is told all the same when the socket ends — once: a table ignores a binding
        // it does not hold.
        await host.GoneAsync(client);
        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));
    }

    // ---- A seat that fell behind.

    [Fact]
    public async Task A_seat_whose_frames_cannot_wait_any_longer_has_its_socket_closed_and_its_table_is_still_told_detached_once()
    {
        var rooms = new ScriptedRooms();
        var held = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(held.Task);
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json: false);

        // The socket's work loop is busy (its table is slow to answer a leave): what the table tells waits in the watch.
        await client.SendAsync(ClientFrames.Leave(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 1, () => "The leave never reached the tables.");
        for (var i = 1; i <= SeatWatch.Capacity; i++)
        {
            Assert.True(watch.Tell(binding, ClientFrames.Told(Open, i)));
        }

        Assert.False(watch.Tell(binding, ClientFrames.Told(Open, 65)));

        // No frame skipped for a seat that stays bound: the socket goes, with none of them sent.
        Assert.Equal(((WebSocketCloseStatus)1012, "seat behind"), await client.ClosedAsync());
        Assert.Empty(client.Of(Open));
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);
        held.SetResult(RoomLeave.RefusedWhilePlaying);
        client.Dispose();
        await StagedClock.InRealTimeAsync(() => !rooms.DetachedBindings.IsEmpty, () => "The table was never told that the binding's socket ended.");
        await StagedClock.InRealTimeAsync(() => host.Realtime.Sum("realtime.sockets") == 0, () => "The socket never ended.");
        Assert.Same(binding, Assert.Single(rooms.DetachedBindings));
    }

    // ---- How long ago the socket pinged.

    [Fact]
    public async Task How_long_since_the_last_ping_counts_from_the_sockets_opening_until_a_ping_arrives_and_no_other_frame_moves_it()
    {
        var rooms = new ScriptedRooms();
        TimeSpan? askedInsideTheJoin = null;
        rooms.OnJoin = (request, _) =>
        {
            // The table binds the watch and may ask in its very next message, before the socket has made the binding its own.
            askedInsideTheJoin = request.Watch.SinceLastPing;
            return ValueTask.FromResult<RoomJoin>(rooms.Accept(request));
        };
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.ConnectAsync(1001);

        // Nine seconds open before its join and its watch: the socket's opening counts — not the watch's making. (Its
        // login first: its answer says the session is there, and the clock is not moved under a socket still opening.)
        await RoomHost.LogInAsync(client);
        host.Clock.Advance(TimeSpan.FromSeconds(9));
        await client.SendAsync(ClientFrames.Join(5001));
        await client.NextAsync();
        var watch = rooms.Joins.Single().Watch;
        Assert.Equal(TimeSpan.FromSeconds(9), askedInsideTheJoin);
        Assert.Equal(TimeSpan.FromSeconds(9), watch.SinceLastPing);

        // Frames that are no ping — a room command, a zone request, a logout of another zone — move nothing.
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await client.SendAsync([6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 300, ["gid"] = 1, ["aid"] = 1 }]);
        await host.SettleAsync(client);
        Assert.Single(rooms.Told);
        Assert.Equal(TimeSpan.FromSeconds(11), watch.SinceLastPing);

        // A ping does, at the moment it arrives.
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(TimeSpan.Zero, watch.SinceLastPing);
        host.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(5), watch.SinceLastPing);

        // One number a socket: a second watch of it reads the same; the first one, replaced, reads none.
        await client.SendAsync(ClientFrames.Join(5001));
        await client.NextAsync();
        var second = rooms.Joins.Last().Watch;
        Assert.NotSame(watch, second);
        Assert.Equal(TimeSpan.FromSeconds(5), second.SinceLastPing);
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);
    }

    [Fact]
    public async Task A_ping_counts_the_moment_it_arrives_while_the_work_loop_is_busy_and_is_answered_from_the_read_loop()
    {
        var rooms = new ScriptedRooms();
        var held = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(held.Task);
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, _, watch) = await BindAsync(host, rooms, 1001, 5001, json: false);
        await client.SendAsync(ClientFrames.Leave(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 1, () => "The leave never reached the tables.");
        host.Clock.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(TimeSpan.FromSeconds(7), watch.SinceLastPing);

        await client.SendAsync(ClientFrames.Ping(3));

        // The pong, and the number: neither waited for the work loop, which still waits for its table.
        Assert.Equal("[6,3]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(TimeSpan.Zero, watch.SinceLastPing);
        Assert.False(held.Task.IsCompleted);
        held.SetResult(RoomLeave.RefusedWhilePlaying);
        Assert.Equal(4L, (long)(await client.NextAsync())[0]!);
    }

    [Fact]
    public async Task A_binding_whose_socket_fell_silent_is_never_ended_cancelled_or_closed_for_it_its_table_decides_on_the_number_alone()
    {
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, binding, watch) = await BindAsync(host, rooms, 1001, 5001, json: false);

        // Ten minutes without a ping (a hidden tab pings never, and still answers frames).
        for (var minute = 0; minute < 10; minute++)
        {
            host.Clock.Advance(TimeSpan.FromMinutes(1));
            await host.SettleAsync(client);
        }

        Assert.True(watch.IsLive);
        Assert.InRange(watch.SinceLastPing, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(11));
        Assert.Empty(rooms.DetachedBindings);
        Assert.True(watch.Tell(binding, ClientFrames.Told(Open, 1)));
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Single(client.Of(Open));
        Assert.Single(rooms.Told);
    }

    // ---- A room command and the binding it was read under.

    [Fact]
    public async Task A_room_command_read_under_a_binding_that_is_over_by_its_turn_is_dropped_whatever_binding_the_socket_has_by_then()
    {
        var rooms = new ScriptedRooms();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, first, _) = await BindAsync(host, rooms, 1001, 5001, json: false);
        rooms.OnJoin = async (request, _) =>
        {
            await second.Task;
            return rooms.Accept(request);
        };

        // A second join waits for its table; a move sent behind it is read while the first binding is still the socket's.
        await client.SendAsync(ClientFrames.Join(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Joins.Count == 2, () => "The second join never reached the tables.");
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        second.SetResult();
        Assert.Equal("""[3,true,0,5001,""]""", (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(client);

        // Not played under the old binding, and not under the new one either: the page sent it before its new snapshot.
        Assert.Empty(rooms.Told);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Same(first, Assert.Single(rooms.DetachedBindings));

        // The next one is the new binding's.
        await client.SendAsync(ClientFrames.Room(5001, 900));
        await host.SettleAsync(client);
        Assert.Same(rooms.Bound.Last(), Assert.Single(rooms.Told).Binding);
    }

    [Fact]
    public async Task A_room_command_sent_ahead_of_its_sockets_own_join_is_dropped_and_closes_nothing()
    {
        // The page's old end-of-round timer fires on its new socket before the snapshot of its join back (probe S9-c).
        var rooms = new ScriptedRooms();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnJoin = async (request, _) =>
        {
            await answer.Task;
            return rooms.Accept(request);
        };
        await using var host = await RoomHost.StartAsync(rooms);
        using var client = await host.LogInAsync(1001);

        await client.SendAsync(ClientFrames.Join(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Joins.Count == 1, () => "The join never reached the tables.");
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        answer.SetResult();
        Assert.Equal("""[3,true,0,5001,""]""", (await client.NextAsync()).ToJsonString());
        await host.SettleAsync(client);

        Assert.Empty(rooms.Told);
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Early));
        await client.SendAsync(ClientFrames.Room(5001, TableWire.Ready));
        await host.SettleAsync(client);
        Assert.Equal(TableWire.Ready, Assert.Single(rooms.Told).Command);
    }

    [Fact]
    public async Task A_room_command_waits_as_its_game_classes_it_a_move_is_never_shed_for_a_busy_queue_a_chat_line_is_and_a_queue_full_of_moves_closes_the_socket()
    {
        var rooms = new ScriptedRooms();
        var first = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(first.Task);
        await using var host = await RoomHost.StartAsync(rooms);
        var (client, _, _) = await BindAsync(host, rooms, 1001, 5001, json: false);

        // The socket's work loop waits for its table: what the page sends meanwhile waits behind it.
        await client.SendAsync(ClientFrames.Leave(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 1, () => "The leave never reached the tables.");

        // Nine chat lines: eight wait, the ninth is shed — the places left are for what may never be dropped.
        for (var line = 1; line <= 9; line++)
        {
            await client.SendAsync(ClientFrames.Room(5001, TableWire.Chat, new JsonObject { ["n"] = line }));
        }

        // A move dropped is a turn and money lost: three moves wait behind the eight, whatever the queue holds.
        for (var move = 1; move <= 3; move++)
        {
            await client.SendAsync(ClientFrames.Room(5001, 900, new JsonObject { ["n"] = move }));
        }

        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());
        first.SetResult(RoomLeave.RefusedWhilePlaying);
        Assert.Equal(4L, (long)(await client.NextAsync())[0]!);
        await host.SettleAsync(client);

        Assert.Equal(
            [.. Enumerable.Range(1, 8).Select(line => (TableWire.Chat, (long)line)), (900L, 1L), (900L, 2L), (900L, 3L)],
            rooms.Told.Select(told => (told.Command, (long)told.Body["n"]!)));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Shed));

        // A queue full to its capacity is a page that floods: the socket goes — never a move skipped — and comes back to a snapshot.
        var second = new TaskCompletionSource<RoomLeave>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.OnLeave = (_, _) => new ValueTask<RoomLeave>(second.Task);
        await client.SendAsync(ClientFrames.Leave(5001));
        await StagedClock.InRealTimeAsync(() => rooms.Leaves.Count == 2, () => "The second leave never reached the tables.");
        for (var move = 1; move <= 17; move++)
        {
            await client.SendAsync(ClientFrames.Room(5001, 900, new JsonObject { ["n"] = move }));
        }

        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "too many requests"), await client.ClosedAsync());
        second.SetResult(RoomLeave.RefusedWhilePlaying);
        Assert.Equal(11, rooms.Told.Count);
    }

    [Fact]
    public async Task The_tables_are_called_from_a_sockets_work_loop_under_no_synchronization_context_and_the_default_scheduler()
    {
        // A table that is opened starts its loop on its caller's context (TableDirectory.Open).
        var rooms = new ScriptedRooms();
        await using var host = await RoomHost.StartAsync(rooms);

        await BindAsync(host, rooms, 1001, 5001, json: false);
        await BindAsync(host, rooms, 1002, TableBench.Pool(91), json: true);

        Assert.Equal(2, rooms.CalledUnder.Count);
        Assert.All(rooms.CalledUnder, called => Assert.True(called.Context is null && ReferenceEquals(called.Scheduler, TaskScheduler.Default)));
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static Task<(RoomClient Client, RoomBinding Binding, SeatWatch Watch)> BindAsync(
        RoomHost host, ScriptedRooms rooms, long playerId, long roomId, bool json, int seat = 0) => host.BindAsync(rooms, playerId, roomId, json, seat);
}
