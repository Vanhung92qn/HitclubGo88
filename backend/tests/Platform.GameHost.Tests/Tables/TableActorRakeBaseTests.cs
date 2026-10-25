using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The rake's base travels with the settlement (seam revision 2, point 8; docs/THIET-KE-P6.md §5.6): the game SAYS what
/// its rake was taken from, the table checks the house's take against it before anything is sent, and the store's brake
/// checks the same again. Nobody derives it from the nets — with chop money they cannot say it: a seat that went out
/// first may end below zero, and what the seats below zero lost is not what the rake was taken from.
/// </summary>
public sealed class TableActorRakeBaseTests
{
    private const long Stake = 1_000;

    /// <summary>The hold of the real game: a hundred stakes a seat.</summary>
    private const long Hold = 100 * Stake;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Move => new() { ["n"] = 1L };

    /// <summary>Four seats of the turn game at a 1,000 table with the real game's hold, one move before the round's end.</summary>
    private static async Task<(TableWorld World, TestSeat[] Seats)> AtTheLastMoveAsync(ToyFaults faults)
    {
        faults.HoldFor = (stake, _) => 100 * stake;
        var world = await TableWorld.CreateAsync(new TakeTurns(faults), stake: Stake, seats: 4);
        var seats = new TestSeat[4];
        for (var place = 0; place < 4; place++)
        {
            seats[place] = await world.SitAsync(1001 + place);
        }

        await world.PastQuietAsync();
        await world.ReadyAsync(seats[1]);
        await world.ReadyAsync(seats[2]);
        await world.ReadyAsync(seats[3]);
        await world.ReadyAsync(seats[0]);
        for (var turn = 0; turn < 4 * TakeTurns.TurnsEach - 1; turn++)
        {
            await world.SayAsync(seats[turn % 4], TakeTurns.Take, Move);
        }

        Assert.Equal((CardRoundStatus.Playing, Hold), (world.Store.StatusOf(world.Store.Rounds.Single()), world.Store.StackOf(1001)));
        return (world, seats);
    }

    /// <summary>The round's end as the game made it, with other money: the record and the result stay the game's own.</summary>
    private static Func<RoundEnd, RoundEnd> Paying(long[] nets, long[] rakes, long collected) => end => end with
    {
        Seats = [.. nets.Select((net, seat) => new SeatResult(seat, net, rakes[seat]))],
        Collected = collected,
        Rake = rakes.Sum(),
    };

