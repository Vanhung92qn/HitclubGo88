using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// What V576 brings (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4, step 4; the lead's G.5 of 2026-12-14), on real PostgreSQL: Tai Xiu's
/// virtual jackpot pool row (100) in game.jackpot_pool — a state row the gen-B wire shows, never a ledger account, no balance, no
/// opening posting — on a database that already holds the jackpot core's rows of every state (CLAUDE.md §4, V554's lesson: a template
/// with no rows proves nothing of a migration). And what V577 does to that row: the owner's numbers of 2026-12-14 (seed 50,000,000,
/// 100 basis points, no cap), the row as V576 left it starting again at the new seed, one a round has grown keeping its amount.
/// </summary>
public sealed class TaiXiuJackpotPoolSchemaTests(PostgresFixture fixture)
{
    private const string BeforeV576 = "20261212220000_IdentityCaptcha";

    private const string V576 = "20261212221000_TaiXiuJackpotPool";

    /// <summary>The row in one line: amount, seed, basis points, cap ("none" for no cap), the newest round in.</summary>
    private const string Row =
        "SELECT amount || ':' || seed || ':' || contribution_bps || ':' || coalesce(cap::text, 'none') || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_comes_in_with_the_owners_numbers_and_the_round_store_reads_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal("50000000:50000000:100:none:0", await db.ScalarAsync<string>(Row + "100"));
        Assert.Equal(50_000_000L, await new TaiXiuWorld(db).Store.ReadJackpotShownAsync(Ct));
    }

    [Fact]
    public async Task V576_adds_one_row_beside_pools_and_pops_of_every_state_and_leaves_the_books_untouched()
    {
        string? booksBefore = null;
        await fixture.MigrateThroughAsync(
            BeforeV576,
            async owner =>
            {
                // The core's rows of every state on the pools earlier migrations brought: a pool grown past its seed, an ask
                // waiting (1), one popped (2) with its share, one cancelled (3) — on Bau Cua Loc Thu (16) and Rong Ho (507).
                await ExecAsync(owner,
                    """
                    UPDATE game.jackpot_pool SET amount = seed + 123456, last_round_id = 77, updated_at = now() WHERE game_id = 16;
                    INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, reason, amount, results)
                    VALUES (16, 101, 9001, 3, now(), 'admin:owner', NULL, 1, NULL, NULL, NULL, NULL),
                           (16, 100, 9000, 2, now(), 'admin:owner', 'popped', 2, now(), NULL, 50123456, ARRAY[3, 3, 3, 3, 3]::smallint[]),
                           (507, 55, 8000, 1, now(), 'admin:owner', NULL, 3, now(), 'a wallet bet on the gate', NULL, NULL);
                    INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won)
                    SELECT id, 42, 'crowd-42', 1000, 50123456 FROM game.jackpot_pop WHERE game_id = 16 AND status = 2;
                    """);
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.jackpot_pool WHERE game_id = 100"));
                booksBefore = await ScalarAsync<string>(owner, Books);
            },
            async owner =>
            {
                // V576's row, as V577 set the owner's numbers on it (no round had added to it).
                Assert.Equal("50000000:50000000:100:none:0", await ScalarAsync<string>(owner, Row + "100"));

                // Every row that was there is as it was: the grown pool, the three asks by state, the share.
                Assert.Equal("123456:77", await ScalarAsync<string>(owner, "SELECT (amount - seed) || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = 16"));
                Assert.Equal(
                    "16:1:9001,16:2:9000,507:3:8000",
                    await ScalarAsync<string>(owner, "SELECT string_agg(game_id || ':' || status || ':' || gn, ',' ORDER BY game_id, status) FROM game.jackpot_pop"));
                Assert.Equal("crowd-42:50123456", await ScalarAsync<string>(owner, "SELECT display_name || ':' || won FROM game.jackpot_share"));
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.jackpot_pop WHERE game_id = 100"));

                // No account, no balance, no posting: the ledger counted the same before and after (seen non-empty: the template's
                // own system accounts are in the count).
                Assert.NotNull(booksBefore);
                Assert.StartsWith("accounts=", booksBefore);
                Assert.DoesNotContain("accounts=0;", booksBefore);
                Assert.Equal(booksBefore, await ScalarAsync<string>(owner, Books));
            });
    }

    /// <summary>
    /// V577 on the row as V576 left it, beside another game's grown pool: the owner's numbers, the amount back at the new seed — a
    /// real UPDATE of a row that is there (CLAUDE.md §4: a template with no rows proves no backfill), no trigger on the table to refuse
    /// or skip it, the other game's row untouched, the ledger untouched.
    /// </summary>
    [Fact]
    public async Task V577_sets_the_owners_numbers_on_the_row_V576_left_and_starts_it_again_at_the_new_seed()
    {
        string? booksBefore = null;
        string? baucuaBefore = null;
        await fixture.MigrateThroughAsync(
            V576,
            async owner =>
            {
                await ExecAsync(owner, "UPDATE game.jackpot_pool SET amount = seed + 123456, last_round_id = 77, updated_at = now() WHERE game_id = 16");
                Assert.Equal("1000000000:1000000000:100:50000000000:0", await ScalarAsync<string>(owner, Row + "100"));
                baucuaBefore = await ScalarAsync<string>(owner, Row + "16");
                booksBefore = await ScalarAsync<string>(owner, Books);
            },
            async owner =>
            {
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM pg_trigger WHERE tgrelid = 'game.jackpot_pool'::regclass AND NOT tgisinternal"));
                Assert.Equal("50000000:50000000:100:none:0", await ScalarAsync<string>(owner, Row + "100"));
                Assert.NotNull(baucuaBefore);
                Assert.Equal(baucuaBefore, await ScalarAsync<string>(owner, Row + "16"));
                Assert.NotNull(booksBefore);
                Assert.DoesNotContain("accounts=0;", booksBefore);
                Assert.Equal(booksBefore, await ScalarAsync<string>(owner, Books));
            });
    }

    /// <summary>V577 on a row a round has grown: the owner's numbers, the amount kept — a pool never drops under what it showed.</summary>
    [Fact]
    public async Task V577_keeps_the_amount_of_a_pool_a_round_has_grown()
    {
        await fixture.MigrateThroughAsync(
            V576,
            owner => ExecAsync(owner, "UPDATE game.jackpot_pool SET amount = 1000123456, last_round_id = 77, updated_at = now() WHERE game_id = 100"),
            async owner => Assert.Equal("1000123456:50000000:100:none:77", await ScalarAsync<string>(owner, Row + "100")));
    }

    /// <summary>
    /// What the ledger holds, in one line: accounts, their balances, transactions, entries. The "after" side runs every migration up to
    /// the latest, so the house funds a later one opens empty (V581: Tài Xỉu MD5's, kind 75) are left out of the count.
    /// </summary>
    private const string Books =
        """
        SELECT 'accounts=' || (SELECT count(*) FROM ledger.account WHERE kind <> 75)
            || ';balances=' || (SELECT coalesce(sum(balance), 0) FROM ledger.account)
            || ';transactions=' || (SELECT count(*) FROM ledger.transaction)
            || ';entries=' || (SELECT count(*) FROM ledger.entry)
        """;

    private static async Task ExecAsync(NpgsqlDataSource owner, string sql)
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
