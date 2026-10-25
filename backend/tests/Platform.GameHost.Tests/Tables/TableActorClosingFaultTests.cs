using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A CLOSE CANNOT STOP HALF-WAY (docs/THIET-KE-P6.md §5.2, §5.6; review FM2-2). What a table counts and writes about
/// itself runs code it does not own — a meter's listeners, a logger's providers — in line, inside the statement that
/// measures, and that code may throw. Wherever a table closes, what became of its round is STATE first, every seat is
/// told and every row handed over, and only then is anything counted or written — and what throws there ends there.
/// Each test makes ONE instrument of the tables throw at every measurement and closes a table over a round.
/// </summary>
/// <remarks>
/// Before this rule a listener of <c>tables.rounds</c> that threw turned an APPLIED void into "in doubt" and then stopped
/// the close between "closing" and its first seat: no word to anybody, no row handed over, the table's row OPEN — the one
/// state the resolver of rounds in doubt cannot see — and a loop that lived on, so that nothing said so.
/// </remarks>
public sealed class TableActorClosingFaultTests
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject LastMove => new() { ["n"] = 1L };

    /// <summary>A round of the turn game in progress at a table of four: two seats play, one watches.</summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest, TestSeat Viewer)> InMidRoundAsync(ToyFaults? faults = null)
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        return (world, owner, guest, viewer);
    }

    /// <summary>The same round one move from its end: the guest's next "take" ends it, and the settlement follows.</summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest, TestSeat Viewer)> AtTheLastMoveAsync()
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 2 });
        await world.SayAsync(owner, TakeTurns.Take, new JsonObject { ["n"] = 3 });
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        return (world, owner, guest, viewer);
    }

    /// <summary>The table closed to its END: nobody sits, every row and the table's own were handed over, and the host was told once.</summary>
    private static void AssertClosedToItsEnd(TableWorld world, int seats)
    {
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(seats, world.Writes.SeatsEnded.Count);
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.False(world.Store.TableIsOpen(world.Table.TableId));
        Assert.Equal(0, world.Store.OpenSeats);
        Assert.Equal((world.Table, false), world.Ended.Single());
    }

    [Theory]
    [InlineData("tables.rounds")]
    [InlineData("tables.open")]
    public async Task A_void_that_was_applied_is_told_as_refunded_and_the_table_closes_to_its_end_whatever_meter_throws(string instrument)
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await using var _ = world;
        using var failing = world.FailingMeter(instrument);

        world.Table.Post(new Stop());
        await world.DrainAsync();

        // ONE void, applied — and told as what it is. Never "under review" for money that is back.
        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.Single(world.Store.Calls, call => call.What == "void");
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords, viewer.LeaveWords));
        Assert.All(new[] { owner, guest, viewer }, seat => Assert.Equal((1_000_000, 0), (world.Store.MainOf(seat.PlayerId), world.Store.StackOf(seat.PlayerId))));
        AssertClosedToItsEnd(world, seats: 3);
        Assert.DoesNotContain(world.Log.Errors, line => line.Contains("IN DOUBT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("tables.rounds", Scripted.Throws)]
    [InlineData("tables.actor.faults", Scripted.Throws)]
    [InlineData("tables.open", Scripted.Throws)]
    [InlineData("tables.rounds", Scripted.Conflict)]
    [InlineData("tables.actor.faults", Scripted.Conflict)]
    public async Task A_round_in_doubt_is_handed_to_the_resolver_whatever_meter_throws_while_its_table_closes(string instrument, Scripted settlement)
    {
        var (world, owner, guest, viewer) = await AtTheLastMoveAsync();
        await using var _ = world;
        using var failing = world.FailingMeter(instrument);
        world.Store.Script("settle", settlement);

        await world.SayAsync(guest, TakeTurns.Take, LastMove);

        // In doubt: the table voids nothing — and closes to its END. Its row is closed: that is where the resolver looks.
        var round = world.Store.Rounds.Single();
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview, TableWords.ClosedByFault), (owner.LeaveWords, guest.LeaveWords, viewer.LeaveWords));
        AssertClosedToItsEnd(world, seats: 3);
        Assert.Contains(world.Log.Errors, line => line.Contains("IN DOUBT", StringComparison.Ordinal));

        // And it ends there, with no restart of the host: voided after its grace, every hold back.
        world.Time.Advance(Grace);
        Assert.Equal(new DoubtSweep(1, 0, 0), ((StoreAnswer<DoubtSweep>.Done)await world.Store.SweepRoundsInDoubtAsync(Grace, TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, Ct)).Value);
        Assert.Equal((0, 0), (world.Store.StackOf(1001), world.Store.StackOf(1002)));
    }

    [Fact]
    public async Task A_quarantine_that_was_answered_is_the_rounds_fate_and_the_table_closes_to_its_end_though_the_meter_that_counts_it_throws()
    {
        var (world, owner, guest, viewer) = await InMidRoundAsync();
        await using var _ = world;
        using var failing = world.FailingMeter("tables.rounds");

        // A balance edited by hand: the void's brake refuses, and the round goes one rung down.
        world.Store.SetStack(1002, 10);
        world.Table.Post(new Stop());
        await world.DrainAsync();

        Assert.Equal(CardRoundStatus.Quarantined, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Single(world.Store.Calls, call => call.What == "quarantine");
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords, viewer.LeaveWords));
        Assert.True(world.Table.Glance.Closed);
        Assert.Equal([world.Table.TableId], world.Writes.TablesClosed);
        Assert.Equal((world.Table, false), world.Ended.Single());
        Assert.DoesNotContain(world.Log.Errors, line => line.Contains("IN DOUBT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_meter_that_throws_while_a_failed_command_is_counted_does_not_end_the_tables_loop()
    {
        var faults = new ToyFaults();
        var (world, owner, guest, _) = await InMidRoundAsync(faults);
        await using var __ = world;
        using var failing = world.FailingMeter("tables.command.faults");
        faults.Handle = (_, _) => new InvalidOperationException("the rules threw");

        // The player's message failed — and that is all: nothing leaves the table's turn, the sender reads "busy".
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });

        Assert.Equal([TableWords.Busy], guest.Errors);
        Assert.False(world.Table.Glance.Closed);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Empty(owner.Errors);

        // The table goes on: the same move, the rules working again, is taken.
        faults.Handle = null;
        await world.SayAsync(guest, TakeTurns.Take, new JsonObject { ["n"] = 1 });
        Assert.Contains((guest.Place, 1, false), faults.Taken);
    }
}
