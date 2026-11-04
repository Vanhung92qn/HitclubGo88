using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The admin's live view asks a table for its round's record so far (<see cref="ReadRecord"/>, docs/THIET-KE-ADMIN-GAME-BAI.md
/// §7): answered on the table's own lane with the round in play and its record — every hand of it — or nothing when no round
/// plays; a record that cannot be written is the view's loss alone, and the round goes on.
/// </summary>
public sealed class TableLiveRecordTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Asked<TableLiveRecord?>> AskAsync(TableWorld world)
    {
        var reply = new TableAsk<TableLiveRecord?>();
        Assert.True(world.Table.Post(new ReadRecord(reply)));
        await world.TurnAsync();
        return await reply.WithinAsync(TimeSpan.FromSeconds(5), TimeProvider.System, Ct);
    }

    [Fact]
    public async Task A_table_answers_its_rounds_record_so_far_while_it_plays_and_nothing_while_it_waits()
    {
        var game = new TakeTurns();
        var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();

        // Waiting: no round, so no record.
        Assert.Equal(new Asked<TableLiveRecord?>(Answered: true, GaveUp: false, Answer: null), await AskAsync(world));

        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        var held = Assert.Single(world.Store.Calls, call => call.What == "hold");

        var asked = await AskAsync(world);
        Assert.True(asked.Answered);
        var live = Assert.IsType<TableLiveRecord>(asked.Answer);
        Assert.Equal(held.RoundId, live.RoundId);
        Assert.Equal(9, live.Record.Format);
        // The turn, then every dealt seat with its secret: the hands no seat's frame shows another.
        Assert.Equal(1 + (2 * 2), live.Record.Bytes.Length);
        Assert.Equal(0, live.Record.Bytes.Span[0]);
    }

    [Fact]
    public async Task A_record_that_cannot_be_written_is_declined_and_the_round_plays_on()
    {
        var game = new TakeTurns();
        game.Faults.RecordSoFar = () => new InvalidOperationException("the record breaks");
        var world = await TableWorld.CreateAsync(game, stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        var asked = await AskAsync(world);
        Assert.False(asked.Answered);

        // The round is still on: a second ask, once the game writes its record again, is answered with it.
        game.Faults.RecordSoFar = null;
        Assert.IsType<TableLiveRecord>((await AskAsync(world)).Answer);
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "void");
    }
}
