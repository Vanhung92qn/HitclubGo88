using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A table of the TABLE STACK (docs/THIET-KE-VI-BAN.md §8 K1–K3; seam 2 revision 4): a seat buys chips with 699 under its
/// sitting's next number and the table is told them after the COMMIT; a seat of the round in play buys nothing and reads
/// its chips; only seats with a stake of chips are dealt, each with its chips, and the round settles between the stacks;
/// a short seat at a waiting table keeps its place thirty seconds; a seat that leaves has its chips cashed out by its
/// sitting's end; a round voided moves no coin and its seats read that their chips are kept.
/// </summary>
public sealed class TableStackTests
{
    private const long Stake = 100;
    private const long StartBetting = 708;

    private static readonly TimeSpan CountdownFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);
    private static readonly TablePolicy Policy = TablePolicy.Default;

    /// <summary>The low-card game at tables of the table stack, counting down as Liêng does: chips from 10 to 100 stakes, dealt from one (or <paramref name="buyIn"/>).</summary>
    private static async Task<TableWorld> WorldAsync(ToyFaults? faults = null, BuyInRules? buyIn = null)
    {
        faults ??= new ToyFaults();
        faults.RulesAs = rules => rules with
        {
            Start = new StartPolicy.ReadyThenCountdown(StartBetting, CountdownFor),
            BuyIn = buyIn ?? new BuyInRules(LeastStakes: 10, MostStakes: 100),
        };
        var world = await TableWorld.CreateAsync(new LowCardPays(faults), Stake, seats: 4);
        world.Store.StackGames.Add(LowCardPays.Id);
        return world;
    }

    private static Task BuyAsync(TableWorld world, TestSeat seat, long amount) =>
        world.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = amount });

    private static BuyInRequest[] BuyIns(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "buy-in").Select(call => (BuyInRequest)call.Request!)];

    private static HoldRequest[] Holds(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!)];

    private static long[] ChipsTold(TestSeat to) => [.. to.Watch.Of(TableWire.BuyIn).Select(frame => (long)frame["m"]!)];

    private static bool Seated(TableWorld world, TestSeat seat) => world.Table.Glance.Seated.Contains(seat.Session.PlayerId);

    [Fact]
    public async Task A_seat_buys_chips_under_its_sittings_next_number_and_the_table_is_told_its_chips_after_the_commit()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, owner, 3_000);

        // 8,000 and 3,000 more is above the most a sitting holds (100 stakes): the WHOLE buy-in is refused (§1 C4).
        await BuyAsync(world, owner, 3_000);

        Assert.Equal([(0, 5_000L), (1, 3_000L), (2, 3_000L)], BuyIns(world).Select(buy => (buy.Number, buy.Amount)));
        Assert.All(BuyIns(world), buy => Assert.Equal((1_000L, 10_000L), (buy.Least, buy.Most)));
        Assert.Equal([5_000L, 8_000L], ChipsTold(owner));
        Assert.Equal([5_000L, 8_000L], ChipsTold(guest));
        Assert.Equal([TableWords.BuyInAboveMost(10_000)], owner.Errors);
        Assert.Equal((992_000L, 8_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
        Assert.Equal(3, world.Meter.Sum("tables.buyins"));
    }

    /// <summary>
    /// A page told a snapshot with no chips sends its buy-in by itself, and one that reads an invitation before the answer
    /// sends the same buy-in again (BBG:1384; live 2026-10-31: chose 1,000, sat with 2,000): the invitation waits for the chips.
    /// </summary>
    [Fact]
    public async Task A_seat_with_no_chips_is_invited_only_after_its_chips_are_told_so_that_its_page_does_not_buy_twice()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        await world.PastQuietAsync();
        Assert.Empty(owner.Watch.Of(TableWire.ReadyInvite));

        await BuyAsync(world, owner, 1_000);
        await world.PastQuietAsync();

        Assert.Equal([TableWire.BuyIn, TableWire.ReadyInvite], owner.Watch.Commands.Where(command => command is TableWire.BuyIn or TableWire.ReadyInvite));

        // A top-up is no reason for another invitation: a Liêng page counts them (TableFrames.ReadyInvite).
        await BuyAsync(world, owner, 1_000);
        await world.PastQuietAsync();
        Assert.Single(owner.Watch.Of(TableWire.ReadyInvite));
        Assert.Equal([1_000L, 2_000L], ChipsTold(owner));
    }

    /// <summary>The seat that comes back with chips has no buy-in on the way: its page shows its ready button at an invitation and nowhere else.</summary>
    [Fact]
    public async Task A_seat_that_comes_back_is_invited_with_its_snapshot_when_it_has_chips_and_after_its_buy_in_when_it_has_none()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var rich = await world.SitAsync(1002);
        var empty = await world.SitAsync(1003);
        await BuyAsync(world, owner, 1_000);
        await BuyAsync(world, rich, 1_000);

        var richBack = await world.RejoinAsync(rich);
        var emptyBack = await world.RejoinAsync(empty);
        await world.PastQuietAsync();

        Assert.Single(richBack.Watch.Of(TableWire.ReadyInvite));
        Assert.Empty(emptyBack.Watch.Of(TableWire.ReadyInvite));

        await BuyAsync(world, emptyBack, 1_000);
        await world.PastQuietAsync();
        Assert.Single(emptyBack.Watch.Of(TableWire.ReadyInvite));
    }

    /// <summary>
    /// The end of a result invites everybody — the seat that lost its last chip too: that is what opens its page's top-up. The
    /// seat that sat down during the result, with its first buy-in on the way, is invited when its chips are told.
    /// </summary>
    [Fact]
    public async Task The_end_of_a_result_invites_a_seat_that_lost_its_last_chip_and_not_one_whose_first_buy_in_is_on_the_way()
    {
        await using var world = await WorldAsync();
        var first = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        await BuyAsync(world, first, 1_000);
        await BuyAsync(world, second, 1_000);

        // One stake each: the loser ends the round with no chip.
        world.Store.SetStack(1001, Stake);
        world.Store.SetStack(1002, Stake);
        await world.ReadyAsync(first);
        await world.ReadyAsync(second);
        await world.AdvanceAsync(CountdownFor);
        await world.AdvanceAsync(LowCardPays.TableClock);
        var late = await world.SitAsync(1003);
        var loser = world.Store.StackOf(1001) == 0 ? first : second;
        Assert.Equal(0, world.Store.StackOf(loser.Session.PlayerId));
        var (loserInvited, lateInvited) = (loser.Watch.Of(TableWire.ReadyInvite).Count, late.Watch.Of(TableWire.ReadyInvite).Count);

        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));

        Assert.Equal(loserInvited + 1, loser.Watch.Of(TableWire.ReadyInvite).Count);
        Assert.Equal(lateInvited, late.Watch.Of(TableWire.ReadyInvite).Count);

        await BuyAsync(world, late, 1_000);
        await world.PastQuietAsync();
        Assert.Equal(lateInvited + 1, late.Watch.Of(TableWire.ReadyInvite).Count);
    }

    /// <summary>
    /// A first buy-in refused leaves its invitation owed; the end of a result invites the seat all the same, and that pays it: the
    /// buy-in after that is no reason for another invitation, a Liêng page counts them (the lead's review of ff5e278).
    /// </summary>
    [Fact]
    public async Task A_seat_invited_by_the_end_of_a_result_owes_no_second_invitation_to_the_buy_in_after_a_refused_one()
    {
        await using var world = await WorldAsync();
        var first = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        await BuyAsync(world, first, 1_000);
        await BuyAsync(world, second, 1_000);
        var refused = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await BuyAsync(world, refused, 20_000);
        Assert.Equal([TableWords.BuyInAboveMost(10_000)], refused.Errors);
        Assert.Empty(refused.Watch.Of(TableWire.ReadyInvite));

        await world.ReadyAsync(first);
        await world.ReadyAsync(second);
        await world.AdvanceAsync(CountdownFor);
        await world.AdvanceAsync(LowCardPays.TableClock);
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.Single(refused.Watch.Of(TableWire.ReadyInvite));

        await BuyAsync(world, refused, 1_000);
        await world.PastQuietAsync();

        Assert.Equal([1_000L], ChipsTold(refused));
        Assert.Single(refused.Watch.Of(TableWire.ReadyInvite));
    }

    [Fact]
    public async Task A_first_buy_in_below_the_least_and_one_the_main_balance_cannot_cover_are_refused_with_their_words_and_spend_their_numbers()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var poor = await world.SitAsync(1002, balance: 500);

        await BuyAsync(world, owner, 999);
        await BuyAsync(world, poor, 1_000);
        await BuyAsync(world, owner, 1_000);

        Assert.Equal([TableWords.BuyInBelowLeast(1_000)], owner.Errors);
        Assert.Equal([TableWords.BuyInCannotCover], poor.Errors);
        Assert.Equal([0, 1], BuyIns(world).Where(buy => buy.PlayerId == 1001).Select(buy => buy.Number));
        Assert.Equal([1_000L], ChipsTold(poor));
        Assert.Equal(0, world.Store.StackOf(1002));
    }

    /// <summary>§11 Q-C: a page sends 699 by itself at a snapshot of a round on (probe L7) — it is answered, and nothing moves.</summary>
    [Fact]
    public async Task A_buy_in_from_a_seat_of_the_round_in_play_moves_nothing_and_its_sender_alone_reads_its_chips()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 2_000);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(CountdownFor);
        Assert.Single(Holds(world));
        var viewer = await world.SitAsync(1003);
        var (ownerTold, guestTold) = (ChipsTold(owner).Length, ChipsTold(guest).Length);

        await BuyAsync(world, owner, 5_000);

        Assert.Equal(2, BuyIns(world).Length);
        Assert.Equal(ownerTold + 1, ChipsTold(owner).Length);
        Assert.Equal(5_000L, ChipsTold(owner)[^1]);
        Assert.Equal(guestTold, ChipsTold(guest).Length);
        Assert.Empty(owner.Errors);
        Assert.Equal(1, world.Meter.Sum("tables.buyins", "echoed: a round on"));

        // A seat with NO chips that only watches the round buys: no round holds it.
        await BuyAsync(world, viewer, 1_000);
        Assert.Equal(3, BuyIns(world).Length);
        Assert.Equal(1_000L, ChipsTold(guest)[^1]);
        Assert.Equal(1_000L, world.Store.StackOf(1003));
    }

    [Fact]
    public async Task Only_seats_with_a_stake_of_chips_are_dealt_each_with_its_chips_and_the_round_settles_between_the_stacks()
    {
        await using var world = await WorldAsync();
        var first = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        var empty = await world.SitAsync(1003);
        await BuyAsync(world, first, 5_000);
        await BuyAsync(world, second, 2_000);
        foreach (var seat in new[] { first, second, empty })
        {
            await world.ReadyAsync(seat);
        }

        await world.AdvanceAsync(CountdownFor);

        // The seat with no chips is not dealt in; the deal asks a stake of chips of each seat, and posts nothing.
        var hold = Assert.Single(Holds(world));
        Assert.Equal((CardMoneyModel.TableStack, Stake), (hold.Model, hold.Hold));
        Assert.Equal([1001L, 1002L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Empty(empty.Watch.Of(LowCardPays.Hand));
        Assert.Equal((995_000L, 998_000L), (world.Store.MainOf(1001), world.Store.MainOf(1002)));

        // The table's clock: the lowest card pays the other seat a stake — between the stacks; the mains do not move.
        await world.AdvanceAsync(LowCardPays.TableClock);
        var settle = (SettleRequest)Assert.Single(world.Store.Calls, call => call.What == "settle").Request!;
        Assert.Equal(0, settle.Seats.Sum(seat => seat.Net));
        Assert.Equal(7_000L, world.Store.StackOf(1001) + world.Store.StackOf(1002));
        Assert.NotEqual(5_000L, world.Store.StackOf(1001));
        Assert.Equal((995_000L, 998_000L), (world.Store.MainOf(1001), world.Store.MainOf(1002)));

        // The seat with no chips watched, and stays through the result: a short seat has a rule of its own.
        await world.AdvanceAsync(LowCardPays.ResultPhaseOf(1));
        Assert.True(Seated(world, empty));
    }

    /// <summary>K3: thirty seconds for the page's top-up, then the seat leaves with the owner's words (§11 Q-D).</summary>
    [Fact]
    public async Task A_seat_short_of_chips_at_a_waiting_table_keeps_its_place_thirty_seconds_and_then_leaves_with_its_words()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var shorty = await world.SitAsync(1002);
        var buyer = await world.SitAsync(1003);
        await BuyAsync(world, owner, 5_000);

        await world.AdvanceAsync(TimeSpan.FromSeconds(20));
        await BuyAsync(world, buyer, 1_000);
        await world.AdvanceAsync(Policy.ShortSeatKept - TimeSpan.FromSeconds(20) - Instant);
        Assert.True(Seated(world, shorty));
        await world.AdvanceAsync(Instant);

        Assert.False(Seated(world, shorty));
        Assert.Equal(TableWords.NotEnoughChips, shorty.LeaveWords);
        Assert.True(Seated(world, buyer));
        Assert.True(Seated(world, owner));
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat short of chips"));
    }

    /// <summary>
    /// Seam 2 revision 5 (Poker: the big blind is two stakes, and its page opens the top-up below two): the deal asks each
    /// seat two stakes of chips under the stacks' locks; a seat found there with one stake and a half is not dealt — short
    /// by the table's own count too, so the table waits, the seat keeps its place for the top-up and then leaves, as a
    /// seat with no stake would.
    /// </summary>
    [Fact]
    public async Task A_game_dealt_from_two_stakes_asks_two_of_each_seat_and_a_seat_with_less_is_short()
    {
        await using var world = await WorldAsync(buyIn: new BuyInRules(LeastStakes: 10, MostStakes: 100, DealtFromStakes: 2));
        var first = await world.SitAsync(1001);
        var shorty = await world.SitAsync(1002);
        await BuyAsync(world, first, 1_000);
        await BuyAsync(world, shorty, 1_000);

        // Under the lock the stack holds one stake and a half: the table's own number (1,000) is older.
        world.Store.SetStack(1002, 150);
        await world.ReadyAsync(first);
        await world.ReadyAsync(shorty);
        await world.AdvanceAsync(CountdownFor);

        var hold = Assert.Single(Holds(world));
        Assert.Equal((CardMoneyModel.TableStack, 2 * Stake), (hold.Model, hold.Hold));
        Assert.Equal([1001L, 1002L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal(1, world.Meter.Sum("tables.hold.refused", "short of chips"));
        Assert.True(Seated(world, shorty));
        Assert.Empty(shorty.Watch.Of(LowCardPays.Hand));

        // One stake and a half deals nobody in: no second hold, and the short seat's time runs out at the waiting table.
        await world.AdvanceAsync(Policy.ShortSeatKept + Policy.PolicyTick);

        Assert.Single(Holds(world));
        Assert.False(Seated(world, shorty));
        Assert.Equal(TableWords.NotEnoughChips, shorty.LeaveWords);
        Assert.Equal(1, world.Meter.Sum("tables.idle.policy", "seat short of chips"));
        Assert.True(Seated(world, first));
    }

    /// <summary>A game dealt from no stake, or from more than its least buy-in (a sitting that buys the least would never be dealt), opens no table.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task A_game_dealt_from_no_stake_or_from_more_than_its_least_buy_in_opens_no_table(int dealtFrom)
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => WorldAsync(buyIn: new BuyInRules(LeastStakes: 10, MostStakes: 100, DealtFromStakes: dealtFrom)));
        Assert.Contains("deals from", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_seat_that_leaves_a_waiting_table_has_its_chips_cashed_out_by_its_sittings_end()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 1_000);
        await BuyAsync(world, guest, 3_000);

        Assert.True((await world.LeaveAsync(guest)).Answer.Left);

        var row = Assert.Single(world.Writes.RowsEnded);
        Assert.Equal([(row, 3_000L)], world.Store.CashedOut);
        Assert.Equal((CardTableWorldFunds, 0L), (world.Store.MainOf(1002), world.Store.StackOf(1002)));
    }

    /// <summary>§11 Q-E: no coin moved under a round of the table stack — its void refunds nothing, and its seats read so.</summary>
    [Fact]
    public async Task A_table_that_closes_under_a_round_of_the_table_stack_voids_it_and_its_seats_read_that_their_chips_are_kept()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 2_000);
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(CountdownFor);
        var round = Assert.Single(Holds(world)).RoundId;

        world.Table.Post(new CloseRequested());
        await world.DrainAsync();

        Assert.Equal(CardRoundStatus.Voided, world.Store.StatusOf(round));
        Assert.Equal(TableWords.ClosedByOperatorChipsKept, owner.LeaveWords);
        Assert.Equal(TableWords.ClosedByOperatorChipsKept, guest.LeaveWords);
        Assert.Contains((1001L, TableNotices.RoundVoidedChipsKept), world.Store.Notices);
        Assert.Equal(7_000L, world.Store.CashedOut.Sum(cashed => cashed.Amount));
        Assert.Equal((CardTableWorldFunds, CardTableWorldFunds), (world.Store.MainOf(1001), world.Store.MainOf(1002)));
    }

    /// <summary>
    /// Seam revision 4, for Mậu Binh: ONE step in which the machine moved for several seats (a clock that ran out for every
    /// hand not yet arranged) counts a machine's turn for EACH of them — so the rule "the machine played every turn"
    /// removes every seat it is true of, not the first alone.
    /// </summary>
    [Fact]
    public async Task A_step_in_which_the_machine_moved_for_several_seats_counts_a_machine_turn_for_each()
    {
        var faults = new ToyFaults();
        var fired = false;
        faults.ElapsedStep = round =>
        {
            if (fired)
            {
                return null;
            }

            fired = true;
            return new RoundStep.Moved(round, [], new ClockRequest.For(Seat: null, TakeTurns.Turn, new ClockToken(99)), MachineMoveFor: 0, Finished: null)
            {
                MachineMovesAlsoFor = [1],
            };
        };
        await using var world = await TableWorld.CreateAsync(new TakeTurns(faults), Stake, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.Single(world.Store.Calls, call => call.What == "hold");

        await world.AdvanceAsync(TakeTurns.Turn + TimeSpan.FromSeconds(1));

        Assert.True(fired);
        Assert.Equal(2, world.Meter.Sum("tables.machine.turns"));
    }

    /// <summary>The others the machine moved for are seats of the deal, each once, never the first itself: else the step is a fault of the table.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_step_that_names_the_machines_other_seats_wrongly_closes_the_table_on_a_fault(int other)
    {
        var faults = new ToyFaults();
        faults.ElapsedStep = round => new RoundStep.Moved(round, [], new ClockRequest.For(Seat: null, TakeTurns.Turn, new ClockToken(99)), MachineMoveFor: 0, Finished: null)
        {
            // 3: no seat of the deal; 0: the first seat again; -1: the other seat twice.
            MachineMovesAlsoFor = other < 0 ? [1, 1] : [other],
        };
        await using var world = await TableWorld.CreateAsync(new TakeTurns(faults), Stake, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);

        await world.AdvanceAsync(TakeTurns.Turn + TimeSpan.FromSeconds(1));

        Assert.True(world.Table.Glance.Closed);
        Assert.Equal(0, world.Meter.Sum("tables.machine.turns"));
    }

    // ---- B2b: the buy-in a generation-B JoinRoom carries (docs/cong/go88/THIET-KE-BAN-CHOI.md §8): the socket hands it to the table
    // as TableCommands.BuyInAtJoin, right after the join; the table buys it as the seat's own 699 when it is the sitting's first.

    private static Task BuyAtJoinAsync(TableWorld world, TestSeat seat, JsonNode? amount) =>
        world.SayAsync(seat, TableCommands.BuyInAtJoin, new JsonObject { ["m"] = amount });

    [Fact]
    public async Task A_joins_buy_in_is_bought_as_a_699_under_the_sittings_first_number_and_the_same_join_again_buys_nothing()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await BuyAtJoinAsync(world, owner, 5_000);
        await BuyAtJoinAsync(world, owner, 5_000);

        // ONE buy-in, under the sitting's number 0, told to the table after its commit; the second join is answered with the chips
        // the seat has, to the seat alone — the page sent its join twice (HOP-DONG-BAN-CHOI.md §2.5), it bought once.
        Assert.Equal([(0, 5_000L)], BuyIns(world).Select(buy => (buy.Number, buy.Amount)));
        Assert.Equal([5_000L, 5_000L], ChipsTold(owner));
        Assert.Equal([5_000L], ChipsTold(guest));
        Assert.Empty(owner.Errors);
        Assert.Equal((995_000L, 5_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
        Assert.Equal(1, world.Meter.Sum("tables.buyins", "applied"));
        Assert.Equal(1, world.Meter.Sum("tables.buyins", "echoed: joined again"));
    }

    [Fact]
    public async Task A_refused_joins_buy_in_spends_its_number_and_sits_the_seat_with_no_chips_and_its_own_699_buys_after_it()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        var poor = await world.SitAsync(1002, balance: 500);

        await BuyAtJoinAsync(world, owner, 999);
        await BuyAtJoinAsync(world, poor, 1_000);

        // Refused with the 699's words; the numbers spent, never sent again under another; seated, no chips.
        Assert.Equal([TableWords.BuyInBelowLeast(1_000)], owner.Errors);
        Assert.Equal([TableWords.BuyInCannotCover], poor.Errors);
        Assert.Equal([(1001L, 0), (1002L, 0)], BuyIns(world).Select(buy => (buy.PlayerId, buy.Number)));
        Assert.True(Seated(world, owner) && Seated(world, poor));
        Assert.Equal((0L, 0L), (world.Store.StackOf(1001), world.Store.StackOf(1002)));

        // The same join again buys nothing: the sitting's first was asked. The seat's top-up is its 699, under the next number.
        await BuyAtJoinAsync(world, owner, 1_000);
        Assert.Equal(2, BuyIns(world).Length);
        Assert.Equal([0L], ChipsTold(owner));
        await BuyAsync(world, owner, 1_000);
        Assert.Equal([0, 1], BuyIns(world).Where(buy => buy.PlayerId == 1001).Select(buy => buy.Number));
        Assert.Equal(1_000L, world.Store.StackOf(1001));

        // The poor seat is never bought for again behind its back: its time as a short seat runs out at the waiting table (K3).
        await world.AdvanceAsync(Policy.ShortSeatKept + Policy.PolicyTick);
        Assert.False(Seated(world, poor));
        Assert.Equal(TableWords.NotEnoughChips, poor.LeaveWords);
        Assert.Equal(3, BuyIns(world).Length);
        Assert.True(Seated(world, owner));
    }

    /// <summary>
    /// An amount that is not a whole number above 0 and at most 2^53 − 1 is no buy-in: the 699's own check, the words "busy", the
    /// store never asked — and the number not spent: the seat's first buy-in is still to come.
    /// </summary>
    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("1.5")]
    [InlineData("\"5000\"")]
    [InlineData("9007199254740992")]
    [InlineData("null")]
    public async Task A_joins_buy_in_of_no_whole_amount_is_dropped_with_the_busy_words_and_asks_the_store_nothing(string amount)
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);

        // The body handed to the table as it is, not through a codec: both of WireCodec's readers already refuse 2^53 (CheckDecoded,
        // CheckSafe), so the table's own bound is the second line, and only a body built here reaches it.
        var body = new JsonObject { ["cmd"] = TableCommands.BuyInAtJoin, ["m"] = JsonNode.Parse(amount) };
        Assert.Equal(Delivery.Taken, world.Table.TryPost(new RoomCommandReceived(owner.Binding, TableCommands.BuyInAtJoin, body)));
        await world.DrainAsync();

        Assert.Empty(BuyIns(world));
        Assert.Equal([TableWords.Busy], owner.Errors);
        Assert.Empty(ChipsTold(owner));
        Assert.True(Seated(world, owner));
    }

    /// <summary>CLAUDE.md §3.3: an answer that is not known is asked again under the SAME number — never bought again under a new one.</summary>
    [Fact]
    public async Task A_joins_buy_in_whose_outcome_is_not_known_is_asked_again_under_the_same_number_and_told_once()
    {
        await using var world = await WorldAsync();
        var owner = await world.SitAsync(1001);
        world.Store.Script("buy-in", Scripted.UnknownApplied);

        world.Post(owner, TableCommands.BuyInAtJoin, new JsonObject { ["m"] = 5_000 });
        Assert.Equal(1, await world.ThroughPausesAsync(world.TurnAsync()));

        var asked = BuyIns(world);
        Assert.Equal(2, asked.Length);
        Assert.Equal(asked[0], asked[1]);
        Assert.Equal(0, asked[0].Number);
        Assert.Equal([5_000L], ChipsTold(owner));
        Assert.Equal((995_000L, 5_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));
    }

    [Fact]
    public async Task A_joins_buy_in_at_a_table_that_holds_per_round_moves_nothing_and_tells_nothing()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), Stake, seats: 4);
        var owner = await world.SitAsync(1001);

        await BuyAtJoinAsync(world, owner, 5_000);

        Assert.Empty(BuyIns(world));
        Assert.Empty(ChipsTold(owner));
        Assert.Empty(owner.Errors);
        Assert.Equal(1, world.Meter.Sum("tables.buyins", "dropped: a join's at a table that holds per round"));
    }

    [Fact]
    public void No_game_may_claim_the_sockets_buy_in_at_a_join_as_a_command_of_its_own()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => TableCommands.For(new ClaimsBuyInAtJoin(new LowCardPays())));
        Assert.Contains(TableCommands.BuyInAtJoin.ToString(System.Globalization.CultureInfo.InvariantCulture), thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TableCommands.BuyInAtJoin, TableCommands.For(new LowCardPays()).Commands.Keys);
    }

    /// <summary>The low-card game, claiming the socket's buy-in at a join among its room commands.</summary>
    private sealed class ClaimsBuyInAtJoin(ITableGame game) : ITableGame
    {
        public int GameId => game.GameId;

        public TableRules Rules => game.Rules;

        public IReadOnlySet<long> RoomCommands { get; } = new HashSet<long>(game.RoomCommands) { TableCommands.BuyInAtJoin };

        public long HoldFor(long stake, int dealt) => game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) => game.Deal(request, random);

        public JsonArray Snapshot(TableSnapshot table) => game.Snapshot(table);
    }

    /// <summary>The words of the frame and of the store say one thing: a test of the host holds them equal (docs/THIET-KE-P6.md §12).</summary>
    [Fact]
    public void The_tables_words_for_a_round_whose_chips_are_kept_are_the_stores_notice()
    {
        Assert.Equal(TableNotices.RoundVoidedChipsKept, TableWords.RoundVoidedChipsKept);
    }

    /// <summary>What a seat of the world is funded with: <see cref="TableWorld.SitAsync"/>'s default balance.</summary>
    private const long CardTableWorldFunds = 1_000_000;
}
