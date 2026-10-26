using System.Collections.Immutable;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// THE SETTLEMENT (docs/THIET-KE-P6.md §5.6, §5.7; seam 1, <see cref="ITableMoney.SettleAsync"/>) on real PostgreSQL,
/// through the runtime role: one ledger transaction that returns every hold, moves the nets, books the rake and writes
/// the round's results — after a brake that lets nothing through that does not add up.
/// </summary>
public sealed class CardTableSettleTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The design's own example (§5.7): stake 1,000, A has 500,000 and B 300,000; B goes out, A holds 7 cards.</summary>
    [Fact]
    public async Task A_settlement_returns_every_hold_pays_the_nets_books_the_rake_and_writes_the_rounds_results_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(500_000), await world.PlayerAsync(300_000));
        var (_, round) = await world.HeldAsync(ann, bob);
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var request = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);

        var settled = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        Assert.False(settled.Replayed);
        Assert.Equal(
            [new SettledSeat(0, ann.Id, -7_000, 0, 493_000, 0), new SettledSeat(1, bob.Id, 6_860, 140, 306_860, 0)],
            settled.Value.Seats);
        Assert.Equal((493_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal((306_860, 0), (await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal(140, await world.HouseRakeAsync());
        Assert.Equal(coins, await world.CoinsAsync());

        // ONE more ledger transaction — a settlement that names the round — with 5 entries: two stacks, two mains, the rake.
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 5, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await world.TransactionsOfAsync(round));
        Assert.Equal(settled.TransactionId, await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-settle:{round}'"));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Settled, Collected: 7_000, Rake: 140, null, Ended: true, Quarantined: false, Dealt: 2, CardTableWorld.Hold, CardTableWorld.Rate),
            await world.RoundAsync(round));
        Assert.Equal(
            "0:-7000:0:493000:7:0,1:6860:140:306860:8:1",
            await db.ScalarAsync<string>($"SELECT string_agg(concat_ws(':', seat, net, rake, balance_after, turns, machine_turns), ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round}"));
        Assert.Equal(
            (1, Convert.ToHexString(request.Record.Span)),
            (await db.ScalarAsync<short>($"SELECT record_format FROM game.card_round WHERE id = {round}"),
                await db.ScalarAsync<string>($"SELECT upper(encode(record, 'hex')) FROM game.card_round WHERE id = {round}")));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    [Fact]
    public async Task The_same_settlement_sent_again_is_answered_applied_as_a_replay_with_the_rows_it_wrote_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var request = world.SettlementOf(round, collected: 13_000, 13_000, -13_000);
        var first = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        // The balances have moved since: what a replay answers is what the settlement WROTE, not today's balance.
        await world.StrandAsync(ann, 250_000);
        await world.ClaimAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        Assert.True(again.Replayed);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal([new SettledSeat(0, ann.Id, 12_740, 260, 1_012_740, 0), new SettledSeat(1, bob.Id, -13_000, 0, 987_000, 0)], again.Value.Seats);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>
    /// V10: a seat that loses EXACTLY its hold gets no entry on its main account — and its balance after the settlement
    /// is told all the same, right, on the first application and on a replay: it is computed inside the transaction and
    /// read back from the seat's row, never taken from a ledger entry.
    /// </summary>
    [Fact]
    public async Task A_seat_that_loses_exactly_its_hold_has_no_entry_on_its_main_account_and_its_balance_after_is_right_first_and_replayed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (winner, loser) = (await world.PlayerAsync(250_000), await world.PlayerAsync(430_000));
        var (_, round) = await world.HeldAsync(winner, loser);
        var request = world.SettlementOf(round, collected: 100_000, 100_000, -100_000);

        var first = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));
        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        SettledSeat[] expected = [new(0, winner.Id, 98_000, 2_000, 348_000, 0), new(1, loser.Id, -100_000, 0, 330_000, 0)];
        Assert.Equal(expected, first.Value.Seats);
        Assert.Equal(expected, again.Value.Seats);
        Assert.Equal((330_000, 0), (await world.MainAsync(loser), await world.StackAsync(loser)));
        Assert.Equal(
            0L,
            await world.CountAsync($"ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.idempotency_key = 'tx:card-settle:{round}' AND e.account_id = {loser.Main.Value}"));
        Assert.Equal(
            4L,
            await world.CountAsync($"ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.idempotency_key = 'tx:card-settle:{round}'"));
    }

    /// <summary>
    /// V41, the chop review's vector: four seats at stake 1,000 — the seat that went out first ends BELOW zero, a loser
    /// ends above. Nets −24,160 / +24,000 / +17,000 / −17,000, rake 160 on a base of 8,000: "the winner's net + rake" is
    /// −24,000 and the losing nets sum to 41,160 — neither is the base. The base is what the request SAYS.
    /// </summary>
    [Fact]
    public async Task The_rakes_base_is_the_number_the_request_says_stored_as_it_is_whatever_the_nets_look_like()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var players = new[] { await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync() };
        var (_, round) = await world.HeldAsync(players);
        var coins = await world.CoinsAsync();
        var request = new SettleRequest(
            world.Host,
            round,
            [new SeatSettlement(0, -24_160, 160, 9, 0), new SeatSettlement(1, 24_000, 0, 4, 0), new SeatSettlement(2, 17_000, 0, 5, 1), new SeatSettlement(3, -17_000, 0, 6, 0)],
            Collected: 8_000,
            Rake: 160,
            RecordFormat: 1,
            new byte[] { 7 });

        var settled = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        Assert.Equal([975_840L, 1_024_000, 1_017_000, 983_000], settled.Value.Seats.Select(seat => seat.BalanceAfter));
        var mains = new List<long>();
        foreach (var player in players)
        {
            mains.Add(await world.MainAsync(player));
        }

        Assert.Equal([975_840L, 1_024_000, 1_017_000, 983_000], mains);
        Assert.Equal((8_000, 160), ((await world.RoundAsync(round))!.Collected, (await world.RoundAsync(round))!.Rake));
        Assert.Equal(160, await world.HouseRakeAsync());
        Assert.Equal(coins, await world.CoinsAsync());
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The brake
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every line of the brake (seam 1, SettleAsync), one wrong request each: invalid, and NOTHING has moved — the round
    /// still plays, every hold is still held, no ledger transaction, no result on any seat.
    /// </summary>
    [Theory]
    [InlineData("the nets and the rake do not sum to zero")]
    [InlineData("a seat loses more than its hold")]
    [InlineData("the rake is not the sum of the seats' rake")]
    [InlineData("a seat pays a rake below zero")]
    [InlineData("the base is below zero")]
    [InlineData("the base is above what the other seat holds")]
    [InlineData("the rake is one coin above the rate of the base")]
    [InlineData("the rake is above the rate after rounding down")]
    [InlineData("a seat of the hold is missing")]
    [InlineData("a seat that is not of the round")]
    [InlineData("a seat twice")]
    [InlineData("no seat at all")]
    public async Task A_settlement_that_fails_a_line_of_the_brake_is_invalid_and_nothing_has_moved(string wrong)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var good = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);
        var request = Wrong(good, wrong);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.SettleAsync(request, Ct);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(outcome);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal(2L, await world.CountAsync($"game.card_round_seat WHERE round_id = {round} AND net IS NULL"));

        // And the round is still there to be settled, by the numbers that do add up.
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(good, Ct));
    }

    /// <summary>A settlement of two seats that fails ONE line of the brake, made of one that passes it.</summary>
    private static SettleRequest Wrong(SettleRequest good, string wrong) => wrong switch
    {
        "the nets and the rake do not sum to zero" => good with { Seats = [good.Seats[0], good.Seats[1] with { Net = 6_861 }] },
        "a seat loses more than its hold" => good with { Collected = 100_000, Rake = 0, Seats = [new SeatSettlement(0, -100_001, 0, 1, 0), new SeatSettlement(1, 100_001, 0, 1, 0)] },
        "the rake is not the sum of the seats' rake" => good with { Seats = [good.Seats[0], good.Seats[1] with { Net = 6_860, Rake = 139 }] },
        "a seat pays a rake below zero" => good with { Seats = [good.Seats[0] with { Rake = -1 }, good.Seats[1] with { Rake = 141 }] },
        "the base is below zero" => good with { Collected = -1, Rake = 0, Seats = [new SeatSettlement(0, -7_000, 0, 1, 0), new SeatSettlement(1, 7_000, 0, 1, 0)] },
        "the base is above what the other seat holds" => good with { Collected = 100_001 },
        "the rake is one coin above the rate of the base" => good with { Rake = 141, Seats = [good.Seats[0], good.Seats[1] with { Net = 6_859, Rake = 141 }] },
        "the rake is above the rate after rounding down" => good with { Collected = 7_049, Rake = 141, Seats = [good.Seats[0], good.Seats[1] with { Net = 6_859, Rake = 141 }] },
        "a seat of the hold is missing" => good with { Rake = 0, Collected = 0, Seats = [new SeatSettlement(0, 0, 0, 1, 0)] },
        "a seat that is not of the round" => good with { Seats = [good.Seats[0], good.Seats[1] with { Seat = 2 }] },
        "a seat twice" => good with { Seats = [good.Seats[0], good.Seats[1] with { Seat = 0 }] },
        "no seat at all" => good with { Rake = 0, Collected = 0, Seats = [] },
        _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "Not a line of the brake."),
    };

    /// <summary>
    /// THE BRAKE IS THE STORE'S OWN (CLAUDE.md: the business lives in C#; a constraint is a second wall, not the rule).
    /// The lines V013 also states as CHECKs on the round and on its seats are kept by the store with those CHECKs
    /// DROPPED: invalid, and nothing has moved. (That the CHECKs hold whoever asks is CardTableSchemaTests'.)
    /// </summary>
    [Theory]
    [InlineData("a seat loses more than its hold")]
    [InlineData("a seat pays a rake below zero")]
    [InlineData("the base is below zero")]
    [InlineData("the base is above what the other seat holds")]
    [InlineData("the rake is one coin above the rate of the base")]
    [InlineData("the rake is above the rate after rounding down")]
    public async Task The_brake_is_the_stores_own_its_lines_hold_with_the_databases_checks_dropped(string wrong)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        await world.AsOwnerAsync("ALTER TABLE game.card_round DROP CONSTRAINT ck_card_round_money; ALTER TABLE game.card_round_seat DROP CONSTRAINT ck_card_round_seat_net");
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.SettleAsync(Wrong(world.SettlementOf(round, collected: 7_000, -7_000, 7_000), wrong), Ct);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(outcome);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
    }

    /// <summary>
    /// THE RAKE IS PENDING COLLECTION (measurement M1, docs/soat/p6/m1-quyet-toan.md): a settlement books its rake on the
    /// pending account its round id names — one of sixteen, opened by V013 with ids above every player's account — and
    /// never touches the house's one row, on which the settlements of every table of every host would queue.
    /// </summary>
    [Fact]
    public async Task A_rounds_rake_is_booked_on_the_pending_account_its_round_id_names_and_the_houses_one_row_is_never_touched()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ids = Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await world.Store.DrawRoundIdsAsync(3, Ct)).Value;
        for (var index = 0; index < ids.Count; index++)
        {
            var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
            var table = await world.TableOfAsync(ann, bob);
            Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(ids.First + index, table, ann, bob), Ct));
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(
                await world.Store.SettleAsync(world.SettlementOf(ids.First + index, collected: 7_000 * (index + 1), -7_000 * (index + 1), 7_000 * (index + 1)), Ct));
        }

        // Three rounds of consecutive ids: three accounts, each with its own round's rake.
        Assert.Equal(
            string.Join(',', Enumerable.Range(0, 3).Select(index => (Shard: (ids.First + index) % 16, Rake: 140 * (index + 1))).OrderBy(booked => booked.Shard).Select(booked => $"{booked.Shard}:{booked.Rake}")),
            await db.ScalarAsync<string>("SELECT string_agg(owner_id || ':' || balance, ',' ORDER BY owner_id) FROM ledger.account WHERE kind = 32 AND balance <> 0"));
        Assert.Equal("0:0", await db.ScalarAsync<string>("SELECT balance || ':' || entry_seq FROM ledger.account WHERE kind = 30"));
        Assert.Equal(
            "0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15",
            await db.ScalarAsync<string>("SELECT string_agg(owner_id::text, ',' ORDER BY owner_id) FROM ledger.account WHERE kind = 32"));

        // Locked after the main account and the table stack of every seat, whoever signs up later — and before the
        // house's own row, which the collection locks with them.
        Assert.True(await db.ScalarAsync<bool>(
            "SELECT (SELECT min(id) FROM ledger.account WHERE kind = 32) > (SELECT max(id) FROM ledger.account WHERE kind IN (1, 2, 3, 10, 20))"
            + " AND (SELECT max(id) FROM ledger.account WHERE kind = 32) < (SELECT id FROM ledger.account WHERE kind = 30)"));
        Assert.Equal(840, await world.HouseRakeAsync());
    }

    /// <summary>
    /// A SEAT'S COUNTS ARE THE CALLER'S TO GET RIGHT (review rs1, L3): turns below zero, or more turns played by the
    /// machine than turns at all, are a bug of whoever built the request — thrown, never answered "invalid". "Invalid"
    /// is voided by its caller, and a round that was fairly played must not be refunded for a wrong statistic.
    /// </summary>
    [Theory]
    [InlineData(3, 4)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public async Task A_settlement_whose_turn_counts_cannot_be_is_thrown_back_at_its_caller_and_the_round_plays_on(int turns, int machineTurns)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var good = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var thrown = await Record.ExceptionAsync(() => world.Store.SettleAsync(
            good with { Seats = [good.Seats[0], good.Seats[1] with { Turns = turns, MachineTurns = machineTurns }] }, Ct));

        Assert.IsAssignableFrom<ArgumentException>(thrown);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(good, Ct));
    }

    /// <summary>The floor is the rate's own: a base of 7,049 at 2 % gives 140.98 — the house takes 140.</summary>
    [Fact]
    public async Task The_most_the_house_takes_is_the_rate_of_the_base_rounded_down()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);

        var settled = await world.Store.SettleAsync(world.SettlementOf(round, collected: 7_049, -7_049, 7_049), Ct);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(settled);
        Assert.Equal(140, await world.HouseRakeAsync());
    }

    /// <summary>
    /// The rate is the ROUND's own — the one its hold recorded — whatever anybody believes it is later (review FM2-5): a
    /// round held at 1 % takes no settlement at 2 %.
    /// </summary>
    [Fact]
    public async Task The_rate_of_the_brake_is_the_one_the_rounds_hold_recorded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var round = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(
            await world.Store.HoldAsync(world.HoldOf(round, table, ann, bob) with { RakeBasisPoints = 100 }, Ct));
        var atTwoPercent = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);
        var atOnePercent = atTwoPercent with { Rake = 70, Seats = [atTwoPercent.Seats[0], atTwoPercent.Seats[1] with { Net = 6_930, Rake = 70 }] };

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(await world.Store.SettleAsync(atTwoPercent, Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(atOnePercent, Ct));
        Assert.Equal(70, await world.HouseRakeAsync());
    }

    /// <summary>
    /// The base is bounded by the seats of the DEAL, not by the table's size (review FM2-5): two seats dealt at a table
    /// of four can have paid one hold between them, not three.
    /// </summary>
    [Fact]
    public async Task The_bound_of_the_rakes_base_counts_the_seats_that_were_dealt_in_not_the_tables_places()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, watcher) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        await world.SitAsync(table, 2, watcher);
        var round = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(round, table, ann, bob), Ct));
        var good = world.SettlementOf(round, collected: 100_000, -100_000, 100_000);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(await world.Store.SettleAsync(good with { Collected = 100_001 }, Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(good, Ct));
    }

    /// <summary>
    /// V10: the brake asks that a table stack hold its hold AT LEAST. Below it the settlement is invalid and nothing
    /// moves; above it the settlement goes through — an excess is reconciliation's to report, and as a gate it would
    /// freeze the money of the seats that did nothing.
    /// </summary>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(-100_000, false)]
    [InlineData(1, true)]
    [InlineData(55_555, true)]
    public async Task A_table_stack_below_its_hold_stops_the_settlement_and_one_above_it_does_not(long byHand, bool settles)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        await world.StrandAsync(ann, byHand);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.SettleAsync(world.SettlementOf(round, collected: 7_000, -7_000, 7_000), Ct);

        if (settles)
        {
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(outcome);
            Assert.Equal((1_000_000 - byHand - 7_000, byHand), (await world.MainAsync(ann), await world.StackAsync(ann)));
            Assert.Equal((1_006_860, 0), (await world.MainAsync(bob), await world.StackAsync(bob)));
        }
        else
        {
            Assert.Contains("below its hold", Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(outcome).Detail, StringComparison.Ordinal);
            LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
            Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
            Assert.Equal(100_000, await world.StackAsync(bob));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The key, and the round that is not there to be settled
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>All of a settlement is its intent, the base and the record too: the same round id with one value different is a conflict.</summary>
    [Theory]
    [InlineData("collected")]
    [InlineData("net")]
    [InlineData("turns")]
    [InlineData("machine turns")]
    [InlineData("record")]
    [InlineData("record format")]
    [InlineData("host")]
    public async Task A_settled_round_asked_again_with_one_value_different_is_a_conflict(string what)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var request = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);
        var applied = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));
        var other = what switch
        {
            "collected" => request with { Collected = 7_001 },
            "net" => request with { Seats = [request.Seats[0] with { Net = -7_001 }, request.Seats[1] with { Net = 6_861 }] },
            "turns" => request with { Seats = [request.Seats[0] with { Turns = 99 }, request.Seats[1]] },
            "machine turns" => request with { Seats = [request.Seats[0], request.Seats[1] with { MachineTurns = 0 }] },
            "record" => request with { Record = new byte[] { 9, 9 } },
            "record format" => request with { RecordFormat = 2 },
            _ => request with { Host = request.Host with { Incarnation = Guid.NewGuid() } },
        };
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.SettleAsync(other, Ct);

        Assert.Equal(applied.TransactionId, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(outcome).AppliedTransactionId);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>
    /// A round that is not this host's to settle is REFUSED, with why — and the refusal comes before the brake: the
    /// numbers of the request are wrong here too, and are never looked at.
    /// </summary>
    [Theory]
    [InlineData("voided", SettleRefusal.RoundVoided)]
    [InlineData("quarantined", SettleRefusal.RoundQuarantined)]
    [InlineData("the slot was claimed again", SettleRefusal.Fenced)]
    [InlineData("another incarnation names the same epoch", SettleRefusal.Fenced)]
    [InlineData("no such round", SettleRefusal.NoSuchRound)]
    public async Task A_round_that_is_not_there_to_be_settled_is_refused_whatever_the_numbers_and_nothing_moves(string how, SettleRefusal expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var good = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);
        var requests = new List<SettleRequest> { good, good with { Collected = -5 } };
        switch (how)
        {
            case "voided":
                Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
                break;
            case "quarantined":
                Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(round, CardTableWorld.UnderReview, Ct)).Value);
                break;
            case "the slot was claimed again":
                await world.ClaimAsync();
                break;
            case "another incarnation names the same epoch":
                requests = [.. requests.Select(request => request with { Host = world.Host with { Incarnation = Guid.NewGuid() } })];
                break;
            default:
                requests = [.. requests.Select(request => request with { RoundId = round + 1 })];
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        foreach (var request in requests)
        {
            Assert.Equal(expected, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(await world.Store.SettleAsync(request, Ct)).Why);
        }

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_round_seat WHERE net IS NOT NULL"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // V7: a settlement against a void
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// V7. A settlement and a void of the same round, fired together on two connections, a thousand rounds: each round
    /// ends exactly ONE way — its money moved once — and the loser of the race is REFUSED with what the winner did.
    /// Nobody is both paid and refunded. Both orders are seen to happen.
    /// </summary>
    [Fact]
    public async Task A_settlement_and_a_void_fired_together_end_each_round_exactly_one_way()
    {
        const int Tables = 8;
        const int RoundsATable = 125;
        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(Tables * 2));
        var world = await CardTableWorld.CreateAsync(db);
        var store = world.AnotherStore(pool, TestDatabase.LedgerOver(pool));
        var seated = new List<(long Table, TestPlayer Ann, TestPlayer Bob)>();
        for (var i = 0; i < Tables; i++)
        {
            var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
            seated.Add((await world.TableOfAsync(ann, bob), ann, bob));
        }

        var coins = await world.CoinsAsync();
        var ends = await Task.WhenAll(seated.Select((table, index) => Task.Run(
            async () =>
            {
                var settledRounds = new List<long>();
                var voidedRounds = new List<long>();
                for (var i = 0; i < RoundsATable; i++)
                {
                    var round = Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await store.DrawRoundIdsAsync(1, Ct)).Value.First;
                    Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await store.HoldAsync(world.HoldOf(round, table.Table, table.Ann, table.Bob), Ct));
                    var settlement = world.SettlementOf(round, collected: 5_000, -5_000, 5_000);

                    // Whichever is started first changes from round to round: both get to be the one that waits.
                    var settleFirst = (i + index) % 2 == 0;
                    var first = settleFirst ? (Task)store.SettleAsync(settlement, Ct) : store.VoidAsync(round, VoidReason.Operator, CardTableWorld.Refunded, Ct);
                    var second = settleFirst ? (Task)store.VoidAsync(round, VoidReason.Operator, CardTableWorld.Refunded, Ct) : store.SettleAsync(settlement, Ct);
                    await Task.WhenAll(first, second);
                    var settle = await (Task<MoneyOutcome<SettledRound, SettleRefusal>>)(settleFirst ? first : second);
                    var @void = await (Task<MoneyOutcome<VoidedRound, VoidRefusal>>)(settleFirst ? second : first);

                    if (settle is MoneyOutcome<SettledRound, SettleRefusal>.Applied)
                    {
                        Assert.Equal(VoidRefusal.RoundSettled, Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Refused>(@void).Why);
                        settledRounds.Add(round);
                    }
                    else
                    {
                        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(@void);
                        Assert.Equal(SettleRefusal.RoundVoided, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Refused>(settle).Why);
                        voidedRounds.Add(round);
                    }
                }

                return (Settled: settledRounds, Voided: voidedRounds);
            },
            Ct)));

        var settled = ends.SelectMany(end => end.Settled).ToList();
        var voided = ends.SelectMany(end => end.Voided).ToList();
        Assert.Equal(Tables * RoundsATable, settled.Count + voided.Count);
        Assert.True(settled.Count > 0 && voided.Count > 0, $"The race was never run both ways: {settled.Count} settled, {voided.Count} voided.");

        // What the DATABASE holds, not what the calls answered: each round has its hold and exactly one end, of the kind
        // its row says; every stack is empty; the house has the rake of the settled rounds and of no other; no coin
        // was made or lost.
        Assert.Equal(settled.Count, await world.CountAsync($"game.card_round WHERE status = {(short)CardRoundStatus.Settled}"));
        Assert.Equal(voided.Count, await world.CountAsync($"game.card_round WHERE status = {(short)CardRoundStatus.Voided}"));
        Assert.Equal(
            0L,
            await world.CountAsync(
                $"""
                game.card_round AS r
                 WHERE (SELECT array_agg(t.kind ORDER BY t.id) FROM ledger.transaction AS t
                         WHERE t.reference_kind = {LedgerReferenceKind.TableRound} AND t.reference_id = r.id)
                       IS DISTINCT FROM ARRAY[{(short)TransactionKind.TableHold}, CASE r.status WHEN 2 THEN {(short)TransactionKind.Settle} ELSE {(short)TransactionKind.VoidRefund} END]::smallint[]
                """));
        Assert.Equal(0L, await world.CountAsync("ledger.account WHERE kind = 3 AND balance <> 0"));
        Assert.Equal(settled.Count * 100L, await world.HouseRakeAsync());
        Assert.Equal(coins, await world.CoinsAsync());
        Assert.Equal(voided.Count * 2L, await world.CountAsync("game.player_notice"));
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Violations.Count == 0, $"{report}: {string.Join("; ", report.Violations)}");

        // Each player's funding, then a hold and one end a round: the audit looked at the rows it vouches for.
        Assert.Equal((Tables * 2) + (Tables * RoundsATable * 2L), report.Transactions);
    }
}
