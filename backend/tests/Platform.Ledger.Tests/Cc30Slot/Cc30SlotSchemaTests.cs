using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;
using Games.Slots.TuLinh;
using Games.Slots.Witcher;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V280 declares must hold whatever the code does (docs/HOP-DONG-SLOT-CC30.md §6), checked on real PostgreSQL through the
/// RUNTIME role, as the hosts write: the Witcher brought in closed with its ONE jackpot (V960, V961), a session that opens with its paid
/// spin only while its game is open and one at a time, moves one version a step and never changes once finished - its pool level with
/// the rest - steps written once at their session's version and once per command, and one operator's order waiting at a time.
/// </summary>
public sealed class Cc30SlotSchemaTests(PostgresFixture fixture)
{
    private const short Gid = WitcherGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_witcher_comes_in_closed_served_by_sessions_with_the_one_jackpot_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (WitcherGame.Pools): the table and the code cannot drift apart. ONE row, of WitcherGame.PoolLevel -
        // V960 laid one down at each of the five bet levels and V961 took the other four away, because the client reads a single key.
        var owner = WitcherGame.PoolOwner;
        var expected = string.Join(
            ',',
            WitcherGame.Pools.Tiers.Select(tier =>
                $"{owner.BetLevel}:{(short)tier}:{WitcherGame.Pools.Seed(tier, owner)}:{WitcherGame.Pools.ContributionBp(tier)}"));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // 10,000 coins of bet level 1, which every bet level plays for (WitcherGame.PoolLevel).
        Assert.Equal(500_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 1 AND tier = 4"));

        // V961 deleted the four pool rows and their accounts together: no pool account is left without its pool.
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>("SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));

        Assert.Equal("cc30_slot_jackpot", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 67"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 67"));
    }

