using System.Collections.Immutable;
using Platform.Core.Ledger;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.Tables;

/// <summary>A player of a store's world: its id, and the login a hold names for it.</summary>
internal sealed record StorePlayer(long Id, long LoginId);

/// <summary>
/// What a script of <see cref="TableStoreAgreementTests"/> does to the world AROUND a store — whichever store it is: the
/// calls of the seam itself are made on <see cref="Money"/>, <see cref="Seats"/> and <see cref="Slots"/>, the same way
/// for both.
/// </summary>
internal interface IStoreWorld : IAsyncDisposable
{
    /// <summary>The fake store: where it is KNOWN to be looser than the seam's words, a script says so and asks this.</summary>
    bool IsFake { get; }

    ITableMoney Money { get; }

    ISeatRegistry Seats { get; }

    ITableSlots Slots { get; }

    /// <summary>The claim that holds slot 1.</summary>
    SlotClaim Host { get; }

    Task<StorePlayer> PlayerAsync(long funds);

    /// <summary>The operator's switch of the game.</summary>
    Task SwitchAsync(bool open);

    Task EndLoginAsync(StorePlayer player);

    /// <summary>The slot's next start: every earlier claim is fenced from now. The new claim.</summary>
    Task<SlotClaim> ClaimAgainAsync();

    /// <summary>By hand, as nothing of the tables does: coins from the main account to the table stack (below zero: back).</summary>
    Task MoveToStackAsync(StorePlayer player, long amount);

    Task<(long Main, long Stack)> MoneyAsync(StorePlayer player);

    Task<long> HouseRakeAsync();

    Task<CardRoundStatus?> StatusAsync(long roundId);

    /// <summary>The words left for the player, oldest first.</summary>
    Task<ImmutableArray<string>> NoticesAsync(StorePlayer player);

    Task<bool> HasOpenSeatAsync(StorePlayer player);

    Task<bool> TableIsOpenAsync(long tableId);
}

/// <summary>
/// THE FAKE STORE AND THE REAL ONE AGREE (docs/THIET-KE-P6.md §8, "what the fake store is still looser at"; step P6.2a).
/// The frame's core is tested against <see cref="FakeTableStore"/>: every behaviour it relies on is spelled there. Each
/// script here is run TWICE through the three interfaces of seam 1 — on the fake, and on
/// <see cref="CardTableStore"/> over real PostgreSQL — and held to ONE set of expectations: what the table would be
/// answered, and where the money is. Where the fake is knowingly looser than the seam's words, the script says so in
/// place, by name; nowhere else may the two differ.
/// </summary>
/// <remarks>
/// What is NOT compared, because the fake cannot show it (the real store's own tests do, in Platform.Ledger.Tests.Tables):
/// two attempts at once, a session that dies, a budget that runs out, the causes of an "unknown", the grace of the
/// resolver on the database's clock, a void whose key conflicts.
/// </remarks>
public sealed class TableStoreAgreementTests(PostgresFixture fixture)
{
    private const int Game = CardTableWorld.Game;
    private const long Stake = CardTableWorld.Stake;
    private const long Hold = CardTableWorld.Hold;
    private const string Refunded = CardTableWorld.Refunded;
    private const string UnderReview = CardTableWorld.UnderReview;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> BothStores => ["the fake store", "PostgreSQL"];

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_hold_and_its_replay(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(100_000));
        var table = await TableOfAsync(world, 2, ann, bob);
        var request = HoldOf(world, await RoundIdAsync(world), table, ann, bob);

