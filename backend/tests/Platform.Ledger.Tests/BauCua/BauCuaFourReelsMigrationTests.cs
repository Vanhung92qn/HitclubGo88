using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// V640 and V641 (Bầu Cua FourReels, 2012: docs/cong/go88/HOP-DONG-BAU-CUA.md §19 H2) on a database that already holds Bầu Cua rows,
/// as production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4).
/// V640 adds reel3 and reel4 to game.baucua_round with two CHECKs NOT VALID, and makes them part of the result the round's trigger
/// keeps; V641 validates the CHECKs in a transaction of its own. Rounds of Lộc Thú (16, with its two reels) and of the classic game
/// (12), in every status, with their positions, gate totals and bets, are written before them and are all there, unchanged, after;
/// the CHECKs are valid; the runtime role opens a 2012 round with four cells, never four alike nor fewer than four, lays a pop's four
/// alike at the close, and cannot change a cell once the round is closed. And V641 truly reads the rows: one it would refuse, slipped
/// in under V640's NOT VALID check, stops it.
/// </summary>
public sealed class BauCuaFourReelsMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V640 on main when it was written (V609, Xóc Đĩa SevenGates' validation).</summary>
    private const string BeforeV640 = "20261215111000_XocDiaSevenGatesValidate";

    /// <summary>V640 itself: the CHECKs added NOT VALID, V641 still to come.</summary>
    private const string V640 = "20261220030000_BauCuaFourReels";

    /// <summary>V641: the end the rows test was written for (V710 adds Bầu Cua Bonus's columns to the round table, tested by its own).</summary>
    private const string V641 = "20261220031000_BauCuaFourReelsValidate";

    private const string CheckViolation = "23514";

    /// <summary>The two CHECKs, as "name=valid" joined by ',' in the names' order.</summary>
    private const string Validated =
        """
        SELECT string_agg(conname || '=' || convalidated, ',' ORDER BY conname)
          FROM pg_constraint
         WHERE conrelid = 'game.baucua_round'::regclass AND conname IN ('ck_baucua_round_four_reels', 'ck_baucua_round_more_reels')
        """;

    /// <summary>
    /// Every row of the family's round tables, one text per row, in a fixed order: what V640 must leave as it was. A round is read
    /// without reel3 and reel4, which V640 adds (NULL for every one of them, checked apart).
    /// </summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT 'round ' || (to_jsonb(r) - 'reel3' - 'reel4')::text AS line FROM game.baucua_round AS r
            UNION ALL SELECT 'player ' || p::text FROM game.baucua_round_player AS p
            UNION ALL SELECT 'gate ' || g::text FROM game.baucua_round_gate AS g
            UNION ALL SELECT 'bet ' || b::text FROM game.baucua_bet AS b) AS all_rows
        """;

    /// <summary>
    /// A round of {game} numbered {gn}, opened an hour ago with its dice and Lộc Thú's {reels} (NULL, NULL for 12), and one player's
    /// bet on the rooster, its gate total and its position — written while it is open, as the stores write them.
    /// </summary>
    private const string OpenRound =
        """
        INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       die1, die2, die3, reel1, reel2)
        SELECT {game}, {gn}, 1000, t, t + interval '1 second', t + interval '31 seconds', t + interval '34 seconds',
               t + interval '36 seconds', t + interval '40 seconds', 2, 3, 4, {reels}
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.baucua_round_player (round_id, player_id, stake)
        SELECT id, 1, 3000 FROM game.baucua_round WHERE game_id = {game} AND gn = {gn};
        INSERT INTO game.baucua_round_gate (round_id, gate, stake)
        SELECT id, 2, 3000 FROM game.baucua_round WHERE game_id = {game} AND gn = {gn};
        INSERT INTO game.baucua_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
        SELECT gen_random_uuid(), id, 1, 1, 0, 2, 3000 FROM game.baucua_round WHERE game_id = {game} AND gn = {gn}
        """;

    /// <summary>The round {game} {gn}, open, moved along the transitions its trigger admits to {status}.</summary>
    private const string MoveRound =
        """
        UPDATE game.baucua_round SET status = CASE WHEN {status} IN (2, 3) THEN 2 ELSE 5 END, closed_at = closes_at
         WHERE game_id = {game} AND gn = {gn} AND {status} <> 1;
        UPDATE game.baucua_round SET status = 3, settled_at = settles_at WHERE game_id = {game} AND gn = {gn} AND {status} = 3;
        UPDATE game.baucua_round_player SET returned = 0
         WHERE round_id = (SELECT id FROM game.baucua_round WHERE game_id = {game} AND gn = {gn}) AND {status} = 3;
        UPDATE game.baucua_round SET status = 4, voided_at = closes_at + interval '1 second'
         WHERE game_id = {game} AND gn = {gn} AND {status} = 4
        """;

    /// <summary>An open 2012 round numbered {gn}, with the cells {reels} (reel1…reel4), as the runtime role opens it.</summary>
    private const string OpenFourReels =
        """
        INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       die1, die2, die3, reel1, reel2, reel3, reel4)
        SELECT 2012, {gn}, 1000, t, t + interval '1 second', t + interval '31 seconds', t + interval '34 seconds',
               t + interval '36 seconds', t + interval '40 seconds', 0, 1, 5, {reels}
          FROM (SELECT now() - interval '1 minute' AS t) AS fixed
        """;

    /// <summary>The two cells V640 adds, which its trigger keeps once the round is closed.</summary>
    private static readonly string[] LaterCells = ["reel3", "reel4"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The live rounds of 12 and of 16 (one each: uq_baucua_round_live) — between them, every live status.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(5, 5)]
    public async Task The_rows_written_before_it_stay_and_2012s_rounds_have_four_cells_never_four_alike_while_open(
        int classicLive, int locThuLive)
    {
        string? before = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV640,
            async db =>
            {
                await ExecuteAsync(
                    db.Admin,
                    """
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'bcplayer01', 'bcplayershow01', repeat('h', 20), 'bcxyzab2', '1')
                    """);

                // Each game's rounds settled and voided, then its live one: Lộc Thú's with its two reels, the classic's with none.
                foreach (var (game, gn, status) in new[] { (12, 1, 3), (12, 2, 4), (12, 3, classicLive), (16, 1, 3), (16, 2, 4), (16, 3, locThuLive) })
                {
                    await ExecuteAsync(db.Admin, Fill(OpenRound, game, gn, status, game == 16 ? $"{gn}, {gn + 2}" : "NULL, NULL"));
                    await ExecuteAsync(db.Admin, Fill(MoveRound, game, gn, status, reels: ""));
                }

                // It sees what it should: six rounds with a bet each, their statuses, Lộc Thú's reels, and no row of 2012 anywhere.
                Assert.Equal(
                    $"6,6,{string.Join(' ', new[] { 3, 3, 4, 4, classicLive, locThuLive }.Order())},3,0,0,0",
                    await db.ScalarAsync<string>(
                        """
                        SELECT (SELECT count(*) FROM game.baucua_round) || ','
                               || (SELECT count(*) FROM game.baucua_bet) || ','
                               || (SELECT string_agg(status::text, ' ' ORDER BY status) FROM game.baucua_round) || ','
                               || (SELECT count(*) FROM game.baucua_round WHERE game_id = 16 AND reel1 IS NOT NULL) || ','
                               || (SELECT count(*) FROM game.lease WHERE game_id = 2012) || ','
                               || (SELECT count(*) FROM game.game_switch WHERE game_id = 2012) || ','
                               || (SELECT count(*) FROM game.jackpot_pool WHERE game_id = 2012)
                        """));
                before = await db.ScalarAsync<string>(Rows);
            },
            async db =>
            {
                Assert.Equal(before, await db.ScalarAsync<string>(Rows));
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_round WHERE reel3 IS NOT NULL OR reel4 IS NOT NULL"));
                Assert.Equal("ck_baucua_round_four_reels=true,ck_baucua_round_more_reels=true", await db.ScalarAsync<string>(Validated));

                // A 2012 round is opened with four cells, never four alike nor fewer: each CHECK refuses by name, each row a good one
                // but for its cells. No 2012 round is live yet, so none of them meets uq_baucua_round_live first.
                foreach (var (reels, check) in new[]
                {
                    ("3, 3, 3, 3", "ck_baucua_round_four_reels"),
                    ("NULL, NULL, NULL, NULL", "ck_baucua_round_four_reels"),
                    ("1, 2, NULL, NULL", "ck_baucua_round_four_reels"),
                    ("NULL, NULL, 3, 4", "ck_baucua_round_more_reels"),
                    ("1, 2, 6, 4", "ck_baucua_round_more_reels"),
                })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, FillFour(1, reels)));
                    Assert.Equal((CheckViolation, check), (refused.SqlState, refused.ConstraintName));
                }

                // Three alike, the fourth apart: the runtime role opens it.
                await ExecuteAsync(db.App, FillFour(1, "1, 1, 1, 2"));

                // At the close (1 -> 2) a pop lays four alike: admitted, the round no longer takes bets.
                await ExecuteAsync(
                    db.App,
                    "UPDATE game.baucua_round SET status = 2, closed_at = closes_at, reel4 = 1 WHERE game_id = 2012 AND gn = 1");
                Assert.Equal(
                    "[1, 1, 1, 1]",
                    await db.ScalarAsync<string>("SELECT (game.baucua_admin_table(2012::smallint) -> 'round' -> 'reels')::text"));

                // Once closed a cell is the result it shows: the settlement that tries to change one is refused, and the round
                // is settled with its cells as they were.
                foreach (var cell in LaterCells)
                {
                    var kept = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                        db.App,
                        $"UPDATE game.baucua_round SET status = 3, settled_at = settles_at, {cell} = 0 WHERE game_id = 2012 AND gn = 1"));
                    Assert.Equal(("GAM02", $"baucua round {await RoundIdAsync(db, 2012, 1)} keeps its result once closed"), (kept.SqlState, kept.MessageText));
                }

                await ExecuteAsync(db.App, "UPDATE game.baucua_round SET status = 3, settled_at = settles_at WHERE game_id = 2012 AND gn = 1");
                Assert.Equal(
                    "1,1,1,1",
                    await db.ScalarAsync<string>("SELECT concat_ws(',', reel1, reel2, reel3, reel4) FROM game.baucua_round WHERE game_id = 2012 AND gn = 1"));

                // The board shows each game's settled results with their reels: 2012's four, Lộc Thú's two, none for the classic.
                Assert.Equal(
                    "[[1, 1, 1, 1]],[[1, 3]],[null]",
                    await db.ScalarAsync<string>(
                        """
                        SELECT concat_ws(',',
                                   jsonb_path_query_array(game.baucua_admin_table(2012::smallint), '$.history[*].reels')::text,
                                   jsonb_path_query_array(game.baucua_admin_table(16::smallint), '$.history[*].reels')::text,
                                   jsonb_path_query_array(game.baucua_admin_table(12::smallint), '$.history[*].reels')::text)
                        """));
            },
            V641);
    }

    /// <summary>
    /// V641's VALIDATE reads every row: between V640 and V641 the NOT VALID checks hold each row written, but not the ones already
    /// there, so a 2012 round showing four alike while open — put there with the check off for a moment, as only such a row could be —
    /// stops V641 with the check's own violation. The control: at V640 the two checks are seen NOT valid, and a new such row is refused
    /// even so.
    /// </summary>
    [Fact]
    public async Task V641_reads_the_rows_V640_did_not_and_stops_on_one_its_check_refuses()
    {
        // The seeding throws the very violation V641 should: the stop counts only once it is done.
        var seeded = false;
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            V640,
            async owner =>
            {
                Assert.Equal("ck_baucua_round_four_reels=false,ck_baucua_round_more_reels=false", await ScalarAsync<string>(owner, Validated));
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, FillFour(1, "4, 4, 4, 4")));
                Assert.Equal((CheckViolation, "ck_baucua_round_four_reels"), (refused.SqlState, refused.ConstraintName));

                var definition = await ScalarAsync<string>(
                    owner,
                    "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = 'game.baucua_round'::regclass AND conname = 'ck_baucua_round_four_reels'");
                await ExecuteAsync(
                    owner,
                    "ALTER TABLE game.baucua_round DROP CONSTRAINT ck_baucua_round_four_reels; "
                    + FillFour(1, "4, 4, 4, 4")
                    + $"; ALTER TABLE game.baucua_round ADD CONSTRAINT ck_baucua_round_four_reels {definition}");
                Assert.Equal("ck_baucua_round_four_reels=false,ck_baucua_round_more_reels=false", await ScalarAsync<string>(owner, Validated));
                seeded = true;
            },
            _ => throw new InvalidOperationException("V641 went through a row its check refuses")));

        Assert.True(seeded, $"the seeding at V640 stopped, not V641: {stopped.MessageText}");
        Assert.Equal((CheckViolation, "ck_baucua_round_four_reels"), (stopped.SqlState, stopped.ConstraintName));
    }

    private static string Fill(string sql, int game, int gn, int status, string reels) =>
        sql.Replace("{game}", game.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{gn}", gn.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{status}", status.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{reels}", reels, StringComparison.Ordinal);

    private static string FillFour(int gn, string reels) => Fill(OpenFourReels, game: 2012, gn, status: 1, reels);

    private static Task<long> RoundIdAsync(TestDatabase db, int game, int gn) =>
        db.ScalarAsync<long>($"SELECT id FROM game.baucua_round WHERE game_id = {game} AND gn = {gn}");

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
