using Games.BanCa;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// V601 and V602 (step B3b) on a database with rows (CLAUDE.md §4: a CHECK validated over an empty template proves nothing): at V600,
/// awards of every kind and kills of every way a fish dies, of both versions. After them every row is as it was, each kill none lucky
/// (1), the two CHECKs added NOT VALID are validated, and both indexes built CONCURRENTLY are valid; no boss row exists. A V602 that
/// stopped half way — its unique index left INVALID by a duplicate piece — is run again whole once the duplicate is gone.
/// </summary>
public sealed class BanCaMiniBossMigrationTests(PostgresFixture fixture)
{
    private const string V600 = "20261215080000_BanCaHaiThanLevels";

    private const string V601 = "20261215092000_BanCaMiniBoss";

    private const string V602 = "20261215093000_BanCaMiniBossValidate";

    private const short HaiThan = BanCaVersions.HaiThanGameId;

    private const int Five = 3;

    private const int Ten = 8;

    private const string UniqueViolation = "23505";

    /// <summary>Every table whose rows V601 and V602 must leave, each row as JSON without the new column, in a fixed order.</summary>
    private static readonly (string Table, string Order)[] Tables =
    [
        ("banca_desk", "t.id"),
        ("banca_session", "t.id"),
        ("banca_bullet", "t.session_id, t.bullet_id"),
        ("banca_award", "t.session_id, t.bullet_id"),
        ("banca_kill", "t.desk_id, t.fish_id"),
        ("banca_laser", "t.id"),
        ("banca_frog", "t.desk_id"),
        ("banca_pop", "t.id"),
        ("banca_cannon", "t.session_id"),
        ("banca_cannon_shot", "t.session_id, t.bullet_id"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rows_of_every_kind_stay_each_kill_is_none_lucky_and_the_checks_and_indexes_are_valid()
    {
        var before = new Dictionary<string, string>();
        await fixture.MigrateThroughWithStoresAsync(
            V600,
            async db =>
            {
                Assert.Equal(0L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'banca_kill' AND column_name = 'lucky'"));
                await SeedAsync(db);
                foreach (var (table, order) in Tables)
                {
                    before[table] = await RowsAsync(db, table, order);
                }

                Assert.Equal("0,1,2,3,4", await db.ScalarAsync<string>("SELECT string_agg(DISTINCT via::text, ',' ORDER BY via::text) FROM game.banca_kill"));
                Assert.Equal("1:1,1:2,1:3,1:4,1:5,1:6,2:1,3:1", await db.ScalarAsync<string>(
                    "SELECT string_agg(DISTINCT kind || ':' || ordinal, ',' ORDER BY kind || ':' || ordinal) FROM game.banca_award"));
                Assert.Equal(1L, await db.ScalarAsync<long>(
                    $"SELECT count(*) FROM game.banca_kill AS k JOIN game.banca_desk AS d ON d.id = k.desk_id WHERE d.game_id = {HaiThan}"));
            },
            async db =>
            {
                foreach (var (table, order) in Tables)
                {
                    Assert.True(before[table].Length > 2, $"{table}: no rows seeded before V601");
                    Assert.Equal(before[table], await RowsAsync(db, table, order));
                }

                Assert.Equal("1:6", await db.ScalarAsync<string>("SELECT string_agg(lucky || ':' || n, ',') FROM (SELECT lucky, count(*) AS n FROM game.banca_kill GROUP BY lucky) AS t"));
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_miniboss"));
                Assert.Equal("ck_banca_award_kind:true,ck_banca_kill_lucky:true", await ValidatedAsync(db));
                Assert.Equal("ix_banca_kill_lucky:true:false,uq_banca_award_piece:true:true", await IndexesAsync(db));

                // The validated CHECKs and the unique index hold what is written from now on.
                var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(
                    "UPDATE game.banca_kill SET lucky = 5 WHERE via = 1"));
                Assert.Equal(("23514", "ck_banca_kill_lucky"), (refused.SqlState, refused.ConstraintName));
            },
            end: V602);
    }

    /// <summary>
    /// The lead's condition of V602: a CREATE INDEX CONCURRENTLY that failed leaves its index INVALID, and IF NOT EXISTS would keep it
    /// so. V602 drops it first, and run again builds it valid.
    /// </summary>
    [Fact]
    public async Task An_invalid_piece_index_left_by_a_failed_build_is_built_again_valid()
    {
        await fixture.MigrateThroughWithStoresAsync(
            V601,
            async db =>
            {
                var world = await BanCaWorld.CreateAsync(db, Ct);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
                var desk = await world.Store.OpenDeskAsync(HaiThan, RoomKind.Normal, seed: 1_999, preRoll: TimeSpan.FromSeconds(30), Ct);
                var (_, hunter) = await world.OpenAsync(1_000_000, desk.Id, 0, Ct);
                await world.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);

                // The same shield of the same boss twice: no host writes it (the stage moves once), the runtime role's own insert may.
                for (var bullet = 1; bullet <= 2; bullet++)
                {
                    await world.ExecuteAsAppAsync(
                        $"INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, multiplier, won) VALUES ({hunter.SessionId}, {bullet}, {desk.Id}, 2, 500, 4, 5, 100, 120, 12000)");
                }

                var failed = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(
                    "CREATE UNIQUE INDEX CONCURRENTLY uq_banca_award_piece ON game.banca_award (desk_id, boss_fish_id, ordinal) WHERE kind = 4 AND ordinal > 1"));
                Assert.Equal(UniqueViolation, failed.SqlState);
                Assert.Equal("uq_banca_award_piece:false:true", await IndexesAsync(db));

                await db.ScalarAsync<object>($"DELETE FROM game.banca_award WHERE session_id = {hunter.SessionId} AND bullet_id = 2");
            },
            async db =>
            {
                Assert.Equal("ix_banca_kill_lucky:true:false,uq_banca_award_piece:true:true", await IndexesAsync(db));
                Assert.Equal("ck_banca_award_kind:true,ck_banca_kill_lucky:true", await ValidatedAsync(db));
                Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_award WHERE kind = 4"));
            },
            end: V602);
    }