        var first = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(request, Ct));

        // The world moves on; the same request then reads what its first application wrote, whatever is true by now.
        await world.EndLoginAsync(ann);
        await world.SwitchAsync(open: false);
        var again = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(request, Ct));

        Assert.Equal((false, true), (first.Replayed, again.Replayed));
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal([new SeatFunds(0, ann.Id, 900_000, 100_000), new SeatFunds(1, bob.Id, 0, 100_000)], first.Value.Seats);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal(((900_000L, 100_000L), (0L, 100_000L)), (await world.MoneyAsync(ann), await world.MoneyAsync(bob)));
        Assert.Equal(CardRoundStatus.Playing, await world.StatusAsync(request.RoundId));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_hold_refused_for_its_seats_names_each_with_its_first_fault_and_debits_nobody(string which)
    {
        await using var world = await OpenAsync(which);
        var (fine, noRow, noLogin, stranded, poor) =
            (await world.PlayerAsync(1_000_000), await world.PlayerAsync(5), await world.PlayerAsync(5), await world.PlayerAsync(150_000), await world.PlayerAsync(99_999));
        var table = await OpenTableAsync(world, seats: 9);
        await SitAsync(world, table, 0, fine);
        await SitAsync(world, table, 2, noLogin);
        await SitAsync(world, table, 3, stranded);
        await SitAsync(world, table, 4, poor);
        await world.EndLoginAsync(noRow);
        await world.EndLoginAsync(noLogin);
        await world.MoveToStackAsync(stranded, 100_000);
        var request = HoldOf(world, await RoundIdAsync(world), table, fine, noRow, noLogin, stranded, poor);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Money.HoldAsync(request, Ct)).Why);

        Assert.Equal(
            [
                new SeatHoldRefusal(1, SeatHoldFault.NoOpenSeat),
                new SeatHoldRefusal(2, SeatHoldFault.LoginNotLive),
                new SeatHoldRefusal(3, SeatHoldFault.StrandedStack),
                new SeatHoldRefusal(4, SeatHoldFault.CannotCover),
            ],
            refusal.Refused);
        Assert.Equal(
            [new SeatFunds(0, fine.Id, 1_000_000, 0), new SeatFunds(1, noRow.Id, 5, 0), new SeatFunds(2, noLogin.Id, 5, 0), new SeatFunds(3, stranded.Id, 50_000, 100_000), new SeatFunds(4, poor.Id, 99_999, 0)],
            refusal.Funds);
        Assert.Equal(((1_000_000L, 0L), (50_000L, 100_000L)), (await world.MoneyAsync(fine), await world.MoneyAsync(stranded)));
        Assert.Null(await world.StatusAsync(request.RoundId));
    }

    /// <summary>A REFUSAL IS REMEMBERED FOR ITS KEY (seam 1, HoldAsync; the lead's ruling on FM2-3) — by both.</summary>
    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_refused_hold_is_refused_for_good_under_its_round_id_whatever_changes(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, poor) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(70_000));
        var table = await TableOfAsync(world, 2, ann, poor);
        await world.SwitchAsync(open: false);
        var closed = HoldOf(world, await RoundIdAsync(world), table, ann, poor);
        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Money.HoldAsync(closed, Ct)).Why);
        await world.SwitchAsync(open: true);
        var short70 = HoldOf(world, await RoundIdAsync(world), table, ann, poor);
        var first = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Money.HoldAsync(short70, Ct)).Why);

        // Both reasons are gone: the switch is open, and the seat was paid (its login stays as it was).
        await PayAsync(world, ann, poor, 500_000);
        var closedAgain = await world.Money.HoldAsync(closed, Ct);
        var shortAgain = await world.Money.HoldAsync(short70, Ct);

        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(closedAgain).Why);
        var again = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(shortAgain).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.CannotCover)], first.Refused);
        Assert.Equal(first.Refused, again.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, poor.Id, 70_000, 0)], again.Funds);
        Assert.Equal(((500_000L, 0L), (570_000L, 0L)), (await world.MoneyAsync(ann), await world.MoneyAsync(poor)));
        Assert.Null(await world.StatusAsync(closed.RoundId));
        Assert.Null(await world.StatusAsync(short70.RoundId));

        // A NEW id holds.
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(HoldOf(world, await RoundIdAsync(world), table, ann, poor), Ct));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_hold_at_a_table_that_is_not_open_under_the_claim_a_second_live_round_and_a_key_asked_with_other_numbers(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000));
        var table = await TableOfAsync(world, 4, ann, bob, cho, dan);
        var closedTable = await OpenTableAsync(world, seats: 2);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Seats.CloseTableAsync(closedTable, Ct)).Value);
        var held = HoldOf(world, await RoundIdAsync(world), table, ann, bob);
        var applied = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(held, Ct));

        var atAClosedTable = await world.Money.HoldAsync(HoldOf(world, await RoundIdAsync(world), closedTable, ann, bob), Ct);
        var secondLiveRound = await world.Money.HoldAsync(
            HoldOf(world, await RoundIdAsync(world), table, ann, bob) with { Seats = [new HeldSeat(2, cho.Id, cho.LoginId), new HeldSeat(3, dan.Id, dan.LoginId)] }, Ct);
        var otherNumbers = await world.Money.HoldAsync(held with { RakeBasisPoints = 300 }, Ct);
        var fenced = world.Host;
        await world.ClaimAgainAsync();
        var afterTheSlotWasClaimedAgain = await world.Money.HoldAsync(HoldOf(world, await RoundIdAsync(world), table, ann, bob) with { Host = fenced }, Ct);

        Assert.IsType<HoldRefusal.TableNotOpen>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(atAClosedTable).Why);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Invalid>(secondLiveRound);
        Assert.Equal(applied.TransactionId, Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Conflict>(otherNumbers).AppliedTransactionId);
        Assert.IsType<HoldRefusal.TableNotOpen>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(afterTheSlotWasClaimedAgain).Why);
        Assert.Equal(((1_000_000L, 0L), (1_000_000L, 0L)), (await world.MoneyAsync(cho), await world.MoneyAsync(dan)));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_settlement_its_rows_its_replay_and_a_seat_that_lost_exactly_its_hold(string which)
    {
        await using var world = await OpenAsync(which);
        var (winner, loser, third) = (await world.PlayerAsync(250_000), await world.PlayerAsync(430_000), await world.PlayerAsync(300_000));
        var table = await TableOfAsync(world, 4, winner, loser, third);
        var round = await RoundIdAsync(world);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(HoldOf(world, round, table, winner, loser, third), Ct));
        var request = new SettleRequest(
            world.Host,
            round,
            [new SeatSettlement(0, 104_900, 2_100, 5, 0), new SeatSettlement(1, -100_000, 0, 4, 4), new SeatSettlement(2, -7_000, 0, 6, 1)],
            Collected: 107_000,
            Rake: 2_100,
            RecordFormat: 1,
            new byte[] { 4, 2 });

        var first = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Money.SettleAsync(request, Ct));
        await PayAsync(world, winner, loser, 1_000);
        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Money.SettleAsync(request, Ct));
        var otherBase = await world.Money.SettleAsync(request with { Collected = 107_001 }, Ct);

        Assert.Equal((false, true), (first.Replayed, again.Replayed));
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(
            [new SettledSeat(0, winner.Id, 104_900, 2_100, 354_900, 0), new SettledSeat(1, loser.Id, -100_000, 0, 330_000, 0), new SettledSeat(2, third.Id, -7_000, 0, 293_000, 0)],
            first.Value.Seats);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal(first.TransactionId, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(otherBase).AppliedTransactionId);
        Assert.Equal(((353_900L, 0L), (331_000L, 0L), (293_000L, 0L)), (await world.MoneyAsync(winner), await world.MoneyAsync(loser), await world.MoneyAsync(third)));
        Assert.Equal(2_100, await world.HouseRakeAsync());
        Assert.Equal(CardRoundStatus.Settled, await world.StatusAsync(round));
    }

    /// <summary>The brake's lines — and the two the review found only one store checking (FM2-5): the rate is the HOLD's, the bound counts the seats DEALT.</summary>
    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_settlement_the_brake_stops_is_invalid_and_moves_nothing(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob, watcher) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000));
        var table = await TableOfAsync(world, 4, ann, bob, watcher);
        var round = await RoundIdAsync(world);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(HoldOf(world, round, table, ann, bob) with { RakeBasisPoints = 100 }, Ct));
        SettleRequest Of(long collected, long rake, params (long Net, long Rake)[] seats) => new(
            world.Host, round, [.. seats.Select((seat, place) => new SeatSettlement(place, seat.Net, seat.Rake, 3, 0))], collected, rake, 1, new byte[] { 1 });
        var good = Of(7_000, 70, (-7_000, 0), (6_930, 70));
        SettleRequest[] wrong =
        [
            Of(7_000, 70, (-7_000, 0), (6_931, 70)),                 // the nets and the rake do not sum to zero
            Of(100_000, 0, (-100_001, 0), (100_001, 0)),              // a seat loses more than its hold
            Of(7_000, 70, (-7_000, 0), (6_930, 69)),                 // the rake is not the sum of the seats' rake
            Of(7_000, 70, (-7_000, -1), (6_930, 71)),                // a seat pays a rake below zero
            Of(-1, 0, (-7_000, 0), (7_000, 0)),                      // the base is below zero
            Of(100_001, 70, (-7_000, 0), (6_930, 70)),               // the base is above what the ONE other seat dealt in holds
            Of(7_000, 71, (-7_000, 0), (6_929, 71)),                 // the rake is above the rate of the base
            Of(7_000, 140, (-7_000, 0), (6_860, 140)),               // …the rate the HOLD recorded (1 %), not the game's 2 %
            good with { Seats = [good.Seats[0]] },                   // a seat of the hold is missing
            good with { Seats = [good.Seats[0], good.Seats[1] with { Seat = 2 }] },   // a seat that was not dealt in
        ];

        foreach (var request in wrong)
        {
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(await world.Money.SettleAsync(request, Ct));
            Assert.Equal(((900_000L, 100_000L), (900_000L, 100_000L)), (await world.MoneyAsync(ann), await world.MoneyAsync(bob)));
        }

        Assert.Equal(CardRoundStatus.Playing, await world.StatusAsync(round));

        // A stack ABOVE its hold stops nothing; one below it stops the settlement, and then the void.
        await world.MoveToStackAsync(ann, 5);
        await world.MoveToStackAsync(bob, -1);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(await world.Money.SettleAsync(good, Ct));
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Invalid>(await world.Money.VoidAsync(round, VoidReason.TableFault, Refunded, Ct));
        await world.MoveToStackAsync(bob, 1);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Money.SettleAsync(good, Ct));
        Assert.Equal(((992_995L, 5L), (1_006_930L, 0L), 70L), (await world.MoneyAsync(ann), await world.MoneyAsync(bob), await world.HouseRakeAsync()));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_settlement_of_a_round_that_is_not_there_to_be_settled_is_refused_with_why(string which)
    {
        await using var world = await OpenAsync(which);
        var players = new List<StorePlayer>();
        for (var i = 0; i < 6; i++)
        {
            players.Add(await world.PlayerAsync(1_000_000));
        }

        var voided = await HeldAsync(world, players[0], players[1]);
        var quarantined = await HeldAsync(world, players[2], players[3]);
        var fenced = await HeldAsync(world, players[4], players[5]);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Money.VoidAsync(voided, VoidReason.Stop, Refunded, Ct));
        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Money.QuarantineAsync(quarantined, UnderReview, Ct)).Value);
        SettleRequest Of(long round, SlotClaim host) => new(host, round, [new SeatSettlement(0, -7_000, 0, 1, 0), new SeatSettlement(1, 6_860, 140, 1, 0)], 7_000, 140, 1, new byte[] { 1 });
        var old = world.Host;

        var ofTheVoided = await world.Money.SettleAsync(Of(voided, old), Ct);
        var ofTheQuarantined = await world.Money.SettleAsync(Of(quarantined, old), Ct);
        var ofNone = await world.Money.SettleAsync(Of(fenced + 1, old), Ct);
        await world.ClaimAgainAsync();
        var byTheFencedHost = await world.Money.SettleAsync(Of(fenced, old), Ct);

        Assert.Equal(SettleRefusal.RoundVoided, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(ofTheVoided).Why);
        Assert.Equal(SettleRefusal.RoundQuarantined, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(ofTheQuarantined).Why);
        Assert.Equal(SettleRefusal.NoSuchRound, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(ofNone).Why);
        Assert.Equal(SettleRefusal.Fenced, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(byTheFencedHost).Why);
        Assert.Equal(CardRoundStatus.Playing, await world.StatusAsync(fenced));
        Assert.Equal(0, await world.HouseRakeAsync());
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_void_its_notices_its_replay_and_the_rounds_it_does_not_take(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(300_000), await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000));
        var round = await HeldAsync(world, ann, bob);
        var settled = await HeldAsync(world, cho, dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Money.SettleAsync(
            new SettleRequest(world.Host, settled, [new SeatSettlement(0, -7_000, 0, 1, 0), new SeatSettlement(1, 6_860, 140, 1, 0)], 7_000, 140, 1, new byte[] { 1 }), Ct));

        var first = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Money.VoidAsync(round, VoidReason.RetireLimit, Refunded, Ct));
        var again = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Money.VoidAsync(round, VoidReason.TableFault, "other words", Ct));
        var ofTheSettled = await world.Money.VoidAsync(settled, VoidReason.Stop, Refunded, Ct);
        var ofNone = await world.Money.VoidAsync(settled + 1, VoidReason.Stop, Refunded, Ct);
        var settleAfter = await world.Money.SettleAsync(
            new SettleRequest(world.Host, round, [new SeatSettlement(0, 0, 0, 1, 0), new SeatSettlement(1, 0, 0, 1, 0)], 0, 0, 1, new byte[] { 1 }), Ct);

        Assert.Equal((false, true), (first.Replayed, again.Replayed));
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, bob.Id, 300_000, 0)], first.Value.Seats);
        Assert.Equal(VoidRefusal.RoundSettled, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(ofTheSettled).Why);
        Assert.Equal(VoidRefusal.NoSuchRound, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(ofNone).Why);
        Assert.Equal(SettleRefusal.RoundVoided, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(settleAfter).Why);
        Assert.Equal(((1_000_000L, 0L), (300_000L, 0L)), (await world.MoneyAsync(ann), await world.MoneyAsync(bob)));

        // One notice a seat of the voided round, written once; none for a round whose result stands.
        Assert.Equal([Refunded], await world.NoticesAsync(ann));
        Assert.Equal([Refunded], await world.NoticesAsync(bob));
        Assert.Empty(await world.NoticesAsync(cho));
        Assert.Equal(CardRoundStatus.Voided, await world.StatusAsync(round));
        Assert.Equal(CardRoundStatus.Settled, await world.StatusAsync(settled));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task A_quarantine_and_what_follows_it(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob, watcher) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000));
        var table = await TableOfAsync(world, 4, ann, bob, watcher);
        var round = await RoundIdAsync(world);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(HoldOf(world, round, table, ann, bob), Ct));

        var first = await world.Money.QuarantineAsync(round, UnderReview, Ct);
        var again = await world.Money.QuarantineAsync(round, "other words", Ct);
        var voidAfter = await world.Money.VoidAsync(round, VoidReason.TableFault, Refunded, Ct);

        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(first).Value);
        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(again).Value);
        Assert.Equal(VoidRefusal.RoundQuarantined, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(voidAfter).Why);

        // No coin moved: the holds stay held. Each seat OF THE ROUND has the words, once; its table is closed.
        Assert.Equal(((900_000L, 100_000L), (900_000L, 100_000L)), (await world.MoneyAsync(ann), await world.MoneyAsync(bob)));
        Assert.Equal([UnderReview], await world.NoticesAsync(ann));
        Assert.Equal([UnderReview], await world.NoticesAsync(bob));
        Assert.Empty(await world.NoticesAsync(watcher));
        Assert.False(await world.TableIsOpenAsync(table));
        Assert.False(await world.HasOpenSeatAsync(ann));
        Assert.False(await world.HasOpenSeatAsync(bob));

        // KNOWN LOOSENESS OF THE FAKE (the design's list of P6.2a, point 6): "the round's table is closed and its open
        // seats ended" is EVERY open seat of the table, by row — the real store's. The fake ends the round's seats only:
        // a seat that watched keeps its row there.
        Assert.Equal(world.IsFake, await world.HasOpenSeatAsync(watcher));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task The_resolver_of_rounds_in_doubt_takes_a_round_playing_under_a_closed_table_and_no_other(string which)
    {
        await using var world = await OpenAsync(which);
        var players = new List<StorePlayer>();
        for (var i = 0; i < 8; i++)
        {
            players.Add(await world.PlayerAsync(1_000_000));
        }

        var (inDoubtTable, inDoubt) = await HeldAtAsync(world, players[0], players[1]);
        var (settledTable, settled) = await HeldAtAsync(world, players[2], players[3]);
        var (_, healthy) = await HeldAtAsync(world, players[4], players[5]);
        var (drainedTable, drained) = await HeldAtAsync(world, players[6], players[7]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Money.SettleAsync(
            new SettleRequest(world.Host, settled, [new SeatSettlement(0, -7_000, 0, 1, 0), new SeatSettlement(1, 6_860, 140, 1, 0)], 7_000, 140, 1, new byte[] { 1 }), Ct));
        await world.MoveToStackAsync(players[6], -1);
        foreach (var table in new[] { inDoubtTable, settledTable, drainedTable })
        {
            Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Seats.CloseTableAsync(table, Ct)).Value);
        }

        var pass = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Slots.SweepRoundsInDoubtAsync(TimeSpan.Zero, Refunded, UnderReview, Ct)).Value;
        var again = Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Slots.SweepRoundsInDoubtAsync(TimeSpan.Zero, Refunded, UnderReview, Ct)).Value;

        Assert.Equal(new DoubtSweep(RoundsVoided: 1, RoundsQuarantined: 1, RoundsLeft: 0), pass);
        Assert.Equal(new DoubtSweep(0, 0, 0), again);
        Assert.Equal(
            (CardRoundStatus.Voided, CardRoundStatus.Settled, CardRoundStatus.Playing, CardRoundStatus.Quarantined),
            (await world.StatusAsync(inDoubt), await world.StatusAsync(settled), await world.StatusAsync(healthy), await world.StatusAsync(drained)));
        Assert.Equal(((1_000_000L, 0L), (1_000_000L, 0L)), (await world.MoneyAsync(players[0]), await world.MoneyAsync(players[1])));
        Assert.Equal([Refunded], await world.NoticesAsync(players[0]));
        Assert.Equal([Refunded], await world.NoticesAsync(players[1]));
        Assert.Empty(await world.NoticesAsync(players[2]));
        Assert.Empty(await world.NoticesAsync(players[4]));
        Assert.Equal([UnderReview], await world.NoticesAsync(players[6]));
        Assert.Equal([UnderReview], await world.NoticesAsync(players[7]));
    }

    [Theory]
    [MemberData(nameof(BothStores))]
    public async Task Who_sits_where_a_seat_given_refused_and_ended_by_its_row(string which)
    {
        await using var world = await OpenAsync(which);
        var (ann, bob) = (await world.PlayerAsync(1_000_000), await world.PlayerAsync(1_000_000));
        var table = await OpenTableAsync(world, seats: 4);
        var other = await OpenTableAsync(world, seats: 2);
        var closed = await OpenTableAsync(world, seats: 2);
        await world.Seats.CloseTableAsync(closed, Ct);

        var first = Assert.IsType<Seating.Seated>(await world.Seats.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct));
        var placeTaken = await world.Seats.SeatAsync(world.Host, new SeatKey(table, 0, bob.Id), Ct);
        var elsewhere = await world.Seats.SeatAsync(world.Host, new SeatKey(other, 0, ann.Id), Ct);
        var both = await world.Seats.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct);
        var atAClosedTable = await world.Seats.SeatAsync(world.Host, new SeatKey(closed, 0, bob.Id), Ct);
        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Seats.ReadStandingAsync(ann.Id, Ct)).Value;
        var ended = await world.Seats.EndSeatAsync(first.SeatRowId, Ct);
        var second = Assert.IsType<Seating.Seated>(await world.Seats.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct));
        var late = await world.Seats.EndSeatAsync(first.SeatRowId, Ct);
        var closedTwice = (await world.Seats.CloseTableAsync(other, Ct), await world.Seats.CloseTableAsync(other, Ct));
        var old = world.Host;
        await world.ClaimAgainAsync();
        var byTheFencedHost = await world.Seats.SeatAsync(old, new SeatKey(table, 1, bob.Id), Ct);
        var tableByTheFencedHost = await world.Seats.OpenTableAsync(old, Game, Stake, 2, Ct);

        Assert.IsType<Seating.PlaceTaken>(placeTaken);
        Assert.IsType<Seating.SeatedElsewhere>(elsewhere);
        Assert.IsType<Seating.SeatedElsewhere>(both);
        Assert.IsType<Seating.TableNotOpen>(atAClosedTable);
        Assert.Equal(new SeatRow(first.SeatRowId, new SeatKey(table, 0, ann.Id), Game, Stake, 4, 1, old.Epoch), standing.Seat);
        Assert.Equal((1_000_000L, 0L), (standing.Balances.Gold, standing.TableStack));
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(ended).Value);
        Assert.NotEqual(first.SeatRowId, second.SeatRowId);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(late).Value);
        Assert.True(await world.HasOpenSeatAsync(ann));
        Assert.Equal((true, false), (Assert.IsType<StoreAnswer<bool>.Done>(closedTwice.Item1).Value, Assert.IsType<StoreAnswer<bool>.Done>(closedTwice.Item2).Value));
        Assert.IsType<Seating.TableNotOpen>(byTheFencedHost);
        Assert.IsType<TableOpening.Fenced>(tableByTheFencedHost);
        Assert.False(await world.HasOpenSeatAsync(bob));
    }

    /// <summary>
    /// The words an operator's void leaves each seat (the worker's tables-void, which cannot see the game host's own words)
    /// are the table's sentence for a round voided and refunded on a fault: one sentence, written twice, held equal here.
    /// </summary>
    [Fact]
    public void The_words_an_operators_void_leaves_are_the_tables_own_for_a_refunded_round()
    {
        Assert.Equal(TableWords.RoundVoidedByFault, SlotCommands.OperatorVoidNotice);
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundUnderReview), (TableNotices.RoundRefunded, TableNotices.RoundUnderReview));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The same calls for both stores
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<IStoreWorld> OpenAsync(string which) =>
        which == "PostgreSQL" ? await PostgresWorld.OpenAsync(await fixture.CreateDatabaseAsync()) : new FakeWorld();

    private static async Task<long> RoundIdAsync(IStoreWorld world) =>
        Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await world.Money.DrawRoundIdsAsync(1, Ct)).Value.First;

    private static async Task<long> OpenTableAsync(IStoreWorld world, int seats) =>
        Assert.IsType<TableOpening.Opened>(await world.Seats.OpenTableAsync(world.Host, Game, Stake, seats, Ct)).TableId;

    private static async Task<long> SitAsync(IStoreWorld world, long table, int seat, StorePlayer player) =>
        Assert.IsType<Seating.Seated>(await world.Seats.SeatAsync(world.Host, new SeatKey(table, seat, player.Id), Ct)).SeatRowId;

    /// <summary>A table of <paramref name="seats"/> places with these players at places 0, 1, 2…</summary>
    private static async Task<long> TableOfAsync(IStoreWorld world, int seats, params StorePlayer[] players)
    {
        var table = await OpenTableAsync(world, seats);
        for (var seat = 0; seat < players.Length; seat++)
        {
            await SitAsync(world, table, seat, players[seat]);
        }

        return table;
    }

    private static HoldRequest HoldOf(IStoreWorld world, long roundId, long tableId, params StorePlayer[] players) =>
        new(world.Host, roundId, tableId, Game, Stake, Hold, CardTableWorld.Rate, RulesVersion: 1, """{"opening":true}""",
            [.. players.Select((player, seat) => new HeldSeat(seat, player.Id, player.LoginId))], CardMoneyModel.HoldPerRound);

    private static async Task<(long Table, long Round)> HeldAtAsync(IStoreWorld world, params StorePlayer[] players)
    {
        var table = await TableOfAsync(world, 2, players);
        var round = await RoundIdAsync(world);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Money.HoldAsync(HoldOf(world, round, table, players), Ct));
        return (table, round);
    }

    private static async Task<long> HeldAsync(IStoreWorld world, params StorePlayer[] players) => (await HeldAtAsync(world, players)).Round;

    /// <summary>Coins from one player's main account to another's: by hand, through each world's own back door.</summary>
    private static async Task PayAsync(IStoreWorld world, StorePlayer from, StorePlayer to, long amount)
    {
        switch (world)
        {
            case FakeWorld fake:
                fake.Pay(from, to, amount);
                break;
            case PostgresWorld real:
                await real.PayAsync(from, to, amount);
                break;
            default:
                throw new InvalidOperationException("A world this suite does not know.");
        }
    }

    /// <summary>The frame's fake store, arranged as its own tests arrange it (<see cref="TableWorld"/>).</summary>
    private sealed class FakeWorld : IStoreWorld
    {
        private readonly FakeTableStore _store = new();
        private long _lastPlayer = 1_000;

        public FakeWorld() => _store.SetSwitch(Game, open: true);

        public bool IsFake => true;

        public ITableMoney Money => _store;

        public ISeatRegistry Seats => _store;

        public ITableSlots Slots => _store;

        public SlotClaim Host { get; private set; } = TableWorld.Host;

        public Task<StorePlayer> PlayerAsync(long funds)
        {
            var id = ++_lastPlayer;
            _store.Fund(id, funds);
            return Task.FromResult(new StorePlayer(id, id + 4_000));
        }

        public Task SwitchAsync(bool open)
        {
            _store.SetSwitch(Game, open);
            return Task.CompletedTask;
        }

        public Task EndLoginAsync(StorePlayer player)
        {
            _store.EndLogin(player.LoginId);
            return Task.CompletedTask;
        }

        public Task<SlotClaim> ClaimAgainAsync()
        {
            _store.Fence();
            Host = Host with { Epoch = Host.Epoch + 1, Incarnation = Guid.NewGuid() };
            return Task.FromResult(Host);
        }

        public Task MoveToStackAsync(StorePlayer player, long amount)
        {
            _store.SetMain(player.Id, _store.MainOf(player.Id) - amount);
            _store.SetStack(player.Id, _store.StackOf(player.Id) + amount);
            return Task.CompletedTask;
        }

        public void Pay(StorePlayer from, StorePlayer to, long amount)
        {
            _store.SetMain(from.Id, _store.MainOf(from.Id) - amount);
            _store.SetMain(to.Id, _store.MainOf(to.Id) + amount);
        }

        public Task<(long Main, long Stack)> MoneyAsync(StorePlayer player) => Task.FromResult((_store.MainOf(player.Id), _store.StackOf(player.Id)));

        public Task<long> HouseRakeAsync() => Task.FromResult(_store.HouseRake);

        public Task<CardRoundStatus?> StatusAsync(long roundId) => Task.FromResult(_store.StatusOf(roundId));

        public Task<ImmutableArray<string>> NoticesAsync(StorePlayer player) =>
            Task.FromResult<ImmutableArray<string>>([.. _store.Notices.Where(notice => notice.PlayerId == player.Id).Select(notice => notice.Body)]);

        public Task<bool> HasOpenSeatAsync(StorePlayer player) => Task.FromResult(_store.HasOpenSeat(player.Id));

        public Task<bool> TableIsOpenAsync(long tableId) => Task.FromResult(_store.TableIsOpen(tableId));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The real store over a database of its own, arranged as its own tests arrange it (<see cref="CardTableWorld"/>).</summary>
    private sealed class PostgresWorld(TestDatabase db, CardTableWorld world) : IStoreWorld
    {
        private readonly Dictionary<long, TestPlayer> _players = [];
        private int _payments;

        public static async Task<PostgresWorld> OpenAsync(TestDatabase db) => new(db, await CardTableWorld.CreateAsync(db));

        public bool IsFake => false;

        public ITableMoney Money => world.Store;

        public ISeatRegistry Seats => world.Store;

        public ITableSlots Slots => world.Store;

        public SlotClaim Host => world.Host;

        public async Task<StorePlayer> PlayerAsync(long funds)
        {
            var player = await world.PlayerAsync(funds);
            _players[player.Id] = player;
            return new StorePlayer(player.Id, player.LoginId);
        }

        public Task SwitchAsync(bool open) => world.SwitchAsync(open);

        public Task EndLoginAsync(StorePlayer player) => world.RevokeAsync(player.LoginId);

        public async Task<SlotClaim> ClaimAgainAsync()
        {
            world.HostIs(await world.ClaimAsync());
            return world.Host;
        }

        public Task MoveToStackAsync(StorePlayer player, long amount) => amount == 0 ? Task.CompletedTask : world.StrandAsync(_players[player.Id], amount);

        public async Task PayAsync(StorePlayer from, StorePlayer to, long amount) =>
            await db.Ledger.PostAsync(
                LedgerCommand.Create(
                    IdempotencyKey.From($"test:pay:{++_payments:D4}"),
                    TransactionKind.Transfer,
                    [new Posting(_players[from.Id].Main, -amount), new Posting(_players[to.Id].Main, amount)]),
                Ct);

        public async Task<(long Main, long Stack)> MoneyAsync(StorePlayer player) => (await world.MainAsync(_players[player.Id]), await world.StackAsync(_players[player.Id]));

        public Task<long> HouseRakeAsync() => world.HouseRakeAsync();

        public async Task<CardRoundStatus?> StatusAsync(long roundId) => (await world.RoundAsync(roundId))?.Status;

        public Task<ImmutableArray<string>> NoticesAsync(StorePlayer player) => world.NoticesAsync(_players[player.Id]);

        public async Task<bool> HasOpenSeatAsync(StorePlayer player) =>
            await world.CountAsync($"game.card_seat WHERE player_id = {player.Id} AND left_at IS NULL") == 1;

        public async Task<bool> TableIsOpenAsync(long tableId) => await world.CountAsync($"game.card_table WHERE id = {tableId} AND status = 1") == 1;

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
