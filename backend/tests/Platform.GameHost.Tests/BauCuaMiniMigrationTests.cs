using Games.BauCua.Mini;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Tests;

/// <summary>
/// V910 and V911 over a database that already holds rounds (CLAUDE.md §4): the lucky number's column added, its check
/// validated, the transition trigger redefined, and game 4012's lease, closed switch and jackpot pool made. 🔴 The rows are
/// seeded in every one of the five statuses, because a migration tried on the empty template is a false green — V554 Sicbo
/// (2026-12-08) passed on the template and killed the deploy on production's rows. This one has no backfill at all, which is
/// what the first check here proves: it touches no round, so the redefined trigger never fires during the migration.
/// </summary>
public sealed class BauCuaMiniMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228100200_NumberGameAdminTable";
    private const string V911 = "20261228110100_BauCuaMiniValidate";

    private const string Columns =
        "game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, " +
        "closed_at, settled_at, voided_at, die1, die2, die3";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_column_comes_in_empty_over_rounds_of_every_status_and_its_check_ends_up_validated()
    {
        var seeded = new Dictionary<long, short>();
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'baucua_round' AND column_name = 'jp_ticket'"));

                // Only one round of a game may be live (uq_baucua_round_live), so the three live statuses take three games: the
                // classic 12 and Lộc Thú 16, which need no reel (a round of 2012 must carry four, ck_baucua_round_four_reels),
                // and Bonus 3012, which has no cell while it is frozen to void (ck_baucua_round_bonus_version).
                seeded[await SeedAsync(owner, 12, 1, 3)] = 3;
                seeded[await SeedAsync(owner, 12, 2, 4)] = 4;
                seeded[await SeedAsync(owner, 12, 3, 1)] = 1;
                seeded[await SeedAsync(owner, 16, 1, 2)] = 2;
                seeded[await SeedAsync(owner, 16, 2, 3)] = 3;
                seeded[await SeedAsync(owner, 3012, 1, 5)] = 5;
                Assert.Equal(5, seeded.Values.Distinct().Count());
            },
            async owner =>
            {
                // The read saw the rows it seeded, each still in the status it was seeded in: the migration moved no round.
                Assert.Equal(seeded.Count, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.baucua_round"));
                foreach (var (id, status) in seeded)
                {
                    Assert.Equal(status, await ScalarAsync<short>(owner, $"SELECT status FROM game.baucua_round WHERE id = {id}"));
                }

                // The column is there, nullable, and empty on every round that was already in.
                Assert.Equal("YES", await ScalarAsync<string>(owner, "SELECT is_nullable FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'baucua_round' AND column_name = 'jp_ticket'"));
                Assert.Equal(seeded.Count, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.baucua_round WHERE jp_ticket IS NULL"));

                // V911 validated the check: a NOT VALID one would still be refusing new rows while leaving old ones unread.
                Assert.True(await ScalarAsync<bool>(owner, "SELECT convalidated FROM pg_constraint WHERE conname = 'ck_baucua_round_jp_ticket'"));

                // The runtime role may write it at the open, and only then (no UPDATE grant).
                Assert.True(await ScalarAsync<bool>(owner, "SELECT has_column_privilege('platform_app', 'game.baucua_round', 'jp_ticket', 'INSERT')"));
                Assert.False(await ScalarAsync<bool>(owner, "SELECT has_column_privilege('platform_app', 'game.baucua_round', 'jp_ticket', 'UPDATE')"));
            },
            end: V911);
    }

    [Fact]
    public async Task The_redefined_trigger_still_refuses_what_it_refused_and_now_keeps_the_lucky_number_too()
    {
        long open = 0;
        long settled = 0;
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                open = await SeedAsync(owner, 16, 1, 1);
                settled = await SeedAsync(owner, 16, 2, 3);
            },
            async owner =>
            {
                // GAM01, the transition V554 Sicbo died on: a settled round told to settle again.
                Assert.Equal("GAM01", await RefusedAsync(owner, $"UPDATE game.baucua_round SET status = 3 WHERE id = {settled}"));
                Assert.Equal("GAM01", await RefusedAsync(owner, $"UPDATE game.baucua_round SET status = 1 WHERE id = {settled}"));

                // GAM02, what a round keeps: the number and the schedule as before, and now the lucky number.
                Assert.Equal("GAM02", await RefusedAsync(owner, $"UPDATE game.baucua_round SET status = 2, closed_at = opens_at, gn = 99 WHERE id = {open}"));
                Assert.Equal("GAM02", await RefusedAsync(owner, $"UPDATE game.baucua_round SET status = 2, closed_at = opens_at, jp_ticket = 7 WHERE id = {open}"));

                // And the transitions it allows still go through.
                Assert.Equal(1, await RowsAsync(owner, $"UPDATE game.baucua_round SET status = 2, closed_at = opens_at WHERE id = {open}"));
                Assert.Equal(1, await RowsAsync(owner, $"UPDATE game.baucua_round SET status = 3, settled_at = settles_at WHERE id = {open}"));
            },
            end: V911);
    }

    [Fact]
    public async Task The_game_comes_in_closed_with_one_pool_and_a_lease()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner => Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.game_switch WHERE game_id = {BauCuaMiniWire.GameId}")),
            async owner =>
            {
                Assert.False(await ScalarAsync<bool>(owner, $"SELECT open FROM game.game_switch WHERE game_id = {BauCuaMiniWire.GameId}"));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.lease WHERE game_id = {BauCuaMiniWire.GameId}"));

                // One pool, the family's numbers (2012's V980), and no second one: "Đại Cát" is no pool (the lead, 2026-12-27).
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {BauCuaMiniWire.GameId}"));
                Assert.Equal(50_000_000L, await ScalarAsync<long>(owner, $"SELECT amount FROM game.jackpot_pool WHERE game_id = {BauCuaMiniWire.GameId}"));
                Assert.Equal(50_000_000L, await ScalarAsync<long>(owner, $"SELECT seed FROM game.jackpot_pool WHERE game_id = {BauCuaMiniWire.GameId}"));
                Assert.Equal(650, await ScalarAsync<int>(owner, $"SELECT contribution_bps FROM game.jackpot_pool WHERE game_id = {BauCuaMiniWire.GameId}"));
                Assert.True(await ScalarAsync<bool>(owner, $"SELECT cap IS NULL FROM game.jackpot_pool WHERE game_id = {BauCuaMiniWire.GameId}"));
            },
            end: V911);
    }

    [Fact]
    public async Task A_lucky_number_outside_six_digits_is_refused_by_the_database()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            _ => Task.CompletedTask,
            async owner =>
            {
                Assert.Equal(BauCuaMiniWire.MostLuckyNumber, BauCuaMiniTickets.Most);
                await SeedAsync(owner, BauCuaMiniWire.GameId, 1, 1, ticket: 0);
                await SeedAsync(owner, BauCuaMiniWire.GameId, 2, 3, ticket: BauCuaMiniTickets.Most);
                Assert.Equal("23514", await RefusedAsync(owner, Insert(BauCuaMiniWire.GameId, 3, 3, BauCuaMiniTickets.Most + 1)));
                Assert.Equal("23514", await RefusedAsync(owner, Insert(BauCuaMiniWire.GameId, 4, 3, -1)));
            },
            end: V911);
    }

    private static string Insert(short game, long gn, short status, int? ticket)
    {
        var closed = status == 1 ? "NULL" : "timestamptz '2026-12-27 10:00:01+07'";
        var settled = status == 3 ? "timestamptz '2026-12-27 10:00:25+07'" : "NULL";
        var voided = status == 4 ? "timestamptz '2026-12-27 10:00:30+07'" : "NULL";

        // jp_ticket is named only by a round that carries one: before V910 the column is not there to name.
        var ticketColumn = ticket is null ? string.Empty : ", jp_ticket";
        var ticketValue = ticket is null
            ? string.Empty
            : ", " + ticket.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"""
            INSERT INTO game.baucua_round ({Columns}{ticketColumn}) VALUES (
                {game}, {gn}, {status}, 1000,
                timestamptz '2026-12-27 10:00:00+07', timestamptz '2026-12-27 10:00:03+07', timestamptz '2026-12-27 10:00:23+07',
                timestamptz '2026-12-27 10:00:24+07', timestamptz '2026-12-27 10:00:26+07', timestamptz '2026-12-27 10:00:32+07',
                {closed}, {settled}, {voided}, 0, 1, 2{ticketValue})
            RETURNING id
            """;
    }

    private static async Task<long> SeedAsync(NpgsqlDataSource owner, short game, long gn, short status, int? ticket = null)
    {
        await using var command = owner.CreateCommand(Insert(game, gn, status, ticket));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<int> RowsAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The SQLSTATE the statement was refused with; the test fails where it went through.</summary>
    private static async Task<string> RefusedAsync(NpgsqlDataSource owner, string sql)
    {
        try
        {
            await RowsAsync(owner, sql);
        }
        catch (PostgresException refused)
        {
            return refused.SqlState;
        }

        Assert.Fail($"the database took a statement it must refuse: {sql}");
        return string.Empty;
    }
}
