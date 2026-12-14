using Games.SamLoc;
using Platform.GameHost.Games.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The seat number a generation-B client is told is the seat the round plays (the portal lead's condition for step B3, from the
/// So luật A lane's reading): the client lays its rows out by <c>sit</c> ascending and puts the next sit at its places 1, 2, 3
/// counter-clockwise (T606/GameController.ts:473-477; TLDLController.ts:135-146, :236-255), and the server's turns go by seat
/// ascending (Round.cs:674-689), the round dealt by each seat's place (TableActor.Round.cs:374). A row that told any other number —
/// its rank among the seats taken — would turn the turns on screen the wrong way once a seat in the middle is empty.
/// </summary>
public sealed class GenerationBSeatRowsTests
{
    [Fact]
    public async Task Each_row_of_a_generation_b_snapshot_tells_its_seats_own_number_when_a_seat_in_the_middle_is_empty()
    {
        await using var world = await TableWorld.CreateAsync(
            new SamLocGame(SamLocVariants.PairStraightsGameId, TableWireKind.GenerationB), stake: 1_000, seats: 5, wire: TableWireKind.GenerationB);
        var first = await world.SitAsync(1);
        var second = await world.SitAsync(2);
        var third = await world.SitAsync(3);
        Assert.Equal([0, 1, 2], new[] { first.Place, second.Place, third.Place });

        await world.LeaveAsync(second);
        var back = await world.RejoinAsync(third);

        // The page back is told the table: the first at 0, itself at 2 — its own seat, the one the round deals it — never 1.
        var rows = Assert.Single(back.Watch.Of(TableWire.Snapshot))["ps"]!.AsArray();
        Assert.Equal(
            [(first.Uid, 0L), (third.Uid, 2L)],
            rows.Select(row => ((string)row!["uid"]!, (long)row["sit"]!)).ToArray());
        Assert.Equal(third.Place, back.Place);
        Assert.All(rows, row => Assert.True(row!.AsObject().ContainsKey("As"), "a generation-B row"));
    }
}
