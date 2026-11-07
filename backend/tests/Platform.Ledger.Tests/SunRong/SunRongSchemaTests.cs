using Games.SunRong;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// What V230 declares must hold whatever the code does (docs/THIET-KE-SUN-RONG.md §5), checked on real PostgreSQL through the
/// RUNTIME role, as the hosts write — and through the owner where only a CHECK stands: the game brought in closed, one live round,
/// no turn before the close, the turn written once with the wheel's own colour, a pop always three of it.
/// </summary>
public sealed class SunRongSchemaTests(PostgresFixture fixture)
{
    private const string AValidTurn = "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 7, gem3 = 6, jackpot = false, source = 1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_its_jackpot_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 501"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 501"));
        Assert.Equal("sun_rong_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 63"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 63"));
        Assert.Equal(
            "10000000:10000000:100:t",
            await db.ScalarAsync<string>("SELECT concat_ws(':', amount, seed, contribution_bps, cap IS NULL) FROM game.jackpot_pool WHERE game_id = 501"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, gn: 1);

        var second = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_sunrong_round_live", second.ConstraintName);
    }

    /// <summary>
    /// 🔴 A round opens with no turn: the runtime role may not even name one, and the owner is stopped by the CHECK. The turn is the
    /// result — written at the close, as the client is first told it, never before.
    /// </summary>
    [Fact]
    public async Task A_round_never_holds_a_turn_while_bets_are_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var named = await Assert.ThrowsAsync<PostgresException>(() => Insert(db.App, gn: 1, turn: true));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, named.SqlState);

        var owner = await Assert.ThrowsAsync<PostgresException>(() => Insert(db.Admin, gn: 1, turn: true));
        Assert.Equal("ck_sunrong_round_turned", owner.ConstraintName);

        var id = await OpenAsync(db, gn: 1);
        // Not even by an update that leaves it open: only the close writes the turn (an update keeping the status is no transition).
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.sunrong_round SET {AValidTurn} WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task The_turn_is_written_at_the_close_whole_and_never_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal("ck_sunrong_round_turned", (await Refused(db, Close(id, turn: null))).ConstraintName);
        Assert.Equal("ck_sunrong_round_turn_whole", (await Refused(db, Close(id, turn: "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 7, gem3 = 6, jackpot = false"))).ConstraintName);
        await ExecuteAsync(db, Close(id, AValidTurn));

        // Never again: not the segment, not the gems, not the time it settles — kept status or not.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.sunrong_round SET segment = 31 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.sunrong_round SET status = 3, settled_at = now(), gem2 = 5 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.sunrong_round SET status = 3, settled_at = now(), settles_at = settles_at + interval '1 second' WHERE id = {id}")).SqlState);
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.sunrong_round SET status = 5 WHERE id = {id}")).SqlState);

        await ExecuteAsync(db, $"UPDATE game.sunrong_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal(9, await db.ScalarAsync<short>($"SELECT segment FROM game.sunrong_round WHERE id = {id}"));
    }

