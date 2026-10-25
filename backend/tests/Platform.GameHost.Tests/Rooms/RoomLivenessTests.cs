using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// "Somebody is behind the seat" from one end to the other (docs/THIET-KE-P6.md §5.10; seam 3,
/// <c>ISeatWatch.SinceLastPing</c>): a real socket's pings, the number its watch reports, and what the frame's core does
/// on it — a "ready" is taken only from a seat whose socket pinged within twelve seconds. A watch that reported the
/// wrong number would make a real player's READY vanish without an echo, or deal a hidden tab in.
/// </summary>
public sealed class RoomLivenessTests
{
    private const string NotAlive = "dropped: not alive";

    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_ready_from_a_socket_that_fell_silent_is_not_taken_however_new_its_watch_and_one_ping_puts_somebody_behind_the_seat_again(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (guest, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await SilentForAsync(host, TimeSpan.FromSeconds(13), pinging: owner);

        // A hidden tab pings never and still answers frames: its "ready" is no sign of life.
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Empty(owner.Of(TableWire.Ready).Concat(guest.Of(TableWire.Ready)));
        Assert.Equal(1, host.Bench.Meter.Sum("tables.moves", NotAlive));

        // Neither is a new watch: the page joins again on the SAME socket — a new binding, and the socket's own silence.
        Assert.Equal(tableId, await RoomHost.JoinAsync(guest, tableId));
        host.PastQuiet();
        await PingAsync(owner, 90);
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Empty(owner.Of(TableWire.Ready).Concat(guest.Of(TableWire.Ready)));
        Assert.Equal(2, host.Bench.Meter.Sum("tables.moves", NotAlive));

        // One ping, counted the moment it arrives: the same command is taken now, and echoed to the whole table.
        await PingAsync(guest, 1);
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Equal(guest.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);
        Assert.Equal(guest.Uid, (string)Assert.Single(guest.Of(TableWire.Ready))["uid"]!);

        // And the owner's start deals both in.
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Single(owner.Of(LowCardPays.Hand));
        Assert.Single(guest.Of(LowCardPays.Hand));
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_page_that_comes_back_on_a_new_socket_is_behind_its_seat_at_once_its_ready_is_taken_and_echoed(bool json)
    {
        // What the real client does with a tab that was hidden in a round: a NEW socket (docs/HOP-DONG-TIEN-LEN.md §7).
        // A watch that said "nobody" until its socket had made the binding its own would lose this READY without an echo.
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (hidden, _) = await host.SitAsync(1002, LowCardPays.Id, json);
        host.PastQuiet();
        await SilentForAsync(host, TimeSpan.FromSeconds(40), pinging: owner);

        using var back = await host.ConnectAsync(1002, json);
        await RoomHost.LogInAsync(back);
        Assert.Equal(tableId, await RoomHost.JoinAsync(back, tableId));
        await back.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        host.PastQuiet();
        await host.SettleAsync(owner, hidden, back);

        Assert.Equal(back.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);
        Assert.Equal(back.Uid, (string)Assert.Single(back.Of(TableWire.Ready))["uid"]!);
        Assert.Empty(hidden.Of(TableWire.Ready));
        Assert.Equal(0, host.Bench.Meter.Sum("tables.moves", NotAlive));

        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, hidden, back);
        Assert.Single(owner.Of(LowCardPays.Hand));
        Assert.Single(back.Of(LowCardPays.Hand));
        Assert.Empty(hidden.Of(LowCardPays.Hand));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_fresh_socket_that_has_not_pinged_yet_is_alive_from_its_opening_its_first_ready_is_taken_and_echoed(bool json)
    {
        // The seam's rule (ISeatWatch.SinceLastPing): a socket that has sent no ping yet is judged from the moment it was
        // accepted. Eleven seconds after its opening, with no ping at all, a guest that just sat down says "ready".
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        using var guest = await host.ConnectAsync(1002, json);
        host.Clock.Advance(TimeSpan.FromSeconds(11));
        await PingAsync(owner, 1);
        await RoomHost.LogInAsync(guest);
        Assert.Equal(tableId, await RoomHost.JoinAsync(guest, TableBench.Pool(LowCardPays.Id)));
        host.PastQuiet();
        await host.SettleAsync(owner, guest);

        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);

        Assert.Equal(guest.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);
        Assert.Equal(guest.Uid, (string)Assert.Single(guest.Of(TableWire.Ready))["uid"]!);
        Assert.Equal(0, host.Bench.Meter.Sum("tables.moves", NotAlive));
    }

    /// <summary>The clock moves on a second at a time; <paramref name="pinging"/> pings every five seconds, as a visible page does, and nobody else pings at all.</summary>
    private static async Task SilentForAsync(RoomHost host, TimeSpan time, RoomClient pinging)
    {
        for (var second = 1; second <= (int)time.TotalSeconds; second++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            if (second % 5 == 0)
            {
                await PingAsync(pinging, second);
            }
        }

        await PingAsync(pinging, 0);
    }

    /// <summary>A ping, and its pong read: whatever its table told the socket meanwhile is read on the way, and kept.</summary>
    private static async Task PingAsync(RoomClient client, long id)
    {
        await client.SendAsync(ClientFrames.Ping(id));
        while ((await client.NextAsync()).ToJsonString() != $"[6,{id}]")
        {
        }
    }
}
