using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// Leaving a table, on the wire (check V17, docs/THIET-KE-P6.md §5.12; docs/HOP-DONG-TIEN-LEN.md §3.2): through the host's
/// real endpoint and its sockets' real loops to the frame's core, in both codecs. What a table decides about a seat is
/// the frame's and has its own tests; these are about what each SOCKET reads, and which socket.
/// </summary>
public sealed class RoomLeaveTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_while_the_table_waits_is_answered_left_and_the_seat_is_free_at_once(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (guest, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await host.SettleAsync(owner, guest);

        await guest.SendAsync(ClientFrames.Leave(tableId));

        Assert.Equal("""[4,true,0,0,0,""]""", (await guest.NextAsync()).ToJsonString());
        await host.SettleAsync(owner, guest);
        Assert.Equal(guest.Uid, (string)Assert.Single(owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2)["p"]!["uid"]!);
        Assert.False(host.Bench.Store.HasOpenSeat(1002));
        Assert.Single(guest.OfType(4));

        // Free for the next player of that pool, at once.
        var (next, same) = await host.SitAsync(1003, LowCardPays.Id, json);
        Assert.Equal(tableId, same);
        Assert.Equal(1L, (long)next.Of(TableWire.Snapshot).Single()["ps"]!.AsArray().Single(row => (string)row!["uid"]! == next.Uid)!["sit"]!);

        // The page that left keeps its socket for a moment and may still tap: dropped, nothing closed.
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Empty(owner.Of(TableWire.Ready));
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_in_mid_round_by_a_seat_of_the_deal_is_refused_with_the_clients_own_sentence_and_the_seat_stays(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var round = await host.RoundAsync(TakeTurns.Id, 2001, 2002, json);

        await round.Guest.SendAsync(ClientFrames.Leave(round.TableId));

        // Six elements, and at index 5 the 47 bytes the client compares (TienLenFullScreenGameView.ts:540): any other text
        // with "false" makes it leave a table at which its seat is still dealt in.
        var refused = await round.Guest.NextAsync();
        Assert.Equal(6, refused.Count);
        Assert.Equal([4L, 0L, 0L, 0L], new[] { (long)refused[0]!, (long)refused[2]!, (long)refused[3]!, (long)refused[4]! });
        Assert.False((bool)refused[1]!);
        Assert.Equal(
            Convert.FromHexString("42E1BAA16E206B68C3B46E67207468E1BB832072E1BB9D69207068C3B26E67206B686920C491616E67206368C6A169"),
            Encoding.UTF8.GetBytes((string)refused[5]!));
        var golden = TableFrames.LeaveRefusedWhilePlaying();
        Assert.Equal(json ? WireCodec.EncodeJson(golden) : WireCodec.EncodeMessagePack(golden), round.Guest.SeenBytes[^1]);

        // The seat stays, bound as it was: nobody reads that it left, and its move is taken when its turn comes.
        await round.Owner.SendAsync(ClientFrames.Room(round.TableId, TakeTurns.Take, new JsonObject { ["n"] = 2 }));
        await host.SettleAsync(round.Owner, round.Guest);
        await round.Guest.SendAsync(ClientFrames.Room(round.TableId, TakeTurns.Take, new JsonObject { ["n"] = 1 }));
        await host.SettleAsync(round.Owner, round.Guest);
        Assert.Equal([round.Owner.Uid, round.Guest.Uid], round.Owner.Of(TakeTurns.Took).Select(took => (string)took["uid"]!));
        Assert.DoesNotContain(round.Owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2);
        Assert.True(host.Bench.Store.HasOpenSeat(2002));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_from_a_socket_that_was_replaced_is_answered_left_and_does_not_touch_the_seat_another_socket_holds(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (old, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await host.SettleAsync(owner, old);

        // The player's second tab: it is sent back to the seat, and takes it over. The first tab is told nothing.
        using var tab = await host.ConnectAsync(1002, json);
        var info = await RoomHost.LogInAsync(tab);
        Assert.Equal(tableId, await RoomHost.JoinAsync(tab, (long)info["lr"]!["rid"]!));
        await host.SettleAsync(owner, old, tab);
        Assert.Empty(old.OfType(4));

        await old.SendAsync(ClientFrames.Leave(tableId));

        Assert.Equal("""[4,true,0,0,0,""]""", (await old.NextAsync()).ToJsonString());
        host.PastQuiet();
        await tab.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, old, tab);
        Assert.True(host.Bench.Store.HasOpenSeat(1002));
        Assert.DoesNotContain(owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2);
        Assert.Equal(tab.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);

        // And the tab that was replaced read ONE leave frame: its own answer.
        Assert.Single(old.OfType(4));
        Assert.Empty(old.Of(TableWire.Ready));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_leave_from_a_socket_that_is_not_bound_while_no_socket_holds_the_seat_is_the_seats_own_leave(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (guest, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await host.SettleAsync(owner, guest);
        await host.GoneAsync(guest);

        // The page came back on a new socket and has not joined yet: its old end-of-round timer sends the leave (probe S9-c).
        using var back = await host.LogInAsync(1002, json);
        await back.SendAsync(ClientFrames.Leave(tableId));

        // Never "you left" with the seat kept: the seat is gone.
        Assert.Equal("""[4,true,0,0,0,""]""", (await back.NextAsync()).ToJsonString());
        await host.SettleAsync(owner, back);
        Assert.False(host.Bench.Store.HasOpenSeat(1002));
        Assert.Contains(owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2 && (string)change["p"]!["uid"]! == back.Uid);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_same_leave_in_mid_round_is_refused_with_the_clients_sentence_and_the_seat_is_kept(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var round = await host.RoundAsync(TakeTurns.Id, 2001, 2002, json);
        await host.GoneAsync(round.Guest);

        using var back = await host.LogInAsync(2002, json);
        await back.SendAsync(ClientFrames.Leave(round.TableId));

        Assert.Equal("""[4,false,0,0,0,"Bạn không thể rời phòng khi đang chơi"]""", (await back.NextAsync()).ToJsonString(Unescaped));
        await host.SettleAsync(round.Owner, back);
        Assert.True(host.Bench.Store.HasOpenSeat(2002));

        // Never a "seat left" for a seat that holds cards.
        Assert.DoesNotContain(round.Owner.Of(TableWire.SeatChange), change => (long)change["t"]! == 2);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_leave_frame_of_a_seat_its_table_takes_away_reaches_the_socket_that_was_bound_once_behind_its_quiet_and_no_other_socket(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (old, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await host.SettleAsync(owner, old);
        using var tab = await host.ConnectAsync(1002, json);
        await RoomHost.LogInAsync(tab);
        await RoomHost.JoinAsync(tab, tableId);
        await host.SettleAsync(owner, old, tab);

        // An operator closes the table: every seat is taken away, each with ONE leave frame.
        Assert.True(host.Bench.Directory.RequestClose(tableId));
        await host.SettleAsync(owner, old, tab);

        // The seat whose snapshot is long past reads it now. The tab that has just joined is still switching to the
        // table's scene: there the frame would throw its player out to the main lobby with no words (probe S8-b2).
        var words = $$"""[4,true,0,0,0,"{{TableWords.ClosedByOperator}}"]""";
        Assert.Equal(words, Assert.Single(owner.OfType(4)).ToJsonString(Unescaped));
        Assert.Same(owner.Seen[^1], owner.OfType(4).Single());
        Assert.Empty(tab.OfType(4));

        host.PastQuiet();
        await host.SettleAsync(owner, old, tab);
        Assert.Equal(words, Assert.Single(tab.OfType(4)).ToJsonString(Unescaped));

        // Once each, six elements with a string last — and none at all for the tab that had been replaced.
        Assert.Single(owner.OfType(4));
        Assert.Empty(old.OfType(4));
        Assert.All(owner.OfType(4).Concat(tab.OfType(4)), frame => Assert.True(frame.Count == 6 && frame[5]!.GetValueKind() == System.Text.Json.JsonValueKind.String));

        // The pages keep their sockets a moment longer, and what they still tap is dropped: nothing is closed for it.
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await tab.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, tab);
        Assert.Equal(2, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unbound));
        Assert.Equal(0, host.Bench.Directory.Count);
        Assert.Empty(host.Logs.Errors);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
