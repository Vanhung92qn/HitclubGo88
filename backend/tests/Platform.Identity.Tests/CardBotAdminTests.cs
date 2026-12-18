using System.Net;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's card-game bots over V094 on a real PostgreSQL (docs/THIET-KE-BOT-GAME-BAI.md §7.1), as backoffice_app:
/// every card game's row and the reserve at a glance; one game's settings written with its audit line; a value out of bounds
/// refused by the database with nothing changed; a game that is no card game refused.
/// </summary>
public sealed class CardBotAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_admin_reads_every_card_games_bots_and_sets_one_audited_within_the_databases_bounds()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.Service.ProvisionBotAsync("adminbot0001", "adminbotsh01", 20_000_000, Ct);
        await h.Service.ProvisionBotAsync("adminbot0002", "adminbotsh02", 5_000_000, Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var admin = new CardBotAdmin(backoffice);
        var actor = await InsertAdminAsync(h);

        var settings = await admin.SettingsAsync(Ct);
        Assert.Equal([1, 2, 4, 5, 6, 7, 8, 603, 604, 2001, 2002, 2004, 2005, 2007, 2008, 3001], settings.Select(row => (int)row.GameId));
        Assert.Equal(new CardBotReserveSummary(2, 25_000_000), await admin.ReserveAsync(Ct));

        // Two bots seat none at the peak (the reserve keeps 10 for the other games): enabling the game seats none.
        var tienLen = settings[0] with { Enabled = true, BotsPerTable = 3, ThinkMinMs = 800, ThinkMaxMs = 3_000, ListPeak = 0 };
        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(tienLen, actor, "smokeadmin", Ip, Ct));
        var stored = (await admin.SettingsAsync(Ct))[0];
        Assert.Equal((true, (short)3, 800, 3_000, (short)0), (stored.Enabled, stored.BotsPerTable, stored.ThinkMinMs, stored.ThinkMaxMs, stored.ListPeak));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'card.bots.set' AND target = 'game:1'"));
        Assert.Equal("admin:smokeadmin", await h.Db.ScalarAsync<string>("SELECT updated_by FROM game.card_bot_settings WHERE game_id = 1"));

        // What the bots give away (V098): saved with the rest, audited, and bounded by the database.
        var giving = stored with { GivePercent = 60, GiveAuto = false, WinDeals = false };
        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(giving, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(giving, (await admin.SettingsAsync(Ct))[0]);
        Assert.Equal(CardBotSetResult.OutOfBounds, await admin.SetAsync(giving with { GivePercent = 101 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(giving, (await admin.SettingsAsync(Ct))[0]);
        Assert.Equal("60", await h.Db.ScalarAsync<string>("SELECT detail->>'givePercent' FROM audit.event WHERE action = 'card.bots.set' AND target = 'game:1' ORDER BY id DESC LIMIT 1"));

        // Never 0 ms of thought: the database refuses it, and Sâm's row is as it was.
        var sam = settings[1];
        Assert.Equal(CardBotSetResult.OutOfBounds, await admin.SetAsync(sam with { Enabled = true, ThinkMinMs = 0 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(sam, (await admin.SettingsAsync(Ct))[1]);

        Assert.Equal(CardBotSetResult.NotACardGame, await admin.SetAsync(sam with { GameId = 100 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(2L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'card.bots.set'"));
    }

    [Fact]
    public async Task A_change_that_seats_more_bots_than_the_reserve_has_is_refused_and_a_lower_one_always_lands()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        for (var i = 0; i < 30; i++)
        {
            Assert.True((await h.Service.ProvisionBotAsync($"reservebot{i:00}", $"reservenm{i:000}", 20_000_000, Ct)).Succeeded);
        }

        // V764 and V765 turn the generation-B games' bots on; this test counts from no game on.
        await using (var off = h.Db.Admin.CreateCommand("UPDATE game.card_bot_settings SET enabled = false"))
        {
            await off.ExecuteNonQueryAsync(Ct);
        }

        // Each bot made with a login, live on the identity's clock (the worker's BotLoginKeeper keeps it so).
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var admin = new CardBotAdmin(backoffice, h.Clock);
        var actor = await InsertAdminAsync(h);
        var settings = await admin.SettingsAsync(Ct);

        // 30 bots with a live login leave the card games 20 at the peak (10 kept for the other games).
        Assert.Equal(30, (await new BotAdmin(backoffice, h.Clock).WalletsAsync(TimeSpan.FromDays(7), Ct)).Live);
        Assert.Equal(20, CardBotAdmin.Room(30));
        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(settings[0] with { Enabled = true, ListPeak = 15 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardBotSetResult.OverReserve, await admin.SetAsync(settings[1] with { Enabled = true, ListPeak = 6 }, actor, "smokeadmin", Ip, Ct));
        Assert.False((await admin.SettingsAsync(Ct))[1].Enabled);

        // Over the reserve already (fewer bots now): lowering a game still lands.
        await using (var gone = h.Db.Admin.CreateCommand("UPDATE identity.login SET revoked_at = now(), revoke_reason = 1 WHERE player_id IN (SELECT id FROM identity.player WHERE kind = 2 ORDER BY id LIMIT 20)"))
        {
            await gone.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(settings[0] with { Enabled = true, ListPeak = 12 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(CardBotSetResult.OverReserve, await admin.SetAsync(settings[0] with { Enabled = true, ListPeak = 13 }, actor, "smokeadmin", Ip, Ct));
        Assert.Equal((short)12, (await admin.SettingsAsync(Ct))[0].ListPeak);
    }

    /// <summary>
    /// A card game with no row — V094 seeded the games known then; one added since has none until a save makes it —: the page gets the
    /// row the database would make for it, the columns' own defaults (held here to the database's by making one), and saving it makes
    /// that row, with its audit line.
    /// </summary>
    [Fact]
    public async Task A_card_game_with_no_row_is_shown_as_the_row_the_database_would_make_and_saving_it_makes_that_row()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var admin = new CardBotAdmin(backoffice);
        var actor = await InsertAdminAsync(h);

        // Every card game of today has its row (V765 made the last two): Tiến Lên 2001's and 3001's taken away stand for games added later.
        Assert.Empty(await admin.UnstoredAsync(Ct));
        await using (var taken = h.Db.Admin.CreateCommand("DELETE FROM game.card_bot_settings WHERE game_id IN (2001, 3001)"))
        {
            Assert.Equal(2, await taken.ExecuteNonQueryAsync(Ct));
        }

        // Every card game is a row or an unstored one, never both; some have none.
        var stored = (await admin.SettingsAsync(Ct)).Select(row => row.GameId).ToList();
        var unstored = await admin.UnstoredAsync(Ct);
        Assert.True(unstored.Count >= 2, $"Card games with no row: {unstored.Count}.");
        Assert.Equal(await CardGamesAsync(h), stored.Concat(unstored.Select(row => row.GameId)).Order());
        Assert.All(unstored, row => Assert.Equal(CardBotAdmin.Unstored(row.GameId), row));

        // The defaults are the database's own: a row made from the game alone reads back as the one shown for it.
        var first = unstored[0];
        await using (var insert = backoffice.CreateCommand($"INSERT INTO game.card_bot_settings (game_id, updated_by) VALUES ({first.GameId}, 'admin:smokeadmin')"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(first, (await admin.SettingsAsync(Ct)).Single(row => row.GameId == first.GameId));
        Assert.DoesNotContain(await admin.UnstoredAsync(Ct), row => row.GameId == first.GameId);

        // Saving one shown with no row makes its row as saved, audited.
        var last = unstored[^1] with { Enabled = true, BotsPerTable = 3, ListPeak = 0 };
        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(last, actor, "smokeadmin", Ip, Ct));
        Assert.Equal(last, (await admin.SettingsAsync(Ct)).Single(row => row.GameId == last.GameId));
        Assert.DoesNotContain(await admin.UnstoredAsync(Ct), row => row.GameId == last.GameId);
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM audit.event WHERE action = 'card.bots.set' AND target = 'game:{last.GameId}'"));
    }

    private static async Task<List<short>> CardGamesAsync(IdentityHarness h)
    {
        await using var command = h.Db.Admin.CreateCommand("SELECT game_id FROM game.card_game ORDER BY game_id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var games = new List<short>();
        while (await reader.ReadAsync(Ct))
        {
            games.Add(reader.GetInt16(0));
        }

        return games;
    }

    private static async Task<long> InsertAdminAsync(IdentityHarness h)
    {
        await using var insert = h.Db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForCardTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
