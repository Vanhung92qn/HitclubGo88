using System.Net;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin page "Bot & bàn ảo" on PostgreSQL, as the admin host's role (docs/THIET-KE-QUAN-LY-BOT.md §9): a save is the next version
/// of the one the page read, checked against every rule, held 90 s later, audited in the same transaction; a page that read an older
/// version is told so; a cancel lands only in time; the stock readers (V442) see the bots and the crowd's names as the hosts do.
/// </summary>
public sealed class BotAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_save_is_the_next_version_checked_held_later_and_audited()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var bots = new BotAdmin(backoffice, TimeProvider.System);
        var actor = await InsertAdminAsync(h);

        // The newest version the migrations left — 1 with the seed alone, more once a new game's migration added one (§16).
        var seed = (await bots.VersionsAsync(5, Ct))[0].Settings;
        var n = seed.Version;
        var bauCua = seed.Of(16)!;

        // 16's guests a little thinner at night: no name moves, the page says so; saved as the next version, held 90 s on.
        var thinner = bauCua with { Day = [.. bauCua.Day.Select(value => (short)(value * 9 / 10))] };
        var saved = await bots.SaveAsync(n, [thinner], null, "đêm thưa hơn", actor, "owner", Ip, Ct);
        Assert.Equal(BotSettingsSaveOutcome.Saved, saved.Outcome);
        Assert.Equal(n + 1, saved.Version);
        var dbNow = await h.Db.ScalarAsync<DateTime>("SELECT now()");
        Assert.InRange((saved.EffectiveAt!.Value - new DateTimeOffset(dbNow, TimeSpan.Zero)).TotalSeconds, 85, 95);
        Assert.Equal(1L, await h.Db.ScalarAsync<long>($"SELECT count(*) FROM audit.event WHERE action = 'bots.settings.save' AND target = 'version:{n + 1}'"));
        Assert.Equal("day", await h.Db.ScalarAsync<string>("SELECT detail->'changes'->0->>'Knob' FROM audit.event WHERE action = 'bots.settings.save'"));
        var stored = (await bots.VersionsAsync(5, Ct))[0].Settings;
        Assert.Equal(thinner.Day, stored.Of(16)!.Day);
        Assert.Equal(seed.Games.Count, stored.Games.Count);

        // A page that read the version before is told another save landed.
        Assert.Equal(BotSettingsSaveOutcome.Conflict, (await bots.SaveAsync(n, [thinner], null, null, actor, "owner", Ip, Ct)).Outcome);

        // Over the rules (the places take more than half the names): nothing written.
        var greedy = bauCua with { Guests = new CrowdPlace(20_000, 20) };
        var refused = await bots.SaveAsync(n + 1, [greedy], null, null, actor, "owner", Ip, Ct);
        Assert.Equal(BotSettingsSaveOutcome.Refused, refused.Outcome);
        Assert.NotEmpty(refused.Problems);
        Assert.Equal(n + 1, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.bot_settings_version"));

        // Nothing changed: nothing written.
        Assert.Equal(BotSettingsSaveOutcome.Unchanged, (await bots.SaveAsync(n + 1, [thinner], null, null, actor, "owner", Ip, Ct)).Outcome);

        // The saved version waits for its time: it can be cancelled once, then the chain goes on from it with the content before it.
        Assert.True(await bots.CancelAsync(n + 1, actor, "owner", Ip, Ct));
        Assert.False(await bots.CancelAsync(n + 1, actor, "owner", Ip, Ct));
        Assert.True((await bots.VersionsAsync(5, Ct))[0].Cancelled);
        var after = await bots.SaveAsync(n + 1, [bauCua with { BetPercent = 60 }], null, null, actor, "owner", Ip, Ct);
        Assert.Equal(n + 2, after.Version);
        var third = (await bots.VersionsAsync(5, Ct))[0].Settings;
        Assert.Equal(seed.Of(16)!.Day, third.Of(16)!.Day);
        Assert.Equal((short?)60, third.Of(16)!.BetPercent);
    }

    [Fact]
    public async Task The_stock_readers_see_the_bots_and_the_crowds_names_as_the_hosts_do()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var names = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            var made = await h.Service.ProvisionBotAsync($"stockbot{i:0000}", $"stocknm{i:00000}", 30_000_000, Ct);
            Assert.True(made.Succeeded, $"bot {i}: {made.Error}");
            names.Add(made.Value);
        }

        // One of them becomes a crowd name: a name, no longer a wallet bot.
        await using (var kind = h.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {names[2]}"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var bots = new BotAdmin(backoffice, TimeProvider.System);

        Assert.Equal([names[2]], (await bots.CrowdNamesAsync(Ct)).Select(name => name.Id));

        var wallets = await bots.WalletsAsync(TimeSpan.FromDays(7), Ct);
        Assert.Equal(3, wallets.Total);
        Assert.Equal(90_000_000, wallets.Coins);
        Assert.Equal(0, wallets.BusyBots);
        Assert.Equal(3, wallets.Bands.Single(band => band.Least == 20_000_000).Bots);

        var pools = await bots.CrowdPoolsAsync(Ct);
        Assert.NotNull(pools.Settings);
        Assert.Equal(100, pools.Settings!.Value.GetProperty("game_id").GetInt32());
    }

    [Fact]
    public async Task Tai_Xius_crowd_numbers_are_set_within_the_tables_bounds_and_audited()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var bots = new BotAdmin(backoffice, TimeProvider.System);
        var actor = await InsertAdminAsync(h);
        short[] hourly = [.. Enumerable.Range(0, 24).Select(hour => (short)(40 + hour))];

        Assert.True(await bots.SetCrowdAsync(1_800, hourly, 5, actor, "owner", Ip, Ct));
        Assert.Equal(1_800, await h.Db.ScalarAsync<int>("SELECT peak_bettors FROM game.crowd_settings WHERE game_id = 100"));
        Assert.Equal((short)63, await h.Db.ScalarAsync<short>("SELECT hourly_percent[24] FROM game.crowd_settings WHERE game_id = 100"));
        Assert.Equal("admin:owner", await h.Db.ScalarAsync<string>("SELECT changed_by FROM game.crowd_settings WHERE game_id = 100"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'bots.crowd.set'"));

        // Out of the table's bounds (at most 20 big entries): refused, nothing changed, nothing audited.
        Assert.False(await bots.SetCrowdAsync(1_000, hourly, 21, actor, "owner", Ip, Ct));
        Assert.Equal(1_800, await h.Db.ScalarAsync<int>("SELECT peak_bettors FROM game.crowd_settings WHERE game_id = 100"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'bots.crowd.set'"));
    }

    private static async Task<long> InsertAdminAsync(IdentityHarness h)
    {
        await using var insert = h.Db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('owner', 'owner', 'AQAAAAIAAYagAAAAEPlaceholderHashForBotTestsOnly===', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
