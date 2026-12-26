using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// What V013 declares, whatever the code does (docs/THIET-KE-P6.md §5.5): each statement here is one a bug — or a role
/// that should not — could send, run against the real schema, and refused by a constraint, an assert-only trigger or a
/// privilege. As the OWNER where the trigger is what must say no (the owner has every privilege), as the RUNTIME role
/// where the privilege is.
/// </summary>
public sealed partial class CardTableSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A NEW game gets its switch CLOSED from the migration that brings it (V28): after V013 nobody is dealt a round of
    /// game 1 until an operator opens it. And what else the migration leaves: two slots, stopped and held by nobody; the
    /// ledger's kind of a hold; no account kind that was not there before (measurement M1 decided none is added).
    /// </summary>
    [Fact]
    public async Task The_migration_leaves_game_1_closed_two_slots_stopped_and_the_ledger_with_one_more_transaction_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var game = await new GameSwitchStore(db.App).ReadAsync(CardTableWorld.Game, Ct);

        Assert.NotNull(game);
        Assert.False(game.Open);
        Assert.Equal(("migration V013", "Tiến Lên Miền Nam: closed until an operator opens it"), (game.ChangedBy, game.Note));
        Assert.Equal(
            "1:0:0:f:f,2:0:0:f:f",
            await db.ScalarAsync<string>("SELECT string_agg(concat_ws(':', slot, state, epoch, incarnation IS NOT NULL, ready_at IS NOT NULL), ',' ORDER BY slot) FROM game.card_host"));
        Assert.Equal("table_hold", await db.ScalarAsync<string>($"SELECT name FROM ledger.transaction_kind WHERE code = {(short)TransactionKind.TableHold}"));

        // Every account kind of every migration (75: V581's house fund; 76: V690's Keno 20/80 round escrow; 77: V750's Bát Môn round
        // escrow; 78: V790's Tam Hoa round escrow; 79: V880's Đào Vàng session escrow; 80: V890's Plinko jackpots; 81: V900's Number Game round
        // escrow; 82: V920's Hắc Hồng round escrow; 83: V930's Cò Quay Nga round escrow; 84: V940's Long Tu round escrow). A migration that
        // adds an account kind changes this list in the same commit.
        Assert.Equal(
            "1,2,3,10,11,20,21,22,23,24,25,26,27,28,29,30,31,32,40,41,50,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,84,90,91",
            await db.ScalarAsync<string>("SELECT string_agg(code::text, ',' ORDER BY code) FROM ledger.account_kind"));

        // The rake's sixteen pending accounts (measurement M1): open, empty, each where its shard's number says.
        Assert.Equal("house_rake_pending:f:f", await db.ScalarAsync<string>("SELECT concat_ws(':', name, allow_negative, singleton) FROM ledger.account_kind WHERE code = 32"));
        Assert.Equal(
            "16:7000000000003200:7000000000003215:0",
            await db.ScalarAsync<string>("SELECT concat_ws(':', count(*), min(id), max(id), sum(balance)) FROM ledger.account WHERE kind = 32 AND id = 7000000000003200 + owner_id"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_table"));

        // The schema says which games are hosted by their tables, each with its money model: game 1, Sâm Lốc (2, V051), Mậu
        // Binh (4, V080) and Phỏm (8, V070) hold per round (1); Liêng (5, V060), Poker (6, V110) and Xì Tố (7, V120) play from
        // the table stack (2); the Hitclub and Go88 versions Tiến Lên HeavyBombs (2001, V583), Sâm Lốc PairStraights (2002,
        // V572), Mậu Binh ScaledScoops (2004, V580), Phỏm RisingEats (2008, V579) and Tiến Lên StakeMultiples (3001, V584) hold
        // per round (1), their Liêng (2005, V604) and Xì Tố (2007, V607) play from the table stack (2) as Sunwin's do; Catte
        // (603, V760) and Cào Rùa (604, V763), families Sunwin has not, hold per round (1); not Tài Xỉu (the rollout's probe asks it). A
        // migration that adds a card game changes this list in the same commit.
        Assert.Equal(
            "1:1,2:1,4:1,5:2,6:2,7:2,8:1,603:1,604:1,2001:1,2002:1,2004:1,2005:2,2007:2,2008:1,3001:1",
            await db.ScalarAsync<string>("SELECT string_agg(game_id::text || ':' || money_model::text, ',' ORDER BY game_id) FROM game.card_game"));
    }

    /// <summary>
    /// What the worker's <c>game-status</c> says of a card game: it has NO lease and NO round of game.round — a card game
    /// is hosted by its tables, not driven by a lease. The rollout's probe (deploy/scripts/game-probe.py) reads exactly
    /// these two nulls to tell such a game from one whose lease is lost; tools/test_game_probe.py holds a copy of this line.
    /// </summary>
    [Fact]
    public async Task The_status_of_a_card_game_has_neither_a_lease_nor_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await GameCommands.StatusAsync(new GameSwitchStore(db.App), ["1"], output, errors, Ct);

        Assert.Equal((GameCommands.Done, string.Empty), (exit, errors.ToString()));
        var line = Instant().Replace(output.ToString().TrimEnd('\r', '\n'), "<instant>");
        Assert.StartsWith(
            """{"game":1,"at":"<instant>","switch":{"open":false,"changed_at":"<instant>","changed_by":"migration V013","note":"Tiến Lên Miền Nam: closed until an operator opens it"},"lease":null,"round":null,"cadence":null,"switch_unknown_to_driver":""",
            line,
            StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z")]
    private static partial Regex Instant();

    /// <summary>
    /// The assert-only triggers and the CHECKs, one statement each, sent by the OWNER — whom no privilege stops: a round
    /// moves only forward and keeps what it was dealt under; its results are written by its settlement and by nothing
    /// else, once; the house's take is braked on the row itself; a closed table, an ended seat and a slot's epoch never
    /// go back.
    /// </summary>
    [Fact]
    public async Task The_schema_refuses_it_whoever_asks()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rows = await RowsAsync(db);
        var wrong = new List<string>();

        // ONE database for all of them: a statement that is refused changes nothing, so each meets the same rows.
        foreach (var (what, sql, sqlState, constraint) in RefusedWhoeverAsks)
        {
            var error = await Record.ExceptionAsync(async () =>
            {
                await using var command = db.Admin.CreateCommand(rows.Fill(sql));
                await command.ExecuteNonQueryAsync(Ct);
            });
            if (error is not PostgresException refused)
            {
                wrong.Add($"{what}: not refused ({error?.GetType().Name ?? "it went through"})");
            }
            else if (sqlState != refused.SqlState || (constraint is not null && constraint != refused.ConstraintName))
            {
                wrong.Add($"{what}: refused by {refused.SqlState} {refused.ConstraintName} ({refused.MessageText}), not by {sqlState} {constraint}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal(40, RefusedWhoeverAsks.Length);
    }

    /// <summary>
    /// A ROUND IS SETTLED ONLY WITH THE RESULTS OF EVERY ONE OF ITS SEATS (review rs1, L1). The store never writes less —
    /// it compares what its statement wrote with the round's seats before it commits — and the schema is the second
    /// wall: a transaction that leaves a round "settled" while a seat of it has no result does not commit, whoever
    /// runs it. Left to commit, such a round could never be given its results (GAM13), a void would find it settled,
    /// and the stacks would keep the holds.
    /// </summary>
    [Theory]
    [InlineData("the runtime role", "no seat")]
    [InlineData("the runtime role", "one seat of two")]
    [InlineData("the owner", "no seat")]
    [InlineData("the owner", "one seat of two")]
    public async Task A_round_is_not_settled_while_a_seat_of_it_has_no_result_whoever_writes_it(string who, string written)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        var move = $"UPDATE game.card_round SET status = 2, ended_at = clock_timestamp(), collected = 0, rake = 0, record = '\\x01', record_format = 1 WHERE id = {round} AND status = 1";
        var sql = written == "no seat"
            ? move
            : $"WITH moved AS ({move} RETURNING id) UPDATE game.card_round_seat AS s SET net = 0, rake = 0, balance_after = 0, turns = 0, machine_turns = 0 FROM moved WHERE s.round_id = moved.id AND s.seat = 0";

        var error = await Record.ExceptionAsync(async () =>
        {
            await using var command = (who == "the owner" ? db.Admin : db.App).CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        });

        Assert.Equal("GAM16", Assert.IsType<PostgresException>(error).SqlState);
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
        Assert.Equal(2L, await world.CountAsync($"game.card_round_seat WHERE round_id = {round} AND net IS NULL"));

        // The round is still there for its real settlement, which writes every seat: it commits.
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct));
        Assert.Equal((0L, 0L), (await world.StackAsync(ann), await world.StackAsync(bob)));
    }

    /// <summary>
    /// THE SCHEMA'S BOUND OF THE RAKE IS EXACT AT EVERY AMOUNT, as the store's own is (review rs1, L5): a numeric
    /// division ROUNDS its quotient past sixteen digits — one coin above the floor — where an integer division does not.
    /// A base of 70,000,000,000,000,006 at 99.99 % gives 69,993,000,000,000,005.9994: the house takes …005, never …006.
    /// (Far above any amount of the platform; the two walls say the same thing all the same.)
    /// </summary>
    [Fact]
    public async Task The_schemas_bound_of_the_rake_does_not_round_up_at_any_amount()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        string Settled(long rake) =>
            "UPDATE game.card_round SET dealt = 9, hold = 9007199254740991, rake_bp = 9999, status = 2, ended_at = now(), record = '\\x01', record_format = 1, "
            + $"collected = 70000000000000006, rake = {rake} WHERE id = {round}";

        // As the owner with the triggers off (the round's facts are rewritten to reach such an amount): only the CHECK speaks.
        var oneAbove = await Record.ExceptionAsync(() => world.AsOwnerAsync(Settled(69_993_000_000_000_006)));
        var theFloor = await Record.ExceptionAsync(() => world.AsOwnerAsync(Settled(69_993_000_000_000_005)));

        Assert.Equal("ck_card_round_money", Assert.IsType<PostgresException>(oneAbove).ConstraintName);
        Assert.Null(theFloor);
        Assert.Equal(69_993_000_000_000_005, (long)((Int128)70_000_000_000_000_006 * 9_999 / 10_000));
    }

    private static readonly (string What, string Sql, string SqlState, string? Constraint)[] RefusedWhoeverAsks =
    [
        ("a table of a game that is not hosted by tables", "INSERT INTO game.card_table (game_id, host_slot, host_epoch, stake, seats) VALUES (100, 1, 1, 1000, 2)", "23503", "card_table_game_id_fkey"),
        ("a game without a switch is said to be hosted by tables", "INSERT INTO game.card_game (game_id) VALUES (3)", "23503", "card_game_game_id_fkey"),
        ("a void by a table names somebody", "UPDATE game.card_round SET status = 3, void_reason = 4, ended_at = now(), voided_by = 'hung', void_note = 'why' WHERE id = {playing}", "23514", "ck_card_round_voided_by"),
        ("a quarantine names who voided", "UPDATE game.card_round SET status = 4, quarantined_at = now(), voided_by = 'hung', void_note = 'why' WHERE id = {playing}", "GAM12", null),
        ("a switch names nobody", "INSERT INTO game.card_host_switch (to_slot, retire_limit_ms, switched_by) VALUES (1, 0, ' ')", "23514", "ck_card_host_switch_by"),
        ("a settled round is voided", "UPDATE game.card_round SET status = 3, void_reason = 1 WHERE id = {settled}", "GAM11", null),
        ("a settled round plays again", "UPDATE game.card_round SET status = 1, ended_at = NULL, collected = NULL, rake = NULL, record = NULL, record_format = NULL WHERE id = {settled}", "GAM11", null),
        ("a voided round is settled", "UPDATE game.card_round SET status = 2, void_reason = NULL, collected = 0, rake = 0, record = '\\x01', record_format = 1 WHERE id = {voided}", "GAM11", null),
        ("a voided round is quarantined", "UPDATE game.card_round SET status = 4, void_reason = NULL, ended_at = NULL, quarantined_at = now() WHERE id = {voided}", "GAM11", null),
        ("a quarantined round is settled", "UPDATE game.card_round SET status = 2, ended_at = now(), collected = 0, rake = 0, record = '\\x01', record_format = 1 WHERE id = {quarantined}", "GAM11", null),
        ("a playing round is rewritten without a move", "UPDATE game.card_round SET hold = hold + 1 WHERE id = {playing}", "GAM11", null),
        ("a move changes the round's hold", "UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), hold = hold + 1 WHERE id = {playing}", "GAM12", null),
        ("a move changes the round's rate", "UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), rake_bp = 9000 WHERE id = {playing}", "GAM12", null),
        ("a move changes the seats it was dealt to", "UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), dealt = 9 WHERE id = {playing}", "GAM12", null),
        ("a move changes the round's host", "UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), host_epoch = host_epoch + 1 WHERE id = {playing}", "GAM12", null),
        ("a void stamps a quarantine", "UPDATE game.card_round SET status = 3, void_reason = 1, ended_at = now(), quarantined_at = now() WHERE id = {playing}", "GAM12", null),
        ("the base is above what the other seat holds", "UPDATE game.card_round SET status = 2, ended_at = now(), collected = 100001, rake = 0, record = '\\x01', record_format = 1 WHERE id = {playing}", "23514", "ck_card_round_money"),
        ("the rake is above the round's rate of the base", "UPDATE game.card_round SET status = 2, ended_at = now(), collected = 7000, rake = 141, record = '\\x01', record_format = 1 WHERE id = {playing}", "23514", "ck_card_round_money"),
        ("the rake is below zero", "UPDATE game.card_round SET status = 2, ended_at = now(), collected = 7000, rake = -1, record = '\\x01', record_format = 1 WHERE id = {playing}", "23514", "ck_card_round_money"),
        ("a round is settled without its record", "UPDATE game.card_round SET status = 2, ended_at = now(), collected = 0, rake = 0 WHERE id = {playing}", "23514", "ck_card_round_settled"),
        ("a round that plays is given a result", "UPDATE game.card_round SET collected = 0, rake = 0, record = '\\x01', record_format = 1, status = 4, quarantined_at = now() WHERE id = {playing}", "23514", "ck_card_round_settled"),
        ("a round is voided without a reason", "UPDATE game.card_round SET status = 3, ended_at = now() WHERE id = {playing}", "23514", "ck_card_round_voided"),
        ("a round is voided for no reason there is", "UPDATE game.card_round SET status = 3, ended_at = now(), void_reason = 7 WHERE id = {playing}", "23514", "ck_card_round_voided"),
        ("a round ends without its time", "UPDATE game.card_round SET status = 3, void_reason = 1 WHERE id = {playing}", "23514", "ck_card_round_status"),
        ("a round is quarantined without its time", "UPDATE game.card_round SET status = 4 WHERE id = {playing}", "23514", "ck_card_round_quarantined"),
        ("a seat's result is written while its round plays", "UPDATE game.card_round_seat SET net = 0, rake = 0, balance_after = 0, turns = 0, machine_turns = 0 WHERE round_id = {playing}", "GAM13", null),
        ("a seat's result is written after its round was settled", "UPDATE game.card_round_seat SET net = net + 1 WHERE round_id = {settled}", "GAM13", null),
        ("a seat's hold is changed", "UPDATE game.card_round_seat SET hold = hold + 1 WHERE round_id = {playing}", "GAM13", null),
        ("a seat's player is changed", "UPDATE game.card_round_seat SET player_id = {other} WHERE round_id = {playing} AND seat = 0", "GAM13", null),
        ("a seat is added to a round", "INSERT INTO game.card_round_seat (round_id, seat, player_id, login_id, hold) VALUES ({playing}, 5, {other}, 1, 100000)", "GAM14", null),
        ("a closed table is opened again", "UPDATE game.card_table SET status = 1, closed_at = NULL WHERE id = {closedTable}", "GAM15", null),
        ("a closed table is closed at another time", "UPDATE game.card_table SET closed_at = closed_at - interval '1 hour' WHERE id = {closedTable}", "GAM15", null),
        ("a table changes its stake", "UPDATE game.card_table SET stake = stake + 1 WHERE id = {closedTable}", "GAM15", null),
        ("a table changes its epoch", "UPDATE game.card_table SET host_epoch = host_epoch + 1 WHERE id = {closedTable}", "GAM15", null),
        ("an ended seat is opened again", "UPDATE game.card_seat SET left_at = NULL WHERE id = {endedSeat}", "GAM15", null),
        ("a seat row is given to another player", "UPDATE game.card_seat SET player_id = {another} WHERE id = {endedSeat}", "GAM15", null),
        ("a slot's epoch goes back", "UPDATE game.card_host SET epoch = epoch - 1 WHERE slot = 1", "GAM15", null),
        ("an answer says both applied and why it was refused", "INSERT INTO game.card_hold_answer (round_id, applied, refusal) VALUES (999999, true, '{}')", "23514", "ck_card_hold_answer_refusal"),
        ("a refusal has no reason", "INSERT INTO game.card_hold_answer (round_id, applied) VALUES (999999, false)", "23514", "ck_card_hold_answer_refusal"),
        ("a slot is retiring without a limit", "UPDATE game.card_host SET state = 2 WHERE slot = 2", "23514", "ck_card_host_retire"),
    ];

    /// <summary>
    /// The moves the schema DOES allow, by the same hand — so that the refusals above are refusals of those statements,
    /// not of every statement: a quarantined round is voided (the operator's command, step P6.2b), keeping the time it
    /// was quarantined.
    /// </summary>
    [Fact]
    public async Task A_quarantined_round_may_be_voided_and_keeps_the_time_it_was_quarantined()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rows = await RowsAsync(db);
        var quarantinedAt = await db.ScalarAsync<DateTime>($"SELECT quarantined_at FROM game.card_round WHERE id = {rows.Quarantined}");

        await using (var command = db.Admin.CreateCommand($"UPDATE game.card_round SET status = 3, void_reason = 5, ended_at = clock_timestamp() WHERE id = {rows.Quarantined} AND status = 4"))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(quarantinedAt, await db.ScalarAsync<DateTime>($"SELECT quarantined_at FROM game.card_round WHERE id = {rows.Quarantined} AND status = 3"));
    }

    /// <summary>
    /// A round has EXACTLY the seats its hold named: one too few is refused when its transaction commits, one too many
    /// when it is inserted, and a seat that holds another amount than its round at once.
    /// </summary>
    [Fact]
    public async Task A_round_is_committed_with_exactly_the_seats_it_was_dealt_to_each_holding_the_rounds_hold()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rows = await RowsAsync(db);
        string Round(long id, int dealt) =>
            $"""
            INSERT INTO game.card_hold_answer (round_id, applied) VALUES ({id}, true);
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters)
            VALUES ({id}, {rows.EmptyTable}, 1, 1, {rows.Epoch}, 1000, 100000, {dealt}, 200, 1, '{"{}"}');
            """;
        string Seat(long id, int seat, long player, long hold) =>
            $"INSERT INTO game.card_round_seat (round_id, seat, player_id, login_id, hold) VALUES ({id}, {seat}, {player}, 1, {hold});";

        var tooFew = await InOneTransactionAsync(db, Round(900_001, 2) + Seat(900_001, 0, rows.Other, 100_000));
        var tooMany = await InOneTransactionAsync(db, Round(900_002, 2) + Seat(900_002, 0, rows.Other, 100_000) + Seat(900_002, 1, rows.Another, 100_000) + Seat(900_002, 2, rows.Third, 100_000));
        var anotherHold = await InOneTransactionAsync(db, Round(900_003, 2) + Seat(900_003, 0, rows.Other, 100_000) + Seat(900_003, 1, rows.Another, 99_999));
        var checkedEarly = await InOneTransactionAsync(db, Round(900_004, 2) + Seat(900_004, 0, rows.Other, 100_000) + "SET CONSTRAINTS ALL IMMEDIATE;" + Seat(900_004, 1, rows.Another, 100_000));
        var exact = await InOneTransactionAsync(db, Round(900_005, 2) + Seat(900_005, 0, rows.Other, 100_000) + Seat(900_005, 1, rows.Another, 100_000));

        Assert.Equal("GAM14", Assert.IsType<PostgresException>(tooFew).SqlState);
        Assert.Equal("GAM14", Assert.IsType<PostgresException>(tooMany).SqlState);
        Assert.Equal("GAM14", Assert.IsType<PostgresException>(anotherHold).SqlState);
        Assert.Equal("GAM14", Assert.IsType<PostgresException>(checkedEarly).SqlState);
        Assert.Null(exact);
        Assert.Equal("900005", await db.ScalarAsync<string>("SELECT string_agg(id::text, ',') FROM game.card_round WHERE id > 900000"));
    }

    /// <summary>
    /// The runtime role adds rows and moves them forward: it deletes nothing, rewrites nothing a move does not write,
    /// inserts no round in another state than "playing", adds no slot — and cannot set the sequence of round ids back.
    /// </summary>
    [Fact]
    public async Task The_runtime_role_is_not_allowed_to_delete_rewrite_or_insert_past_a_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rows = await RowsAsync(db);
        var wrong = new List<string>();
        foreach (var sql in DeniedToTheRuntimeRole)
        {
            var error = await Record.ExceptionAsync(async () =>
            {
                await using var command = db.App.CreateCommand(rows.Fill(sql));
                await command.ExecuteNonQueryAsync(Ct);
            });
            if (error is not PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege })
            {
                wrong.Add($"{sql}: {(error as PostgresException)?.SqlState ?? error?.GetType().Name ?? "it went through"}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Equal(32, DeniedToTheRuntimeRole.Length);
    }

    private static readonly string[] DeniedToTheRuntimeRole =
    [
        "INSERT INTO game.card_game (game_id) VALUES (100)",
        "DELETE FROM game.card_game",
        "DELETE FROM game.card_round WHERE id = {playing}",
        "DELETE FROM game.card_round_seat WHERE round_id = {playing}",
        "DELETE FROM game.card_hold_answer WHERE round_id = {playing}",
        "DELETE FROM game.card_table WHERE id = {closedTable}",
        "DELETE FROM game.card_seat WHERE id = {endedSeat}",
        "DELETE FROM game.player_notice",
        "DELETE FROM game.card_report",
        "DELETE FROM game.card_host WHERE slot = 2",
        "TRUNCATE game.card_round CASCADE",
        "UPDATE game.card_round SET hold = 1 WHERE id = {playing}",
        "UPDATE game.card_round SET dealt = 9 WHERE id = {playing}",
        "UPDATE game.card_round SET rake_bp = 10000 WHERE id = {playing}",
        "UPDATE game.card_round SET host_epoch = 1 WHERE id = {playing}",
        "UPDATE game.card_round_seat SET hold = 1 WHERE round_id = {playing}",
        "UPDATE game.card_round_seat SET player_id = {other} WHERE round_id = {playing}",
        "UPDATE game.card_hold_answer SET applied = false, refusal = '{}' WHERE round_id = {playing}",
        "UPDATE game.card_table SET host_epoch = 99 WHERE id = {closedTable}",
        "UPDATE game.card_table SET stake = 1 WHERE id = {closedTable}",
        "UPDATE game.card_seat SET player_id = {another} WHERE id = {endedSeat}",
        "UPDATE game.card_seat SET seated_at = now() WHERE id = {endedSeat}",
        "UPDATE game.player_notice SET body = 'other words'",
        "UPDATE game.card_host SET slot = 3 WHERE slot = 2",
        "INSERT INTO game.card_host (slot) VALUES (3)",
        "INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters, status) VALUES (5, 1, 1, 1, 1, 1, 1, 2, 0, 1, '{}', 2)",
        "INSERT INTO game.card_round_seat (round_id, seat, player_id, hold, net, rake, balance_after, turns, machine_turns) VALUES ({playing}, 7, {other}, 1, 1000000, 0, 0, 0, 0)",
        "INSERT INTO game.card_round_seat (round_id, seat, player_id, hold, actor_kind) VALUES ({playing}, 7, {other}, 1, 2)",
        "INSERT INTO game.card_table (game_id, host_slot, host_epoch, stake, seats, status, closed_at) VALUES (1, 1, 1, 1, 2, 2, now())",
        "INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES (2, true, now(), 'a host')",
        "SELECT setval('game.card_round_id', 1)",
        "ALTER SEQUENCE game.card_round_id RESTART",
    ];

    /// <summary>The store is ONE instance behind the three interfaces of seam 1.</summary>
    [Fact]
    public async Task The_store_is_registered_once_behind_its_three_interfaces()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(db.App);
        services.AddPlatformLedger();
        services.AddCardTableStore();
        await using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<CardTableStore>();

        Assert.Same(store, provider.GetRequiredService<ITableMoney>());
        Assert.Same(store, provider.GetRequiredService<ISeatRegistry>());
        Assert.Same(store, provider.GetRequiredService<ITableSlots>());
        Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await store.DrawRoundIdsAsync(1, Ct));
    }

    /// <summary>
    /// The two bounds the store states for whoever waits on an attempt of its (<see cref="CardTableStore.DoubtGrace"/>,
    /// <see cref="CardTableStore.SeatAttempt"/>) are sums of the runtime role's own timeouts (V002). Read here from the
    /// role as the cluster has it: a timeout changed there and not here turns this red.
    /// </summary>
    [Fact]
    public async Task The_bounds_the_store_states_are_the_runtime_roles_timeouts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        async Task<TimeSpan> SettingAsync(string name)
        {
            await using var command = db.App.CreateCommand($"SELECT (extract(epoch FROM current_setting('{name}')::interval) * 1000)::bigint");
            return TimeSpan.FromMilliseconds((long)(await command.ExecuteScalarAsync(Ct))!);
        }

        var idleInTransaction = await SettingAsync("idle_in_transaction_session_timeout");
        var statement = await SettingAsync("statement_timeout");
        var lockWait = await SettingAsync("lock_timeout");

        Assert.Equal((TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5)), (idleInTransaction, statement, lockWait));
        Assert.Equal(idleInTransaction + statement, CardTableStore.DoubtGrace);
        Assert.Equal(statement + TimeSpan.FromSeconds(5), CardTableStore.SeatAttempt);
        Assert.True(CardTableStore.MoneyCall > CardTableStore.MoneyStatement && CardTableStore.MoneyStatement >= lockWait);
    }

    private static async Task<Exception?> InOneTransactionAsync(TestDatabase db, string statements)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        try
        {
            foreach (var statement in statements.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                await using var command = new NpgsqlCommand(statement, connection, transaction);
                await command.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
            return null;
        }
        catch (PostgresException refused)
        {
            return refused;
        }
    }

    /// <summary>One round in each state, a closed table, an ended seat, and players nothing of theirs is held for.</summary>
    private static async Task<Rows> RowsAsync(TestDatabase db)
    {
        var world = await CardTableWorld.CreateAsync(db);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 11; i++)
        {
            players.Add(await world.PlayerAsync());
        }

        var (_, playing) = await world.HeldAsync(players[0], players[1]);
        var (_, settled) = await world.HeldAsync(players[2], players[3]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
        var (_, voided) = await world.HeldAsync(players[4], players[5]);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var (_, quarantined) = await world.HeldAsync(players[6], players[7]);
        Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(quarantined, CardTableWorld.UnderReview, Ct));
        var closedTable = await world.TableAsync();
        var endedSeat = await world.SitAsync(closedTable, 0, players[8]);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(endedSeat, Ct)).Value);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(closedTable, Ct)).Value);
        return new Rows(playing, settled, voided, quarantined, closedTable, endedSeat, await world.TableAsync(), world.Host.Epoch, players[8].Id, players[9].Id, players[10].Id);
    }

    private sealed record Rows(
        long Playing, long Settled, long Voided, long Quarantined, long ClosedTable, long EndedSeat, long EmptyTable, long Epoch, long Other, long Another, long Third)
    {
        public string Fill(string sql) => sql
            .Replace("{playing}", Playing.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{settled}", Settled.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{voided}", Voided.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{quarantined}", Quarantined.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{closedTable}", ClosedTable.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{endedSeat}", EndedSeat.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{other}", Other.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{another}", Another.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
