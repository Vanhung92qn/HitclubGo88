using Games.Qilin;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Qilin;

/// <summary>
/// What V290 declares must hold whatever the code does (docs/THIET-KE-QILIN.md §7), checked on real PostgreSQL through the
/// RUNTIME role, as the hosts write — and through the owner where only a CHECK stands: the game brought in closed, one live round,
/// no throw before the close, the throw written once with the walk's own stop, a pop always three of a gate the stop wins, and
/// every round starting where the game's newest round left the qilin.
/// </summary>
public sealed class QilinSchemaTests(PostgresFixture fixture)
{
    // From tile 1, 2-3-4 walks 9 tiles to tile 10 (Lam, even): gems Vàng, Lam, Đỏ.
    private const string AValidThrow = "d1 = 2, d2 = 3, d3 = 4, end_position = 10, gem1 = 2, gem2 = 6, gem3 = 4, jackpot = false, source = 1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 508"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 508"));
        Assert.Equal("qilin_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 68"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 68"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, gn: 1, start: 1);

        var second = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2, start: 1));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_qilin_round_live", second.ConstraintName);
    }

    /// <summary>
    /// 🔴 A round opens with no throw: the runtime role may not even name one, and the owner is stopped by the CHECK. The throw is
    /// the result — written at the close, as the client is first told it, never before.
    /// </summary>
    [Fact]
    public async Task A_round_never_holds_a_throw_while_bets_are_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var named = await Assert.ThrowsAsync<PostgresException>(() => Insert(db.App, gn: 1, start: 1, thrown: true));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, named.SqlState);

        var owner = await Assert.ThrowsAsync<PostgresException>(() => Insert(db.Admin, gn: 1, start: 1, thrown: true));
        Assert.Equal("ck_qilin_round_thrown", owner.ConstraintName);

        var id = await OpenAsync(db, gn: 1, start: 1);
        // Not even by an update that leaves it open: only the close writes the throw.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.qilin_round SET {AValidThrow} WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task The_throw_is_written_at_the_close_whole_and_never_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);

        Assert.Equal("ck_qilin_round_thrown", (await Refused(db, Close(id, thrown: null))).ConstraintName);
        Assert.Equal("ck_qilin_round_throw_whole", (await Refused(db, Close(id, "d1 = 2, d2 = 3, d3 = 4, end_position = 10, gem1 = 2, gem2 = 6, gem3 = 4, jackpot = false"))).ConstraintName);
        Assert.Equal("ck_qilin_round_dice", (await Refused(db, Close(id, "d1 = 7, d2 = 1, d3 = 1, end_position = 10, gem1 = 2, gem2 = 6, gem3 = 4, jackpot = false, source = 1"))).ConstraintName);
        await ExecuteAsync(db, Close(id, AValidThrow));

        // Never again: not the dice, not the gems, not the time it settles — kept status or not.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.qilin_round SET d1 = 3, d3 = 3 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.qilin_round SET status = 3, settled_at = now(), gem2 = 5 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.qilin_round SET status = 3, settled_at = now(), settles_at = settles_at + interval '1 second' WHERE id = {id}")).SqlState);
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.qilin_round SET status = 5 WHERE id = {id}")).SqlState);

        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal(10, await db.ScalarAsync<short>($"SELECT end_position FROM game.qilin_round WHERE id = {id}"));
    }

    /// <summary>The database's walk is the rules' walk: every throw from the round's start closes with its stop and no other.</summary>
    [Fact]
    public async Task Every_throw_closes_with_its_walks_stop_and_with_no_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);
        await using var connection = await db.App.OpenConnectionAsync(Ct);

        var checkedThrows = 0;
        foreach (var dice in Dice.All)
        {
            var stop = new Walk(1, dice).End;
            var other = (stop % Board.TileCount) + 1;
            Assert.True(await ClosesAsync(connection, id, dice, stop), $"{dice} refused its own stop {stop}");
            Assert.False(await ClosesAsync(connection, id, dice, other), $"{dice} took stop {other}");
            checkedThrows++;
        }

        Assert.Equal(216, checkedThrows);
    }

    [Fact]
    public async Task Three_alike_gems_are_a_pop_of_a_gate_the_stop_wins_and_nothing_else_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);
        const string Walk = "d1 = 2, d2 = 3, d3 = 4, end_position = 10";

        // Tile 10 is Lam (6) and even (0). No pop of the round: three alike not called a pop.
        Assert.Equal("ck_qilin_round_jackpot", (await Refused(db, Close(id, $"{Walk}, gem1 = 6, gem2 = 6, gem3 = 6, jackpot = false, source = 1"))).ConstraintName);

        // V293's guard comes first (a BEFORE trigger): a round laid popping has its popped ask, on the gate its gems show. With the
        // round's pop there, as a close writes it: a pop of a gate tile 10 loses (Vàng, Lẻ); a pop not from a pop; a pop of unlike gems.
        await PoppedAsync(db, id, gate: 2);
        Assert.Equal("ck_qilin_round_jackpot", (await Refused(db, Close(id, $"{Walk}, gem1 = 2, gem2 = 2, gem3 = 2, jackpot = true, source = 4"))).ConstraintName);
        await PoppedAsync(db, id, gate: 1);
        Assert.Equal("ck_qilin_round_jackpot", (await Refused(db, Close(id, $"{Walk}, gem1 = 1, gem2 = 1, gem3 = 1, jackpot = true, source = 4"))).ConstraintName);
        await PoppedAsync(db, id, gate: 6);
        Assert.Equal("ck_qilin_round_jackpot", (await Refused(db, Close(id, $"{Walk}, gem1 = 6, gem2 = 6, gem3 = 6, jackpot = true, source = 2"))).ConstraintName);
        Assert.Equal("ck_qilin_round_jackpot", (await Refused(db, Close(id, $"{Walk}, gem1 = 6, gem2 = 0, gem3 = 6, jackpot = true, source = 4"))).ConstraintName);

        // A pop of the stop's parity (Chẵn) is one.
        await PoppedAsync(db, id, gate: 0);
        await ExecuteAsync(db, Close(id, $"{Walk}, gem1 = 0, gem2 = 0, gem3 = 0, jackpot = true, source = 4"));
    }

    /// <summary>
    /// 🔴 The board's chain: each round starts where the newest round left the qilin — its stop, or its start when it was voided
    /// before throwing — and the game's first round on tile 1.
    /// </summary>
    [Fact]
    public async Task Every_round_starts_where_the_newest_round_left_the_qilin()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 1, start: 5))).SqlState);
        var first = await OpenAsync(db, gn: 1, start: 1);
        await ExecuteAsync(db, Close(first, AValidThrow));
        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 3, settled_at = now() WHERE id = {first}");

        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2, start: 1))).SqlState);
        var second = await OpenAsync(db, gn: 2, start: 10);
        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 5, closed_at = now() WHERE id = {second}");
        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 4, voided_at = now() WHERE id = {second}");

        // A voided round never threw: the qilin did not move.
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 3, start: 11))).SqlState);
        await OpenAsync(db, gn: 3, start: 10);
    }

    [Fact]
    public async Task The_close_fixes_the_settlement_after_it_and_within_a_minute()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);

        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidThrow, settlesIn: "-1 second"))).SqlState);
        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidThrow, settlesIn: "61 seconds"))).SqlState);
        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidThrow, settlesIn: "29.5 seconds", endsAfter: "61 seconds"))).SqlState);
        await ExecuteAsync(db, Close(id, AValidThrow, settlesIn: "29.5 seconds", endsAfter: "9 seconds"));
    }

    [Fact]
    public async Task A_round_voided_from_betting_never_has_a_throw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);

        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.qilin_round SET status = 5, closed_at = now(), {AValidThrow} WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 5, closed_at = now() WHERE id = {id}");
        await ExecuteAsync(db, $"UPDATE game.qilin_round SET status = 4, voided_at = now() WHERE id = {id}");
        Assert.True(await db.ScalarAsync<bool>($"SELECT d1 IS NULL AND end_position IS NULL FROM game.qilin_round WHERE id = {id}"));
    }

    [Fact]
    public async Task A_bet_is_written_only_while_its_round_is_open_and_a_position_only_grows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var player = await players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1, start: 1);

        await ExecuteAsync(db, $"INSERT INTO game.qilin_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 2000)");
        await ExecuteAsync(db, $"INSERT INTO game.qilin_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 0, 2000)");
        Assert.Equal("ck_qilin_bet_gate", (await Refused(db, $"INSERT INTO game.qilin_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 7, 1000)")).ConstraintName);
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.qilin_round_player SET stake = 1000 WHERE round_id = {id}")).SqlState);

        await ExecuteAsync(db, Close(id, AValidThrow));
        Assert.Equal("GAM03", (await Refused(db, $"INSERT INTO game.qilin_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 6, 1000)")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.qilin_round_player SET stake = 3000 WHERE round_id = {id}")).SqlState);
        // The result is the settlement's, once the round is settled.
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.qilin_round_player SET returned = 0 WHERE round_id = {id}")).SqlState);
    }

    [Fact]
    public async Task The_runtime_role_can_not_rewrite_what_it_was_not_given()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1, start: 1);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.qilin_round SET gn = 9 WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.qilin_round SET start_position = 2 WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.qilin_round SET closes_at = now() WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.qilin_round WHERE id = {id}")).SqlState);
    }

    private static string Close(long id, string? thrown, string settlesIn = "29.5 seconds", string endsAfter = "6 seconds") =>
        $"""
        UPDATE game.qilin_round
           SET status = 2, closed_at = now(), settles_at = now() + interval '{settlesIn}',
               ends_at = now() + interval '{settlesIn}' + interval '{endsAfter}'{(thrown is null ? "" : ", " + thrown)}
         WHERE id = {id}
        """;

    private static async Task<bool> ClosesAsync(NpgsqlConnection connection, long id, Dice dice, int stop)
    {
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        try
        {
            await using var command = new NpgsqlCommand(
                Close(id, $"d1 = {dice.D1}, d2 = {dice.D2}, d3 = {dice.D3}, end_position = {stop}, gem1 = 1, gem2 = 2, gem3 = 3, jackpot = false, source = 1"),
                connection,
                transaction);
            await command.ExecuteNonQueryAsync(Ct);
            return true;
        }
        catch (PostgresException ex) when (ex.ConstraintName == "ck_qilin_round_walk")
        {
            return false;
        }
        finally
        {
            await transaction.RollbackAsync(Ct);
        }
    }

    private static Task<long> OpenAsync(TestDatabase db, long gn, int start) => Insert(db.App, gn, start, thrown: false);

    private static async Task<long> Insert(NpgsqlDataSource source, long gn, int start, bool thrown)
    {
        var columns = thrown ? ", d1, d2, d3, end_position, gem1, gem2, gem3, source" : "";
        var values = thrown ? ", 2, 3, 4, 10, 2, 6, 4, 1" : "";
        await using var command = source.CreateCommand(
            $"""
            INSERT INTO game.qilin_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position{columns})
            VALUES (508, {gn}, 1000, 100000000, now(), now() + interval '28 seconds', now() + interval '41.5 seconds',
                    now() + interval '47.5 seconds', {start}{values})
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    // The round's ask popped on gate (the one pop it has), as its close writes it — by the owner, the triggers off: this round is not
    // past its close.
    private static async Task PoppedAsync(TestDatabase db, long roundId, int gate)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var pop = new NpgsqlCommand(
            $"""
            DELETE FROM game.jackpot_pop WHERE game_id = 508 AND round_id = {roundId};
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES (508, {roundId}, 1, {gate}, now(), 'admin:tester', 2, now(), 50000000, ARRAY[{gate}, {gate}, {gate}]::smallint[])
            """,
            connection,
            transaction))
        {
            await pop.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static Task<PostgresException> Refused(TestDatabase db, string sql) => Assert.ThrowsAsync<PostgresException>(async () =>
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    });
}
