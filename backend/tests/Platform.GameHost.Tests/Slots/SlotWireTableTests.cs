using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MiniPoker;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.KimCuong.AnyTwo;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The versions each wire serves, under the gid its client names them by (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1): Sunwin's
/// serves Mini Poker alone, by its canonical id; the generation-B wire names Kim Cương AnyTwo, 2202, by 202, Thần Tài WildPops, 2204, by
/// 204, Tây Du Ký, 606, by 218 and Mèo Tài Lộc, 605, by 224 — all of them both ways — and serves no game its client does not play. The
/// generation-B games it has no wire for yet are paused, not served (docs/cong/go88/HOP-DONG-SLOT-LON.md §2). Two wires under one gid, or
/// for one game, are refused at once.
/// </summary>
public sealed class SlotWireTableTests
{
    [Fact]
    public void The_generation_b_wire_names_kim_cuong_202_than_tai_204_tay_du_ky_218_and_meo_tai_loc_224_both_ways_and_mini_poker_as_it_is()
    {
        var table = SocketDialects.SimmsJsonSlots;

        Assert.Equal("199,202,204,218,224", string.Join(',', table.All.Select(wire => wire.ClientGameId).Order()));
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.Of(202)!.Machine.GameId);
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.CanonicalOf(202));
        Assert.Equal(202, table.ClientOf(SlotMachines.KimCuongAnyTwoGid));
        Assert.Equal(SlotMachines.ThanTaiWildPopsGid, table.Of(204)!.Machine.GameId);
        Assert.Equal(SlotMachines.ThanTaiWildPopsGid, table.CanonicalOf(204));
        Assert.Equal(204, table.ClientOf(SlotMachines.ThanTaiWildPopsGid));
        Assert.Null(table.Of(SlotMachines.ThanTaiWildPopsGid));

        // Tây Du Ký is 218 to this client and runs as 606, which is nothing to Sunwin's Avenger, also 218 (docs/cong/go88/HOP-DONG-SLOT-LON.md §4).
        Assert.Equal(SlotMachines.TayDuKyGid, table.Of(218)!.Machine.GameId);
        Assert.Equal(SlotMachines.TayDuKyGid, table.CanonicalOf(218));
        Assert.Equal(218, table.ClientOf(SlotMachines.TayDuKyGid));
        Assert.Null(table.Of(SlotMachines.TayDuKyGid));

        // Mèo Tài Lộc is 224 to this client and runs as 605; Sunwin's wire serves no such game (§6).
        Assert.Equal(SlotMachines.MeoTaiLocGid, table.Of(224)!.Machine.GameId);
        Assert.Equal(SlotMachines.MeoTaiLocGid, table.CanonicalOf(224));
        Assert.Equal(224, table.ClientOf(SlotMachines.MeoTaiLocGid));
        Assert.Null(table.Of(SlotMachines.MeoTaiLocGid));
        Assert.Equal(MiniPokerMachine.Gid, table.CanonicalOf(MiniPokerMachine.Gid));
        Assert.Equal(MiniPokerMachine.Gid, table.ClientOf(MiniPokerMachine.Gid));

        // No gid 2202 in this client, and 202 is only its name for 2202: no game of that id is served.
        Assert.Null(table.Of(SlotMachines.KimCuongAnyTwoGid));
        Assert.Null(table.Serving(202));
        // A gid it has no wire for is left as it is: the ban of that very gid, a refusal under it.
        Assert.Equal(219, table.CanonicalOf(219));
        Assert.Equal(219, table.ClientOf(219));
        Assert.Equal(100_000, table.ClientOf(100_000));
    }

    [Fact]
    public void The_generation_b_wire_pauses_bong_da_alone_and_serves_it_not()
    {
        var table = SocketDialects.SimmsJsonSlots;

        foreach (var gid in new[] { 205 })
        {
            Assert.True(table.IsUnwired(gid));
            Assert.Null(table.Of(gid));
        }

        Assert.False(table.IsUnwired(204));
        Assert.False(table.IsUnwired(224));
        Assert.False(table.IsUnwired(219));

        // 218 is served now: it is no longer paused.
        Assert.False(table.IsUnwired(218));
    }

    [Fact]
    public void Sunwins_wire_serves_mini_poker_alone_by_its_canonical_id()
    {
        var table = SocketDialects.SunwinSlots;

        Assert.Equal([MiniPokerMachine.Gid], table.All.Select(wire => wire.ClientGameId));
        Assert.All(table.All, wire => Assert.Equal(wire.Machine.GameId, wire.ClientGameId));
        Assert.Null(table.Of(202));
        Assert.Null(table.Of(204));
        Assert.Null(table.Serving(SlotMachines.KimCuongAnyTwoGid));
        Assert.Null(table.Serving(SlotMachines.ThanTaiWildPopsGid));
        Assert.Null(table.Serving(SlotMachines.TayDuKyGid));
        Assert.Null(table.Of(224));
        Assert.Null(table.Serving(SlotMachines.MeoTaiLocGid));
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.ClientOf(SlotMachines.KimCuongAnyTwoGid));

        // It pauses nothing.
        foreach (var gid in new[] { 204, 205, 218, 224 })
        {
            Assert.False(table.IsUnwired(gid));
        }
    }

    [Fact]
    public void Two_wires_under_one_gid_or_for_one_game_and_an_unwired_gid_served_or_named_twice_are_refused()
    {
        var gid = Assert.Throws<ArgumentException>(() => new SlotWireTable([new Renamed(new MiniPokerWire(), 202), new KimCuongAnyTwoWire()]));
        Assert.Contains("client's gid 202", gid.Message, StringComparison.Ordinal);

        var game = Assert.Throws<ArgumentException>(() => new SlotWireTable([new MiniPokerWire(), new Renamed(new MiniPokerSimmsJsonWire(), 299)]));
        Assert.Contains("the game 199", game.Message, StringComparison.Ordinal);

        var served = Assert.Throws<ArgumentException>(() => new SlotWireTable([new MiniPokerWire()], unwired: [199]));
        Assert.Contains("gid 199 is unwired twice, or served", served.Message, StringComparison.Ordinal);
        var twice = Assert.Throws<ArgumentException>(() => new SlotWireTable([new MiniPokerWire()], unwired: [205, 205]));
        Assert.Contains("gid 205 is unwired twice, or served", twice.Message, StringComparison.Ordinal);
    }

    /// <summary>A wire that names its version by another gid.</summary>
    private sealed class Renamed(ISlotWire inner, short clientGameId) : ISlotWire
    {
        public ISlotMachine Machine => inner.Machine;

        public short ClientGameId => clientGameId;

        public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => inner.Subscribed(jackpots);

        public JsonArray Spun(SlotSpinTaken spin) => inner.Spun(spin);
    }
}
