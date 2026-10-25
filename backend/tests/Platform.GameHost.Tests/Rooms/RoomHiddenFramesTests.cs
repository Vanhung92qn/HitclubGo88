using System.Text.Json.Nodes;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// What a seat alone may see reaches the socket bound to THAT sitting and no other (check V1, the cases that go through a
/// socket's real work loop; docs/THIET-KE-P6.md §5.4): a deal, a viewer, a seat bound anew while frames still wait for its
/// old socket, a zone that logs out and in as another account in mid-round, a kick — against the frame's core playing its
/// toy games, whose private frames carry a number nobody else may read, in both codecs. (The rounds of Tiến Lên, and the
/// sweep over hundreds of thousands of them, come with the game: step P6.5a.)
/// </summary>
public sealed class RoomHiddenFramesTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Every_private_frame_of_a_round_reaches_the_socket_of_its_own_seat_and_a_viewer_reads_none(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json, seats: 4);
        var (second, _) = await host.SitAsync(1002, LowCardPays.Id, json, seats: 4);
        var (third, _) = await host.SitAsync(1003, LowCardPays.Id, json, seats: 4);
        host.PastQuiet();
        await second.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await third.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(second, third, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, second, third);

        // Somebody sits down in mid-round and watches; a seat of the deal shows its card.
        var (viewer, same) = await host.SitAsync(1004, LowCardPays.Id, json, seats: 4);
        Assert.Equal(tableId, same);
        await second.SendAsync(ClientFrames.Room(tableId, LowCardPays.Show));
        host.PastQuiet();
        await host.SettleAsync(owner, second, third, viewer);

        // The numbers the deal drew, in seat order: each on its own socket, twice for the seat that showed, nowhere else.
        Assert.Equal([7L], Hidden(owner, "card"));
        Assert.Equal([3L, 3L], Hidden(second, "card"));
        Assert.Equal([11L], Hidden(third, "card"));
        Assert.Empty(Hidden(viewer, "card"));
        Assert.Equal(3L, (long)viewer.Of(TableWire.Snapshot).Single()["gS"]!);
        Assert.All(new[] { owner, third, viewer }, seat => Assert.Equal(second.Uid, (string)Assert.Single(seat.Of(LowCardPays.Shown))["uid"]!));
        Assert.Empty(second.Of(LowCardPays.Shown));

        // The round ends on its clock, and its result is everybody's: the same scan now finds every card on every socket.
        host.Clock.Advance(LowCardPays.TableClock + TimeSpan.FromSeconds(1));
        foreach (var seat in new[] { owner, second, third, viewer })
        {
            var result = await seat.NextAsync(LowCardPays.Result);
            Assert.Equal([7L, 3L, 11L], result["ps"]!.AsArray().Select(row => (long)row!["card"]!));
        }

        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_seat_bound_to_a_new_socket_gets_its_own_view_there_and_what_still_waited_for_the_old_socket_is_never_sent_anywhere(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var round = await host.RoundAsync(TakeTurns.Id, 2001, 2002, json);
        Assert.Equal([7L], Hidden(round.Owner, "secret"));
        Assert.Equal([3L], Hidden(round.Guest, "secret"));

        // The guest's page comes back on a second socket: its snapshot, and the quiet behind it.
        using var second = await host.ConnectAsync(2002, json);
        await RoomHost.LogInAsync(second);
        await RoomHost.JoinAsync(second, round.TableId);
        Assert.Equal(3L, (long)second.Of(TableWire.Snapshot).Single()["secret"]!);

        // The owner moves: the frame of it waits out the second socket's quiet...
        await round.Owner.SendAsync(ClientFrames.Room(round.TableId, TakeTurns.Take, new JsonObject { ["n"] = 2 }));
        await host.SettleAsync(round.Owner, round.Guest, second);
        Assert.Single(round.Owner.Of(TakeTurns.Took));
        Assert.Empty(second.Of(TakeTurns.Took));

        // ...and the page comes back once more, on a third socket, before that quiet is over.
        using var third = await host.ConnectAsync(2002, json);
        await RoomHost.LogInAsync(third);
        await RoomHost.JoinAsync(third, round.TableId);
        host.PastQuiet();
        await host.SettleAsync(round.Owner, round.Guest, second, third);

        // The frame that waited died with its binding: not on the socket it was for, not on the one that took the seat —
        // whose snapshot shows the move already (a move told after the snapshot that shows it is a move played twice).
        Assert.Empty(second.Of(TakeTurns.Took));
        Assert.Empty(third.Of(TakeTurns.Took));
        Assert.Equal([2L, 0L], third.Of(TableWire.Snapshot).Single()["points"]!.AsArray().Select(points => (long)points!));
        Assert.Empty(round.Guest.Of(TakeTurns.Took));
        Assert.Equal([3L], Hidden(third, "secret"));
        Assert.Equal([3L], Hidden(second, "secret"));
        Assert.Equal([7L], Hidden(round.Owner, "secret"));

        // The seat is the third socket's: its move is taken, and told to the sockets that are bound NOW.
        await third.SendAsync(ClientFrames.Room(round.TableId, TakeTurns.Take, new JsonObject { ["n"] = 1 }));
        await host.SettleAsync(round.Owner, round.Guest, second, third);
        Assert.Equal(1L, (long)Assert.Single(third.Of(TakeTurns.Took))["n"]!);
        Assert.Equal(2, round.Owner.Of(TakeTurns.Took).Count);
        Assert.Empty(second.Of(TakeTurns.Took));
        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Empty(host.Logs.Errors);
    }

    public static TheoryData<bool, string> LostLogins => new()
    {
        { false, "another account" }, { true, "another account" }, { false, "kicked" }, { true, "kicked" },
    };

    [Theory]
    [MemberData(nameof(LostLogins))]
    public async Task A_socket_whose_zone_lost_its_login_in_mid_round_reads_nothing_more_of_the_table_whoever_logs_in_on_it(bool json, string how)
    {
        await using var host = await RoomHost.StartAsync();
        var round = await host.RoundAsync(LowCardPays.Id, 1001, 1002, json);
        host.Fund(1003);
        var guest = round.Guest;
        Assert.Equal([3L], Hidden(guest, "card"));

        // The guest's page comes back on the same socket's table once more, so that a snapshot's quiet runs; the owner
        // shows: that frame waits in the guest's watch.
        await RoomHost.JoinAsync(guest, round.TableId);
        await round.Owner.SendAsync(ClientFrames.Room(round.TableId, LowCardPays.Show));
        await host.SettleAsync(round.Owner, guest);
        Assert.Empty(guest.Of(LowCardPays.Shown));
        var read = guest.Seen.Count;

        if (how == "kicked")
        {
            await host.KickAsync(1002);
            Assert.Equal("[2,true,0]", (await guest.NextAsync()).ToJsonString());
        }
        else
        {
            // Logged out, and another account logged in on the very socket that was bound to the seat.
            await guest.SendAsync(ClientFrames.LogOut(TableWire.Zone));
            Assert.Equal("[2,true,0]", (await guest.NextAsync()).ToJsonString());
            Assert.False((await RoomHost.LogInAsync(guest, playerId: 1003)).ContainsKey("lr"));
        }

        // The quiet ends, the round ends, its result is told: none of it on that socket.
        var after = guest.Seen.Count;
        host.PastQuiet();
        host.Clock.Advance(LowCardPays.TableClock + TimeSpan.FromSeconds(1));
        await round.Owner.NextAsync(LowCardPays.Result);
        await host.SettleAsync(round.Owner, guest);
        Assert.Empty(guest.Seen.Skip(after));
        Assert.Equal(how == "kicked" ? 1 : 4, after - read);

        // By structure, not by the last check: the binding died with its login, and nothing was ever misdirected.
        Assert.Equal(0, host.Realtime.Sum("tables.private.misdirected"));
        Assert.Empty(host.Logs.Errors);
        Assert.True(host.Bench.Store.HasOpenSeat(1002));
    }

    /// <summary>Every number a socket has read under the key <paramref name="name"/>, anywhere in any frame, in order.</summary>
    private static List<long> Hidden(RoomClient client, string name)
    {
        var found = new List<long>();
        foreach (var frame in client.Seen)
        {
            Collect(frame, name, found);
        }

        return found;
    }

    private static void Collect(JsonNode? node, string name, List<long> found)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    Collect(item, name, found);
                }

                break;
            case JsonObject map:
                foreach (var (key, value) in map)
                {
                    if (key == name && value is JsonValue number)
                    {
                        found.Add((long)number);
                    }
                    else
                    {
                        Collect(value, name, found);
                    }
                }

                break;
        }
    }
}
