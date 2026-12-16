using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// V710 and V711 (Bầu Cua Bonus, 3012: docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §7, §8.2) on a database that already holds Bầu Cua rounds,
/// as production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4).
/// Rounds in every status are written before them and are all there, unchanged, after; 3012 comes in closed; the two CHECKs are valid.
/// Then what the cells may be: none at the open; decided at the close (1 → 2) of a 3012 round, and only then; kept once decided; on
/// different animals; of the right shape; never on another game's round; and the runtime role may write them only by an UPDATE.
/// V712 and V713 after them: a cell's profit 2 at least (contract §1, pm ≥ 2), on a database whose 3012 rounds already hold cells.
/// </summary>
public sealed class BauCuaBonusMigrationTests(PostgresFixture fixture)
{
    /// <summary>
    /// Before V710: V641, the newest migration of the family's round table before it (Bầu Cua 2012's validation, which came onto main
    /// after V710 was written on V609). From there on a 2012 round has its four cells (V640), so the one written here has them.
    /// </summary>
    private const string BeforeV710 = "20261220031000_BauCuaFourReelsValidate";

    /// <summary>V711: the end these tests were written for (a later migration of the family table is tested by its own).</summary>
    private const string V711 = "20261220090100_BauCuaBonusValidate";

    /// <summary>V713: V712's CHECK of a cell's profit validated — the end of the profit's test.</summary>
    private const string V713 = "20261220090300_BauCuaBonusProfitValidate";

    private const string CheckViolation = "23514";

    private const string KeepsItsCells = "GAM02";

    /// <summary>The two CHECKs, as "name=valid" joined by ',' in the names' order.</summary>
    private const string Validated =
        """
        SELECT string_agg(conname || '=' || convalidated, ',' ORDER BY conname)
          FROM pg_constraint
         WHERE connamespace = 'game'::regnamespace AND conname IN ('ck_baucua_round_bonus', 'ck_baucua_round_bonus_version')
        """;

