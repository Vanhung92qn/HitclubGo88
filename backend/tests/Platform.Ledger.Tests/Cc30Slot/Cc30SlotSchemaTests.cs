using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V280 declares must hold whatever the code does (docs/THIET-KE-SLOT-CC30.md §6), checked on real PostgreSQL through the
/// RUNTIME role, as the hosts write: Na Tra brought in closed with its 28 jackpots, a session that opens with its paid spin only
/// while its game is open and one at a time, moves one version a step and never changes once finished, steps written once at
/// their session's version and once per command, and one operator's order waiting at a time.
/// </summary>
public sealed class Cc30SlotSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Na_tra_comes_in_closed_served_by_sessions_with_the_28_jackpots_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 421"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 421)"));

        // The pools are the rules' (NaTraGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, NaTraGame.Ladder.Coins.Count).SelectMany(level => JackpotTiers.All.Select(tier =>
            {
                var bet = NaTraGame.Ladder.At(level, 1)!.Value;
                return $"{level}:{(short)tier}:{NaTraGame.Pools.Seed(tier, bet)}:{NaTraGame.Pools.ContributionBp(tier)}";
            })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 421"));
        Assert.Equal(28L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 421"));
        Assert.Equal(5_000_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 421 AND bet_level = 7 AND tier = 4"));

        Assert.Equal("cc30_slot_jackpot", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 67"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 67"));
    }

    [Fact]
    public async Task A_session_opens_with_its_paid_spin_only_while_its_game_is_open_and_one_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);

        Assert.Equal("trg_cc30_slot_session_opened", (await Refused(db, Session(player, version: 1, open: true))).ConstraintName);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(421, open: true, "the tests", "open for the tests", Ct));

        Assert.Equal("trg_cc30_slot_session_opened", (await Refused(db, Session(player, version: 2, open: true))).ConstraintName);
        await IdAsync(db, Session(player, version: 1, open: true));
        var second = await Refused(db, Session(player, version: 1, open: true));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_cc30_slot_session_open", second.ConstraintName);

        // An open session waits for a command; a finished one for none.
        Assert.Equal("ck_cc30_slot_session_next", (await Refused(db, Session(player, version: 1, open: true, next: "NULL"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_session_next", (await Refused(db, Session(player, version: 1, open: false, next: "3"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_session_next", (await Refused(db, Session(player, version: 1, open: true, next: "1"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_session_state", (await Refused(db, Session(player, version: 1, open: false, state: "'[]'"))).ConstraintName);
    }

    [Fact]
    public async Task A_session_moves_one_version_a_step_and_never_changes_once_finished()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(421, open: true, "the tests", "open for the tests", Ct));
        var id = await IdAsync(db, Session(player, version: 1, open: true));

        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 3 WHERE id = {id}")).ConstraintName);
        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET state = '{{\"a\":1}}' WHERE id = {id}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, won = 500, next_command = 3 WHERE id = {id}");
        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 3, won = 499 WHERE id = {id}")).ConstraintName);

        // What it was opened with: the runtime role may not even name it.
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_session SET total_bet = 1 WHERE id = {id}")).SqlState);

        Assert.Equal("ck_cc30_slot_session_finished", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 3, status = 2, next_command = NULL WHERE id = {id}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 3, status = 2, next_command = NULL, finished_at = now() WHERE id = {id}");
        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 4, won = 900 WHERE id = {id}")).ConstraintName);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.cc30_slot_session WHERE id = {id}")).SqlState);

        // Finished, it no longer holds the player's one open session.
        await IdAsync(db, Session(player, version: 1, open: true));
    }

    [Fact]
    public async Task A_step_is_its_sessions_version_written_once_and_a_command_answered_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(1_000, Ct);
        var other = await world.PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(421, open: true, "the tests", "open for the tests", Ct));
        var id = await IdAsync(db, Session(player, version: 1, open: true));

        Assert.Equal("trg_cc30_slot_step_assert", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2"))).ConstraintName);
        Assert.Equal("trg_cc30_slot_step_assert", (await Refused(db, Step(id, other.Id, version: 1, command: 1, "c-1"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_command", (await Refused(db, Step(id, player.Id, version: 1, command: 3, "c-1"))).ConstraintName);
        await ExecuteAsync(db, Step(id, player.Id, version: 1, command: 1, "c-1", money: "contribution, won, top_up) VALUES", values: "2200, 150000, 2"));

        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, next_command = 3 WHERE id = {id}");
        Assert.Equal("ck_cc30_slot_step_command", (await Refused(db, Step(id, player.Id, version: 2, command: 1, "c-2"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_paid_spin", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "contribution) VALUES", values: "1"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_pop", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "jackpot_tier) VALUES", values: "4"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_pop", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "jackpot_won) VALUES", values: "500"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_pop", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "boost) VALUES", values: "500"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_shown", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2", shown: "'\"text\"'"))).ConstraintName);

        // The command id of the paid spin, sent again for the free spin: the step that answered it stands, nothing is played twice.
        var again = await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-1"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, again.SqlState);
        Assert.Equal("uq_cc30_slot_step_command", again.ConstraintName);
        await ExecuteAsync(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "won, jackpot_tier, jackpot_won, boost, top_up) VALUES", values: "300, 4, 5000000, 0, 5000000"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-3"))).SqlState);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_step SET won = 1 WHERE session_id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.cc30_slot_step WHERE session_id = {id}")).SqlState);
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE session_id = {id}"));
    }

    [Fact]
    public async Task One_order_waits_for_a_players_next_paid_spin_and_is_consumed_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);

        // Orders are the admin host's to write (V282); here the owner stands in for it.
        await using (var first = db.Admin.CreateCommand($"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (421, {player.Id}, {NaTraOrders.JackpotPick}, 4, 'the tests')"))
        {
            Assert.Equal(1, await first.ExecuteNonQueryAsync(Ct));
        }

        await using var second = db.Admin.CreateCommand($"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES (421, {player.Id}, {NaTraOrders.Nothing}, 'the tests')");
        var waiting = await Assert.ThrowsAsync<PostgresException>(async () => await second.ExecuteNonQueryAsync(Ct));
        Assert.Equal("uq_cc30_slot_force_waiting", waiting.ConstraintName);

        Assert.Equal("ck_cc30_slot_force_applied", (await Refused(db, $"UPDATE game.cc30_slot_force SET status = 2 WHERE player_id = {player.Id}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_force SET status = 2, applied_session_id = 1, applied_at = now() WHERE player_id = {player.Id} AND status = 1");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_force SET kind = 1 WHERE player_id = {player.Id}")).SqlState);
        Assert.Equal(1, await second.ExecuteNonQueryAsync(Ct));
    }

    private static string Session(TestPlayer player, int version, bool open, string? next = null, string state = "'{}'") =>
        $"""
        INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, extra_level, coin, total_bet, version,
                                            status, next_command, state, won, outcome_from, business_day, finished_at)
        VALUES (nextval('game.cc30_slot_session_id_seq'), gen_random_uuid(), 421, {player.Id}, {player.LoginId}, 5, 5, 2500, 220000, {version},
                {(open ? 1 : 2)}, {next ?? (open ? "2" : "NULL")}, {state}, 0, 1, DATE '2026-11-06', {(open ? "NULL" : "now()")})
        RETURNING id
        """;

    private static string Step(long session, long playerId, int version, int command, string commandId, string money = "contribution) VALUES", string values = "0", string shown = "'{}'") =>
        $"""
        INSERT INTO game.cc30_slot_step (session_id, version, player_id, command_id, command, shown, {money}
            ({session}, {version}, {playerId}, '{commandId}', {command}, {shown}, {values})
        """;

    private static async Task<long> IdAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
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
