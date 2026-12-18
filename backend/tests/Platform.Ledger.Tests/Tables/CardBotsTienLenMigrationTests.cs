using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// V765: Tiến Lên 2001's and 3001's bots on — on a database that already holds rows of game.card_bot_settings, as production does: V764's,
/// the Sunwin games' and rows an admin saved or changed. Each of the two gets its row on, with the columns' defaults and three bots a table
/// (its largest table, 4, less a seat); a row an admin saved for one of them stays; every other row stays as it was, to its time of writing.
/// At the peak the card games on want 400 bots, under the 405 the reserve leaves them.
/// </summary>
public sealed class CardBotsTienLenMigrationTests(PostgresFixture fixture)
{
    /// <summary>Before V765: V764, the migration before it by its stamp.</summary>
    private const string BeforeV765 = "20261226100000_CardBotsGenerationB";

    private const string V765 = "20261226101000_CardBotsTienLen";

    /// <summary>A row's settings, but whether it is on.</summary>
    private const string Settings =
        "bots_per_table, join_min_ms, join_max_ms, coalesce(stake_min::text, '-'), coalesce(stake_max::text, '-'), rounds_min, rounds_max, "
        + "think_min_ms, think_max_ms, arrange_min_ms, arrange_max_ms, skill, decoy_tables, buy_in_min_stakes, buy_in_max_stakes, loss_cap, "
        + "recovery_mode, recovery_exit, recover_with_people_only, list_peak, give_percent, give_auto, win_deals";

    private const string Everything = "game_id, enabled, " + Settings + ", updated_by, updated_at";

    private const string ButTheTime = "game_id, enabled, " + Settings + ", updated_by";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tien_len_2001_and_3001_get_their_bots_on_and_every_row_saved_before_stays()
    {
        string? before = null;
        await fixture.MigrateThroughAsync(
            BeforeV765,
            async owner =>
            {
                // Neither has a row yet: what V765 writes is its own.
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM game.card_bot_settings WHERE game_id IN (2001, 3001)"));

                // A row an admin saved for 3001, and V764's Phỏm and Sunwin's Tiến Lên changed by an admin.
                await ExecuteAsync(owner, "INSERT INTO game.card_bot_settings (game_id, enabled, bots_per_table, list_peak, updated_by) VALUES (3001, false, 2, 7, 'admin:smokeadmin')");
                await ExecuteAsync(owner, "UPDATE game.card_bot_settings SET bots_per_table = 2, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 2008");
                await ExecuteAsync(owner, "UPDATE game.card_bot_settings SET enabled = true, think_min_ms = 800, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 1");
                before = await ScalarAsync<string>(owner, Rows(Everything, "game_id <> 2001"));

                // Sunwin's seven and V764's seven, and the admin's 3001.
                Assert.Equal(15, before.Split('\n').Length);
                Assert.Contains("\n3001 f 2 ", before, StringComparison.Ordinal);
            },
            async owner =>
            {
                // Every row there was stays as it was, to its time of writing — the admin's 3001 among them.
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows(Everything, "game_id <> 2001")));

                // 2001's row on, three bots a table, the rest the columns' defaults, the seed's.
                Assert.Equal(Seeded(2001), await ScalarAsync<string>(owner, Rows(ButTheTime, "game_id = 2001")));
            },
            end: V765);
    }

    [Fact]
    public async Task With_no_row_saved_before_both_are_on_and_the_card_games_want_400_bots_at_the_peak()
    {
        await fixture.MigrateThroughAsync(
            BeforeV765,
            async owner =>
            {
                // V764's games and Poker on: eight games of 40.
                Assert.Equal(320L, await ScalarAsync<long>(owner, "SELECT sum(list_peak) FROM game.card_bot_settings WHERE enabled"));
            },
            async owner =>
            {
                Assert.Equal(
                    string.Join('\n', Seeded(2001), Seeded(3001)),
                    await ScalarAsync<string>(owner, Rows(ButTheTime, "game_id IN (2001, 3001)")));

                // Ten games of 40: under the 405 the reserve leaves the card games (450 bots with a live login, less max(10, 10 %)).
                Assert.Equal(400L, await ScalarAsync<long>(owner, "SELECT sum(list_peak) FROM game.card_bot_settings WHERE enabled"));
            },
            end: V765);
    }

    /// <summary>The <paramref name="columns"/> of the rows <paramref name="where"/> picks, one line a row in game order; a flag reads t or f.</summary>
    private static string Rows(string columns, string where) =>
        $"SELECT coalesce(string_agg(concat_ws(' ', {columns}), E'\\n' ORDER BY game_id), '') FROM game.card_bot_settings WHERE {where}";

    /// <summary>A row V765 writes, but its time of writing: on, three bots a table, the rest the columns' defaults, the seed's.</summary>
    private static string Seeded(int gameId) =>
        $"{gameId} t 3 2000 8000 - - 5 30 600 5000 15000 45000 3 0 20 60 500000 1 0 t 40 25 t t worker:seed";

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
