using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V764: the generation-B card games' bots on — on a database that already holds rows of game.card_bot_settings, as production does: the
/// Sunwin games' rows of V094, V111 and V121, a row an admin saved for one of the new games and rows an admin changed. Each game of V764
/// gets its row on, with its family's numbers and the bots a table its largest table less a seat; the row the admin saved stays; Poker 6's
/// row, still the seed's, is turned on and nothing else of it changes; every other row stays as it was, to its time of writing; Tiến Lên
/// 2001 and 3001, whose bots did not play yet, get none (theirs are V765's).
/// </summary>
public sealed class CardBotsGenerationBMigrationTests(PostgresFixture fixture)
{
    /// <summary>Before V764: the newest migration before it by its stamp (V774).</summary>
    private const string BeforeV764 = "20261224100000_JackpotPopRuleGame";

    private const string V764 = "20261226100000_CardBotsGenerationB";

    /// <summary>The games V764 adds a row for.</summary>
    private const string Added = "603, 604, 2002, 2004, 2005, 2007, 2008";

    /// <summary>A row's settings, but whether it is on.</summary>
    private const string Settings =
        "bots_per_table, join_min_ms, join_max_ms, coalesce(stake_min::text, '-'), coalesce(stake_max::text, '-'), rounds_min, rounds_max, "
        + "think_min_ms, think_max_ms, arrange_min_ms, arrange_max_ms, skill, decoy_tables, buy_in_min_stakes, buy_in_max_stakes, loss_cap, "
        + "recovery_mode, recovery_exit, recover_with_people_only, list_peak, give_percent, give_auto, win_deals";

    private const string Everything = "game_id, enabled, " + Settings + ", updated_by, updated_at";

    private const string ButTheTime = "game_id, enabled, " + Settings + ", updated_by";

    private const string ButTheFlagAndTheTime = "game_id, " + Settings + ", updated_by";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_generation_b_games_get_their_bots_on_and_every_row_saved_before_stays()
    {
        string? before = null;
        string? poker = null;
        await fixture.MigrateThroughAsync(
            BeforeV764,
            async owner =>
            {
                // None of V764's games has a row yet: what it writes is its own.
                Assert.Equal(0L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM game.card_bot_settings WHERE game_id IN ({Added})"));

                // A row an admin saved for one of them, and Sunwin's Tiến Lên and Liêng changed by an admin.
                await ExecuteAsync(owner, "INSERT INTO game.card_bot_settings (game_id, enabled, bots_per_table, list_peak, updated_by) VALUES (2004, false, 2, 7, 'admin:smokeadmin')");
                await ExecuteAsync(owner, "UPDATE game.card_bot_settings SET enabled = true, think_min_ms = 800, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 1");
                await ExecuteAsync(owner, "UPDATE game.card_bot_settings SET list_peak = 12, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 5");
                before = await ScalarAsync<string>(owner, Rows(Everything, "game_id <> 6"));
                poker = await ScalarAsync<string>(owner, Rows(ButTheFlagAndTheTime, "game_id = 6"));

                // Sunwin's 1, 2, 4, 5, 7 and 8, and the admin's 2004.
                Assert.Equal(7, before.Split('\n').Length);
                Assert.Contains("\n2004 f 2 ", before, StringComparison.Ordinal);
                Assert.False(await ScalarAsync<bool>(owner, "SELECT enabled FROM game.card_bot_settings WHERE game_id = 6"));
            },
            async owner =>
            {
                // Every row there was stays as it was, to its time of writing — the admin's 2004 among them.
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows(Everything, $"game_id <> 6 AND game_id NOT IN ({Added}) OR game_id = 2004")));

                // Poker's row, still the seed's: on, and nothing else of it changed (its chips 60 to 200 stakes, V111).
                Assert.Equal(poker, await ScalarAsync<string>(owner, Rows(ButTheFlagAndTheTime, "game_id = 6")));
                Assert.True(await ScalarAsync<bool>(owner, "SELECT enabled FROM game.card_bot_settings WHERE game_id = 6"));
                Assert.StartsWith("6 8 2000 8000 - - 5 30 600 5000 15000 45000 3 0 60 200 ", poker, StringComparison.Ordinal);

                // Each new row on, with its family's numbers and its bots a table.
                Assert.Equal(
                    string.Join('\n', new[] { (603, 5), (604, 8), (2002, 4), (2005, 8), (2007, 4), (2008, 3) }.Select(game => Seeded(game.Item1, game.Item2))),
                    await ScalarAsync<string>(owner, Rows(ButTheTime, $"game_id IN ({Added}) AND game_id <> 2004")));

                // Tiến Lên 2001 and 3001: no bots play them, no row.
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.card_bot_settings WHERE game_id IN (2001, 3001)"));

                // At the peak: the six new games and Poker on, and Sunwin's Tiến Lên the admin turned on: eight games of 40.
                Assert.Equal(320L, await ScalarAsync<long>(owner, "SELECT sum(list_peak) FROM game.card_bot_settings WHERE enabled"));
            },
            end: V764);
    }

    [Fact]
    public async Task A_poker_row_an_admin_saved_stays_off()
    {
        string? poker = null;
        await fixture.MigrateThroughAsync(
            BeforeV764,
            async owner =>
            {
                await ExecuteAsync(owner, "UPDATE game.card_bot_settings SET list_peak = 10, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 6");
                poker = await ScalarAsync<string>(owner, Rows(Everything, "game_id = 6"));
                Assert.StartsWith("6 f 8 ", poker, StringComparison.Ordinal);
            },
            async owner =>
            {
                Assert.Equal(poker, await ScalarAsync<string>(owner, Rows(Everything, "game_id = 6")));

                // The seven new rows alone are on.
                Assert.Equal(Added, await ScalarAsync<string>(owner, "SELECT string_agg(game_id::text, ', ' ORDER BY game_id) FROM game.card_bot_settings WHERE enabled"));
            },
            end: V764);
    }

    /// <summary>The <paramref name="columns"/> of the rows <paramref name="where"/> picks, one line a row in game order; a flag reads t or f.</summary>
    private static string Rows(string columns, string where) =>
        $"SELECT coalesce(string_agg(concat_ws(' ', {columns}), E'\\n' ORDER BY game_id), '') FROM game.card_bot_settings WHERE {where}";

    /// <summary>A row V764 writes, but its time of writing: on, its bots a table, the rest the columns' defaults, the seed's.</summary>
    private static string Seeded(int gameId, int botsPerTable) =>
        $"{gameId} t {botsPerTable} 2000 8000 - - 5 30 600 5000 15000 45000 3 0 20 60 500000 1 0 t 40 25 t t worker:seed";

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
