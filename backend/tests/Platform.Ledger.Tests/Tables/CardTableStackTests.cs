using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// THE TABLE STACK (docs/THIET-KE-VI-BAN.md, approved 2026-10-26; V050) on real PostgreSQL, through the runtime role: the
/// buy-in (T1), the deal that posts nothing (T2), the settlement between the stacks (T3), the void that moves no coin,
/// and the cash-out (T4) — in the transaction that ends a sitting, by the sweep of a slot, and by the cash-out of stacks
/// nobody uses. Each race the design names (§4) is run, and each crash point of a settlement.
/// </summary>
public sealed class CardTableStackTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------------
    // T1 — the buy-in
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_buy_in_moves_coins_from_the_main_account_to_the_table_stack_once_under_its_sittings_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        var coins = await world.Cards.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var request = world.BuyInOf(table, rows[0], 0, ann, number: 0, amount: 50_000);

        var first = Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Applied>(await world.Store.BuyInAsync(request, Ct));
        var again = Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Applied>(await world.Store.BuyInAsync(request, Ct));

        Assert.Equal((false, true, first.TransactionId), (first.Replayed, again.Replayed, again.TransactionId));
        Assert.Equal(new BoughtIn(Chips: 50_000, Balance: 950_000), first.Value);
        Assert.Equal(first.Value, again.Value);
        Assert.Equal((950_000, 50_000), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 2, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.TableBuyIn], await world.TransactionsOfSittingAsync(rows[0]));
        Assert.Equal(first.TransactionId, await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{rows[0]}:0'"));

        // A top-up takes the next number, from one coin, up to the most a sitting holds — and not one coin above it: the
        // WHOLE of that one is refused, never cut (§1 C4).
        Assert.Equal(new BoughtIn(Chips: 100_000, Balance: 900_000), await world.BuyAsync(table, rows[0], 0, ann, number: 1, amount: 50_000));
        Assert.Equal(BuyInRefusal.AboveMost, Refused(await world.Store.BuyInAsync(world.BuyInOf(table, rows[0], 0, ann, number: 2, amount: 1), Ct)));
        Assert.Equal((900_000, 100_000), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        Assert.Equal(coins, await world.Cards.CoinsAsync());
        await LedgerProbe.AssertReconciledAsync(db, before.Transactions + 2, Ct);
    }

    [Fact]
    public async Task A_buy_in_is_refused_in_the_contracts_order_and_its_refusal_is_remembered_for_its_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, poor) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(5_000));
        var (table, rows) = await world.TableOfAsync(ann, bob, poor);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        Task<MoneyOutcome<BoughtIn, BuyInRefusal>> BuyAsync(long row, int seat, TestPlayer player, int number, long amount) =>
            world.Store.BuyInAsync(world.BuyInOf(table, row, seat, player, number, amount), Ct);

        Assert.Equal(BuyInRefusal.BelowLeast, Refused(await BuyAsync(rows[0], 0, ann, 0, CardTableStackWorld.Least - 1)));
        Assert.Equal(BuyInRefusal.AboveMost, Refused(await BuyAsync(rows[1], 1, bob, 0, CardTableStackWorld.Most + 1)));
        Assert.Equal(BuyInRefusal.CannotCover, Refused(await BuyAsync(rows[2], 2, poor, 0, CardTableStackWorld.Least)));
        Assert.Equal(BuyInRefusal.SittingNotOpen, Refused(await BuyAsync(rows[1], 0, bob, 1, CardTableStackWorld.Least)));

        // The game closed: refused, and the number is SPENT. Opened again, that number answers that refusal — an attempt
        // the host gave up on a connection, arriving late, commits nothing (FM2-3). The number asked for ANOTHER buy-in is
        // a conflict, never the earlier refusal passed off as its answer (CLAUDE.md rule 3; review rs-vb1, L6).
        await world.SwitchAsync(open: false);
        Assert.Equal(BuyInRefusal.GameClosed, Refused(await BuyAsync(rows[1], 1, bob, 2, CardTableStackWorld.Least)));
        await world.SwitchAsync(open: true);
        Assert.Equal(BuyInRefusal.GameClosed, Refused(await BuyAsync(rows[1], 1, bob, 2, CardTableStackWorld.Least)));
        Assert.Equal(0L, Conflicted(await BuyAsync(rows[1], 1, bob, 2, 20_000)));
        Assert.Equal(0L, Conflicted(await BuyAsync(rows[0], 0, ann, 0, CardTableStackWorld.Least)));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(5L, await world.Cards.CountAsync("game.card_buy_in WHERE NOT applied"));

        // The next numbers apply — and one that applied answers another intent under it with a conflict too.
        Assert.Equal(new BoughtIn(CardTableStackWorld.Least, CardTableWorld.Funds - CardTableStackWorld.Least), await world.BuyAsync(table, rows[0], 0, ann, 1, CardTableStackWorld.Least));
        Assert.Equal(new BoughtIn(20_000, CardTableWorld.Funds - 20_000), await world.BuyAsync(table, rows[1], 1, bob, 3, 20_000));
        Assert.Equal(
            await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{rows[1]}:3'"),
            Conflicted(await BuyAsync(rows[1], 1, bob, 3, 30_000)));

        // A table that closed takes no buy-in.
        Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct));
        Assert.Equal(BuyInRefusal.TableNotOpen, Refused(await BuyAsync(rows[0], 0, ann, 2, 1_000)));
        Assert.Equal((CardTableStackWorld.Least, 20_000L), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));
    }

    /// <summary>B2: while a round holds a player's chips no buy-in moves them — refused UNDER THE LOCK of the stack.</summary>
    [Fact]
    public async Task While_a_round_holds_a_players_chips_a_buy_in_is_refused_and_after_the_round_one_applies()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        Assert.Equal(BuyInRefusal.InRound, Refused(await world.Store.BuyInAsync(world.BuyInOf(table, rows[0], 0, ann, 1, 10_000), Ct)));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct));
        Assert.Equal(new BoughtIn(69_800, 940_000), await world.BuyAsync(table, rows[0], 0, ann, 2, 10_000));
    }

    [Fact]
    public async Task A_thousand_attempts_of_one_buy_in_at_once_apply_it_exactly_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        var request = world.BuyInOf(table, rows[0], 0, ann, 0, 50_000);
        using var inFlight = new SemaphoreSlim(64);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 1_000).Select(_ => Task.Run(async () =>
        {
            await inFlight.WaitAsync(Ct);
            try
            {
                return await world.Store.BuyInAsync(request, Ct);
            }
            finally
            {
                inFlight.Release();
            }
        })));

        Assert.Single(outcomes, outcome => outcome is MoneyOutcome<BoughtIn, BuyInRefusal>.Applied { Replayed: false });
        Assert.All(outcomes, outcome => Assert.True(
            outcome is MoneyOutcome<BoughtIn, BuyInRefusal>.Applied or MoneyOutcome<BoughtIn, BuyInRefusal>.Unknown or MoneyOutcome<BoughtIn, BuyInRefusal>.Unavailable,
            outcome.ToString()));
        Assert.Equal(1L, await world.Cards.CountAsync($"ledger.transaction WHERE idempotency_key = 'tx:card-buyin:{rows[0]}:0'"));
        Assert.Equal((950_000, 50_000), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // T2 — the deal
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_deal_posts_nothing_and_writes_the_round_with_each_seats_chips()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var round = await world.Cards.RoundIdAsync();
        var request = world.DealOf(round, table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var dealt = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));
        var again = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));
        var other = await world.Store.HoldAsync(request with { Stake = 2_000, Hold = 2_000 }, Ct);

        Assert.Equal((false, 0L, true, 0L), (dealt.Replayed, dealt.TransactionId, again.Replayed, again.TransactionId));
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 50_000), new SeatFunds(1, bob.Id, 970_000, 30_000)], dealt.Value.Seats);
        Assert.Equal(dealt.Value.Seats, again.Value.Seats);
        Assert.Equal(0L, Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Conflict>(other).AppliedTransactionId);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Playing, null, null, null, Ended: false, Quarantined: false, Dealt: 2, Hold: 50_000, CardTableWorld.Rate),
            await world.Cards.RoundAsync(round));
        Assert.Equal((short)CardMoneyModel.TableStack, await world.ModelOfAsync(round));
        Assert.Equal("0:50000:-:-:-:-,1:30000:-:-:-:-", await world.SeatsOfAsync(round));
    }

    [Fact]
    public async Task A_deal_refuses_a_seat_with_fewer_chips_than_the_least_and_the_refusal_is_remembered_for_the_round_id()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        var round = await world.Cards.RoundIdAsync();
        var request = world.DealOf(round, table, ann, bob);

        var first = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(request, Ct)).Why);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var again = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(request, Ct)).Why);

        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.CannotCover)], first.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 50_000), new SeatFunds(1, bob.Id, 1_000_000, 0)], first.Funds);
        Assert.Equal(first.Refused, again.Refused);
        Assert.Null(await world.Cards.RoundAsync(round));

        // Another deal under that id: a conflict, never the refusal of the deal it was (CLAUDE.md rule 3; review round 2, L2).
        Assert.Equal(0L, Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Conflict>(await world.Store.HoldAsync(world.DealOf(round, table, bob, ann), Ct)).AppliedTransactionId);

        // A new id deals.
        var (dealt, held) = await world.DealtAsync(table, ann, bob);
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 50_000), new SeatFunds(1, bob.Id, 970_000, 30_000)], held.Seats);
        Assert.Equal(CardRoundStatus.Playing, (await world.Cards.RoundAsync(dealt))!.Status);
    }

    /// <summary>
    /// B2 at the deal: a player whose sitting ended while a round held its chips, seated at another table before that
    /// round ended, is refused by that table's deal (StrandedStack) — two rounds never hold one stack — until the round has
    /// ended, and then dealt with the chips it left (review rs-vb1, L5).
    /// </summary>
    [Fact]
    public async Task A_deal_refuses_a_seat_whose_chips_another_round_holds_until_that_round_has_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        Assert.True(Done(await world.Store.EndSeatAsync(rows[0], Ct)));
        var (other, otherRows) = await world.TableOfAsync(ann, cho);
        await world.BuyAsync(other, otherRows[1], 1, cho, 0, 20_000);
        var request = world.DealOf(await world.Cards.RoundIdAsync(), other, ann, cho);

        var refused = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(request, Ct)).Why);

        Assert.Equal([new SeatHoldRefusal(0, SeatHoldFault.StrandedStack)], refused.Refused);
        Assert.Null(await world.Cards.RoundAsync(request.RoundId));

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct));
        var (_, held) = await world.DealtAsync(other, ann, cho);
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 59_800), new SeatFunds(1, cho.Id, 980_000, 20_000)], held.Seats);
    }

    /// <summary>§4: a buy-in and a deal sent at once — whichever locks the stack first, the deal's chips are the stack's.</summary>
    [Fact]
    public async Task A_buy_in_and_a_deal_sent_at_once_never_disagree_on_a_seats_chips()
    {
        const int Races = 200;
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, CardTableStackWorld.Least);
        await world.BuyAsync(table, rows[1], 1, bob, 0, CardTableStackWorld.Least);
        var bought = 0;
        for (var race = 1; race <= Races; race++)
        {
            var round = await world.Cards.RoundIdAsync();
            var number = race;
            var buy = Task.Run(() => world.Store.BuyInAsync(world.BuyInOf(table, rows[0], 0, ann, number, 100), Ct));
            var deal = Task.Run(() => world.Store.HoldAsync(world.DealOf(round, table, ann, bob), Ct));
            await Task.WhenAll(buy, deal);

            var held = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await deal);
            switch (await buy)
            {
                case MoneyOutcome<BoughtIn, BuyInRefusal>.Applied:
                    bought++;
                    break;
                case var other:
                    Assert.Equal(BuyInRefusal.InRound, Refused(other));
                    break;
            }

            // The chips the deal wrote are what the stack holds: nothing moves it while the round plays.
            Assert.Equal(await world.Cards.StackAsync(ann), held.Value.Seats[0].Chips);
            Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        }

        Assert.Equal(CardTableStackWorld.Least + (100L * bought), await world.Cards.StackAsync(ann));
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // T3 — the settlement
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_settlement_moves_chips_between_the_stacks_and_books_the_rake_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var coins = await world.Cards.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var request = world.Cards.SettlementOf(round, 10_000, 10_000, -10_000);

        var first = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));
        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        Assert.Equal((false, true, first.TransactionId), (first.Replayed, again.Replayed, again.TransactionId));
        Assert.Equal([new SettledSeat(0, ann.Id, 9_800, 200, 950_000, 59_800), new SettledSeat(1, bob.Id, -10_000, 0, 970_000, 20_000)], first.Value.Seats);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal(((950_000L, 59_800L), (970_000L, 20_000L)), ((await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)), (await world.Cards.MainAsync(bob), await world.Cards.StackAsync(bob))));
        Assert.Equal(200, await world.Cards.HouseRakeAsync());
        Assert.Equal(coins, await world.Cards.CoinsAsync());

        // ONE ledger transaction, under the round of the TABLE STACK (reference kind 9, never 3): two stacks and the rake.
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 3, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.Settle], await world.TransactionsOfAsync(round));
        Assert.Empty(await world.Cards.TransactionsOfAsync(round));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Settled, Collected: 10_000, Rake: 200, null, Ended: true, Quarantined: false, Dealt: 2, Hold: 50_000, CardTableWorld.Rate),
            await world.Cards.RoundAsync(round));
        Assert.Equal("0:50000:9800:200:950000:59800,1:30000:-10000:0:970000:20000", await world.SeatsOfAsync(round));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    /// <summary>The brake: a request that does not add up moves nothing, and says which line it failed — for the log.</summary>
    [Fact]
    public async Task A_settlement_that_does_not_add_up_is_invalid_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        SettleRequest Of(long net0, long net1, long collected, long rake0 = 0) =>
            new(world.Cards.Host, round, [new SeatSettlement(0, net0, rake0, 5, 0), new SeatSettlement(1, net1, 0, 5, 0)], collected, rake0, 1, new byte[] { 7 });
        async Task<string> InvalidAsync(SettleRequest request) =>
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(await world.Store.SettleAsync(request, Ct)).Detail;

        Assert.Equal("seat 1 would lose 30001, more than its chips at the deal, 30000", await InvalidAsync(Of(30_001, -30_001, 0)));
        Assert.Equal("the nets and the rake sum to 50, not to zero", await InvalidAsync(Of(100, -50, 0)));
        Assert.Equal("the rake's base 50001 is not within what the other seats brought, 50000", await InvalidAsync(Of(9_800, -10_000, 50_001, 200)));
        Assert.Equal("the rake 201 is above 200 basis points of its base 10000", await InvalidAsync(Of(9_799, -10_000, 10_000, 201)));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));

        // B3: a coin moved into a stack under the round — by hand — and the round's settlement is no longer the stack's.
        await world.Cards.StrandAsync(bob, 1);
        Assert.Equal("the table stack of seat 1 holds 30001, not its chips at the deal, 30000", await InvalidAsync(Of(9_800, -10_000, 10_000, 200)));
        Assert.Equal(CardRoundStatus.Playing, (await world.Cards.RoundAsync(round))!.Status);
        Assert.Equal((50_000, 30_001), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));
    }

    /// <summary>A settlement that moves no chip — every net 0, no rake — has nothing for the ledger: the round's row is its key.</summary>
    [Fact]
    public async Task A_settlement_that_moves_no_chip_settles_the_round_without_a_ledger_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var still = new SettleRequest(world.Cards.Host, round, [new SeatSettlement(0, 0, 0, 3, 0), new SeatSettlement(1, 0, 0, 3, 1)], 0, 0, 1, new byte[] { 9 });

        var first = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(still, Ct));
        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(still, Ct));
        var otherRecord = await world.Store.SettleAsync(still with { Record = new byte[] { 8 } }, Ct);
        var moving = await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct);

        Assert.Equal((false, 0L, true, 0L), (first.Replayed, first.TransactionId, again.Replayed, again.TransactionId));
        Assert.Equal([new SettledSeat(0, ann.Id, 0, 0, 950_000, 50_000), new SettledSeat(1, bob.Id, 0, 0, 970_000, 30_000)], first.Value.Seats);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal(0L, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(otherRecord).AppliedTransactionId);
        Assert.Equal(0L, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(moving).AppliedTransactionId);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Settled, (await world.Cards.RoundAsync(round))!.Status);
        Assert.Equal("0:50000:0:0:950000:50000,1:30000:0:0:970000:30000", await world.SeatsOfAsync(round));
    }

    /// <summary>§4: a settlement and a void of one round sent at once — exactly one of them, every time (CLAUDE.md rule 18).</summary>
    [Fact]
    public async Task A_settlement_and_a_void_of_one_round_sent_at_once_end_it_exactly_one_way_every_time()
    {
        const int Races = 100;
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, CardTableStackWorld.Most);
        await world.BuyAsync(table, rows[1], 1, bob, 0, CardTableStackWorld.Most);
        var (settled, voided) = (0, 0);
        var stacks = (Ann: CardTableStackWorld.Most, Bob: CardTableStackWorld.Most);
        for (var race = 0; race < Races; race++)
        {
            var (round, _) = await world.DealtAsync(table, ann, bob);
            var request = race % 2 == 0 ? world.Cards.SettlementOf(round, 1_000, 1_000, -1_000) : world.Cards.SettlementOf(round, 1_000, -1_000, 1_000);
            var settle = Task.Run(() => world.Store.SettleAsync(request, Ct));
            var voiding = Task.Run(() => world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
            await Task.WhenAll(settle, voiding);

            switch (await settle, await voiding)
            {
                case (MoneyOutcome<SettledRound, SettleRefusal>.Applied { Replayed: false }, MoneyOutcome<VoidedRound, VoidRefusal>.Refused { Why: VoidRefusal.RoundSettled }):
                    settled++;
                    stacks = (stacks.Ann + request.Seats[0].Net, stacks.Bob + request.Seats[1].Net);
                    Assert.Equal(CardRoundStatus.Settled, (await world.Cards.RoundAsync(round))!.Status);
                    break;
                case (MoneyOutcome<SettledRound, SettleRefusal>.Refused { Why: SettleRefusal.RoundVoided }, MoneyOutcome<VoidedRound, VoidRefusal>.Applied { Replayed: false }):
                    voided++;
                    Assert.Equal(CardRoundStatus.Voided, (await world.Cards.RoundAsync(round))!.Status);
                    Assert.Empty(await world.TransactionsOfAsync(round));
                    break;
                case var other:
                    Assert.Fail($"Round {round} ended {other}: not exactly one way.");
                    break;
            }
        }

        Assert.Equal(Races, settled + voided);
        Assert.Equal((stacks.Ann, stacks.Bob), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));
        Assert.Equal((long)settled, await world.Cards.CountAsync($"ledger.transaction WHERE kind = {(short)TransactionKind.Settle} AND reference_kind = {LedgerReferenceKind.TableStackRound}"));
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => [.. Enum.GetValues<LedgerFaultPoint>()];

    /// <summary>§10: a settlement that dies half-way leaves no entry and no settled row — it is ONE transaction.</summary>
    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_settlement_killed_at_any_point_leaves_nothing_of_it_and_the_same_request_then_applies_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = fault.InjectAsync;
        var store = world.Cards.AnotherStore(db.App, ledger);
        var request = world.Cards.SettlementOf(round, 10_000, 10_000, -10_000);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var seatsBefore = await world.SeatsOfAsync(round);

        var killed = await store.SettleAsync(request, Ct);

        Assert.True(fault.Fired && terminated, $"The settlement never reached {point}, or its session outlived it.");
        if (point == LedgerFaultPoint.BeforeCommit)
        {
            Assert.Equal(UnknownOutcomeCause.CommitUnanswered, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Unknown>(killed).Cause);
        }
        else
        {
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Unavailable>(killed);
        }

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.Cards.RoundAsync(round))!.Status);
        Assert.Equal(seatsBefore, await world.SeatsOfAsync(round));

        Assert.False(Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await store.SettleAsync(request, Ct)).Replayed);
        Assert.True(Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await store.SettleAsync(request, Ct)).Replayed);
        Assert.Equal((59_800, 20_000), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(before.Transactions + 1, after.Transactions);
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The void
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_void_of_a_table_stack_round_moves_no_coin_and_tells_every_seat_its_chips_are_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var first = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var again = Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.TableFault, "other words", Ct));
        var settleAfter = await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct);

        Assert.Equal((false, 0L, true, 0L), (first.Replayed, first.TransactionId, again.Replayed, again.TransactionId));
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 50_000), new SeatFunds(1, bob.Id, 970_000, 30_000)], first.Value.Seats);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal(SettleRefusal.RoundVoided, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(settleAfter).Why);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(VoidReason.Stop, (await world.Cards.RoundAsync(round))!.Reason);

        // Whatever words the caller brought for a refund, the seats read that nothing moved: their chips are kept (§11 Q-E).
        Assert.Equal([TableNotices.RoundVoidedChipsKept], await world.Cards.NoticesAsync(ann));
        Assert.Equal([TableNotices.RoundVoidedChipsKept], await world.Cards.NoticesAsync(bob));

        // A round that was settled is not voided.
        var (settled, _) = await world.DealtAsync(table, ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(settled, 10_000, 10_000, -10_000), Ct));
        Assert.Equal(VoidRefusal.RoundSettled, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(await world.Store.VoidAsync(settled, VoidReason.Stop, CardTableWorld.Refunded, Ct)).Why);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // T4 — the cash-out
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_sitting_ends_with_its_whole_stack_cashed_out_in_the_same_transaction_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var ended = await world.Store.EndSeatAsync(rows[0], Ct);
        var again = await world.Store.EndSeatAsync(rows[0], Ct);
        var empty = await world.Store.EndSeatAsync(rows[1], Ct);

        Assert.Equal((true, false, true), (Done(ended), Done(again), Done(empty)));
        Assert.Equal((false, false), (await world.OpenAsync(rows[0]), await world.OpenAsync(rows[1])));
        Assert.Equal((CardTableWorld.Funds, 0L), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 2), (after.Transactions, after.Entries));
        Assert.Equal([TransactionKind.TableBuyIn, TransactionKind.TableCashOut], await world.TransactionsOfSittingAsync(rows[0]));
        Assert.Equal(1L, await world.Cards.CountAsync($"ledger.transaction WHERE idempotency_key = 'tx:card-cashout:{rows[0]}'"));
        Assert.Empty(await world.TransactionsOfSittingAsync(rows[1]));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    /// <summary>B2 and §5: a sitting that ends while a round holds its chips ends alone; the chips follow once the round has ended.</summary>
    [Fact]
    public async Task A_sitting_ended_while_a_round_holds_its_chips_ends_alone_and_its_stack_is_cashed_out_after_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);

        Assert.True(Done(await world.Store.EndSeatAsync(rows[0], Ct)));

        Assert.False(await world.OpenAsync(rows[0]));
        Assert.Equal((950_000, 50_000), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.Cards.SettlementOf(round, 10_000, 10_000, -10_000), Ct));
        Assert.Equal(new StackSweep(1, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);

        Assert.Equal((1_009_800, 0), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        Assert.Equal([TransactionKind.TableBuyIn, TransactionKind.TableCashOut], await world.TransactionsOfSittingAsync(rows[0]));
        Assert.Equal((970_000, 20_000), (await world.Cards.MainAsync(bob), await world.Cards.StackAsync(bob)));
        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);
    }

    /// <summary>§4: the stack of a round in doubt waits for the resolver — a cash-out before it would leave a settlement sent again short.</summary>
    [Fact]
    public async Task A_stack_whose_round_is_in_doubt_stays_until_the_resolver_ends_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct));

        Assert.Equal((true, true), (Done(await world.Store.EndSeatAsync(rows[0], Ct)), Done(await world.Store.EndSeatAsync(rows[1], Ct))));
        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);
        Assert.Equal((50_000, 30_000), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));

        Assert.Equal(
            new DoubtSweep(1, 0, 0),
            Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await world.Store.SweepRoundsInDoubtAsync(TimeSpan.Zero, CardTableWorld.Refunded, CardTableWorld.UnderReview, Ct)).Value);
        Assert.Equal(new StackSweep(2, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);

        Assert.Equal(((CardTableWorld.Funds, 0L), (CardTableWorld.Funds, 0L)), ((await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)), (await world.Cards.MainAsync(bob), await world.Cards.StackAsync(bob))));
        Assert.Equal(CardRoundStatus.Voided, (await world.Cards.RoundAsync(round))!.Status);
        Assert.Equal([TableNotices.RoundVoidedChipsKept], await world.Cards.NoticesAsync(ann));
    }

    /// <summary>
    /// More stranded stacks than a page: ONE pass asks every one of them — a pass that took the first page again would
    /// leave the rest behind it for good when the first page can never be cashed out (review round 2, L1).
    /// </summary>
    [Fact]
    public async Task One_pass_of_the_cash_out_of_stacks_nobody_uses_cashes_out_more_stranded_stacks_than_a_page()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        const int Stranded = 201;
        var rows = new List<long>(Stranded);
        for (var first = 0; first < Stranded; first += 9)
        {
            var players = new List<TestPlayer>();
            for (var i = first; i < Math.Min(first + 9, Stranded); i++)
            {
                players.Add(await world.PlayerAsync());
            }

            var (table, seats) = await world.TableOfAsync([.. players]);
            for (var seat = 0; seat < players.Count; seat++)
            {
                await world.BuyAsync(table, seats[seat], seat, players[seat], 0, CardTableStackWorld.Least);
            }

            rows.AddRange(seats);
        }

        await world.Cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = now() WHERE id IN ({string.Join(", ", rows)})");

        Assert.Equal(new StackSweep(Stranded, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);
        Assert.Equal(0L, await world.Cards.CountAsync($"ledger.account WHERE kind = {(short)AccountKind.PlayerTableStack} AND balance <> 0"));
        Assert.Equal((long)Stranded, await world.Cards.CountAsync("ledger.transaction WHERE idempotency_key LIKE 'tx:card-cashout:%'"));
    }

    [Fact]
    public async Task The_cash_out_of_stacks_nobody_uses_never_touches_a_stack_of_the_hold_model()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var ann = await world.PlayerAsync();
        var table = await world.Cards.TableOfAsync(ann);
        var row = await db.ScalarAsync<long>($"SELECT id FROM game.card_seat WHERE table_id = {table}");
        Assert.True(Done(await world.Store.EndSeatAsync(row, Ct)));
        await world.Cards.StrandAsync(ann, 7_000);

        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);

        Assert.Equal(7_000, await world.Cards.StackAsync(ann));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The sweep of a slot
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>§5: the next start of a slot cashes out every stack its earlier epochs left — BEFORE its door opens.</summary>
    [Fact]
    public async Task The_sweep_of_a_slot_cashes_out_every_stack_its_earlier_epochs_left_and_only_then_is_the_slot_swept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        var (other, otherRows) = await world.TableOfAsync(cho);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        await world.BuyAsync(other, otherRows[0], 0, cho, 0, 20_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var next = await world.Cards.ClaimAsync();
        world.Cards.HostIs(next);

        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;
        var again = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;

        Assert.Equal(new SlotSweep(TablesClosed: 2, RoundsVoided: 1, RoundsQuarantined: 0, SeatsEnded: 3, LiveRoundsLeft: 0, StacksCashedOut: 3, StacksLeft: 0), sweep);
        Assert.Equal(new SlotSweep(0, 0, 0, 0, 0, 0, 0), again);
        foreach (var player in new[] { ann, bob, cho })
        {
            Assert.Equal((CardTableWorld.Funds, 0L), (await world.Cards.MainAsync(player), await world.Cards.StackAsync(player)));
        }

        Assert.Equal(CardRoundStatus.Voided, (await world.Cards.RoundAsync(round))!.Status);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(1, next.Epoch, Ct)).Value);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// A sitting ended by a hand that did not cash it out — what no statement of the store leaves, and a fault may: the
    /// next sweep of its slot names it, cashes it out and counts it. Marking the slot swept compares the ROUNDS alone: the
    /// stacks are the sweep's count, which the host waits on (review rs-vb1, L3).
    /// </summary>
    [Fact]
    public async Task A_stack_a_hand_ended_without_its_cash_out_is_cashed_out_by_the_next_sweep_of_its_slot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.Cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = now() WHERE id = {rows[0]}");
        var next = await world.Cards.ClaimAsync();
        world.Cards.HostIs(next);

        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;

        Assert.Equal(new SlotSweep(TablesClosed: 1, RoundsVoided: 0, RoundsQuarantined: 0, SeatsEnded: 1, LiveRoundsLeft: 0, StacksCashedOut: 1, StacksLeft: 0), sweep);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(1, next.Epoch, Ct)).Value);
        Assert.Equal((CardTableWorld.Funds, 0L), (await world.Cards.MainAsync(ann), await world.Cards.StackAsync(ann)));
        Assert.Equal([TransactionKind.TableBuyIn, TransactionKind.TableCashOut], await world.TransactionsOfSittingAsync(rows[0]));
    }

    /// <summary>
    /// Step 5 of a slot's sweep — the count its door opens on, at 0 (TableHost) — counts a stranded stack the pass could not
    /// move, and never a stack a round still holds: a quarantined round leaves the count, and so does what it holds, for its
    /// operator (review rs-vb1, M2). Counted, those would keep the slot's door shut until somebody resolves the round; not
    /// counted, a stranded stack would let the door open before its chips are home.
    /// </summary>
    [Fact]
    public async Task The_sweep_of_a_slot_counts_a_stack_its_pass_could_not_move_and_never_one_a_round_still_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        var (other, otherRows) = await world.TableOfAsync(cho);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        await world.BuyAsync(other, otherRows[0], 0, cho, 0, 20_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        await world.Cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = now() WHERE id = {otherRows[0]}");

        // The round is quarantined, as the sweep or the resolver leaves a round whose void cannot apply: it closes its table,
        // ends both sittings, and holds ann's and bob's chips until an operator resolves it.
        Assert.Equal(
            CardRoundStatus.Quarantined,
            Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(round, CardTableWorld.UnderReview, Ct)).Value);
        var next = await world.Cards.ClaimAsync();
        world.Cards.HostIs(next);

        // cho's cash-out dies once its postings are known: no answer — the pass leaves it to the next.
        var terminated = false;
        var fault = new OneShotFault(LedgerFaultPoint.AfterPostingsResolved, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        var ledger = TestDatabase.LedgerOver(db.App);
        ledger.FaultInjector = fault.InjectAsync;
        var store = world.Cards.AnotherStore(db.App, ledger);

        var first = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;

        Assert.True(fault.Fired && terminated, "cho's cash-out never reached its postings, or its session outlived it.");
        Assert.Equal(new SlotSweep(TablesClosed: 1, RoundsVoided: 0, RoundsQuarantined: 0, SeatsEnded: 0, LiveRoundsLeft: 0, StacksCashedOut: 0, StacksLeft: 1), first);
        Assert.Equal((50_000, 30_000, 20_000), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob), await world.Cards.StackAsync(cho)));

        var second = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;

        Assert.Equal(new SlotSweep(TablesClosed: 0, RoundsVoided: 0, RoundsQuarantined: 0, SeatsEnded: 0, LiveRoundsLeft: 0, StacksCashedOut: 1, StacksLeft: 0), second);
        Assert.Equal((CardTableWorld.Funds, 0L), (await world.Cards.MainAsync(cho), await world.Cards.StackAsync(cho)));
        Assert.Equal((50_000, 30_000), (await world.Cards.StackAsync(ann), await world.Cards.StackAsync(bob)));
        Assert.Equal(CardRoundStatus.Quarantined, (await world.Cards.RoundAsync(round))!.Status);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await store.MarkSweptAsync(1, next.Epoch, Ct)).Value);
    }

    /// <summary>
    /// R1: a stack that holds chips AFTER its last sitting's cash-out applied was credited by something no round explains.
    /// It is a person's: no sweep names it, moves it or waits on it — counted as left, it would keep a slot's door shut for
    /// good (review rs-vb1, M2).
    /// </summary>
    [Fact]
    public async Task A_stack_credited_after_its_sittings_cash_out_is_left_to_a_person_and_never_counted_as_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        Assert.True(Done(await world.Store.EndSeatAsync(rows[0], Ct)));
        await world.Cards.StrandAsync(ann, 7_000);
        var next = await world.Cards.ClaimAsync();
        world.Cards.HostIs(next);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var stranded = Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value;
        var sweep = Assert.IsType<StoreAnswer<SlotSweep>.Done>(await world.Store.SweepEarlierEpochsAsync(1, next.Epoch, CardTableWorld.Notices, Ct)).Value;

        Assert.Equal(new StackSweep(0, 0), stranded);
        Assert.Equal((0, 0), (sweep.StacksCashedOut, sweep.StacksLeft));
        Assert.Equal(7_000, await world.Cards.StackAsync(ann));
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>
    /// A sitting whose cash-out can never apply — its key taken by another intent — ends ALONE: the seat is not kept open
    /// by money that cannot move, and its stack is a person's, which no sweep counts as left (review rs-vb1, M2).
    /// </summary>
    [Fact]
    public async Task A_sitting_whose_cash_out_can_never_apply_ends_alone_and_leaves_its_stack_to_a_person()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"tx:card-cashout:{rows[0]}"),
                TransactionKind.Transfer,
                [new Posting(ann.Main, -1), new Posting(bob.Main, 1)]),
            Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        Assert.True(Done(await world.Store.EndSeatAsync(rows[0], Ct)));

        Assert.False(await world.OpenAsync(rows[0]));
        Assert.Equal(50_000, await world.Cards.StackAsync(ann));
        Assert.Equal(new StackSweep(0, 0), Assert.IsType<StoreAnswer<StackSweep>.Done>(await world.Store.CashOutStrandedAsync(Ct)).Value);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The schema
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Q-A: a table stack below zero is refused by the DATABASE, whatever code asks (ck_account_balance_non_negative).</summary>
    [Fact]
    public async Task The_database_never_lets_a_table_stack_go_below_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, CardTableStackWorld.Least);
        var stack = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, ann.Id, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<InsufficientFundsException>(() => db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"test:below-zero:{Guid.NewGuid():N}"),
                TransactionKind.Transfer,
                [new Posting(stack, -(CardTableStackWorld.Least + 1)), new Posting(ann.Main, CardTableStackWorld.Least + 1)]),
            Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardTableStackWorld.Least, await world.Cards.StackAsync(ann));
    }

    private static BuyInRefusal Refused(MoneyOutcome<BoughtIn, BuyInRefusal> outcome) =>
        Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Refused>(outcome).Why;

    private static long Conflicted(MoneyOutcome<BoughtIn, BuyInRefusal> outcome) =>
        Assert.IsType<MoneyOutcome<BoughtIn, BuyInRefusal>.Conflict>(outcome).AppliedTransactionId;

    private static bool Done(StoreAnswer<bool> answer) => Assert.IsType<StoreAnswer<bool>.Done>(answer).Value;
}