    /// <summary>Every round as it was before V710 — the columns it had then, by name: what V710 must leave as it was.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT concat_ws(' ', r.id, r.game_id, r.gn, r.status, r.min_stake, r.opens_at, r.betting_at, r.closes_at, r.reveals_at,
                             r.settles_at, r.ends_at, r.closed_at, r.settled_at, r.voided_at, r.die1, r.die2, r.die3, r.reel1, r.reel2) AS line
              FROM game.baucua_round AS r) AS all_rows
        """;

    /// <summary>Every round with its cells, as V711 left them: what V712 and V713 must leave as they were.</summary>
    private const string RowsWithCells =
        """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT concat_ws(' ', r.id, r.game_id, r.gn, r.status, r.closed_at, r.settled_at, r.voided_at, r.die1, r.die2, r.die3,
                             r.bonus_gates, r.bonus_dice, r.bonus_payouts) AS line
              FROM game.baucua_round AS r) AS all_rows
        """;

    /// <summary>The rounds of {values}, each (game, number, status) — its times, its freeze, its settlement or void as the status has them.</summary>
    private const string Round =
        """
        INSERT INTO game.baucua_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       closed_at, settled_at, voided_at, die1, die2, die3)
        SELECT g.game_id, g.gn, g.status, 1000,
               t, t + interval '2 seconds', t + interval '17 seconds', t + interval '20.5 seconds', t + interval '21 seconds', t + interval '34 seconds',
               CASE WHEN g.status <> 1 THEN t + interval '17 seconds' END,
               CASE WHEN g.status = 3 THEN t + interval '21 seconds' END,
               CASE WHEN g.status = 4 THEN t + interval '18 seconds' END,
               0, 1, 1
          FROM (VALUES {values}) AS g(game_id, gn, status),
               (SELECT now() - interval '1 hour' AS t) AS fixed
        """;

    /// <summary>What a settlement may not do to a closed round's cells: change a profit, move a cell, drop them all.</summary>
    private static readonly string[] ClosedChanges =
        ["bonus_payouts = '{9,2}'", "bonus_gates = '{4,1}'", "bonus_gates = NULL, bonus_dice = NULL, bonus_payouts = NULL"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_rounds_written_before_it_stay_and_3012_comes_in_closed()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV710,
            async owner =>
            {
                // One live round a game (1, 2 or 5: uq_baucua_round_live): Lộc Thú's open, the classic's closed, 2012's frozen to void
                // (with its four cells); and each of the first two with a settled and a voided round behind it.
                await ExecuteAsync(owner, Rounds("(16, 1, 3), (16, 2, 4), (16, 3, 1), (12, 1, 3), (12, 2, 4), (12, 3, 2)"));
                await ExecuteAsync(
                    owner,
                    Rounds("(2012, 1, 5)").Replace("die1, die2, die3)", "die1, die2, die3, reel1, reel2, reel3, reel4)", StringComparison.Ordinal)
                        .Replace("0, 1, 1\n", "0, 1, 1, 0, 1, 2, 3\n", StringComparison.Ordinal));
                Assert.Equal(
                    "7,1=1 2=1 3=2 4=2 5=1,0,0",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT (SELECT count(*) FROM game.baucua_round) || ','
                               || (SELECT string_agg(status || '=' || n, ' ' ORDER BY status)
                                     FROM (SELECT status, count(*) AS n FROM game.baucua_round GROUP BY status) AS per_status) || ','
                               || (SELECT count(*) FROM game.lease WHERE game_id = 3012) || ','
                               || (SELECT count(*) FROM game.game_switch WHERE game_id = 3012)
                        """));
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal("ck_baucua_round_bonus=true,ck_baucua_round_bonus_version=true", await ScalarAsync<string>(owner, Validated));
                Assert.Equal(
                    "7",
                    await ScalarAsync<string>(
                        owner,
                        "SELECT count(*)::text FROM game.baucua_round WHERE bonus_gates IS NULL AND bonus_dice IS NULL AND bonus_payouts IS NULL"));
                Assert.Equal(
                    "false,migration V710,1",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT s.open || ',' || s.changed_by || ',' || (SELECT count(*) FROM game.lease WHERE game_id = 3012)
                          FROM game.game_switch AS s WHERE s.game_id = 3012
                        """));

                // The runtime role writes the cells by the close's UPDATE alone: it cannot insert a round with them.
                Assert.Equal(
                    "false,false,false,true,true,true",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT string_agg(has_column_privilege('platform_app', 'game.baucua_round', c, p)::text, ',' ORDER BY p, c)
                          FROM unnest(ARRAY['bonus_dice', 'bonus_gates', 'bonus_payouts']) AS c,
                               unnest(ARRAY['INSERT', 'UPDATE']) AS p
                        """));
            },
            V711);
    }

    [Fact]
    public async Task A_3012_round_takes_its_cells_at_its_close_and_keeps_them()
    {
        await fixture.MigrateThroughAsync(
            BeforeV710,
            _ => Task.CompletedTask,
            async owner =>
            {
                await ExecuteAsync(owner, Rounds("(3012, 1, 1)"));
                var id = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012");

                // The close: 1 → 2 with two cells on different animals.
                await ExecuteAsync(
                    owner,
                    $"UPDATE game.baucua_round SET status = 2, closed_at = now(), bonus_gates = '{{4,0}}', bonus_dice = '{{2,1}}', bonus_payouts = '{{8,2}}' WHERE id = {id}");

                // Closed, the cells are kept: changing them, or dropping them, as the round settles, is refused.
                foreach (var change in ClosedChanges)
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                        owner, $"UPDATE game.baucua_round SET status = 3, settled_at = now(), {change} WHERE id = {id}"));
                    Assert.Equal(KeepsItsCells, refused.SqlState);
                }

                // Settled with them as they were.
                await ExecuteAsync(owner, $"UPDATE game.baucua_round SET status = 3, settled_at = now() WHERE id = {id}");
                Assert.Equal(
                    "3 {4,0} {2,1} {8,2}",
                    await ScalarAsync<string>(owner, $"SELECT concat_ws(' ', status, bonus_gates, bonus_dice, bonus_payouts) FROM game.baucua_round WHERE id = {id}"));
            },
            V711);
    }

    [Fact]
    public async Task No_round_has_cells_out_of_place_or_out_of_shape()
    {
        await fixture.MigrateThroughAsync(
            BeforeV710,
            _ => Task.CompletedTask,
            async owner =>
            {
                // At the open: never.
                var atOpen = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner,
                    Rounds("(3012, 1, 1)").Replace("die1, die2, die3)", "die1, die2, die3, bonus_gates, bonus_dice, bonus_payouts)", StringComparison.Ordinal)
                        .Replace("0, 1, 1\n", "0, 1, 1, '{1}'::smallint[], '{1}'::smallint[], '{2}'::int[]\n", StringComparison.Ordinal)));
                Assert.Equal(KeepsItsCells, atOpen.SqlState);

                await ExecuteAsync(owner, Rounds("(3012, 1, 1), (16, 1, 1), (12, 1, 1)"));
                var bonus = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012");
                var classic = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 16");
                var frozen = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 12");

                // A 3012 round closed without cells, another game's closed with some: ck_baucua_round_bonus_version.
                foreach (var (statement, constraint) in new[]
                {
                    ($"UPDATE game.baucua_round SET status = 2, closed_at = now() WHERE id = {bonus}", "ck_baucua_round_bonus_version"),
                    ($"UPDATE game.baucua_round SET status = 2, closed_at = now(), bonus_gates = '{{1}}', bonus_dice = '{{1}}', bonus_payouts = '{{2}}' WHERE id = {classic}", "ck_baucua_round_bonus_version"),
                    // Out of shape: lengths that differ, an element NULL, an animal, a count or a profit out of range, one array alone.
                    (Close(bonus, "'{1,2}'", "'{1}'", "'{2,2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1,2}'", "'{1,NULL}'", "'{2,2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{6}'", "'{1}'", "'{2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1}'", "'{0}'", "'{2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1}'", "'{4}'", "'{2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1}'", "'{1}'", "'{0}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1}'", "'{1}'", "'{1000001}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{1}'", "NULL", "'{2}'"), "ck_baucua_round_bonus"),
                    (Close(bonus, "'{0,1,2,3,4,5,6}'", "'{1,1,1,1,1,1,1}'", "'{2,2,2,2,2,2,2}'"), "ck_baucua_round_bonus"),
                })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, statement));
                    Assert.Equal((CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
                }

                // Two cells on one animal; cells laid as the round is frozen to void (1 → 5): the trigger refuses.
                var twice = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, Close(bonus, "'{3,3}'", "'{1,2}'", "'{2,4}'")));
                Assert.Equal(KeepsItsCells, twice.SqlState);
                var voiding = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner,
                    $"UPDATE game.baucua_round SET status = 5, closed_at = now(), bonus_gates = '{{1}}', bonus_dice = '{{1}}', bonus_payouts = '{{2}}' WHERE id = {frozen}"));
                Assert.Equal(KeepsItsCells, voiding.SqlState);

                // The control: the same round closes with good cells, and a round of another game closes without any.
                await ExecuteAsync(owner, Close(bonus, "'{0,1,2,3,4,5}'", "'{1,2,3,1,2,3}'", "'{2,4,30,2,4,1000000}'"));
                await ExecuteAsync(owner, $"UPDATE game.baucua_round SET status = 2, closed_at = now() WHERE id = {classic}");
                Assert.Equal("2,2", await ScalarAsync<string>(owner, $"SELECT string_agg(status::text, ',' ORDER BY id) FROM game.baucua_round WHERE id IN ({bonus}, {classic})"));
            },
            V711);
    }

    [Fact]
    public async Task A_cell_of_profit_one_is_refused_and_the_rounds_with_cells_before_it_stay()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            V711,
            async owner =>
            {
                // Rounds of the classic versions, and two of 3012 closed with their cells — one settled, one still closed —, as the
                // version writes them before V712: a round's cells come with its close (1 -> 2), never with its INSERT.
                await ExecuteAsync(owner, Rounds("(16, 1, 3), (16, 2, 4), (16, 3, 1), (12, 1, 3), (12, 2, 2), (3012, 1, 1)"));
                var settled = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012 AND gn = 1");
                await ExecuteAsync(owner, Close(settled, "'{4,0}'", "'{2,1}'", "'{8,2}'"));
                await ExecuteAsync(owner, $"UPDATE game.baucua_round SET status = 3, settled_at = now() WHERE id = {settled}");
                await ExecuteAsync(owner, Rounds("(3012, 2, 1)"));
                var closed = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012 AND gn = 2");
                await ExecuteAsync(owner, Close(closed, "'{3}'", "'{3}'", "'{1000000}'"));
                Assert.Equal(
                    "3012:2:{3}:{3}:{1000000},3012:3:{4,0}:{2,1}:{8,2}",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT string_agg(concat_ws(':', game_id, status, bonus_gates, bonus_dice, bonus_payouts), ',' ORDER BY status)
                          FROM game.baucua_round WHERE bonus_gates IS NOT NULL
                        """));
                before = await ScalarAsync<string>(owner, RowsWithCells);
            },
            async owner =>
            {
                Assert.Equal(before, await ScalarAsync<string>(owner, RowsWithCells));
                Assert.Equal(
                    "true",
                    await ScalarAsync<string>(
                        owner,
                        """
                        SELECT convalidated::text FROM pg_constraint
                         WHERE connamespace = 'game'::regnamespace AND conname = 'ck_baucua_round_bonus_profit'
                        """));

                // The closed round settles; the next one may not close with a cell of profit 1 — alone, or beside a good one.
                var closed = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012 AND gn = 2");
                await ExecuteAsync(owner, $"UPDATE game.baucua_round SET status = 3, settled_at = now() WHERE id = {closed}");
                await ExecuteAsync(owner, Rounds("(3012, 3, 1)"));
                var next = await ScalarAsync<long>(owner, "SELECT id FROM game.baucua_round WHERE game_id = 3012 AND gn = 3");
                foreach (var (gates, dice, payouts) in new[] { ("'{1}'", "'{1}'", "'{1}'"), ("'{1,5}'", "'{1,2}'", "'{2,1}'") })
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(owner, Close(next, gates, dice, payouts)));
                    Assert.Equal((CheckViolation, "ck_baucua_round_bonus_profit"), (refused.SqlState, refused.ConstraintName));
                }

                // The control: the same round closes with the least profit there is.
                await ExecuteAsync(owner, Close(next, "'{1,5}'", "'{1,2}'", "'{2,2}'"));
                Assert.Equal(
                    "2 {1,5} {1,2} {2,2}",
                    await ScalarAsync<string>(owner, $"SELECT concat_ws(' ', status, bonus_gates, bonus_dice, bonus_payouts) FROM game.baucua_round WHERE id = {next}"));
            },
            V713);
    }

    private static string Close(long id, string gates, string dice, string payouts) =>
        $"UPDATE game.baucua_round SET status = 2, closed_at = now(), bonus_gates = {gates}, bonus_dice = {dice}, bonus_payouts = {payouts} WHERE id = {id}";

    private static string Rounds(string values) => Round.Replace("{values}", values, StringComparison.Ordinal);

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
}
