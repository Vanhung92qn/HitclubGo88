using System.Globalization;
using System.Security.Cryptography;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// THE HOUSE'S LEG OF A CARD ROUND (docs/cong/go88/HOP-DONG-CAO-RUA.md §18, V761) on real PostgreSQL: a round of the hold-per-round
/// model whose game lets the house pay it (Cào Rùa's bonus, three stakes) is paid from the house's capital IN ITS OWN SETTLEMENT, one
/// ledger transaction; the nets and the rake of its seats sum to what the house pays. Everywhere else the house pays nothing, and a
/// settlement that pays nothing states, locks and writes byte for byte what it did before (§18.6, items 1-4). The game of these tests
/// is Tiến Lên (1), given a bound by hand: the code of no game pays into its rounds yet.
/// </summary>
public sealed class CardTableHousePaidTests(PostgresFixture fixture)
{
    /// <summary>The house's capital: the singleton of kind 31 (V002).</summary>
    private const long HouseCapital = 8_000_000_000_000_031;

    /// <summary>The bound the tests give game 1: the house pays a round at most three of its stakes, as Cào Rùa's bonus.</summary>
    private const short Bound = 3;

    private const long Bonus = Bound * CardTableWorld.Stake;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// §18.6 item 1: a settlement the house pays nothing into states, byte for byte, the intent it stated before the house could pay
    /// a round — written out here, not taken from the store — posts nothing on the house's capital, and leaves its round's
    /// <c>house_paid</c> at 0; and no card game the migrations bring lets the house pay it a coin.
    /// </summary>
    [Fact]
    public async Task A_settlement_the_house_pays_nothing_into_states_the_intent_it_always_stated_and_touches_no_capital()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var capital = await CapitalAsync(db);
        var request = world.SettlementOf(round, collected: 7_000, -7_000, 7_000);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        var host = world.Host;
        var record = Convert.ToHexString(SHA256.HashData(request.Record.Span));
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"card settle {round}|host {host.Slot}:{host.Epoch}:{host.Incarnation:N}|seats 0:-7000:0:7:0 1:6860:140:8:1|collected 7000|rake 140|format 1|record {record}");
        Assert.Equal(Convert.ToHexString(IntentHash.OfWithinLocked(TransactionKind.Settle, new LedgerReference(LedgerReferenceKind.TableRound, round), intent)), await IntentOfAsync(db, round));
        Assert.Equal(capital, await CapitalAsync(db));
        Assert.Equal(0L, await world.CountAsync($"ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.idempotency_key = 'tx:card-settle:{round}' AND e.account_id = {HouseCapital}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {round}"));

        // Every card game the migrations bring, Cào Rùa's aside (its own migration, later, writes its bound): the house pays none
        // of them a coin. The count proves the look saw them (fifteen when the house's leg came in).
        Assert.Equal(0L, await world.CountAsync("game.card_game WHERE game_id <> 604 AND house_bonus_stakes <> 0"));
        Assert.True(await world.CountAsync("game.card_game WHERE game_id <> 604") >= 15);
    }

    /// <summary>
    /// The house's capital is a singleton every house-banked game posts on (§18.3): a settlement the house pays nothing into neither
    /// locks it nor waits for it. Held FOR UPDATE by another session for the whole settlement, the capital does not stop it.
    /// </summary>
    [Fact]
    public async Task A_settlement_the_house_pays_nothing_into_does_not_wait_for_the_house_capital()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        await using var other = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await other.BeginTransactionAsync(Ct);
        await using (var lockIt = new NpgsqlCommand($"SELECT id FROM ledger.account WHERE id = {HouseCapital} FOR UPDATE", other, holding))
        {
            Assert.Equal(HouseCapital, (long)(await lockIt.ExecuteScalarAsync(Ct))!);
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        bounded.CancelAfter(TimeSpan.FromSeconds(60));
        var settled = await world.Store.SettleAsync(world.SettlementOf(round, collected: 7_000, -7_000, 7_000), bounded.Token);

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(settled);
        await holding.RollbackAsync(Ct);
    }

    /// <summary>
    /// §18.6 item 2: the house pays three stakes into a round of a game whose bound is three — to the seat that won it, or to one that
    /// lost it (and still ends two stakes up). One ledger transaction: every hold back, the nets, the rake on the base the request
    /// says (the bonus is no part of it), the capital down by what the house pays; the round says what it was paid; the ledger
    /// reconciles; and the same settlement sent again is a replay that moves nothing.
    /// </summary>
    [Theory]
    [InlineData("the seat that won the round")]
    [InlineData("a seat that lost the round")]
    public async Task The_house_pays_into_a_round_from_its_capital_in_the_settlements_one_transaction(string receiver)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        await BoundAsync(world, Bound);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob, cat);
        var capital = await CapitalAsync(db);
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // Ann wins the round: bob and cat lose a stake each, the base is 2,000 and its rake 40. The bonus goes to `receiver`.
        long[] nets = receiver == "the seat that won the round" ? [1_960 + Bonus, -1_000, -1_000] : [1_960, -1_000, -1_000 + Bonus];
        var request = Paid(world, round, nets);

        var settled = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));

        Assert.False(settled.Replayed);
        Assert.Equal(
            nets.Select(net => (net, CardTableWorld.Funds + net)).ToArray(),
            settled.Value.Seats.Select(seat => (seat.Net, seat.BalanceAfter)).ToArray());
        Assert.Equal(
            nets.Select(net => CardTableWorld.Funds + net).ToArray(),
            new[] { await world.MainAsync(ann), await world.MainAsync(bob), await world.MainAsync(cat) });
        Assert.Equal((0L, 0L, 0L), (await world.StackAsync(ann), await world.StackAsync(bob), await world.StackAsync(cat)));
        Assert.Equal(40, await world.HouseRakeAsync());
        Assert.Equal(capital - Bonus, await CapitalAsync(db));
        Assert.Equal(coins + Bonus, await world.CoinsAsync());
        Assert.Equal(
            $"{Bonus}:2000:40",
            await db.ScalarAsync<string>($"SELECT house_paid || ':' || collected || ':' || rake FROM game.card_round WHERE id = {round}"));

        // ONE more ledger transaction, of 8 entries: three stacks, three mains, the rake, the capital.
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 8, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.TableHold, TransactionKind.Settle], await world.TransactionsOfAsync(round));
        Assert.Equal(
            -Bonus,
            await db.ScalarAsync<long>($"SELECT e.amount FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.idempotency_key = 'tx:card-settle:{round}' AND e.account_id = {HouseCapital}"));

        // Its intent says what the house pays, after all it said before.
        var host = world.Host;
        var record = Convert.ToHexString(SHA256.HashData(request.Record.Span));
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"card settle {round}|host {host.Slot}:{host.Epoch}:{host.Incarnation:N}|seats 0:{nets[0]}:40:1:0 1:{nets[1]}:0:1:0 2:{nets[2]}:0:1:0|collected 2000|rake 40|format 1|record {record}|house {Bonus}");
        Assert.Equal(Convert.ToHexString(IntentHash.OfWithinLocked(TransactionKind.Settle, new LedgerReference(LedgerReferenceKind.TableRound, round), intent)), await IntentOfAsync(db, round));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);

        var again = Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(request, Ct));
        Assert.True(again.Replayed);
        Assert.Equal(settled.Value.Seats, again.Value.Seats);
        LedgerProbe.AssertUnchanged(after, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>
    /// §18.6 item 3, THE BRAKE: what the house pays is what the nets and the rake sum to, to the coin, and within what the round's
    /// game lets it pay — nothing at a game whose bound is 0, never below zero. Each wrong settlement is invalid, nothing has moved
    /// (every count of the ledger, every balance), the brake says which line, and the round is still there to settle.
    /// </summary>
    [Theory]
    [InlineData("the house pays a coin more than the nets and the rake sum to", Bound, "sum to 2000, not to the 2001 the house pays")]
    [InlineData("the house pays a coin less than the nets and the rake sum to", Bound, "sum to 2000, not to the 1999 the house pays")]
    [InlineData("the house pays at a game whose bound is 0", 0, "not within 0 and 0")]
    [InlineData("the house pays below zero", Bound, "the house would pay -1000, not within 0 and 3000")]
    [InlineData("the house pays a coin above the bound", Bound, "the house would pay 3001, not within 0 and 3000")]
    public async Task A_settlement_whose_house_leg_is_wrong_is_invalid_and_nothing_has_moved(string wrong, short bound, string said)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        await BoundAsync(world, bound);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob, cat);
        var good = Paid(world, round, [1_960, -1_000, -1_000 + Bonus]);
        var request = wrong switch
        {
            "the house pays a coin more than the nets and the rake sum to" => Paid(world, round, [1_960, -1_000, 1_000]) with { HousePaid = 2_001 },
            "the house pays a coin less than the nets and the rake sum to" => Paid(world, round, [1_960, -1_000, 1_000]) with { HousePaid = 1_999 },
            "the house pays at a game whose bound is 0" => good,
            "the house pays below zero" => Paid(world, round, [1_960, -1_000, -2_000]),
            "the house pays a coin above the bound" => Paid(world, round, [1_960, -1_000, -1_000 + Bonus + 1]),
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "Not a line of the brake."),
        };
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.SettleAsync(request, Ct);

        Assert.Contains(said, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(outcome).Detail, StringComparison.Ordinal);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {round}"));

        // And the round is still there to be settled — by the house paying what its game lets it pay, or nothing.
        var settles = bound == 0 ? world.SettlementOf(round, collected: 2_000, 2_000, -1_000, -1_000) : good;
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(settles, Ct));
    }

    /// <summary>
    /// §18.6 item 3, THE TABLE STACK: the house pays nothing into a round played from the table stack (Liêng, Xì Tố) — whatever its
    /// game says. Invalid, nothing has moved.
    /// </summary>
    [Fact]
    public async Task The_house_pays_nothing_into_a_round_of_the_table_stack()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        await world.Cards.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = {Bound} WHERE game_id = {CardTableStackWorld.Game}");
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 30_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var paid = new SettleRequest(world.Cards.Host, round, [new SeatSettlement(0, 1_000, 0, 3, 0), new SeatSettlement(1, 0, 0, 3, 1)], 0, 0, 1, new byte[] { 9 }, HousePaid: 1_000);

        var outcome = await world.Store.SettleAsync(paid, Ct);

        Assert.Contains("the house would pay 1000 into a round of the table stack", Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(outcome).Detail, StringComparison.Ordinal);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {round}"));
    }

    /// <summary>
    /// §18.6 item 3, THE TABLE STACK, A SETTLEMENT THAT MOVES NO CHIP (the lead's review of H1): every net 0, no rake, but the house
    /// paying — Invalid while the round plays; and once the round is settled by the settlement that moves no chip (its row is its key,
    /// no ledger key says so), a request that has the house pay it is a CONFLICT, never a replay of it. The same request without the
    /// house is the replay it always was. Nothing moves.
    /// </summary>
    [Fact]
    public async Task A_settlement_of_the_table_stack_that_moves_no_chip_is_not_replayed_by_one_the_house_pays_into()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        await world.Cards.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = {Bound} WHERE game_id = {CardTableStackWorld.Game}");
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 30_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        var (round, _) = await world.DealtAsync(table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var still = new SettleRequest(world.Cards.Host, round, [new SeatSettlement(0, 0, 0, 3, 0), new SeatSettlement(1, 0, 0, 3, 1)], 0, 0, 1, new byte[] { 9 });

        var playing = await world.Store.SettleAsync(still with { HousePaid = 1_000 }, Ct);
        var first = await world.Store.SettleAsync(still, Ct);
        var paid = await world.Store.SettleAsync(still with { HousePaid = 1_000 }, Ct);
        var again = await world.Store.SettleAsync(still, Ct);

        Assert.Contains("the house would pay 1000 into a round of the table stack", Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Invalid>(playing).Detail, StringComparison.Ordinal);
        Assert.False(Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(first).Replayed);
        Assert.Equal(0L, Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Conflict>(paid).AppliedTransactionId);
        Assert.True(Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(again).Replayed);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal((CardRoundStatus.Settled, 0L), ((await world.Cards.RoundAsync(round))!.Status, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {round}")));
    }

    /// <summary>
    /// §18.6 item 4, THE SCHEMA'S WALLS, met by the runtime role with no brake before them (one statement each, on one database: a
    /// statement refused changes nothing): a round is paid by the house only as it is settled, only under the hold model, never below
    /// zero and never above its stake times its game's bound — GAM20, AFTER the row is written; a round that plays is not rewritten.
    /// </summary>
    [Fact]
    public async Task The_schema_refuses_a_house_leg_the_runtime_role_writes_past_the_brake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var cards = world.Cards;
        var players = new List<TestPlayer>();
        for (var i = 0; i < 6; i++)
        {
            players.Add(await cards.PlayerAsync());
        }

        var (_, playing) = await cards.HeldAsync(players[0], players[1]);
        var (_, bounded) = await cards.HeldAsync(players[2], players[3]);
        var (table, rows) = await world.TableOfAsync(players[4], players[5]);
        await world.BuyAsync(table, rows[0], 0, players[4], 0, 30_000);
        await world.BuyAsync(table, rows[1], 1, players[5], 0, 30_000);
        var (stacked, _) = await world.DealtAsync(table, players[4], players[5]);
        await cards.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = {Bound} WHERE game_id IN ({CardTableWorld.Game}, {CardTableStackWorld.Game})");
        const string Settled = "status = 2, ended_at = now(), collected = 0, rake = 0, record = '\\x01', record_format = 1";
        (string What, string Sql, string SqlState, string? Constraint)[] refused =
        [
            ("a playing round is paid without a move", $"UPDATE game.card_round SET house_paid = 1000 WHERE id = {playing}", "GAM11", null),
            ("a round is settled paid above its bound", $"UPDATE game.card_round SET {Settled}, house_paid = {Bonus + 1} WHERE id = {bounded}", "GAM20", null),
            ("a round is settled paid below zero", $"UPDATE game.card_round SET {Settled}, house_paid = -1 WHERE id = {playing}", "23514", "ck_card_round_house_paid"),
            ("a round is voided paid", $"UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), house_paid = 1000 WHERE id = {playing}", "23514", "ck_card_round_house_paid"),
            ("a round is quarantined paid", $"UPDATE game.card_round SET status = 4, quarantined_at = now(), house_paid = 1000 WHERE id = {playing}", "23514", "ck_card_round_house_paid"),
            ("a round of the table stack is settled paid", $"UPDATE game.card_round SET {Settled}, house_paid = 1000 WHERE id = {stacked}", "23514", "ck_card_round_house_paid"),
        ];
        var wrong = new List<string>();

        foreach (var (what, sql, sqlState, constraint) in refused)
        {
            var error = await Record.ExceptionAsync(async () =>
            {
                await using var command = db.App.CreateCommand(sql);
                await command.ExecuteNonQueryAsync(Ct);
            });
            if (error is not PostgresException postgres)
            {
                wrong.Add($"{what}: not refused ({error?.GetType().Name ?? "it went through"})");
            }
            else if (sqlState != postgres.SqlState || (constraint is not null && constraint != postgres.ConstraintName))
            {
                wrong.Add($"{what}: refused by {postgres.SqlState} {postgres.ConstraintName} ({postgres.MessageText}), not by {sqlState} {constraint}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal(
            "1:0,1:0,1:0",
            await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || house_paid, ',' ORDER BY id) FROM game.card_round WHERE id IN ({playing}, {bounded}, {stacked})"));

        // At its bound the wall lets the row be written — the statement goes through; the round's seats have no result, so its
        // transaction does not commit (GAM16, deferred), and nothing of it stays.
        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        await using (var atTheBound = new NpgsqlCommand($"UPDATE game.card_round SET {Settled}, house_paid = {Bonus} WHERE id = {bounded}", connection, transaction))
        {
            Assert.Equal(1, await atTheBound.ExecuteNonQueryAsync(Ct));
            Assert.Equal("GAM16", Assert.IsType<PostgresException>(await Record.ExceptionAsync(() => transaction.CommitAsync(Ct))).SqlState);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT house_paid FROM game.card_round WHERE id = {bounded}"));
    }

    /// <summary>
    /// The lead's condition 1 (§18.8): GAM20 holds on an INSERT as on an UPDATE — no path inserts a round already settled today, and a
    /// wall that relied on that would open the day one does. The OWNER, whom no privilege stops, with every trigger on, inserts a
    /// settled round paid a coin above its bound: refused, GAM20. The same row at its bound passes the wall (its transaction is
    /// rolled back: a round without seats never commits).
    /// </summary>
    [Theory]
    [InlineData(Bonus + 1, "GAM20")]
    [InlineData(Bonus, null)]
    public async Task A_settled_round_inserted_paid_above_its_bound_is_refused_whoever_inserts_it(long housePaid, string? sqlState)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        await BoundAsync(world, Bound);
        var table = await world.TableAsync();
        var round = await world.RoundIdAsync();
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var answer = new NpgsqlCommand($"INSERT INTO game.card_hold_answer (round_id, applied) VALUES ({round}, true)", connection, transaction))
        {
            await answer.ExecuteNonQueryAsync(Ct);
        }

        await using var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters,
                                         status, ended_at, collected, rake, record_format, record, money_model, house_paid)
            SELECT {round}, t.id, t.game_id, t.host_slot, t.host_epoch, t.stake, {CardTableWorld.Hold}, 2, {CardTableWorld.Rate}, 1, jsonb_build_object(),
                   2, now(), 0, 0, 1, '\x01', 1, {housePaid}
              FROM game.card_table AS t WHERE t.id = {table}
            """,
            connection,
            transaction);
        var error = await Record.ExceptionAsync(() => insert.ExecuteNonQueryAsync(Ct));

        if (sqlState is null)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(sqlState, Assert.IsType<PostgresException>(error).SqlState);
        }

        await transaction.RollbackAsync(Ct);
        Assert.Equal(0L, await world.CountAsync($"game.card_round WHERE id = {round}"));
    }

    /// <summary>A settlement of the round's three seats at places 0, 1, 2 — ann won the base of 2,000, its rake 40 on her seat — whose
    /// house leg is what its nets and its rake sum to.</summary>
    private static SettleRequest Paid(CardTableWorld world, long round, long[] nets) =>
        new(
            world.Host,
            round,
            [.. nets.Select((net, seat) => new SeatSettlement(seat, net, seat == 0 ? 40 : 0, Turns: 1, MachineTurns: 0))],
            Collected: 2_000,
            Rake: 40,
            RecordFormat: 1,
            new byte[] { 7, 7, (byte)round },
            HousePaid: nets.Sum() + 40);

    /// <summary>The bound of game 1, as Cào Rùa's own migration writes its own: by the owner.</summary>
    private static Task BoundAsync(CardTableWorld world, short bound) =>
        world.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = {bound} WHERE game_id = {CardTableWorld.Game}");

    private static Task<long> CapitalAsync(TestDatabase db) => db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE id = {HouseCapital}");

    private static Task<string> IntentOfAsync(TestDatabase db, long round) =>
        db.ScalarAsync<string>($"SELECT upper(encode(intent_hash, 'hex')) FROM ledger.transaction WHERE idempotency_key = 'tx:card-settle:{round}'");
}
