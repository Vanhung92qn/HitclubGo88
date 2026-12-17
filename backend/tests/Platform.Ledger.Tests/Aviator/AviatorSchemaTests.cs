using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// What V200 declares must hold whatever the code does (docs/THIET-KE-AVIATOR.md §5), checked on real PostgreSQL through the RUNTIME
/// role, as the hosts write: the game brought in closed, one live round, the crash written once, a hand never cashing out after it.
/// </summary>
public sealed class AviatorSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 2506"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lease WHERE game_id = 2506"));
        Assert.Equal("aviator_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 61"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 61"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, gn: 1);

        var second = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_aviator_round_live", second.ConstraintName);
    }

    [Fact]
    public async Task A_round_moves_only_forward_and_its_crash_is_written_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.aviator_round SET status = 3, settled_at = now() WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET status = 2, closed_at = now() WHERE id = {id}");
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.aviator_round SET status = 1, closed_at = NULL WHERE id = {id}")).SqlState);

        // All of the flight or none of it, the crash time being flying_at + crash_ms.
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Refused(db, $"UPDATE game.aviator_round SET flying_at = now() WHERE id = {id}")).SqlState);
        var skewed = await Refused(db, $"UPDATE game.aviator_round SET flying_at = now(), crash_ms = 100, crash_rate = 150, crash_at = now() WHERE id = {id}");
        Assert.Equal("ck_aviator_round_crash", skewed.ConstraintName);

        await ExecuteAsync(db, $"UPDATE game.aviator_round SET flying_at = now(), crash_ms = 100, crash_rate = 150, crash_at = now() + interval '100 milliseconds' WHERE id = {id}");

        // 🔴 Never again: not the rate, not the time.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.aviator_round SET crash_rate = 900 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.aviator_round SET status = 3, settled_at = now() + interval '1 hour', crash_rate = 900 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.aviator_round SET status = 5, crash_rate = 900 WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task A_round_settles_only_flown_and_after_its_crash()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET status = 2, closed_at = now() WHERE id = {id}");

        var never = await Refused(db, $"UPDATE game.aviator_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal("ck_aviator_round_flight", never.ConstraintName);

        await ExecuteAsync(db, $"UPDATE game.aviator_round SET flying_at = now(), crash_ms = 60000, crash_rate = 900, crash_at = now() + interval '60 seconds' WHERE id = {id}");
        var early = await Refused(db, $"UPDATE game.aviator_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal("ck_aviator_round_settled_after_crash", early.ConstraintName);
    }

    [Fact]
    public async Task A_bet_is_written_only_while_its_round_is_open_one_a_panel()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);

        await BetAsync(db, id, player.Id, player.LoginId, 1);
        var twice = await Assert.ThrowsAsync<PostgresException>(() => BetAsync(db, id, player.Id, player.LoginId, 1));
        Assert.Equal("uq_aviator_bet_panel", twice.ConstraintName);
        var panel = await Assert.ThrowsAsync<PostgresException>(() => BetAsync(db, id, player.Id, player.LoginId, 3));
        Assert.Equal("ck_aviator_bet_panel", panel.ConstraintName);

        await ExecuteAsync(db, $"UPDATE game.aviator_round SET status = 2, closed_at = now() WHERE id = {id}");
        var late = await Assert.ThrowsAsync<PostgresException>(() => BetAsync(db, id, player.Id, player.LoginId, 2));
        Assert.Equal("GAM03", late.SqlState);
    }

    [Fact]
    public async Task No_hand_cashes_out_after_the_crash_whatever_the_code_decided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        var bet = await BetAsync(db, id, player.Id, player.LoginId, 1);
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET status = 2, closed_at = now() WHERE id = {id}");
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET flying_at = now() - interval '10 seconds', crash_ms = 7000, crash_rate = 150, crash_at = now() - interval '3 seconds' WHERE id = {id}");

        // A hand, timed after the crash.
        var hand = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 120, won = 1200, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("GAM05", hand.SqlState);
        // A hand at the crash rate itself.
        var atRate = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 150, won = 1500, cashed_at = now() - interval '5 seconds' WHERE id = {bet}");
        Assert.Equal("GAM05", atRate.SqlState);
        // Above the crash, whoever it says it is.
        var above = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 151, won = 1510, auto = true, auto_rate = 151, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("GAM04", above.SqlState);
        // A cash-out does not move the rate it pays: this would pass for an automatic one after the crash.
        var moved = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 120, won = 1200, auto = true, auto_rate = 120, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("GAM04", moved.SqlState);
        // An automatic one pays its own rate.
        var other = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 140, won = 1400, auto = true, auto_rate = 120, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("GAM04", other.SqlState);
        // A rate may not change past the crash: the settlement would pay it.
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.aviator_bet SET auto_rate = 120 WHERE id = {bet}")).SqlState);
    }

    [Fact]
    public async Task What_a_bet_returns_is_its_stake_at_its_rate_rounded_down_and_it_leaves_open_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        var bet = await BetAsync(db, id, player.Id, player.LoginId, 1);
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET status = 2, closed_at = now() WHERE id = {id}");
        await ExecuteAsync(db, $"UPDATE game.aviator_round SET flying_at = now(), crash_ms = 60000, crash_rate = 900, crash_at = now() + interval '60 seconds' WHERE id = {id}");

        var wrong = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 150, won = 1501, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("ck_aviator_bet_won", wrong.ConstraintName);
        var partial = await Refused(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 150, won = 1500 WHERE id = {bet}");
        Assert.Equal("ck_aviator_bet_cashed", partial.ConstraintName);
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.aviator_bet SET status = 3 WHERE id = {bet}")).SqlState);
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.aviator_bet SET status = 4 WHERE id = {bet}")).SqlState);

        await ExecuteAsync(db, $"UPDATE game.aviator_bet SET status = 2, cash_rate = 150, won = 1500, cashed_at = now() WHERE id = {bet}");
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.aviator_bet SET cash_rate = 151, won = 1510 WHERE id = {bet}")).SqlState);
    }

    [Fact]
    public async Task The_runtime_role_can_not_rewrite_what_it_was_not_given()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        var bet = await BetAsync(db, id, player.Id, player.LoginId, 1);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.aviator_bet SET stake = 5 WHERE id = {bet}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.aviator_round SET script_seed = 5 WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.aviator_bet WHERE id = {bet}")).SqlState);
    }

    private static async Task<long> OpenAsync(TestDatabase db, long gn)
    {
        await using var command = db.App.CreateCommand(
            $"""
            INSERT INTO game.aviator_round (game_id, gn, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed)
            VALUES (2506, {gn}, now(), now() + interval '8 seconds', now() + interval '11 seconds', now() + interval '100 seconds', 1000, 3000, 7)
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<long> BetAsync(TestDatabase db, long roundId, long playerId, long loginId, int panel)
    {
        await using var command = db.App.CreateCommand(
            $"INSERT INTO game.aviator_bet (round_id, player_id, login_id, eid, stake) VALUES ({roundId}, {playerId}, {loginId}, {panel}, 1000) RETURNING id");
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
