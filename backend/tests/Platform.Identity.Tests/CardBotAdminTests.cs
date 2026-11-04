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
        Assert.Equal([1, 2, 4, 5, 6, 7, 8], settings.Select(row => (int)row.GameId));
        Assert.Equal(new CardBotReserveSummary(2, 25_000_000), await admin.ReserveAsync(Ct));

        var tienLen = settings[0] with { Enabled = true, BotsPerTable = 3, ThinkMinMs = 800, ThinkMaxMs = 3_000, ListPeak = 120 };
        Assert.Equal(CardBotSetResult.Ok, await admin.SetAsync(tienLen, actor, "smokeadmin", Ip, Ct));
        var stored = (await admin.SettingsAsync(Ct))[0];
        Assert.Equal((true, (short)3, 800, 3_000, (short)120), (stored.Enabled, stored.BotsPerTable, stored.ThinkMinMs, stored.ThinkMaxMs, stored.ListPeak));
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