    /// <summary>
    /// What B3a's hosts write, before V601: Thiềm Thừ's dragon balls and pop; its frog's roar, coin and critical pop, and the gun's
    /// free bullets, one catching (via 4); a bullet's catch with a fish taken along (via 0, 1), a roar's fish (via 3), a laser's (via 2);
    /// Hải Thần's bullet catch. A kill the store writes now names its luck, which V600 has not, so every kill but the gun's is the
    /// runtime role's own insert, as V600's host wrote it.
    /// </summary>
    private static async Task SeedAsync(TestDatabase db)
    {
        var world = await BanCaWorld.CreateAsync(db, Ct);
        await BanCaHaiThanTests.DragonPopAsync(world, BanCaVersions.ThiemThuGameId);

        // The frog: its roar and a coin, then a critical shot; its gun's free bullets, one catching at ×5.
        var pond = await world.DeskAsync(RoomKind.Frog, Ct);
        var (_, tamer) = await world.OpenAsync(1_000_000, pond.Id, 0, Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 1, shots: [new(1, 1_000), new(2, 1_000), new(3, 1_000)]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 2, hits: [
            new BanCaHit(1, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.FrogStage, 1, null, null, 60) { FromStage = 0 } },
            new BanCaHit(2, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, 5) }]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 3, hits: [
            new BanCaHit(3, BanCaGame.FrogFishId(1), FishKinds.GoldenFrog, 0) { Pop = new BanCaPopAsk(4, BanCaPopCause.FrogCritical, 1) }]), Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 4) with { CannonShots = [11, 12] }, Ct);
        await world.WriteAsync(BanCaWorld.Batch(tamer, pond, 5, hits: [
            new BanCaHit(11, 201, Ten, 10) { Cannon = true, Boost = 5 }, new BanCaHit(12, 202, Ten, 0) { Cannon = true }]), Ct);

        // The roar's fish (via 3), under its roar's bullet and batch.
        await world.ExecuteAsAppAsync(
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, via) VALUES ({pond.Id}, 101, {tamer.SessionId}, 1, 2, {Five}, 1000, 5, 5000, 3)");

        // A bullet's catch (via 0) taking a fish along (via 1), and a laser's (via 2), at a room-1 desk of 400.
        var desk = await world.DeskAsync(Ct);
        var (player, hunter) = await world.OpenAsync(1_000_000, desk.Id, 0, Ct);
        await world.WriteAsync(BanCaWorld.Batch(hunter, desk, 1, shots: [new(1, 100)]), Ct);
        await world.ExecuteAsAppAsync(
            $"""
            INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, via) VALUES ({desk.Id}, 11, {hunter.SessionId}, 1, 2, {Ten}, 100, 10, 1000, 0);
            INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, via) VALUES ({desk.Id}, 12, {hunter.SessionId}, 1, 2, {Five}, 100, 5, 500, 11, 1);
            INSERT INTO game.banca_laser (id, player_id, granted_session_id, granted_seq, squid_fish_id, bet, budget, expires_at) VALUES (9001, {player.Id}, {hunter.SessionId}, 2, 300, 100, {SpecialFish.LaserBudget}, clock_timestamp() + interval '1 day');
            INSERT INTO game.banca_kill (desk_id, fish_id, session_id, seq, fish_kind, bet, multiplier, won, laser_id, via) VALUES ({desk.Id}, 13, {hunter.SessionId}, 3, {Ten}, 100, 10, 1000, 9001, 2);
            """);

        // Hải Thần's bullet catch.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
        var sea = await world.Store.OpenDeskAsync(HaiThan, RoomKind.Normal, seed: 1_999, preRoll: TimeSpan.FromSeconds(30), Ct);
        var (_, diver) = await world.OpenAsync(1_000_000, sea.Id, 0, Ct);
        await world.WriteAsync(BanCaWorld.Batch(diver, sea, 1, shots: [new(1, 100)]), Ct);
        await world.ExecuteAsAppAsync(
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, via) VALUES ({sea.Id}, 21, {diver.SessionId}, 1, 2, {Ten}, 100, 10, 1000, 0)");
    }

    private static Task<string> RowsAsync(TestDatabase db, string table, string order) => db.ScalarAsync<string>(
        $"SELECT coalesce(string_agg((to_jsonb(t) - 'lucky')::text, ';' ORDER BY {order}), '') FROM game.{table} AS t");

    /// <summary>The two CHECKs V601 adds NOT VALID, and whether each is validated.</summary>
    private static Task<string> ValidatedAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT string_agg(conname || ':' || convalidated, ',' ORDER BY conname) FROM pg_constraint
         WHERE conname IN ('ck_banca_award_kind', 'ck_banca_kill_lucky') AND connamespace = 'game'::regnamespace
        """);

    /// <summary>V602's indexes: valid, and unique.</summary>
    private static Task<string> IndexesAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT string_agg(c.relname || ':' || i.indisvalid || ':' || i.indisunique, ',' ORDER BY c.relname)
          FROM pg_index AS i JOIN pg_class AS c ON c.oid = i.indexrelid
         WHERE c.relname IN ('uq_banca_award_piece', 'ix_banca_kill_lucky') AND c.relnamespace = 'game'::regnamespace
        """);
}
