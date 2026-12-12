using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The database's portal (V570, docs/cong/KE-HOACH-HITCLUB-GO88.md §5 step 1.1), on real PostgreSQL: stamped by the migration that creates it
/// with the portal the migrator's sessions name, written once whoever asks, read by the runtime roles alone; and the migrator's rule — another
/// portal's database is refused before anything is migrated, a database from before portals is sunwin's alone.
/// </summary>
public sealed class PortalStampTests(PostgresFixture fixture)
{
    private static readonly Portal Original = Portal.Parse(null);
    private static readonly Portal Hitclub = Portal.Parse("hitclub");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_database_migrated_without_the_migrator_is_the_original_portals_and_its_stamp_never_changes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var stamp = await db.ScalarAsync<string>("SELECT name || ' ' || stamped_at::text FROM platform.portal");

        Assert.Equal(Portal.Original, await PortalStamp.ReadAsync(db.App, Ct));

        // Written once, whoever asks — the owner, a superuser here, included.
        foreach (var (sql, trigger) in new[]
                 {
                     ("UPDATE platform.portal SET name = 'hitclub'", "trg_portal_written_once"),
                     ("DELETE FROM platform.portal", "trg_portal_written_once"),
                     ("TRUNCATE platform.portal", "trg_portal_never_truncated"),
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.Admin, sql));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
            Assert.Equal(trigger, refused.ConstraintName);
        }

        // One row at most, and a name that is no portal's is refused even where the row would conflict: the CHECK runs first.
        var second = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.Admin, "INSERT INTO platform.portal (id, name) VALUES (false, 'hitclub')"));
        Assert.Equal("portal_id_check", second.ConstraintName);
        var noName = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(db.Admin, "INSERT INTO platform.portal (name) VALUES ('Hit Club') ON CONFLICT (id) DO NOTHING"));
        Assert.Equal("portal_name_check", noName.ConstraintName);
        Assert.Equal(0, await ExecuteAsync(db.Admin, "INSERT INTO platform.portal (name) VALUES ('hitclub') ON CONFLICT (id) DO NOTHING"));

        Assert.Equal(stamp, await db.ScalarAsync<string>("SELECT name || ' ' || stamped_at::text FROM platform.portal"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM platform.portal"));
    }

    [Fact]
    public async Task The_runtime_roles_read_the_stamp_write_nothing_of_it_and_no_other_role_reads_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "true true false false false false",
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ',
                       has_table_privilege('platform_app', 'platform.portal', 'SELECT')::text,
                       has_table_privilege('backoffice_app', 'platform.portal', 'SELECT')::text,
                       has_table_privilege('platform_app', 'platform.portal', 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')::text,
                       has_table_privilege('backoffice_app', 'platform.portal', 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')::text,
                       has_table_privilege('live_monitor_reader', 'platform.portal', 'SELECT')::text,
                       has_schema_privilege('public', 'platform', 'USAGE')::text)
                """));

        // As the hosts read it: the game hosts, the api and the worker as platform_app, the admin host as backoffice_app.
        Assert.Equal(Portal.Original, await PortalStamp.ReadAsync(db.App, Ct));
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        Assert.Equal(Portal.Original, await PortalStamp.ReadAsync(backoffice, Ct));
        var write = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "UPDATE platform.portal SET name = 'hitclub'"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, write.SqlState);
    }

    [Fact]
    public async Task V570_stamps_the_portal_the_migrators_sessions_name()
    {
        await fixture.WithMigrationsPendingAfterAsync(MigrationBefore(PortalStamp.MigrationId), async owner =>
        {
            // The migrator's pool, as Platform.Migrator makes it: every session of it names the portal.
            var database = await ScalarAsync<string>(owner, "SELECT current_database()");
            var server = Environment.GetEnvironmentVariable("ConnectionStrings__PlatformTest")!;
            var ownerString = new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;
            await using var migrator = NpgsqlDataSource.Create(PortalStamp.ForMigrator(ownerString, Hitclub));
            Assert.Equal("hitclub", await ScalarAsync<string>(migrator, $"SELECT current_setting('{PortalStamp.SessionSetting}')"));

            await using var services = new ServiceCollection().AddDbContext<PlatformDbContext>(options => options.UseNpgsql(migrator)).BuildServiceProvider();
            await LiveMigration.ApplyAsync(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger.Instance, Ct);

            Assert.Equal("hitclub", await PortalStamp.ReadAsync(owner, Ct));
            Assert.Contains(PortalStamp.MigrationId, await HistoryAsync(owner));
        });
    }

    [Fact]
    public async Task A_database_from_before_portals_is_migrated_by_the_original_portals_migrator_alone()
    {
        await fixture.WithMigrationsPendingAfterAsync(MigrationBefore(PortalStamp.MigrationId), async owner =>
        {
            var history = await HistoryAsync(owner);
            Assert.NotEmpty(history);
            Assert.DoesNotContain(PortalStamp.MigrationId, history);

            var refusal = await PortalStamp.RefusalBeforeMigratingAsync(owner, Hitclub, history, Ct);
            Assert.NotNull(refusal);
            Assert.Contains("from before portals", refusal, StringComparison.Ordinal);
            Assert.Null(await PortalStamp.RefusalBeforeMigratingAsync(owner, Original, history, Ct));
            Assert.Equal(history, await HistoryAsync(owner));
        });
    }

    [Fact]
    public async Task Past_V570_the_stamp_decides_and_an_empty_stamp_is_refused_by_every_portal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var history = await HistoryAsync(db.Admin);
        Assert.Contains(PortalStamp.MigrationId, history);

        Assert.Null(await PortalStamp.RefusalBeforeMigratingAsync(db.Admin, Original, history, Ct));
        var refusal = await PortalStamp.RefusalBeforeMigratingAsync(db.Admin, Hitclub, history, Ct);
        Assert.Equal("the database belongs to the portal 'sunwin', this process to 'hitclub' (Platform:Portal).", refusal);

        // A state no role reaches: the owner takes the triggers off to empty it. Nobody may run on it then — not even the original portal.
        await ExecuteAsync(
            db.Admin,
            """
            BEGIN;
            ALTER TABLE platform.portal DISABLE TRIGGER trg_portal_written_once;
            DELETE FROM platform.portal;
            ALTER TABLE platform.portal ENABLE TRIGGER trg_portal_written_once;
            COMMIT;
            """);
        Assert.Null(await PortalStamp.ReadAsync(db.App, Ct));
        Assert.NotNull(await PortalStamp.RefusalBeforeMigratingAsync(db.Admin, Original, history, Ct));
        Assert.NotNull(PortalStamp.RefusalOf(Original, null));
    }

    [Fact]
    public async Task A_new_database_is_any_portals_and_its_check_reads_nothing()
    {
        // A pool whose every connection would fail: the rule decides on the empty history alone.
        await using var nowhere = NpgsqlDataSource.Create("Host=unused.invalid;Database=unused;Username=unused");

        Assert.Null(await PortalStamp.RefusalBeforeMigratingAsync(nowhere, Hitclub, [], Ct));
        Assert.Null(await PortalStamp.RefusalBeforeMigratingAsync(nowhere, Original, [], Ct));
    }

    [Fact]
    public async Task A_database_this_version_never_migrated_has_no_portal_and_is_refused()
    {
        await fixture.WithMigrationsPendingAfterAsync(MigrationBefore(PortalStamp.MigrationId), async owner =>
        {
            var refused = await Assert.ThrowsAsync<PortalRefusedException>(() => PortalStamp.ReadAsync(owner, Ct));
            Assert.Contains("V570", refused.Reason, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_command_runs_on_its_portals_database_alone_and_is_refused_when_it_cannot_tell()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Null(await CommandRefusalAsync(db.AppConnectionString, null));
        Assert.Equal(
            "the database belongs to the portal 'sunwin', this process to 'hitclub' (Platform:Portal).",
            await CommandRefusalAsync(db.AppConnectionString, "hitclub"));
        // Closed when it cannot tell, in one line and never a crash: a portal that is no name, a database that does not answer.
        Assert.Contains(Portal.ConfigurationKey, await CommandRefusalAsync(db.AppConnectionString, "Hit Club"), StringComparison.Ordinal);
        Assert.StartsWith(
            "the database's portal could not be read: ",
            await CommandRefusalAsync("Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=2", null),
            StringComparison.Ordinal);
        // No connection string: there is no database to be wrong about, and the command says on its own that it has none.
        Assert.Null(await CommandRefusalAsync(null, "hitclub"));
    }

    [Theory]
    [InlineData(null, "sunwin")]
    [InlineData("", "sunwin")]
    [InlineData("hitclub", "hitclub")]
    [InlineData("go88", "go88")]
    [InlineData("go", "go")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345", "abcdefghijklmnopqrstuvwxyz012345")]
    public void A_portals_name_is_a_lower_case_letter_then_letters_or_digits(string? configured, string name)
    {
        var portal = Portal.Parse(configured);

        Assert.Equal(name, portal.Name);
        Assert.Equal(name == Portal.Original, portal.OwnsThePortallessDatabase);
    }

    [Theory]
    [InlineData("Hitclub")]
    [InlineData("9club")]
    [InlineData("g")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
    [InlineData("hit club")]
    [InlineData("hit-club")]
    [InlineData("hít")]
    [InlineData(" sunwin")]
    public void Anything_else_stops_the_process_before_it_opens_a_connection(string configured)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Portal.Parse(configured));

        Assert.Contains(Portal.ConfigurationKey, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_migrators_connection_string_names_the_portal_and_keeps_what_it_had()
    {
        var plain = new NpgsqlConnectionStringBuilder(PortalStamp.ForMigrator("Host=db;Database=platform;Username=owner;Password=secret", Hitclub));
        Assert.Equal("-c platform.portal=hitclub", plain.Options);
        Assert.Equal("secret", plain.Password);
        Assert.Equal("platform", plain.Database);

        var withOptions = new NpgsqlConnectionStringBuilder(PortalStamp.ForMigrator("Host=db;Options=-c search_path=game", Hitclub));
        Assert.Equal("-c search_path=game -c platform.portal=hitclub", withOptions.Options);
    }

    /// <summary>What a worker's command is told, its configuration naming this connection string and this portal.</summary>
    private static Task<string?> CommandRefusalAsync(string? connectionString, string? portal) =>
        PortalStamp.RefusalForCommandAsync(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"ConnectionStrings:{DatabaseServiceCollectionExtensions.ConnectionStringName}"] = connectionString,
                    [Portal.ConfigurationKey] = portal,
                })
                .Build(),
            Ct);

    /// <summary>The migration just before <paramref name="id"/>, in the order EF applies them.</summary>
    private static string MigrationBefore(string id)
    {
        var all = typeof(EmbeddedSql).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Migration)) && !type.IsAbstract)
            .Select(type => type.GetCustomAttribute<MigrationAttribute>()?.Id)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToList();
        return all[all.IndexOf(id) - 1];
    }

    private static async Task<List<string>> HistoryAsync(NpgsqlDataSource owner)
    {
        await using var command = owner.CreateCommand("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1""");
        var history = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            history.Add(reader.GetString(0));
        }

        return history;
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<int> ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return await command.ExecuteNonQueryAsync(Ct);
    }
}
