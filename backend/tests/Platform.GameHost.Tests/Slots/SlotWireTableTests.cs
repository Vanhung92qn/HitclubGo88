using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.Slots.KimCuong.AnyTwo;
using Platform.GameHost.Games.Slots.KimCuong.Classic;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.GameHost.Realtime.Dialects;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The versions each wire serves, under the gid its client names them by (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1): Sunwin's
/// names every version by its canonical id; the generation-B wire names Kim Cương AnyTwo, 2202, by 202 — both ways — and serves
/// neither Sunwin's Kim Cương nor any game its client does not play. Two wires under one gid, or for one game, are refused at once.
/// </summary>
public sealed class SlotWireTableTests
{
    [Fact]
    public void The_generation_b_wire_names_kim_cuong_any_two_202_both_ways_and_mini_poker_as_it_is()
    {
        var table = SocketDialects.SimmsJsonSlots;

        Assert.Equal("199,202", string.Join(',', table.All.Select(wire => wire.ClientGameId).Order()));
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.Of(202)!.Machine.GameId);
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.CanonicalOf(202));
        Assert.Equal(202, table.ClientOf(SlotMachines.KimCuongAnyTwoGid));
        Assert.Equal(MiniPokerMachine.Gid, table.CanonicalOf(MiniPokerMachine.Gid));
        Assert.Equal(MiniPokerMachine.Gid, table.ClientOf(MiniPokerMachine.Gid));

        // No gid 2202 in this client, and Sunwin's Kim Cương is no version of it.
        Assert.Null(table.Of(SlotMachines.KimCuongAnyTwoGid));
        Assert.Null(table.Serving(KimCuongClassicMachine.Gid));
        // A gid it has no wire for is left as it is: the ban of that very gid, a refusal under it.
        Assert.Equal(219, table.CanonicalOf(219));
        Assert.Equal(219, table.ClientOf(219));
        Assert.Equal(100_000, table.ClientOf(100_000));
    }

    [Fact]
    public void Sunwins_wire_names_every_version_by_its_canonical_id_and_never_serves_2202()
    {
        var table = SocketDialects.SunwinSlots;

        Assert.All(table.All, wire => Assert.Equal(wire.Machine.GameId, wire.ClientGameId));
        Assert.Equal(KimCuongClassicMachine.Gid, table.Of(202)!.Machine.GameId);
        Assert.Equal(202, table.CanonicalOf(202));
        Assert.Null(table.Of(SlotMachines.KimCuongAnyTwoGid));
        Assert.Null(table.Serving(SlotMachines.KimCuongAnyTwoGid));
        Assert.Equal(SlotMachines.KimCuongAnyTwoGid, table.ClientOf(SlotMachines.KimCuongAnyTwoGid));
    }

    [Fact]
    public void Two_wires_under_one_gid_or_for_one_game_are_refused()
    {
        var gid = Assert.Throws<ArgumentException>(() => new SlotWireTable([new KimCuongClassicWire(), new KimCuongAnyTwoWire()]));
        Assert.Contains("client's gid 202", gid.Message, StringComparison.Ordinal);

        var game = Assert.Throws<ArgumentException>(() => new SlotWireTable([new MiniPokerWire(), new Renamed(new MiniPokerSimmsJsonWire(), 299)]));
        Assert.Contains("the game 199", game.Message, StringComparison.Ordinal);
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
