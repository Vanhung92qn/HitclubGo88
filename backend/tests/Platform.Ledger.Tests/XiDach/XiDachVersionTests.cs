using Games.XiDach;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// What a version of Xì Dách keeps apart from the family's others (docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.6, §8.7, step X1), on real
/// PostgreSQL through the runtime role: the "chống non" setting a row per player AND version (V720) — kept across the migration on a database
/// that already holds settings, as production's do — and its deploy's window; a setting sent again and first settings sent at once; and the
/// seats: one live seat a player in the whole family, but a store reads, keeps alive and ends only its version's. The other version is 422:
/// no store serves it, and its rows here are written by the owner, as the database keeps them.
/// </summary>
public sealed class XiDachVersionTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V720 on main when it was written: V609, Xóc Đĩa SevenGates validated.</summary>
    private const string BeforeV720 = "20261215111000_XocDiaSevenGatesValidate";

    /// <summary>V720 itself: the end of the tests of what it does, so that V721 (which drops its window's key) does not change what they read.</summary>
    private const string V720 = "20261220100000_XiDachSettingPerVersion";

    /// <summary>Xì Hoàng Gia's id: the version V720's DEFAULT names, and the other version here — no store serves it.</summary>
    private const short HoangGia = 422;

    /// <summary>Every setting row as text, in a fixed order — what V720 must keep, the version aside.</summary>
    private const string Settings =
        "SELECT coalesce(string_agg((player_id, auto_draw, auto_draw_score, updated_at)::text, E'\\n' ORDER BY player_id), '') FROM game.xidach_setting";

    /// <summary>Every row a sit may write, as text: the seats, the guests, the tables (their seq).</summary>
    private const string SeatRows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'seat ' || s::text AS line FROM game.xidach_seat AS s
            UNION ALL SELECT 'guest ' || g::text FROM game.xidach_guest AS g
            UNION ALL SELECT 'table ' || t::text FROM game.xidach_table AS t) AS all_rows
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------------------------
    // V720 on a database with settings
    // ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task V720_keeps_every_setting_written_before_it_as_422s()
    {
        // CLAUDE.md §4: a migration tried on the empty template proves nothing. Four players set "chống non" the way the hosts before V720
        // wrote it (no version: the row was the player's).
        (long Id, bool Enabled, int Score)[] set = [];
        string? before = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV720,
            async db =>
            {
                var players = new TaiXiuWorld(db);
                set =
                [
                    ((await players.PlayerAsync(100_000, Ct)).Id, true, 16),
                    ((await players.PlayerAsync(100_000, Ct)).Id, false, 17),
                    ((await players.PlayerAsync(100_000, Ct)).Id, true, 18),
                    ((await players.PlayerAsync(100_000, Ct)).Id, false, 16),
                ];
                foreach (var (id, enabled, score) in set)
                {
                    await ExecAsync(db.App, "INSERT INTO game.xidach_setting (player_id, auto_draw, auto_draw_score, updated_at) VALUES ($1, $2, $3, clock_timestamp())",
                        Bigint(id), Bool(enabled), Smallint((short)score));
                }

                Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_setting"));
                before = await db.ScalarAsync<string>(Settings);
            },
            async db =>
            {
                // The same rows, every column as it was, each 422's: nothing added, nothing lost.
                Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_setting"));
                Assert.Equal(before, await db.ScalarAsync<string>(Settings));
                Assert.Equal(4L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE game_id = {HoangGia}"));
                foreach (var (id, enabled, score) in set)
                {
                    Assert.Equal(1L, await db.ScalarAsync<long>(
                        $"SELECT count(*) FROM game.xidach_setting WHERE player_id = {id} AND game_id = {HoangGia} AND auto_draw = {enabled} AND auto_draw_score = {score}"));
                }

                // The keys and the CHECK V720 leaves: (player, version), the window's key on the player, 16..21.
                Assert.Equal(
                    "ck_xidach_setting_score CHECK (((auto_draw_score >= 16) AND (auto_draw_score <= 21)))\n" +
                    "uq_xidach_setting_player UNIQUE (player_id)\n" +
                    "xidach_setting_pkey PRIMARY KEY (player_id, game_id)",
                    await db.ScalarAsync<string>(
                        """
                        SELECT string_agg(conname || ' ' || pg_get_constraintdef(oid), E'\n' ORDER BY conname) FROM pg_constraint
                         WHERE conrelid = 'game.xidach_setting'::regclass AND contype IN ('p', 'u', 'c')
                        """));
            },
            V720);
    }

    [Fact]
    public async Task In_V720s_window_the_hosts_before_it_still_write_theirs_and_a_player_has_one_setting_for_every_version()
    {
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV720,
            _ => Task.CompletedTask,
            async db =>
            {
                var players = new TaiXiuWorld(db);
                var store = new XiDachRoundStore(db.App, db.Ledger, GameId);

                // A host of the code before V720, as the runtime role: its upsert names no version and arbitrates on the player alone. Its rows
                // are 422's (the DEFAULT), and the setting moves.
                const string Before =
                    """
                    INSERT INTO game.xidach_setting (player_id, auto_draw, auto_draw_score, updated_at) VALUES ($1, $2, $3, clock_timestamp())
                    ON CONFLICT (player_id) DO UPDATE SET auto_draw = EXCLUDED.auto_draw, auto_draw_score = EXCLUDED.auto_draw_score, updated_at = EXCLUDED.updated_at
                    """;
                var old = (await players.PlayerAsync(100_000, Ct)).Id;
                await ExecAsync(db.App, Before, Bigint(old), Bool(true), Smallint(17));
                await ExecAsync(db.App, Before, Bigint(old), Bool(true), Smallint(18));
                Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {old} AND game_id = {HoangGia} AND auto_draw_score = 18"));

                // 🔴 While the window's key stands a player has ONE row for every version: X1's upsert of another version where 422's row is
                // fails on it (23505) and writes nothing — so 2422 stays closed until V721. Here as the runtime role, the statement the store runs.
                const string X1 =
                    """
                    INSERT INTO game.xidach_setting (player_id, game_id, auto_draw, auto_draw_score, updated_at) VALUES ($1, $2, $3, $4, clock_timestamp())
                    ON CONFLICT (player_id, game_id)
                    DO UPDATE SET auto_draw = EXCLUDED.auto_draw, auto_draw_score = EXCLUDED.auto_draw_score, updated_at = EXCLUDED.updated_at
                    """;
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecAsync(db.App, X1, Bigint(old), Smallint(GameId), Bool(true), Smallint(20)));
                Assert.Equal((PostgresErrorCodes.UniqueViolation, "uq_xidach_setting_player"), (refused.SqlState, refused.ConstraintName));

                // Through the store of 2422, the same: it fails loudly, never as done, and 422's row stays as it was.
                var failed = await Assert.ThrowsAsync<PostgresException>(() => store.SetAutoDrawAsync(old, enabled: true, 20, Ct));
                Assert.Equal((PostgresErrorCodes.UniqueViolation, "uq_xidach_setting_player"), (failed.SqlState, failed.ConstraintName));
                Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {old} AND game_id = {HoangGia} AND auto_draw_score = 18"));
                Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {old}"));

                // The family's ceiling, 16..21, by the database: 21 holds, 22 and 15 do not.
                var high = (await players.PlayerAsync(100_000, Ct)).Id;
                await ExecAsync(db.Admin, X1, Bigint(high), Smallint(GameId), Bool(true), Smallint(21));
                foreach (var score in new short[] { 22, 15 })
                {
                    var outside = (await players.PlayerAsync(100_000, Ct)).Id;
                    var check = await Assert.ThrowsAsync<PostgresException>(() => ExecAsync(db.Admin, X1, Bigint(outside), Smallint(GameId), Bool(true), Smallint(score)));
                    Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_xidach_setting_score"), (check.SqlState, check.ConstraintName));
                }
            },
            V720);
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // The setting through the store
    // ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_versions_setting_is_never_read_here_and_its_round_draws_by_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);

        // A's only setting is the other version's: on, at 18. 2422 reads none: off at 16, as the client is told.
        await world.AsOwnerAsync($"INSERT INTO game.xidach_setting (player_id, game_id, auto_draw, auto_draw_score, updated_at) VALUES ({a.Id}, {HoangGia}, true, 18, clock_timestamp())", Ct);
        Assert.Equal((false, AutoDraw.LeastTarget), await world.Store.ReadAutoDrawAsync(a.Id, Ct));

        // The round's "chống non" reads 2422's settings alone: A's hand (2♥ 4♣, 6) is not drawn — read, it would draw from a deck with no card left.
        // About 15 s into the draw phase: past "chống non"'s 14 s.
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, a, "a", MainBet(5_000))).IsDone);
        var deck = new ScriptedDeck("2C", "9B", "4H", "6R");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);
        await world.ShiftAsync(round, TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(0, await world.Store.AutoDrawAsync(lease, round, deck, Ct));
        var hand = (await world.RoundAsync(round, Ct)).Hands.Single(h => h.Key.PlayerId == a.Id);
        Assert.Equal(["2C", "4H"], hand.Cards.Select(c => c.Code));
        Assert.False(hand.AutoDrawn);
    }

    [Fact]
    public async Task The_same_setting_sent_again_is_one_row_and_a_refused_one_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // The client sends again what it got no answer to: the same row, the same values.
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(player.Id, enabled: true, 17, Ct));
        var first = await db.ScalarAsync<string>(Settings);
        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(player.Id, enabled: true, 17, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {player.Id} AND game_id = {GameId} AND auto_draw AND auto_draw_score = 17"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_setting"));

        // Outside 2422's 16..21 is refused before anything is written.
        var kept = await db.ScalarAsync<string>(Settings);
        Assert.NotEqual(first, kept); // the second write moved updated_at: it did write
        foreach (var score in new[] { 22, 15 })
        {
            Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.Store.SetAutoDrawAsync(player.Id, enabled: false, score, Ct));
        }

        Assert.Equal(kept, await db.ScalarAsync<string>(Settings));
        Assert.Equal((true, 17), await world.Store.ReadAutoDrawAsync(player.Id, Ct));
    }

    [Fact]
    public async Task First_settings_sent_at_once_end_in_one_row_a_player_and_each_is_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        const int Players = 24;
        const int AtOnce = 6;
        var players = new List<long>();
        for (var i = 0; i < Players; i++)
        {
            players.Add((await world.Players.PlayerAsync(100_000, Ct)).Id);
        }

        // Each player's FIRST settings, several at once: every one is done — none fails on the window's key, which is not the upsert's
        // arbiter — and each player has one row, of one of the scores it sent.
        using var start = new SemaphoreSlim(0);
        var writes = players.SelectMany(player => Enumerable.Range(0, AtOnce).Select(async k =>
        {
            await start.WaitAsync(Ct);
            return await world.Store.SetAutoDrawAsync(player, enabled: k % 2 == 0, AutoDraw.LeastTarget + (k % 3), Ct);
        })).ToList();
        start.Release(writes.Count);
        Assert.All(await Task.WhenAll(writes), answer => Assert.Equal(XiDachAnswer.Done, answer));
        Assert.Equal(Players, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_setting"));
        Assert.Equal(Players, await db.ScalarAsync<long>($"SELECT count(DISTINCT player_id) FROM game.xidach_setting WHERE game_id = {GameId} AND auto_draw_score BETWEEN 16 AND 18"));
    }

    // ---------------------------------------------------------------------------------------------------------------------------------
    // Seats: one in the family, each version's own
    // ---------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_seat_at_another_versions_table_is_never_read_kept_or_ended_here_and_sitting_meets_it_as_elsewhere_writing_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var full = await world.PublicTableAsync(2, Ct);

        // The other version's table and the player's seat there, an hour unseen — as its own host holds them.
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var other = await db.ScalarAsync<long>(
            $"""
            INSERT INTO game.xidach_table (game_id, kind, owner_id, stake, entry, main_most, side_least, side_most, capacity)
            SELECT {HoangGia}, kind, owner_id, stake, entry, main_most, side_least, side_most, capacity FROM game.xidach_table WHERE id = {full}
            RETURNING id
            """);
        await world.AsOwnerAsync(
            $"INSERT INTO game.xidach_seat (table_id, player_id, joined_at, last_seen_at) VALUES ({other}, {player.Id}, clock_timestamp() - interval '1 hour', clock_timestamp() - interval '1 hour')",
            Ct);

        // 2422's table full of guests: a player's sit there makes room first — a guest leaves — so a sit that fails after it has written.
        var capacity = await db.ScalarAsync<int>($"SELECT capacity::integer FROM game.xidach_table WHERE id = {full}");
        for (var i = 0; i < capacity; i++)
        {
            var guest = await world.CrowdNameAsync("guest" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Ct);
            await world.AsOwnerAsync($"INSERT INTO game.xidach_guest (table_id, player_id, joined_at, wallet_shown) VALUES ({full}, {guest}, clock_timestamp(), 10000000)", Ct);
        }

        var before = await db.ScalarAsync<string>(SeatRows);

        // Not read, not kept alive, not ended: none of it is 2422's.
        Assert.Null(await world.Store.ReadSeatTableAsync(player.Id, Ct));
        await world.Store.TouchSeatsAsync([player.Id], Ct);
        Assert.Equal(0, await world.Store.EndStaleSeatsAsync(Ct));

        // Sitting at 2422's table meets the family's one seat: Elsewhere, no table named — and the guest who left for it is back, every row as it was.
        var (answer, elsewhere) = await world.Store.SitAsync(full, player.Id, 1_000_000, Ct);
        Assert.Equal((XiDachAnswer.Refused(XiDachRefusal.Elsewhere), (long?)null), (answer, elsewhere));
        Assert.Equal(before, await db.ScalarAsync<string>(SeatRows));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_seat WHERE player_id = {player.Id} AND left_at IS NULL AND table_id = {other}"));
        Assert.Equal((long)capacity, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_guest WHERE table_id = {full} AND left_at IS NULL"));
    }

    [Fact]
    public async Task Sits_of_one_player_at_two_tables_at_once_end_in_one_seat_and_none_fails()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var first = await world.PublicTableAsync(1, Ct);
        var second = await world.PublicTableAsync(2, Ct);
        for (var i = 0; i < 20; i++)
        {
            // At once, a player has no seat yet in either: whichever writes first sits; the other moves it (it reads the seat, no stake
            // holds it) or meets it as Elsewhere — never a unique violation out of the store.
            var player = await world.Players.PlayerAsync(1_000_000, Ct);
            using var start = new SemaphoreSlim(0);
            var sits = new[] { first, second }.Select(async table =>
            {
                await start.WaitAsync(Ct);
                return (await world.Store.SitAsync(table, player.Id, 1_000_000, Ct)).Answer;
            }).ToList();
            start.Release(sits.Count);
            var answers = await Task.WhenAll(sits);
            Assert.All(answers, answer => Assert.True(answer.IsDone || answer.Refusal == XiDachRefusal.Elsewhere, $"sit: {answer}"));
            Assert.Contains(answers, answer => answer.IsDone);
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_seat WHERE player_id = {player.Id} AND left_at IS NULL"));

            // It leaves, so that the tables never fill up.
            Assert.Equal(XiDachAnswer.Done, await world.Store.LeaveAsync((await world.Store.ReadSeatTableAsync(player.Id, Ct))!.Value, player.Id, Ct));
        }
    }

    private static async Task ExecAsync(NpgsqlDataSource dataSource, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bool(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };
}