    [Fact]
    public async Task A_seat_that_went_out_first_and_was_chopped_ends_below_zero_and_its_round_is_settled_on_the_base_the_game_said()
    {
        // The round of the chop review (docs/soat/p6/rc1-chop.md, CM-1 and N-1), as its settlement: seat 0 went out first
        // and owes 48 cards of chop money; it collects 8 cards from the three others and pays the rake of THAT — 160 —
        // and ends 24,160 below zero. Its net plus its rake is negative; what the seats below zero lost is 41,160; the
        // rake's base is neither: 8,000.
        long[] nets = [-24_160, 24_000, 17_000, -17_000];
        var faults = new ToyFaults { EndAs = Paying(nets, rakes: [160, 0, 0, 0], collected: 8_000) };
        var (world, seats) = await AtTheLastMoveAsync(faults);
        await using var _ = world;
        var total = world.Store.Total;

        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        // Settled as the game said it, to the coin: nothing was voided for a round that was legally won.
        var round = world.Store.Rounds.Single();
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round));
        Assert.Equal(8_000, world.Store.CollectedOf(round));
        Assert.Equal(160, world.Store.HouseRake);
        Assert.Equal(nets.Select(net => 1_000_000 + net), Enumerable.Range(0, 4).Select(seat => world.Store.MainOf(1001 + seat)));
        Assert.All(Enumerable.Range(0, 4), seat => Assert.Equal(0, world.Store.StackOf(1001 + seat)));
        Assert.Equal(total, world.Store.Total);
        Assert.DoesNotContain(world.Store.Calls, call => call.What is "void" or "quarantine");
        Assert.False(world.Table.Glance.Closed);

        // The request carried the base, and every seat read its own net in the result.
        var request = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle").Request!;
        Assert.Equal((8_000L, 160L), (request.Collected, request.Rake));
        var result = seats[0].Watch.Of(TakeTurns.Result).Single();
        Assert.Equal(nets, result["ps"]!.AsArray().Select(row => (long)row!["mX"]!));
        Assert.Empty(world.Log.Errors);
    }

    public static TheoryData<string, long[], long[], long> WrongBases => new()
    {
        // The rate is 2 %: 8,000 carries a rake of 160 at most.
        { "a rake above its rate", [-24_161, 24_000, 17_000, -17_000], [161, 0, 0, 0], 8_000 },
        // The same rake of 160 on a base one coin too small for it.
        { "a base the rake cannot have been taken from", [-24_160, 24_000, 17_000, -17_000], [160, 0, 0, 0], 7_999 },
        { "a base below zero", [-24_000, 24_000, 17_000, -17_000], [0, 0, 0, 0], -1 },
        // Three other seats hold 100,000 each: nobody collected more than that.
        { "a base above what the other seats hold", [-24_000, 24_000, 17_000, -17_000], [0, 0, 0, 0], 300_001 },
    };

    [Theory]
    [MemberData(nameof(WrongBases))]
    public async Task An_end_whose_rake_does_not_fit_its_base_stops_at_the_table_before_anything_is_sent(string what, long[] nets, long[] rakes, long collected)
    {
        var faults = new ToyFaults { EndAs = Paying(nets, rakes, collected) };
        var (world, seats) = await AtTheLastMoveAsync(faults);
        await using var _ = world;

        // On a player's move it is that command's failure: the mover reads "busy" and the round goes on as it was.
        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        Assert.True(world.Store.Calls.All(call => call.What != "settle"), what);
        Assert.Equal([TableWords.Busy], seats[3].Errors);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.Equal((1, 0), (world.Meter.Sum("tables.command.faults"), world.Meter.Sum("tables.actor.faults")));

        // On the round's own clock nobody's input is behind it: a fault of the table, and the round is voided.
        await world.AdvanceAsync(TakeTurns.Turn);

        var round = world.Store.Rounds.Single();
        Assert.True(world.Store.Calls.All(call => call.What != "settle"), what);
        Assert.Equal((CardRoundStatus.Voided, VoidReason.TableFault), (world.Store.StatusOf(round), world.Store.VoidReasonOf(round)));
        Assert.All(Enumerable.Range(0, 4), seat => Assert.Equal((1_000_000, 0), (world.Store.MainOf(1001 + seat), world.Store.StackOf(1001 + seat))));
        Assert.Equal(TableWords.RoundVoidedByFault, seats[0].LeaveWords);
    }

    [Fact]
    public async Task The_largest_base_and_the_largest_rake_of_it_are_taken()
    {
        // The edges, inside: three other seats lose their whole hold, and the house takes its whole 2 % of that.
        long[] nets = [300_000 - 6_000, -Hold, -Hold, -Hold];
        var faults = new ToyFaults { EndAs = Paying(nets, rakes: [6_000, 0, 0, 0], collected: 300_000) };
        var (world, seats) = await AtTheLastMoveAsync(faults);
        await using var _ = world;

        await world.SayAsync(seats[3], TakeTurns.Take, Move);

        var round = world.Store.Rounds.Single();
        Assert.Equal((CardRoundStatus.Settled, 300_000L, 6_000L), (world.Store.StatusOf(round), world.Store.CollectedOf(round), world.Store.HouseRake));
        Assert.Empty(world.Log.Errors);
    }

    public static TheoryData<string, long, long, long> RefusedByTheBrake => new()
    {
        // what, the winner's rake, the base, the rake the request states
        { "a rake above its rate", 161, 8_000, 161 },
        { "a base the rake cannot have been taken from", 160, 7_999, 160 },
        { "a base below zero", 0, -1, 0 },
        { "a base above what the other seats hold", 0, 300_001, 0 },
        { "a rake that is not the sum of the seats' rake", 160, 8_000, 159 },
    };

    [Theory]
    [MemberData(nameof(RefusedByTheBrake))]
    public async Task The_stores_brake_refuses_the_same_nothing_moves_and_the_void_that_follows_returns_every_hold(string what, long rakePaid, long collected, long rake)
    {
        // The table never sends such a settlement (the test above). The store does not rest on that: its brake is the
        // contract's own, and what answers "invalid" has moved nothing — the caller voids, one rung down.
        var (world, _) = await AtTheLastMoveAsync(new ToyFaults());
        await using var __ = world;
        var round = world.Store.Rounds.Single();
        ImmutableArray<SeatSettlement> seats =
            [new(0, -24_000 - rake, rakePaid, 2, 0), new(1, 24_000, 0, 2, 0), new(2, 17_000, 0, 2, 0), new(3, -17_000, 0, 2, 0)];
        var request = new SettleRequest(TableWorld.Host, round, seats, collected, rake, RecordFormat: 2, new byte[] { 1 });

        var answer = await world.Store.SettleAsync(request, Ct);

        Assert.True(answer is MoneyOutcome<SettledRound, SettleRefusal>.Invalid, $"{what}: {answer}");
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));
        Assert.All(Enumerable.Range(0, 4), seat => Assert.Equal((1_000_000 - Hold, Hold), (world.Store.MainOf(1001 + seat), world.Store.StackOf(1001 + seat))));
        Assert.Equal(0, world.Store.HouseRake);

        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.TableFault, TableWords.RoundVoidedByFault, Ct));
        Assert.All(Enumerable.Range(0, 4), seat => Assert.Equal((1_000_000, 0), (world.Store.MainOf(1001 + seat), world.Store.StackOf(1001 + seat))));
    }

    [Fact]
    public async Task The_base_is_part_of_what_a_settlement_states_the_same_key_with_another_base_is_a_conflict()
    {
        var (world, _) = await AtTheLastMoveAsync(new ToyFaults());
        await using var __ = world;
        var round = world.Store.Rounds.Single();
        ImmutableArray<SeatSettlement> seats = [new(0, 2_940, 60, 2, 0), new(1, -1_000, 0, 2, 0), new(2, -1_000, 0, 2, 0), new(3, -1_000, 0, 2, 0)];
        var first = new SettleRequest(TableWorld.Host, round, seats, Collected: 3_000, Rake: 60, RecordFormat: 2, new byte[] { 1 });

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(first, Ct));

        Assert.True(await world.Store.SettleAsync(first, Ct) is MoneyOutcome<SettledRound, SettleRefusal>.Applied { Replayed: true });
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(await world.Store.SettleAsync(first with { Collected = 3_001 }, Ct));
        Assert.Equal(3_000, world.Store.CollectedOf(round));
    }
}