    /// <summary>The database's wheel is the rules' wheel: every segment closes with its colour and with no other.</summary>
    [Fact]
    public async Task Every_segment_closes_with_its_colour_and_with_no_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);
        await using var connection = await db.App.OpenConnectionAsync(Ct);

        for (var segment = 0; segment < Wheel.Segments; segment++)
        {
            var gem = (int)Wheel.GemAt(segment);
            var other = (gem % Gems.Count) + 1;
            Assert.True(await ClosesAsync(connection, id, segment, gem), $"segment {segment} refused its own colour {gem}");
            Assert.False(await ClosesAsync(connection, id, segment, other), $"segment {segment} took colour {other}");
        }
    }

    [Fact]
    public async Task Three_alike_gems_are_a_pop_of_the_wheels_colour_and_nothing_else_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        // No pop of the round: three alike not called a pop; of another colour; a stop style the client does not have.
        Assert.Equal("ck_sunrong_round_jackpot", (await Refused(db, Close(id, "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 3, gem3 = 3, jackpot = false, source = 1"))).ConstraintName);
        Assert.Equal("ck_sunrong_round_jackpot", (await Refused(db, Close(id, "segment = 9, gem = 3, stop_style = 5, gem1 = 7, gem2 = 7, gem3 = 7, jackpot = false, source = 1"))).ConstraintName);
        Assert.Equal("ck_sunrong_round_stop_style", (await Refused(db, Close(id, "segment = 9, gem = 3, stop_style = 14, gem1 = 3, gem2 = 7, gem3 = 6, jackpot = false, source = 1"))).ConstraintName);

        // V233's guard comes first (a BEFORE trigger): a round laid popping has its popped ask. With the round's pop on Red there, as a
        // close writes it: called a pop without the pop's source; a pop with unlike gems; then the pop itself.
        await PoppedAsync(db, id, gate: 3);
        Assert.Equal("ck_sunrong_round_jackpot", (await Refused(db, Close(id, "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 3, gem3 = 3, jackpot = true, source = 2"))).ConstraintName);
        Assert.Equal("ck_sunrong_round_jackpot", (await Refused(db, Close(id, "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 7, gem3 = 3, jackpot = true, source = 4"))).ConstraintName);
        await ExecuteAsync(db, Close(id, "segment = 9, gem = 3, stop_style = 5, gem1 = 3, gem2 = 3, gem3 = 3, jackpot = true, source = 4"));
    }

    // The round's ask popped on gate, as its close writes it — by the owner, the triggers off: this round is not past its close.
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
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES (501, {roundId}, 1, {gate}, now(), 'admin:tester', 2, now(), 50000000, ARRAY[{gate}, {gate}, {gate}]::smallint[])
            """,
            connection,
            transaction))
        {
            Assert.Equal(1, await pop.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    [Fact]
    public async Task The_close_fixes_the_settlement_after_it_and_within_a_minute()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidTurn, settlesIn: "-1 second"))).SqlState);
        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidTurn, settlesIn: "61 seconds"))).SqlState);
        Assert.Equal("GAM02", (await Refused(db, Close(id, AValidTurn, settlesIn: "28 seconds", endsAfter: "61 seconds"))).SqlState);
        await ExecuteAsync(db, Close(id, AValidTurn, settlesIn: "28.5 seconds", endsAfter: "17 seconds"));
    }

    [Fact]
    public async Task A_round_voided_from_betting_never_has_a_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.sunrong_round SET status = 5, closed_at = now(), {AValidTurn} WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.sunrong_round SET status = 5, closed_at = now() WHERE id = {id}");
        await ExecuteAsync(db, $"UPDATE game.sunrong_round SET status = 4, voided_at = now() WHERE id = {id}");
        Assert.True(await db.ScalarAsync<bool>($"SELECT segment IS NULL FROM game.sunrong_round WHERE id = {id}"));
    }

    [Fact]
    public async Task A_bet_is_written_only_while_its_round_is_open_and_a_position_only_grows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var player = await players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);

        await ExecuteAsync(db, $"INSERT INTO game.sunrong_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 2000)");
        await ExecuteAsync(db, $"INSERT INTO game.sunrong_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 7, 2000)");
        Assert.Equal("ck_sunrong_bet_gate", (await Refused(db, $"INSERT INTO game.sunrong_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 8, 1000)")).ConstraintName);
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.sunrong_round_player SET stake = 1000 WHERE round_id = {id}")).SqlState);

        await ExecuteAsync(db, Close(id, AValidTurn));
        Assert.Equal("GAM03", (await Refused(db, $"INSERT INTO game.sunrong_bet (request_id, round_id, player_id, login_id, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 7, 1000)")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.sunrong_round_player SET stake = 3000 WHERE round_id = {id}")).SqlState);
        // The result is the settlement's, once the round is settled.
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.sunrong_round_player SET returned = 0 WHERE round_id = {id}")).SqlState);
    }

    [Fact]
    public async Task The_runtime_role_can_not_rewrite_what_it_was_not_given()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.sunrong_round SET gn = 9 WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.sunrong_round SET closes_at = now() WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.sunrong_round WHERE id = {id}")).SqlState);
    }

    private static string Close(long id, string? turn, string settlesIn = "28.5 seconds", string endsAfter = "7 seconds") =>
        $"""
        UPDATE game.sunrong_round
           SET status = 2, closed_at = now(), settles_at = now() + interval '{settlesIn}',
               ends_at = now() + interval '{settlesIn}' + interval '{endsAfter}'{(turn is null ? "" : ", " + turn)}
         WHERE id = {id}
        """;

    private static async Task<bool> ClosesAsync(NpgsqlConnection connection, long id, int segment, int gem)
    {
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        try
        {
            await using var command = new NpgsqlCommand(
                Close(id, $"segment = {segment}, gem = {gem}, stop_style = 5, gem1 = 1, gem2 = 2, gem3 = 3, jackpot = false, source = 1"),
                connection,
                transaction);
            await command.ExecuteNonQueryAsync(Ct);
            return true;
        }
        catch (PostgresException ex) when (ex.ConstraintName == "ck_sunrong_round_gem")
        {
            return false;
        }
        finally
        {
            await transaction.RollbackAsync(Ct);
        }
    }

    private static Task<long> OpenAsync(TestDatabase db, long gn) => Insert(db.App, gn, turn: false);

    private static async Task<long> Insert(NpgsqlDataSource source, long gn, bool turn)
    {
        var columns = turn ? ", segment, gem, stop_style, gem1, gem2, gem3, source" : "";
        var values = turn ? ", 9, 3, 5, 3, 7, 6, 1" : "";
        await using var command = source.CreateCommand(
            $"""
            INSERT INTO game.sunrong_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at{columns})
            VALUES (501, {gn}, 1000, 100000000, now(), now() + interval '25 seconds', now() + interval '53.5 seconds',
                    now() + interval '60.5 seconds'{values})
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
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
