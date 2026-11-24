using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The "Bot Telegram" page's service against real PostgreSQL, through the admin host's role (docs/THIET-KE-XAC-MINH-SDT.md §9, §16 point 10):
/// a token is checked and sealed before any SQL; each change is audited in its own transaction with the version or the switch, never the
/// token; the page shows "checking" — not the previous bot's name — until the worker checked the new version; a token the hosts' key does
/// not open says so; a host without the key seals nothing.
/// </summary>
public sealed class TelegramBotAdminTests(PostgresFixture fixture)
{
    private const string Token = "123456789:AAEtokentokentokentokentokentoken-_x";
    private const string Secret = "AAEtokentokentokentokentokentoken-_x";
    private const string NewToken = "555666777:AAEnewtokennewtokennewtokennewtoken_";

    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_token_is_sealed_audited_by_its_version_only_and_shown_as_checking_until_the_worker_checks_it()
    {
        await using var w = await World.CreateAsync(fixture);

        var empty = await w.Admin.ReadAsync(Ct);
        Assert.Equal(("no-token", false, false, true), (empty.Status, empty.Enabled, empty.HasToken, empty.HostHasKey));
        Assert.Equal(TelegramBotAdminOutcome.NoToken, await w.Admin.SetEnabledAsync(true, w.Actor, Ip, Ct));
        Assert.Equal(TelegramBotAdminOutcome.NotAToken, await w.Admin.SetTokenAsync("not a token at all", w.Actor, Ip, Ct));
        Assert.Equal(TelegramBotAdminOutcome.NotAToken, await w.Admin.SetTokenAsync(null, w.Actor, Ip, Ct));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'telegram.%'"));

        // Pasted with a line break: trimmed, sealed, a new version, the page says "checking".
        Assert.Equal(TelegramBotAdminOutcome.Done, await w.Admin.SetTokenAsync(" " + Token + "\n", w.Actor, Ip, Ct));
        var set = await w.Admin.ReadAsync(Ct);
        Assert.Equal(("checking", 1, (string?)null), (set.Status, set.Version, set.Username));
        Assert.Equal(Token, w.Sealer.Open((await w.Bots.ReadAsync(Ct)).SealedToken!));

        await w.Bots.RecordCheckAsync(1, 123456789, "lienhe_test_bot", null, Ct);
        Assert.Equal(("off", "lienhe_test_bot", 123456789L), Status(await w.Admin.ReadAsync(Ct)));
        Assert.Equal(TelegramBotAdminOutcome.Done, await w.Admin.SetEnabledAsync(true, w.Actor, Ip, Ct));
        Assert.Equal(("ok", "lienhe_test_bot", 123456789L), Status(await w.Admin.ReadAsync(Ct)));

        // A new token: the old bot's name is not shown while the new one is checked (the lead's point 3).
        Assert.Equal(TelegramBotAdminOutcome.Done, await w.Admin.SetTokenAsync(NewToken, w.Actor, Ip, Ct));
        Assert.Equal(("checking", (string?)null, (long?)null), Status(await w.Admin.ReadAsync(Ct)));

        // Audited in the change's own transaction: the version or the switch — never the token, nor its sealed bytes.
        Assert.Equal(
            ["telegram.bot.token {\"version\": 1}", "telegram.bot.switch {\"enabled\": true}", "telegram.bot.token {\"version\": 2}"],
            await w.AuditAsync());
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.event WHERE detail::text LIKE '%{Secret}%' OR detail::text LIKE '%123456789:%' OR detail::text LIKE '%\\\\x%'"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.telegram_bot WHERE position(convert_to('{Secret}', 'UTF8') IN token_sealed) > 0"));
    }

    [Fact]
    public async Task A_token_the_hosts_key_cannot_open_is_told_and_a_host_without_the_key_seals_nothing()
    {
        await using var w = await World.CreateAsync(fixture);
        await w.Admin.SetTokenAsync(Token, w.Actor, Ip, Ct);
        await w.Bots.RecordCheckAsync(1, null, null, TelegramPlayerBotService.KeyError, Ct);

        Assert.Equal("key", (await w.Admin.ReadAsync(Ct)).Status);

        var keyless = new TelegramBotAdmin(w.Backoffice, new TelegramTokenSealer(World.Options(null)));
        Assert.False((await keyless.ReadAsync(Ct)).HostHasKey);
        Assert.Equal(TelegramBotAdminOutcome.NoKey, await keyless.SetTokenAsync(NewToken, w.Actor, Ip, Ct));
        Assert.Equal(1, (await w.Bots.ReadAsync(Ct)).Version); // nothing written
    }

    private static (string Status, string? Username, long? BotId) Status(TelegramBotView view) => (view.Status, view.Username, view.BotId);

    private sealed class World : IAsyncDisposable
    {
        private World(TestDatabase db, long actor)
        {
            Db = db;
            Actor = actor;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Sealer = new TelegramTokenSealer(Options(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))));
            Admin = new TelegramBotAdmin(Backoffice, Sealer);
            Bots = new TelegramBotStore(db.App, TimeProvider.System);
        }

        public TestDatabase Db { get; }

        public long Actor { get; }

        public NpgsqlDataSource Backoffice { get; }

        public TelegramTokenSealer Sealer { get; }

        public TelegramBotAdmin Admin { get; }

        public TelegramBotStore Bots { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var db = await fixture.CreateDatabaseAsync();
            await using var insert = db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('tgadmin', 'tgadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return new World(db, (long)(await insert.ExecuteScalarAsync(Ct))!);
        }

        public static TelegramOptions Options(string? key) => TelegramOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
            .Build());

        public async Task<List<string>> AuditAsync()
        {
            await using var command = Db.Admin.CreateCommand(
                "SELECT action || ' ' || detail::text FROM audit.event WHERE action LIKE 'telegram.%' AND target = 'telegram_bot' AND actor_user_id = $1 ORDER BY id");
            command.Parameters.Add(new NpgsqlParameter { Value = Actor });
            var lines = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                lines.Add(reader.GetString(0));
            }

            return lines;
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
