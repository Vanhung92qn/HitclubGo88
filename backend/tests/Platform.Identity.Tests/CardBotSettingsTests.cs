using Npgsql;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The card-game bots' settings over V094 on a real PostgreSQL (docs/THIET-KE-BOT-GAME-BAI.md §7.1, §12.4): a row per card
/// game, turned off, with the owner's defaults; the database bounds every value; the admin host (backoffice_app) tunes and
/// adds rows, the game host (platform_app, <see cref="CardBotSettingsStore"/>) only reads them.
/// </summary>
public sealed class CardBotSettingsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_card_game_has_a_row_turned_off_with_the_owners_defaults()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var rows = await new CardBotSettingsStore(db.App).ReadAsync(Ct);

        Assert.Equal([1, 2, 4, 5, 6, 7, 8], rows.Select(row => (int)row.GameId));

        // Poker's bots buy deeper than the common defaults, which would come up against the table's own least of 40 stakes (V111).
        Assert.Equal(((short)60, (short)200), rows.Where(row => row.GameId == 6).Select(row => (row.BuyInMinStakes, row.BuyInMaxStakes)).Single());
        Assert.All(rows, row =>
        {
            Assert.False(row.Enabled);
            Assert.Equal(8, row.BotsPerTable);
            Assert.Equal((600, 5000), (row.ThinkMinMs, row.ThinkMaxMs));
            Assert.Equal(3, row.Skill);
            Assert.Equal((500_000L, (short)1, 0L), (row.LossCap, row.RecoveryMode, row.RecoveryExit));
            Assert.True(row.RecoverWithPeopleOnly);
            Assert.Equal((null, null), (row.StakeMin, row.StakeMax));
            Assert.Equal(40, row.ListPeak);
            Assert.Equal(((short)25, true, true), (row.GivePercent, row.GiveAuto, row.WinDeals));
        });
    }

    [Fact]
    public async Task The_database_refuses_settings_out_of_bounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        foreach (var set in new[]
        {
            "think_min_ms = 0",
            "think_min_ms = 3000, think_max_ms = 2000",
            "bots_per_table = 9",
            "skill = 4",
            "recovery_mode = 3",
            "loss_cap = 500000, recovery_exit = -500000",
            "stake_min = 1000, stake_max = 500",
            "list_peak = 501",
            "give_percent = 101",
            "give_percent = -1",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.Admin, $"UPDATE game.card_bot_settings SET {set} WHERE game_id = 1"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_admin_role_tunes_and_adds_rows_and_the_host_role_only_reads()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var host = new CardBotSettingsStore(db.App);

        await ExecuteAsync(backoffice, "UPDATE game.card_bot_settings SET enabled = true, think_min_ms = 800, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 1");
        var tienLen = (await host.ReadAsync(Ct)).Single(row => row.GameId == 1);
        Assert.Equal((true, 800), (tienLen.Enabled, tienLen.ThinkMinMs));

        // How much of its rounds a game gives away (V098) reaches the host as the admin sets it.
        await ExecuteAsync(backoffice, "UPDATE game.card_bot_settings SET give_percent = 40, give_auto = false, win_deals = false, updated_by = 'admin:smokeadmin', updated_at = now() WHERE game_id = 1");
        tienLen = (await host.ReadAsync(Ct)).Single(row => row.GameId == 1);
        Assert.Equal(((short)40, false, false), (tienLen.GivePercent, tienLen.GiveAuto, tienLen.WinDeals));

        // A card game without a row gets one from the admin host, the defaults filling it.
        await ExecuteAsync(db.Admin, "DELETE FROM game.card_bot_settings WHERE game_id = 8");
        await ExecuteAsync(backoffice, "INSERT INTO game.card_bot_settings (game_id, updated_by) VALUES (8, 'admin:smokeadmin')");
        Assert.Equal(500_000, (await host.ReadAsync(Ct)).Single(row => row.GameId == 8).LossCap);

        foreach (var (source, sql) in new[]
        {
            (backoffice, "UPDATE game.card_bot_settings SET game_id = 3 WHERE game_id = 1"),
            (backoffice, "DELETE FROM game.card_bot_settings WHERE game_id = 1"),
            (db.App, "UPDATE game.card_bot_settings SET enabled = true WHERE game_id = 2"),
            (db.App, "UPDATE game.card_bot_settings SET give_percent = 90 WHERE game_id = 2"),
        })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(source, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
