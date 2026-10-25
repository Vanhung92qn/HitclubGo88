using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// Room frames are routed socket → binding → table → game → cmd, never by cmd alone (check V16, docs/THIET-KE-P6.md §5.9;
/// CLAUDE.md §8): through the host's real endpoint and its sockets' real loops, to the frame's core playing two games
/// that give the SAME command number two meanings, in both codecs.
/// </summary>
public sealed class RoomRoutingTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task One_command_number_reaches_the_game_of_the_table_its_socket_is_bound_to_and_means_what_that_game_says(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);
        var turns = await RoundAsync(host, TakeTurns.Id, 2001, 2002, json);
        Assert.NotEqual(low.TableId, turns.TableId);
        var passed = Passed(host);

        // 900 at the first table is "show"; 900 at the second is "take two points".
        await low.Owner.SendAsync(ClientFrames.Room(low.TableId, 900));
        await turns.Owner.SendAsync(ClientFrames.Room(turns.TableId, 900, new JsonObject { ["n"] = 2 }));
        await host.SettleAsync(low.Owner, low.Guest, turns.Owner, turns.Guest);

        Assert.Equal(low.Owner.Uid, (string)Assert.Single(low.Guest.Of(LowCardPays.Shown))["uid"]!);
        Assert.Single(low.Owner.Of(LowCardPays.YouShowed));
        foreach (var seat in new[] { turns.Owner, turns.Guest })
        {
            var took = Assert.Single(seat.Of(TakeTurns.Took));
            Assert.Equal((turns.Owner.Uid, 2L), ((string)took["uid"]!, (long)took["n"]!));
        }

        // And nothing of either game at the other's table.
        Assert.All(new[] { low.Owner, low.Guest }, seat => Assert.Empty(seat.Of(TakeTurns.Took)));
        Assert.All(new[] { turns.Owner, turns.Guest }, seat => Assert.Empty(seat.Of(LowCardPays.Shown).Concat(seat.Of(LowCardPays.YouShowed))));
        Assert.Equal(2, Passed(host) - passed);
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_room_command_that_names_another_room_than_its_sockets_own_is_dropped_and_reaches_no_table(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);
        var turns = await RoundAsync(host, TakeTurns.Id, 2001, 2002, json);
        var moves = host.Bench.Meter.Sum("tables.moves");

        // Bound to the first table, and a frame that names the second: routed by its binding alone it would be played at
        // the first table as that table's own "show".
        await low.Owner.SendAsync(ClientFrames.Room(turns.TableId, 900, new JsonObject { ["n"] = 2 }));
        await host.SettleAsync(low.Owner, low.Guest, turns.Owner, turns.Guest);

        Assert.Empty(low.Guest.Of(LowCardPays.Shown));
        Assert.Empty(low.Owner.Of(LowCardPays.YouShowed));
        Assert.All(new[] { turns.Owner, turns.Guest }, seat => Assert.Empty(seat.Of(TakeTurns.Took)));
        Assert.Equal(moves, host.Bench.Meter.Sum("tables.moves"));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.AnotherRoom));

        // The socket lives, and its own table still takes its move.
        await low.Owner.SendAsync(ClientFrames.Room(low.TableId, 900));
        await host.SettleAsync(low.Owner, low.Guest);
        Assert.Single(low.Guest.Of(LowCardPays.Shown));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_command_the_game_of_the_sockets_table_does_not_list_is_dropped_at_the_socket_and_never_reaches_the_table(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);
        var moves = host.Bench.Meter.Sum("tables.moves");

        await low.Owner.SendAsync(ClientFrames.Room(low.TableId, LowCardPays.Hand));
        await low.Owner.SendAsync(ClientFrames.Room(low.TableId, 704));
        await host.SettleAsync(low.Owner, low.Guest);

        Assert.Equal(moves, host.Bench.Meter.Sum("tables.moves"));
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unlisted));
        Assert.Empty(low.Owner.Of(TableWire.Error));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_room_command_from_a_socket_that_is_bound_to_nothing_is_dropped_and_counted_and_its_socket_lives(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);
        using var stranger = await host.LogInAsync(3001, json);
        using var silent = await host.ConnectAsync(3002, json);
        var moves = host.Bench.Meter.Sum("tables.moves");

        // Logged in and bound to nothing; and not logged in at all.
        await stranger.SendAsync(ClientFrames.Room(low.TableId, 900));
        await silent.SendAsync(ClientFrames.Room(low.TableId, 900));
        await host.SettleAsync(stranger, silent, low.Owner, low.Guest);

        Assert.Empty(stranger.Seen.Skip(3));
        Assert.Empty(silent.Seen);
        Assert.Empty(low.Guest.Of(LowCardPays.Shown));
        Assert.Equal(moves, host.Bench.Meter.Sum("tables.moves"));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.NotLoggedIn));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_room_command_that_is_no_room_command_at_all_is_dropped_and_its_socket_lives(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);

        // No room, a room that is no number, no body, a body with no command, a command that is no number.
        await low.Owner.SendAsync([5, "Simms"]);
        await low.Owner.SendAsync([5, "Simms", "x", new JsonObject { ["cmd"] = 900 }]);
        await low.Owner.SendAsync([5, "Simms", low.TableId]);
        await low.Owner.SendAsync([5, "Simms", low.TableId, new JsonObject { ["n"] = 1 }]);
        await low.Owner.SendAsync([5, "Simms", low.TableId, new JsonObject { ["cmd"] = "900" }]);
        await host.SettleAsync(low.Owner, low.Guest);

        Assert.Equal(5, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Malformed));
        Assert.Empty(low.Guest.Of(LowCardPays.Shown));
        await low.Owner.SendAsync(ClientFrames.Room(low.TableId, 900));
        await host.SettleAsync(low.Owner, low.Guest);
        Assert.Single(low.Guest.Of(LowCardPays.Shown));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_join_into_a_pool_is_answered_with_the_tables_own_id_and_then_exactly_one_snapshot_in_that_order(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        using var first = await host.LogInAsync(1001, json);

        await first.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id)));
        await host.SettleAsync(first);

        // [3, true, 0, rid, ""], THEN the 202 the table told before the answer was even queued — and nothing else.
        var tableId = (long)first.Seen[3][3]!;
        Assert.Equal($"""[3,true,0,{tableId},""]""", first.Seen[3].ToJsonString());
        Assert.Equal(TableWire.Snapshot, RoomClient.CommandOf(first.Seen[4]));
        Assert.Equal(5, first.Seen.Count);

        // The table's OWN id — the one this host holds it under — never the pool's number, never -1.
        Assert.InRange(tableId, 1, TableWire.FirstPoolNumber - 1);
        Assert.NotNull(host.Bench.Directory.Find(tableId));

        // The room every later frame of that page names is the one it was answered.
        using var second = await host.LogInAsync(1002, json);
        Assert.Equal(tableId, await RoomHost.JoinAsync(second, TableBench.Pool(LowCardPays.Id)));
        host.PastQuiet();
        await second.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(first, second);
        Assert.Equal(second.Uid, (string)Assert.Single(first.Of(TableWire.Ready))["uid"]!);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_join_by_a_tables_own_id_that_this_host_does_not_hold_closes_the_socket_and_is_never_answered(bool json)
    {
        // Another table server's table, or one that is gone: never "joined", and never a refusal either — the page may be
        // AT that table, where the answer is not read and a refusal leaves the table blank for good.
        await using var host = await RoomHost.StartAsync();
        var low = await RoundAsync(host, LowCardPays.Id, 1001, 1002, json);
        using var lost = await host.LogInAsync(3001, json);
        using var stranger = await host.LogInAsync(3002, json);

        await lost.SendAsync(ClientFrames.Join(777_777));
        await stranger.SendAsync(ClientFrames.Join(low.TableId));

        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await lost.ClosedAsync());
        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await stranger.ClosedAsync());
        Assert.Empty(lost.OfType(3));
        Assert.Empty(stranger.OfType(3));
        Assert.False(host.Bench.Store.HasOpenSeat(3002));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_socket_whose_zone_is_not_logged_in_is_answered_all_the_same_a_pool_with_words_a_tables_own_id_by_closing_a_leave_with_left(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        using var pool = await host.ConnectAsync(3001, json);
        using var back = await host.ConnectAsync(3002, json);

        await pool.SendAsync(ClientFrames.Leave(48_211));
        await pool.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id)));
        await back.SendAsync(ClientFrames.Join(48_211));

        Assert.Equal("""[4,true,0,0,0,""]""", (await pool.NextAsync()).ToJsonString());
        Assert.Equal("""[3,false,0,0,"Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."]""", (await pool.NextAsync()).ToJsonString(Unescaped));
        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await back.ClosedAsync());
        Assert.Empty(back.Seen);
        Assert.Equal(0, host.Bench.Directory.Count);
    }

    [Fact]
    public async Task On_a_host_that_holds_no_tables_the_room_frames_are_ignored_as_they_were_before_the_tables_came()
    {
        await using var host = await RoomHost.StartAsync(tables: false);
        using var client = await host.LogInAsync(1001, lobby: true);

        await client.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id)));
        await client.SendAsync(ClientFrames.Leave(48_211));
        await client.SendAsync(ClientFrames.Room(48_211, 900));

        Assert.Empty(await client.FlushAsync());
        Assert.Equal(1, host.Logs.Count(line => line == "Frame ignored: request type 3"));
        Assert.Equal(1, host.Logs.Count(line => line == "Frame ignored: request type 4"));
        Assert.Equal(1, host.Logs.Count(line => line == "Frame ignored: request type 5"));

        // And its LogIn read what a lobby's LogIn always read: the balances, through their reader.
        Assert.Equal(1, host.Ledger.Reads);
        Assert.Empty(host.Bench.Book.Standings);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static double Passed(RoomHost host) => host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Passed);

    private static Task<TableRound> RoundAsync(RoomHost host, int gameId, long ownerId, long guestId, bool json) => host.RoundAsync(gameId, ownerId, guestId, json);
}
