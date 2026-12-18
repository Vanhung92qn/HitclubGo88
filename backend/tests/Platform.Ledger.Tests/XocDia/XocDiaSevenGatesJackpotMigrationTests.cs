using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// V803 and V804 (Xóc Đĩa 2009's jackpot "Hũ Phụng": docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng") on a database that already holds Xóc
/// Đĩa rows, as production does — a template the fixture clones holds none, so a migration that only passes there proves nothing
/// (CLAUDE.md §4). V803 adds the round's four slot cells with a CHECK NOT VALID, makes them part of the result the round's trigger keeps,
/// widens V774's rule CHECK to 2009 and adds 2009's pool; V804 validates the CHECK in a transaction of its own. 2009's rounds in every
/// status — the Phoenix room's among them — and rows of 9 and 14 are written before them and are all there, unchanged and without cells,
/// after. The lead's read-only check before the deploy (deploy/scripts/xocdia2009-jackpot-before.sql) is run on both sides: "go" before,
/// "STOP" with a pool of 2009 slipped in, "none" after. And V804 truly reads the rows: one it would refuse, slipped in under V803's NOT
/// VALID check, stops it.
/// </summary>
public sealed class XocDiaSevenGatesJackpotMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V803 on main when it was written (V802, the house rooms' guests).</summary>
    private const string BeforeV803 = "20261225100200_XocDiaSevenGatesBotSettings";

    /// <summary>V803 itself: the cells' CHECK added NOT VALID, V804 still to come.</summary>
    private const string V803 = "20261225100300_XocDiaSevenGatesJackpot";

    private const string V804 = "20261225100400_XocDiaSevenGatesJackpotValidate";

    private const string CheckViolation = "23514";

    /// <summary>The cells' CHECK, as "name=valid".</summary>
    private const string Validated =
        "SELECT conname || '=' || convalidated FROM pg_constraint WHERE conrelid = 'game.xocdia_round'::regclass AND conname = 'ck_xocdia_round_slot'";

    /// <summary>
    /// Every round of the family, one text per row, in a fixed order: what V803 must leave as it was. A round is read without the four
    /// cells V803 adds (NULL for every one of them, checked apart).
    /// </summary>
    private const string Rows =
        """
        SELECT string_agg((to_jsonb(r) - 'slot1' - 'slot2' - 'slot3' - 'slot4')::text, E'\n' ORDER BY r.id) FROM game.xocdia_round AS r
        """;

    /// <summary>The rounds of {values}, each (game, room, number, status) — its times, its freeze, its settlement or void as the status has them.</summary>
    private const string Round =
        """
        INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       closed_at, settled_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
        SELECT g.game_id, g.room, g.gn, g.status, 1000,
               t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds', t + interval '31 seconds',
               CASE WHEN g.status <> 1 THEN t + interval '23 seconds' END,
               CASE WHEN g.status = 3 THEN t + interval '23.5 seconds' END,
               CASE WHEN g.status = 4 THEN t + interval '24 seconds' END,
               0, 1, 0, 1, k, md5('0-1-0-1|' || k)
          FROM (VALUES {values}) AS g(game_id, room, gn, status),
               (SELECT now() - interval '1 hour' AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_rows_written_before_it_stay_without_cells_and_the_lead_s_check_says_go_before_and_none_after()
    {
        var check = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "deploy", "scripts", "xocdia2009-jackpot-before.sql"), Ct);
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV803,
            async owner =>
            {
                // 2009's rounds in every status (1 open, 2 closed, 3 settled, 4 voided, 5 frozen to void) — the Phoenix room's settled,
                // voided and closed —, one live round a room (uq_xocdia_round_live); a settled round of 9 and of 14.
                await ExecuteAsync(
                    owner,
                    Rounds("(2009, 9, 1, 3), (2009, 9, 2, 4), (2009, 9, 3, 2), (2009, 8, 1, 1), (2009, 7, 1, 5), (2009, 0, 1, 3), (9, 5, 1, 3), (14, 0, 1, 3)"));
                Assert.Equal(
                    "8,1=1 2=1 3=4 4=1 5=1",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.xocdia_round) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.xocdia_round GROUP BY status) AS per_status)
                        """));
                before = await ScalarAsync<string>(owner, Rows);

                // The lead's check: go, having read the Phoenix room's three rounds.
                Assert.Equal(
                    "0,0,0,0,true,0,true,false,status 2: 1, status 3: 1, status 4: 1,go",
                    await ScalarAsync<string>(owner, Verdict(check)));

                // A pool of 2009 already there stops it, and says why (in a transaction rolled back: nothing stays).
                await using (var connection = await owner.OpenConnectionAsync(Ct))
                await using (var transaction = await connection.BeginTransactionAsync(Ct))
                {
                    await using (var pool = new NpgsqlCommand(
                        "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES (2009, 1, 1, 50, NULL, now())",
                        connection,
                        transaction))
                    {
                        await pool.ExecuteNonQueryAsync(Ct);
                    }

                    await using var verdict = new NpgsqlCommand($"SELECT verdict FROM ({check.TrimEnd().TrimEnd(';')}) AS c", connection, transaction);
                    Assert.Equal("STOP: 2009 has a pool already", (string)(await verdict.ExecuteScalarAsync(Ct))!);
                    await transaction.RollbackAsync(Ct);
                }
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.xocdia_round WHERE num_nonnulls(slot1, slot2, slot3, slot4) > 0"));
                Assert.Equal("ck_xocdia_round_slot=true", await ScalarAsync<string>(owner, Validated));
                Assert.Equal(
                    "50000000,50000000,50,",
                    await ScalarAsync<string>(owner, "SELECT concat_ws(',', amount, seed, contribution_bps, coalesce(cap::text, '')) FROM game.jackpot_pool WHERE game_id = 2009"));
                Assert.Equal("none: V803 is applied already", await ScalarAsync<string>(owner, $"SELECT verdict FROM ({check.TrimEnd().TrimEnd(';')}) AS c"));

                // A closed Phoenix round's cells cannot be laid now, not even with its settlement: the result is kept once closed (the
                // round's trigger); and a room other than 9 has none at all (the CHECK).
                var kept = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner,
                    """
                    UPDATE game.xocdia_round SET status = 3, settled_at = settles_at, slot1 = 1, slot2 = 1, slot3 = 1, slot4 = 1
                     WHERE game_id = 2009 AND room = 9 AND gn = 3
                    """));
                Assert.Equal(("GAM02", true), (kept.SqlState, kept.MessageText.Contains("keeps its result once closed", StringComparison.Ordinal)));
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner,
                    Rounds("(2009, 6, 1, 3)").Replace("md5('0-1-0-1|' || k)", "md5('0-1-0-1|' || k), 1, 1, 1, 1", StringComparison.Ordinal)
                        .Replace("result_key, md5)", "result_key, md5, slot1, slot2, slot3, slot4)", StringComparison.Ordinal)));
                Assert.Equal((CheckViolation, "ck_xocdia_round_slot"), (refused.SqlState, refused.ConstraintName));
            },
            V804);
    }

    /// <summary>
    /// V804's VALIDATE reads every row: between V803 and V804 the NOT VALID check holds each row written, but not the ones already there,
    /// so a row with cells outside the Phoenix room — put there with the check off for a moment, as only such a row could be — stops V804
    /// with the check's own violation. The control: at V803 the check is seen NOT valid, and a new such row is refused even so.
    /// </summary>
    [Fact]
    public async Task V804_reads_the_rows_V803_did_not_and_stops_on_one_its_check_refuses()
    {
        var seeded = false;
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughAsync(
            V803,
            async owner =>
            {
                Assert.Equal("ck_xocdia_round_slot=false", await ScalarAsync<string>(owner, Validated));
                var withCells = Rounds("(2009, 3, 1, 3)")
                    .Replace("md5('0-1-0-1|' || k)", "md5('0-1-0-1|' || k), 2, 2, 2, 2", StringComparison.Ordinal)
                    .Replace("result_key, md5)", "result_key, md5, slot1, slot2, slot3, slot4)", StringComparison.Ordinal);
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, withCells));
                Assert.Equal((CheckViolation, "ck_xocdia_round_slot"), (refused.SqlState, refused.ConstraintName));

                var definition = await ScalarAsync<string>(owner, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_xocdia_round_slot'");
                await ExecuteAsync(
                    owner,
                    $"ALTER TABLE game.xocdia_round DROP CONSTRAINT ck_xocdia_round_slot; {withCells}; ALTER TABLE game.xocdia_round ADD CONSTRAINT ck_xocdia_round_slot {definition}");
                Assert.Equal("ck_xocdia_round_slot=false", await ScalarAsync<string>(owner, Validated));
                seeded = true;
            },
            _ => throw new InvalidOperationException("V804 went through a row its check refuses")));

        Assert.True(seeded, $"the seeding at V803 stopped, not V804: {stopped.MessageText}");
        Assert.Equal((CheckViolation, "ck_xocdia_round_slot"), (stopped.SqlState, stopped.ConstraintName));
    }

    private static string Rounds(string values) => Round.Replace("{values}", values, StringComparison.Ordinal);

    /// <summary>The lead's check as one text: its columns but the counts of origin 2 (none here), joined by ','.</summary>
    private static string Verdict(string check) =>
        $"""
        SELECT concat_ws(',', pool_2009, pops_2009, rule_pops_not_100, slot_columns, rule_check_is_v774::text, rule_pops,
                         v802_applied::text, v803_applied::text, phoenix_rounds, verdict)
          FROM ({check.TrimEnd().TrimEnd(';')}) AS c
        """;

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    // The repository from the test binary (CLAUDE.md beside backend/), on a workstation and in the CI container alike.
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Repository root (CLAUDE.md + backend/) not found above {AppContext.BaseDirectory}.");
    }
}
