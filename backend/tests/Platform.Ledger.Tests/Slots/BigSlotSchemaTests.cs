using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// What V220 declares must hold whatever the code does (docs/THIET-KE-SLOT-LON.md §6), checked on real PostgreSQL through the
/// RUNTIME role, as the hosts write: Than Tai brought in closed with its jackpots, free spins that move only with a spin, a gamble
/// that plays and then ends once, one at a time, and a pick that keeps 198/100 or nothing.
/// </summary>
public sealed class BigSlotSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Than_tai_comes_in_closed_with_its_three_jackpots_and_the_gamble_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 204"));
        Assert.Equal(
            "100:500000:100,1000:5000000:100,10000:50000000:100",
            await db.ScalarAsync<string>("SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = 204"));
        Assert.Equal("slot_gamble_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 62"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 62"));

        // A mini slot's spin, which names none of the new columns, gets their defaults: none of them waits for a value.
        Assert.Equal(
            4L,
            await db.ScalarAsync<long>(
                """
                SELECT count(*)
                  FROM information_schema.columns
                 WHERE table_schema = 'game' AND table_name = 'slot_spin' AND is_nullable = 'NO' AND column_default IS NOT NULL
                   AND column_name IN ('free_spin', 'free_spins_won', 'free_spins_left', 'bonus_won')
                """));
    }

    /// <summary>V223 (docs/THIET-KE-SLOT-LON.md §16, TC6, TC9): Thủy Cung closed, its jackpots as Thần Tài's, an index for its whole spins.</summary>
    [Fact]
    public async Task Thuy_cung_comes_in_closed_with_its_three_jackpots_and_an_index_for_its_whole_spins()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 205"));
        Assert.Equal(
            "100:500000:100,1000:5000000:100,10000:50000000:100",
            await db.ScalarAsync<string>("SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = 205"));

        // A version with a bonus round ranks its spins whole, from an index of their own; the mini slots keep theirs as it was.
        Assert.Equal(
            "CREATE INDEX ix_slot_spin_top_whole ON game.slot_spin USING btree (game_id, (((won + bonus_won) + jackpot_won)) DESC, id DESC) WHERE (((won + bonus_won) + jackpot_won) > 0)",
            await db.ScalarAsync<string>("SELECT indexdef FROM pg_indexes WHERE schemaname = 'game' AND indexname = 'ix_slot_spin_top_whole'"));
        Assert.Equal(
            "CREATE INDEX ix_slot_spin_top ON game.slot_spin USING btree (game_id, ((won + jackpot_won)) DESC, id DESC) WHERE ((won + jackpot_won) > 0)",
            await db.ScalarAsync<string>("SELECT indexdef FROM pg_indexes WHERE schemaname = 'game' AND indexname = 'ix_slot_spin_top'"));
    }

    /// <summary>V224 (docs/THIET-KE-SLOT-LON.md §17, AV5, AV13): Avenger closed, its jackpots as Thần Tài's; no ranking, so no index of its own.</summary>
    [Fact]
    public async Task Avenger_comes_in_closed_with_its_three_jackpots()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 218"));
        Assert.Equal("migration V224", await db.ScalarAsync<string>("SELECT changed_by FROM game.game_switch WHERE game_id = 218"));
        Assert.Equal(
            "100:500000:100,1000:5000000:100,10000:50000000:100",
            await db.ScalarAsync<string>("SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = 218"));
    }

    /// <summary>V225 (docs/THIET-KE-SLOT-LON.md §18, HT4, HT16): Hải Tặc closed, its jackpots at its own stakes; no ranking, so no index of its own.</summary>
    [Fact]
    public async Task Hai_tac_comes_in_closed_with_its_three_jackpots_at_its_own_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 217"));
        Assert.Equal("migration V225", await db.ScalarAsync<string>("SELECT changed_by FROM game.game_switch WHERE game_id = 217"));
        Assert.Equal(
            "1000:5000000:100,10000:50000000:100,100000:500000000:100",
            await db.ScalarAsync<string>("SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake) FROM game.slot_pool WHERE game_id = 217"));
    }

    /// <summary>
    /// V226 (HT8, HT9): a chain of free spins opens with no reel stuck - inserted, or awarded to free spins at zero - and keeps its
    /// multiplier and every reel it stuck until it ends; both move only with a spin; free spins at zero keep no chain.
    /// </summary>
    [Fact]
    public async Task A_chain_keeps_its_multiplier_and_its_stuck_reels_until_it_ends()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var key = $"player_id = {player.Id} AND game_id = 217 AND stake = 1000";

        // A first award never opens a chain with a reel stuck: the Wilds of the spin that won it do not carry over.
        Assert.Equal(
            "trg_slot_free_spin_guard",
            (await Refused(db, $"INSERT INTO game.slot_free_spin (player_id, game_id, stake, remaining, lines, last_spin_id, sticky_reels, multiplier) VALUES ({player.Id}, 217, 10000, 8, '{{0}}', 1, 2, 1)")).ConstraintName);

        // A chain of 8 at ×2, as a paid spin of five Free symbols opens it; then a free spin sticks reel 3 (bit 2).
        await ExecuteAsync(db, $"INSERT INTO game.slot_free_spin (player_id, game_id, stake, remaining, lines, last_spin_id, sticky_reels, multiplier) VALUES ({player.Id}, 217, 1000, 8, '{{0,1}}', 1, 0, 2)");
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 7, sticky_reels = 4, last_spin_id = 2 WHERE {key}");

        // Not without a spin; a stuck reel never comes unstuck while the chain runs; its multiplier stays.
        Assert.Equal("trg_slot_free_spin_guard", (await Refused(db, $"UPDATE game.slot_free_spin SET sticky_reels = 6 WHERE {key}")).ConstraintName);
        Assert.Equal("trg_slot_free_spin_guard", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 6, sticky_reels = 2, last_spin_id = 3 WHERE {key}")).ConstraintName);
        Assert.Equal("trg_slot_free_spin_guard", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 6, multiplier = 1, last_spin_id = 3 WHERE {key}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 6, sticky_reels = 6, last_spin_id = 3 WHERE {key}");
        Assert.Equal("ck_slot_free_spin_chain", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 5, sticky_reels = 38, last_spin_id = 4 WHERE {key}")).ConstraintName);

        // Its last spin ends it, back to no chain at all.
        Assert.Equal("ck_slot_free_spin_chain", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 0, last_spin_id = 4 WHERE {key}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 0, sticky_reels = 0, multiplier = 1, last_spin_id = 4 WHERE {key}");

        // The next award opens another, on its own lines, at a multiplier the family has, with no reel stuck.
        Assert.Equal("ck_slot_free_spin_chain", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 8, multiplier = 3, last_spin_id = 5 WHERE {key}")).ConstraintName);
        Assert.Equal("trg_slot_free_spin_guard", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 8, sticky_reels = 14, last_spin_id = 5 WHERE {key}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 8, lines = '{{3}}', last_spin_id = 5 WHERE {key}");
        Assert.Equal("0:1:{3}", await db.ScalarAsync<string>($"SELECT sticky_reels || ':' || multiplier || ':' || lines::text FROM game.slot_free_spin WHERE {key}"));
    }

    /// <summary>V226 (HT8, HT9): a paid spin's row is never multiplied and sticks no reel - the chain it opens starts clean.</summary>
    [Fact]
    public async Task A_paid_spin_is_never_multiplied_and_sticks_no_reel()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(217, open: true, "the tests", "open for the tests", Ct));
        var pool = await db.ScalarAsync<long>("SELECT id FROM game.slot_pool WHERE game_id = 217 AND stake = 1000");

        string Spin(string chain) =>
            $$"""
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines,
                                        contribution, top_up, won, jackpot_won, outcome_from, free_spin, sticky_reels, multiplier)
            VALUES (nextval('game.slot_spin_id_seq'), gen_random_uuid(), 217, {{player.Id}}, {{player.LoginId}}, {{pool}}, 1000, '{0}', 1000,
                    '{8,8,8,8,8,8,8,8,8,8,8,8,8,8,8}', '{}', 10, 0, 0, 0, 1, {{chain}})
            """;

        Assert.Equal("ck_slot_spin_chain", (await Refused(db, Spin("false, 0, 2"))).ConstraintName);
        Assert.Equal("ck_slot_spin_chain", (await Refused(db, Spin("false, 4, 1"))).ConstraintName);
        Assert.Equal("ck_slot_spin_chain", (await Refused(db, Spin("true, 32, 1"))).ConstraintName);
        Assert.Equal("ck_slot_spin_chain", (await Refused(db, Spin("true, 0, 3"))).ConstraintName);
        await ExecuteAsync(db, Spin("true, 14, 2"));
        await ExecuteAsync(db, Spin("false, 0, 1"));
    }

    [Fact]
    public async Task Free_spins_move_only_with_a_spin_and_their_lines_change_only_once_spent()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        await ExecuteAsync(db, $"INSERT INTO game.slot_free_spin (player_id, game_id, stake, remaining, lines, last_spin_id) VALUES ({player.Id}, 204, 100, 3, '{{0,1}}', 1)");
        var key = $"player_id = {player.Id} AND game_id = 204 AND stake = 100";

        var still = await Refused(db, $"UPDATE game.slot_free_spin SET remaining = 2 WHERE {key}");
        Assert.Equal("trg_slot_free_spin_guard", still.ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 2, last_spin_id = 2 WHERE {key}");

        var relined = await Refused(db, $"UPDATE game.slot_free_spin SET lines = '{{0}}', last_spin_id = 3 WHERE {key}");
        Assert.Equal("trg_slot_free_spin_guard", relined.ConstraintName);
        Assert.Equal("ck_slot_free_spin_remaining", (await Refused(db, $"UPDATE game.slot_free_spin SET remaining = -1, last_spin_id = 3 WHERE {key}")).ConstraintName);

        // Spent, then awarded again by a spin on other lines.
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 0, last_spin_id = 4 WHERE {key}");
        await ExecuteAsync(db, $"UPDATE game.slot_free_spin SET remaining = 6, lines = '{{0,1,2}}', last_spin_id = 5 WHERE {key}");

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.slot_free_spin WHERE {key}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.slot_free_spin SET player_id = player_id WHERE {key}")).SqlState);
    }

    [Fact]
    public async Task A_gamble_plays_then_ends_once_and_one_plays_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var id = await GambleAsync(db, player.Id, spinId: 10, status: 2, credit: 2_376);

        var second = await Refused(db, Insert(await NextGambleIdAsync(db), player.Id, spinId: 11, status: 2, credit: 2_376));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_slot_gamble_playing", second.ConstraintName);

        Assert.Equal("trg_slot_gamble_guard", (await Refused(db, $"UPDATE game.slot_gamble SET step = 3, credit = 9314 WHERE id = {id}")).ConstraintName);
        Assert.Equal("trg_slot_gamble_guard", (await Refused(db, $"UPDATE game.slot_gamble SET credit = 9999 WHERE id = {id}")).ConstraintName);
        Assert.Equal("trg_slot_gamble_guard", (await Refused(db, $"UPDATE game.slot_gamble SET status = 3, collected_by = 1, ended_at = now(), credit = 1 WHERE id = {id}")).ConstraintName);
        Assert.Equal("ck_slot_gamble_lost", (await Refused(db, $"UPDATE game.slot_gamble SET step = 2, status = 4, ended_at = now() WHERE id = {id}")).ConstraintName);
        Assert.Equal("ck_slot_gamble_collected", (await Refused(db, $"UPDATE game.slot_gamble SET status = 3, ended_at = now() WHERE id = {id}")).ConstraintName);

        // Collected for what it holds: then never again.
        await ExecuteAsync(db, $"UPDATE game.slot_gamble SET status = 3, collected_by = 1, ended_at = now() WHERE id = {id}");
        Assert.Equal("trg_slot_gamble_guard", (await Refused(db, $"UPDATE game.slot_gamble SET step = 2, credit = 4704, status = 2, ended_at = NULL, collected_by = NULL WHERE id = {id}")).ConstraintName);

        // One gamble a win; the next one may play now the first has ended.
        var again = await Refused(db, Insert(await NextGambleIdAsync(db), player.Id, spinId: 10, status: 2, credit: 2_376));
        Assert.Equal("uq_slot_gamble_spin", again.ConstraintName);
        await GambleAsync(db, player.Id, spinId: 11, status: 2, credit: 2_376);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.slot_gamble WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task A_pick_keeps_198_per_hundred_or_nothing_and_a_lever_only_loses_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var id = await GambleAsync(db, player.Id, spinId: 10, status: 2, credit: 2_376);

        await ExecuteAsync(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after) VALUES ({id}, 1, true, 1200, 2376)");
        Assert.Equal("ck_slot_gamble_step_outcome", (await Refused(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after) VALUES ({id}, 2, true, 2376, 4705)")).ConstraintName);
        Assert.Equal("ck_slot_gamble_step_outcome", (await Refused(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after) VALUES ({id}, 2, false, 2376, 1)")).ConstraintName);
        Assert.Equal("ck_slot_gamble_step_steered", (await Refused(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after, steered) VALUES ({id}, 2, true, 2376, 4704, true)")).ConstraintName);
        await ExecuteAsync(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after, steered) VALUES ({id}, 2, false, 2376, 0, true)");

        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Refused(db, $"INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after) VALUES ({id}, 2, false, 2376, 0)")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.slot_gamble_step SET won = true WHERE gamble_id = {id}")).SqlState);
    }

    [Fact]
    public async Task A_spins_bonus_round_is_all_there_or_not_at_all()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(204, open: true, "the tests", "open for the tests", Ct));
        var pool = await db.ScalarAsync<long>("SELECT id FROM game.slot_pool WHERE game_id = 204 AND stake = 100");

        string Spin(string bonus) =>
            $$"""
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines,
                                        contribution, top_up, won, jackpot_won, outcome_from, bonus_multiplier, bonus_items, bonus_won)
            VALUES (nextval('game.slot_spin_id_seq'), gen_random_uuid(), 204, {{player.Id}}, {{player.LoginId}}, {{pool}}, 100, '{0}', 100,
                    '{8,8,8,8,8,8,8,8,8,8,8,8,8,8,8}', '{}', 1, 0, 0, 0, 1, {{bonus}})
            """;

        Assert.Equal("ck_slot_spin_bonus", (await Refused(db, Spin("2, NULL, 0"))).ConstraintName);
        Assert.Equal("ck_slot_spin_bonus", (await Refused(db, Spin("NULL, '{1,0}', 0"))).ConstraintName);
        Assert.Equal("ck_slot_spin_bonus", (await Refused(db, Spin("NULL, NULL, 500"))).ConstraintName);
        Assert.Equal("ck_slot_spin_bonus", (await Refused(db, Spin("2, '{0}', 500"))).ConstraintName);
        await ExecuteAsync(db, Spin("2, '{1,0}', 500"));
        await ExecuteAsync(db, Spin("NULL, NULL, 0"));
    }

    private static async Task<long> NextGambleIdAsync(TestDatabase db) => await db.ScalarAsync<long>("SELECT nextval('game.slot_gamble_id_seq')");

    private static async Task<long> GambleAsync(TestDatabase db, long playerId, long spinId, int status, long credit)
    {
        var id = await NextGambleIdAsync(db);
        await ExecuteAsync(db, Insert(id, playerId, spinId, status, credit));
        return id;
    }

    private static string Insert(long id, long playerId, long spinId, int status, long credit) =>
        $"INSERT INTO game.slot_gamble (id, game_id, player_id, spin_id, base, credit, step, status) VALUES ({id}, 204, {playerId}, {spinId}, 1200, {credit}, 1, {status})";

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