    /// <summary>
    /// Hắc Thoại Ngộ Không comes in the same way (V1001, ticket 36): closed, served by sessions, with ELEVEN pools — one GRAND a
    /// bet level, because its client reads a key a level (docs/cong/go88/HOP-DONG-NGO-KHONG.md §7). Each seed is 20,000 coins of
    /// its own level, which is the number the client's own trial starts from, and the feed is 1 % of the spin.
    /// </summary>
    [Fact]
    public async Task Ngo_khong_comes_in_closed_served_by_sessions_with_one_jackpot_of_each_of_its_eleven_bet_levels()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const short gid = NgoKhongGame.Gid;

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {gid})"));

        // The pools are the rules' (NgoKhongGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            NgoKhongGame.Ladder.All.SelectMany(bet =>
                NgoKhongGame.Pools.Tiers.Select(tier =>
                    $"{bet.BetLevel}:{(short)tier}:{NgoKhongGame.Pools.Seed(tier, bet)}:{NgoKhongGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {gid}"));
        Assert.Equal(11L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {gid}"));

        // The eleven the client's trial starts from (Config9831.js DEFAULT_TRIAL_JACKPOT, and the recording's trialJpl).
        Assert.Equal(
            "400000,800000,1200000,2000000,4000000,8000000,12000000,20000000,40000000,200000000,400000000",
            await db.ScalarAsync<string>($"SELECT string_agg(seed::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = {gid}"));
        Assert.Equal(11L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {gid} AND contribution_bp = 100"));
    }

    /// <summary>
    /// Ăn Khế Trả Vàng (V1025): twenty pools, four tiers at each of its five bet levels - the opposite of the Witcher, because this
    /// version's client reads a jackpot key per bet (AKTV_JP_&lt;totalBet / 250&gt;_&lt;TIER&gt;). Seeded so many coins of each level's own
    /// coin, which is what holds its return at 95 % whatever a spin stakes.
    /// </summary>
    [Fact]
    public async Task An_khe_tra_vang_comes_in_closed_with_a_pool_of_every_tier_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const short gid = AnKheTraVangGame.Gid;

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {gid})"));

        // The pools are the rules' (AnKheTraVangGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            AnKheTraVangGame.Ladder.All.SelectMany(bet => AnKheTraVangGame.Pools.Tiers.Select(tier =>
                $"{bet.BetLevel}:{(short)tier}:{AnKheTraVangGame.Pools.Seed(tier, bet)}:{AnKheTraVangGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {gid}"));
        Assert.Equal(20L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {gid}"));

        // The two ends of the ladder, spelled out: Mini of bet 250 is 200 coins of 10, Grand of bet 100,000 is 100,000 coins of
        // 4,000 - the 400,000,000 the vendor's own server paid in the recorded session.
        Assert.Equal(2_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {gid} AND bet_level = 1 AND tier = 1"));
        Assert.Equal(400_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {gid} AND bet_level = 5 AND tier = 4"));

        // No pool of it has been played for yet, so no ledger account of one exists (the first paid spin makes it).
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                $"SELECT count(*) FROM ledger.account AS a JOIN game.cc30_slot_pool AS p ON p.id = a.owner_id WHERE a.kind = 67 AND p.game_id = {gid}"));
    }

    /// <summary>
    /// Kho Báu Tứ Linh (V1045): thirty-two pools, four tiers at each of its EIGHT bet levels, because its client keys the panel by
    /// the bet level and not by the extra one (T322/Jackpot.js, which T557/Jackpot9991.js does not override) — exactly the
    /// thirty-two keys of its Config9991.js DEFAULT_TRIAL_JACKPOT.
    /// </summary>
    [Fact]
    public async Task Tu_linh_comes_in_closed_with_a_pool_of_every_tier_at_every_one_of_its_eight_bet_levels()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const short gid = TuLinhGame.Gid;

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {gid})"));

        // The pools are the rules' (TuLinhGame.Pools): the table and the code cannot drift apart.
        var expected = string.Join(
            ',',
            TuLinhGame.Ladder.All
                .Where(bet => bet.ExtraLevel == 1)
                .SelectMany(bet => TuLinhGame.Pools.Tiers.Select(tier =>
                    $"{bet.BetLevel}:{(short)tier}:{TuLinhGame.Pools.Seed(tier, bet)}:{TuLinhGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {gid}"));
        Assert.Equal(32L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {gid}"));

        // The one seed the recorded server showed: Mini of bet level 5 is 200 coins of 2,500, and the bowl it paid was 503,300 —
        // that seed with 3,300 contributed on top (docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md §7).
        Assert.Equal(500_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {gid} AND bet_level = 5 AND tier = 1"));
        Assert.Equal(12_500_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {gid} AND bet_level = 8 AND tier = 4"));

        // The four tiers are fed 15, 20, 25 and 40 basis points, one per cent of a paid spin in all.
        Assert.Equal(
            100L,
            await db.ScalarAsync<long>($"SELECT sum(contribution_bp) FROM game.cc30_slot_pool WHERE game_id = {gid} AND bet_level = 1"));
    }

    [Fact]
    public async Task A_session_opens_with_its_paid_spin_only_while_its_game_is_open_and_one_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);

        Assert.Equal("trg_cc30_slot_session_opened", (await Refused(db, Session(player, version: 1, open: true))).ConstraintName);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));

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
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));
        var id = await IdAsync(db, Session(player, version: 1, open: true));

        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 3 WHERE id = {id}")).ConstraintName);
        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET state = '{{\"a\":1}}' WHERE id = {id}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, won = 500, next_command = 3 WHERE id = {id}");
        Assert.Equal("trg_cc30_slot_session_guard", (await Refused(db, $"UPDATE game.cc30_slot_session SET version = 3, won = 499 WHERE id = {id}")).ConstraintName);

        // What it was opened with: the runtime role may not even name it - pool_level, which says the pools the session plays for, with it.
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_session SET total_bet = 1 WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_session SET pool_level = 2 WHERE id = {id}")).SqlState);

        // And whoever CAN name it is refused all the same: pool_level joined the opening tuple in V961.
        Assert.Equal(
            "trg_cc30_slot_session_guard",
            (await AdminRefused(db, $"UPDATE game.cc30_slot_session SET version = 3, pool_level = 2 WHERE id = {id}")).ConstraintName);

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
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));
        var id = await IdAsync(db, Session(player, version: 1, open: true));

        Assert.Equal("trg_cc30_slot_step_assert", (await Refused(db, Step(id, player.Id, version: 2, command: 3, "c-2"))).ConstraintName);
        Assert.Equal("trg_cc30_slot_step_assert", (await Refused(db, Step(id, other.Id, version: 1, command: 1, "c-1"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_command", (await Refused(db, Step(id, player.Id, version: 1, command: 3, "c-1"))).ConstraintName);
        await ExecuteAsync(db, Step(id, player.Id, version: 1, command: 1, "c-1", money: "contribution, won, top_up) VALUES", values: "1000, 108000, 2"));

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
        await ExecuteAsync(db, Step(id, player.Id, version: 2, command: 3, "c-2", money: "won, jackpot_tier, jackpot_won, boost, top_up) VALUES", values: "300, 4, 50000000, 0, 50000000"));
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
        await using (var first = db.Admin.CreateCommand(
            $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({Gid}, {player.Id}, {WitcherOrders.Jackpot}, 4, 'the tests')"))
        {
            Assert.Equal(1, await first.ExecuteNonQueryAsync(Ct));
        }

        await using var second = db.Admin.CreateCommand(
            $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES ({Gid}, {player.Id}, {WitcherOrders.Nothing}, 'the tests')");
        var waiting = await Assert.ThrowsAsync<PostgresException>(async () => await second.ExecuteNonQueryAsync(Ct));
        Assert.Equal("uq_cc30_slot_force_waiting", waiting.ConstraintName);

        Assert.Equal("ck_cc30_slot_force_applied", (await Refused(db, $"UPDATE game.cc30_slot_force SET status = 2 WHERE player_id = {player.Id}")).ConstraintName);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_force SET status = 2, applied_session_id = 1, applied_at = now() WHERE player_id = {player.Id} AND status = 1");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.cc30_slot_force SET kind = 1 WHERE player_id = {player.Id}")).SqlState);
        Assert.Equal(1, await second.ExecuteNonQueryAsync(Ct));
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
        var mine = $"game_id = {Gid} AND player_id = {player.Id}";
        await AdminAsync(db, $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES ({Gid}, {player.Id}, {WitcherOrders.FreeGame}, 'the tests')");

        // While it waits a later order takes its place (V282): its content changes, nothing else of it.
        await AdminAsync(db, $"UPDATE game.cc30_slot_force SET kind = {WitcherOrders.Jackpot}, tier = 4, created_by = 'later', created_at = clock_timestamp() WHERE {mine} AND status = 1");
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
        await AdminAsync(db, $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, created_by) VALUES ({Gid}, {player.Id}, {WitcherOrders.Nothing}, 'the tests')");
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 3, kind = {WitcherOrders.FreeGame} WHERE {mine} AND status = 1")).ConstraintName);
        await AdminAsync(db, $"UPDATE game.cc30_slot_force SET status = 3 WHERE {mine} AND status = 1");
        Assert.Equal("trg_cc30_slot_force_moves_once", (await AdminRefused(db, $"UPDATE game.cc30_slot_force SET status = 1 WHERE {mine} AND status = 3")).ConstraintName);
        Assert.Equal("1:2:4|3:3:", await db.ScalarAsync<string>($"SELECT string_agg(kind || ':' || status || ':' || coalesce(tier::text, ''), '|' ORDER BY id) FROM game.cc30_slot_force WHERE {mine}"));
    }

    /// <summary>
    /// V1080 (L2): the family's thirteenth bet level — the client keys it "d" (BetLadder.KeyOf), the database keeps it as 13. A pool,
    /// a session and a carry of level 13 are written; of level 14, none. V1000 held the line at 11 until Sư Tử Hộ Vệ (634) brought
    /// thirteen. The Witcher itself has five levels and carries nothing.
    /// </summary>
    [Fact]
    public async Task A_pool_a_session_and_a_carry_are_of_bet_level_1_to_13()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));

        var pool = $"INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp) VALUES ({Gid}, {{0}}, 1, 1000, 0)";
        await AdminAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, pool, 13));
        Assert.Equal("ck_cc30_slot_pool_bet_level", (await AdminRefused(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, pool, 14))).ConstraintName);

        await IdAsync(db, Session(player, version: 1, open: false, betLevel: 13));
        Assert.Equal("ck_cc30_slot_session_levels", (await Refused(db, Session(player, version: 1, open: false, betLevel: 14))).ConstraintName);
        Assert.Equal("ck_cc30_slot_session_levels", (await Refused(db, Session(player, version: 1, open: false, extraLevel: -1))).ConstraintName);
        await IdAsync(db, Session(player, version: 1, open: false, betLevel: 13, poolLevel: 13));
        Assert.Equal("ck_cc30_slot_session_pool_level", (await Refused(db, Session(player, version: 1, open: false, poolLevel: 14))).ConstraintName);
        Assert.Equal("ck_cc30_slot_session_pool_level", (await Refused(db, Session(player, version: 1, open: false, poolLevel: 0))).ConstraintName);

        await ExecuteAsync(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, {Gid}, 13, '{{}}')");
        Assert.Equal(
            "ck_cc30_slot_carry_bet_level",
            (await Refused(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, {Gid}, 14, '{{}}')")).ConstraintName);
        Assert.Equal(
            "ck_cc30_slot_carry_state",
            (await Refused(db, $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, {Gid}, 9, '[]')")).ConstraintName);
    }

    /// <summary>
    /// V391 (L1): the respin, command 5 (PlayCommand.Respin) — a session waits for it and a step is one, a later step's money and no
    /// more: it pays and pops, never feeds a pool. Command 6, a gamble round, is never a later step (V1055, Cc30SlotGambleStepTests).
    /// </summary>
    [Fact]
    public async Task A_session_waits_for_a_respin_and_a_later_step_is_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));

        Assert.Equal("ck_cc30_slot_session_next", (await Refused(db, Session(player, version: 1, open: true, next: "6"))).ConstraintName);
        var id = await IdAsync(db, Session(player, version: 1, open: true, next: "5"));
        await ExecuteAsync(db, Step(id, player.Id, version: 1, command: 1, "c-1", money: "contribution, won, top_up) VALUES", values: "1000, 0, 0"));
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, next_command = 5 WHERE id = {id}");

        Assert.Equal("ck_cc30_slot_step_command", (await Refused(db, Step(id, player.Id, version: 2, command: 6, "c-2"))).ConstraintName);
        Assert.Equal("ck_cc30_slot_step_paid_spin", (await Refused(db, Step(id, player.Id, version: 2, command: 5, "c-2", money: "contribution) VALUES", values: "1"))).ConstraintName);
        await ExecuteAsync(db, Step(id, player.Id, version: 2, command: 5, "c-2", money: "won, jackpot_tier, jackpot_won, boost, top_up) VALUES", values: "300, 4, 50000000, 0, 50000000"));
        Assert.Equal("1,5", await db.ScalarAsync<string>($"SELECT string_agg(command::text, ',' ORDER BY version) FROM game.cc30_slot_step WHERE session_id = {id}"));
    }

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

    /// <summary>
    /// The Witcher's bet "50": bet level 5, extra level 0, a coin of 5,000, 100,000 a spin - playing for the one pool of level 1
    /// (<see cref="WitcherGame.PoolLevel"/>), which is what <c>pool_level</c> says.
    /// </summary>
    private static string Session(
        TestPlayer player, int version, bool open, string? next = null, string state = "'{}'", int betLevel = 5, int extraLevel = 0, int poolLevel = WitcherGame.PoolLevel) =>
        $"""
        INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, pool_level, extra_level, coin, total_bet,
                                            version, status, next_command, state, won, outcome_from, business_day, finished_at)
        VALUES (nextval('game.cc30_slot_session_id_seq'), gen_random_uuid(), {Gid}, {player.Id}, {player.LoginId}, {betLevel}, {poolLevel}, {extraLevel}, 5000, 100000,
                {version}, {(open ? 1 : 2)}, {next ?? (open ? "3" : "NULL")}, {state}, 0, 1, DATE '2026-12-28', {(open ? "NULL" : "now()")})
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
