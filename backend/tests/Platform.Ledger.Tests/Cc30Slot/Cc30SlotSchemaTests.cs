using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Games.Slots.Momotaro;
using Games.Slots.LanSinh;
using Games.Slots.LocMaNhuY;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TayDu;
using Games.Slots.TuThanThu;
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

    [Fact]
    public async Task Ong_do_comes_in_closed_served_by_sessions_with_the_16_jackpots_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 418"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 418)"));

        // The pools are the rules' (OngDoGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            OngDoGame.Ladder.All.SelectMany(bet => OngDoGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{OngDoGame.Pools.Seed(tier, bet)}:{OngDoGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 418"));
        Assert.Equal(16L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 418"));
        Assert.Equal(2_000_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 418 AND bet_level = 8 AND tier = 4"));
        Assert.Equal(28L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 421"));
    }

    [Fact]
    public async Task Bi_ngo_comes_in_closed_served_by_sessions_with_the_10_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 429"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 429)"));

        // The pools are the rules' (BiNgoGame.Pools), level 10 among them (V390): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            BiNgoGame.Ladder.All.SelectMany(bet => BiNgoGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{BiNgoGame.Pools.Seed(tier, bet)}:{BiNgoGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 429"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 429"));
        Assert.Equal(1_000_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 429 AND bet_level = 10 AND tier = 4"));
    }

    [Fact]
    public async Task Frankenstein_comes_in_closed_served_by_sessions_with_the_10_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 433"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 433)"));

        // The pools are the rules' (FrankensteinGame.Pools), level 10 among them (V390): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            FrankensteinGame.Ladder.All.SelectMany(bet => FrankensteinGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{FrankensteinGame.Pools.Seed(tier, bet)}:{FrankensteinGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 433"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 433"));
        Assert.Equal(750_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 433 AND bet_level = 10 AND tier = 4"));
    }

    [Fact]
    public async Task Loc_ma_nhu_y_comes_in_closed_served_by_sessions_with_the_10_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 333"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 333)"));

        // The pools are the rules' (LocMaNhuYGame.Pools: 500 total bets, 1%): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            LocMaNhuYGame.Ladder.All.SelectMany(bet => LocMaNhuYGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{LocMaNhuYGame.Pools.Seed(tier, bet)}:{LocMaNhuYGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 333"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 333"));
        Assert.Equal(500_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 333 AND bet_level = 10 AND tier = 4"));
    }

    [Fact]
    public async Task Momotaro_comes_in_closed_served_by_sessions_with_the_10_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 432"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 432)"));

        // The pools are the rules' (MomotaroGame.Pools), level 10 among them (V390): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            MomotaroGame.Ladder.All.SelectMany(bet => MomotaroGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{MomotaroGame.Pools.Seed(tier, bet)}:{MomotaroGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 432"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 432"));
        Assert.Equal(800_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 432 AND bet_level = 10 AND tier = 4"));
    }

    [Fact]
    public async Task Tu_than_thu_comes_in_closed_served_by_sessions_with_the_8_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 411"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 411)"));

        // The pools are the rules' (TuThanThuGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            TuThanThuGame.Ladder.All.SelectMany(bet => TuThanThuGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{TuThanThuGame.Pools.Seed(tier, bet)}:{TuThanThuGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 411"));
        Assert.Equal(8L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 411"));

        // 1,000 total bets at level 8 (500,000 a spin): the recording's trial pool.
        Assert.Equal(500_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 411 AND bet_level = 8 AND tier = 4"));
    }

    [Fact]
    public async Task Lan_sinh_comes_in_closed_served_by_sessions_with_the_40_jackpots_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 330"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 330)"));

        // The pools are the rules' (LanSinhGame.Pools), four tiers at each of the ten levels: the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            LanSinhGame.Ladder.All.SelectMany(bet => LanSinhGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{LanSinhGame.Pools.Seed(tier, bet)}:{LanSinhGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 330"));
        Assert.Equal(40L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 330"));
        Assert.Equal(1_000_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 330 AND bet_level = 10 AND tier = 4"));
        Assert.Equal(50_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 330 AND bet_level = 1 AND tier = 1"));
    }

    [Fact]
    public async Task Tay_du_comes_in_closed_served_by_sessions_with_the_18_jackpots_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 412"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 412)"));

        // The pools are the rules' (TayDuGame.Pools), MINOR, MAJOR and GRAND at each of the six levels: the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            TayDuGame.Ladder.All.SelectMany(bet => TayDuGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{TayDuGame.Pools.Seed(tier, bet)}:{TayDuGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 412"));
        Assert.Equal(18L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 412"));

        // TutorialData9947.json's trial pools of level 6 (500,000 a spin): 12,500,000 · 50,000,000 · 250,000,000.
        Assert.Equal(250_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 412 AND bet_level = 6 AND tier = 4"));
        Assert.Equal(12_500_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 412 AND bet_level = 6 AND tier = 2"));
    }

    [Fact]
    public async Task Santa_comes_in_closed_served_by_sessions_with_the_10_grands_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 431"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 431)"));

        // The pools are the rules' (SantaGame.Pools), one a bet level — the bought free game (extra level 1) feeds its level's: the table
        // and the code cannot drift apart.
        var expected = string.Join(
            ',',
            SantaGame.Ladder.All.Where(bet => bet.ExtraLevel == 0).SelectMany(bet => SantaGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{SantaGame.Pools.Seed(tier, bet)}:{SantaGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                "SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = 431"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = 431"));

        // 500 total bets at level 4 (10,000 a spin): the recording's trial pool (DEFAULT_TRIAL_JACKPOT, Config9780.ts:41-52).
        Assert.Equal(5_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 431 AND bet_level = 4 AND tier = 4"));
        Assert.Equal(500_000_000L, await db.ScalarAsync<long>("SELECT seed FROM game.cc30_slot_pool WHERE game_id = 431 AND bet_level = 10 AND tier = 4"));
    }

    [Fact]
    public async Task A_session_of_extra_level_0_is_written_and_a_player_carries_one_object_a_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(418, open: true, "the tests", "open for the tests", Ct));

        // Ông Đồ's bet "80": bet level 8, extra level 0, a coin of 20,000, 1,000,000 a spin.
        Assert.Equal("ck_cc30_slot_session_levels", (await Refused(db, OngDoSession(player, extraLevel: -1))).ConstraintName);
        await IdAsync(db, OngDoSession(player, extraLevel: 0));

        // The runtime role writes a level's carry and moves it; one row a level; a JSON object; never deleted.
        var starting = OngDoGame.Write(OngDoCarry.Starting);
        var insert = $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 418, 8, '{starting}')";
        await ExecuteAsync(db, insert);
        var twice = await Refused(db, insert);
        Assert.Equal((PostgresErrorCodes.UniqueViolation, "pk_cc30_slot_carry"), (twice.SqlState, twice.ConstraintName));
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_carry SET state = '{starting}', updated_at = clock_timestamp() WHERE player_id = {player.Id} AND game_id = 418 AND bet_level = 8");
        Assert.Equal("ck_cc30_slot_carry_state", (await Refused(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 418, 7, '[]')")).ConstraintName);
        Assert.Equal("ck_cc30_slot_carry_bet_level", (await Refused(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 418, 0, '{starting}')")).ConstraintName);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.cc30_slot_carry WHERE player_id = {player.Id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_carry SET bet_level = 7 WHERE player_id = {player.Id}")).SqlState);
        Assert.Equal(OngDoCarry.Starting.Roll, OngDoGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string>
        {
            [8] = await db.ScalarAsync<string>($"SELECT state::text FROM game.cc30_slot_carry WHERE player_id = {player.Id} AND game_id = 418 AND bet_level = 8"),
        }), 8).Roll);
    }

    /// <summary>
    /// OD9: an order leaves waiting once — applied or cancelled — and what it orders never changes as it does; applied or cancelled
    /// it never changes again. The database holds it whoever writes: here the owner, who may write anything else of the table.
    /// </summary>
    [Fact]
    public async Task An_order_leaves_waiting_once_and_what_it_orders_never_changes_as_it_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var mine = $"game_id = 418 AND player_id = {player.Id}";
        await AdminAsync(db, $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (418, {player.Id}, {OngDoOrders.FreeGame}, 3, 'the tests')");

        // While it waits a later order takes its place (V282): its content changes, nothing else of it.
        await AdminAsync(db, $"UPDATE game.cc30_slot_force SET kind = {OngDoOrders.FreeGame}, tier = 4, created_by = 'later', created_at = clock_timestamp() WHERE {mine} AND status = 1");
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET game_id = 421 WHERE {mine}")).ConstraintName);

        // Applied with another content: refused. Applied as it is — the runtime role, as the store does: once.
        Assert.Equal(
            "trg_cc30_slot_force_moves_once",
            (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 2, applied_session_id = 1, applied_at = now(), tier = 3 WHERE {mine}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_force SET status = 2, applied_session_id = 1, applied_at = now() WHERE {mine} AND status = 1");
        Assert.Equal(4, await db.ScalarAsync<short>($"SELECT tier FROM game.cc30_slot_force WHERE {mine}"));

        // Applied, it never changes again: not cancelled, not applied to another session, not waiting again.
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 3, applied_session_id = NULL, applied_at = NULL WHERE {mine}")).ConstraintName);
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET applied_session_id = 2 WHERE {mine}")).ConstraintName);
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 1, applied_session_id = NULL, applied_at = NULL WHERE {mine}")).ConstraintName);

        // Cancelled, the same: what it ordered stays, and it never waits again.
        await AdminAsync(db, $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES (418, {player.Id}, {OngDoOrders.Nothing}, 'the tests')");
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 3, kind = {OngDoOrders.FreeGame} WHERE {mine} AND status = 1")).ConstraintName);
        await AdminAsync(db, $"UPDATE game.cc30_slot_force SET status = 3 WHERE {mine} AND status = 1");
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 1 WHERE {mine} AND status = 3")).ConstraintName);
        Assert.Equal("1:2:4|2:3:", await db.ScalarAsync<string>($"SELECT string_agg(kind || ':' || status || ':' || coalesce(tier::text, ''), '|' ORDER BY id) FROM game.cc30_slot_force WHERE {mine}"));
    }

    /// <summary>
    /// V390 (L2): the family's tenth bet level — the client keys it "a" (BetLadder.KeyOf), the database keeps it as 10. A pool, a
    /// session and a carry of level 10 are written; of level 11, none.
    /// </summary>
    [Fact]
    public async Task A_pool_a_session_and_a_carry_are_of_bet_level_1_to_10()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(418, open: true, "the tests", "open for the tests", Ct));

        var pool = "INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp) VALUES (418, {0}, 1, 1000, 0)";
        await AdminAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, pool, 10));
        Assert.Equal("ck_cc30_slot_pool_bet_level", (await AdminRefused(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, pool, 11))).ConstraintName);

        await IdAsync(db, OngDoSession(player, extraLevel: 0, betLevel: 10));
        Assert.Equal("ck_cc30_slot_session_levels", (await Refused(db, OngDoSession(player, extraLevel: 0, betLevel: 11))).ConstraintName);

        var starting = OngDoGame.Write(OngDoCarry.Starting);
        await ExecuteAsync(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 418, 10, '{starting}')");
        Assert.Equal(
            "ck_cc30_slot_carry_bet_level",
            (await Refused(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 418, 11, '{starting}')")).ConstraintName);
    }

    /// <summary>
    /// V391 (L1): the respin, command 5 (PlayCommand.Respin) — a session waits for it and a step is one, a later step's money and no
    /// more: it pays and pops, never feeds a pool. Command 6 is nothing of the family.
    /// </summary>
    [Fact]
    public async Task A_session_waits_for_a_respin_and_a_later_step_is_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(421, open: true, "the tests", "open for the tests", Ct));

        Assert.Equal("ck_cc30_slot_session_next", (await Refused(db, Session(player, version: 1, open: true, next: "6"))).ConstraintName);
        var id = await IdAsync(db, Session(player, version: 1, open: true, next: "5"));
        await ExecuteAsync(db, Step(id, player.Id, version: 1, command: 1, "c-1", money: "contribution, won, top_up) VALUES", values: "2200, 0, 0"));
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, next_command = 5 WHERE id = {id}");

        Assert.Equal("ck_cc30_slot_step_command", (await Refused(db, Step(id, player.Id, version: 2, command: 6, "c-2"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_paid_spin", (await Refused(db, Step(id, player.Id, version: 2, command: 5, "c-2", money: "contribution) VALUES", values: "1"))).ConstraintName);
        await ExecuteAsync(db, Step(id, player.Id, version: 2, command: 5, "c-2", money: "won, jackpot_tier, jackpot_won, boost, top_up) VALUES", values: "300, 4, 5000000, 0, 5000000"));
        Assert.Equal("1,5", await db.ScalarAsync<string>($"SELECT string_agg(command::text, ',' ORDER BY version) FROM game.cc30_slot_step WHERE session_id = {id}"));
    }

    private static string OngDoSession(TestPlayer player, int extraLevel, int betLevel = 8) =>
        $"""
        INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, extra_level, coin, total_bet, version,
                                            status, next_command, state, won, outcome_from, business_day, finished_at)
        VALUES (nextval('game.cc30_slot_session_id_seq'), gen_random_uuid(), 418, {player.Id}, {player.LoginId}, {betLevel}, {extraLevel}, 20000, 1000000, 1,
                2, NULL, '{OngDoGame.Write(OngDoCarry.Starting)}', 0, 1, DATE '2026-11-07', now())
        RETURNING id
        """;

    private static async Task AdminAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static Task<PostgresException> AdminRefused(TestDatabase db, string sql) => Assert.ThrowsAsync<PostgresException>(async () =>
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    });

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
