using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// Real PostgreSQL for money tests (CLAUDE.md section 4: never an in-memory substitute).
/// Migrates a template database once per test run; every test gets a fresh copy of it.
/// </summary>
/// <remarks>
/// Without <c>ConnectionStrings__PlatformTest</c> the database tests are SKIPPED on a workstation — but when
/// <c>PLATFORM_REQUIRE_DATABASE=1</c> (set by the CI stack) a missing database is a FAILURE: a money test
/// suite that silently skipped itself would report green while proving nothing.
/// </remarks>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string AppRolePassword = "platform_app_test";
    public const string BackofficeRolePassword = "backoffice_app_test";
    public const string LiveMonitorRolePassword = "live_monitor_reader_test";

    /// <summary>
    /// Advisory-lock key held while a fixture changes CLUSTER-wide state: migrations alter the platform_app role, and the
    /// fixture sets its password. Several test assemblies share one cluster and run at once (the ledger and the identity
    /// tests); two concurrent ALTER ROLE of one role fail with XX000 "tuple concurrently updated", and every test of the
    /// losing assembly fails with it. Taken in the base database, which every assembly connects to.
    /// </summary>
    internal const long ClusterSetupLockKey = 0x504C_4154_464F_524D;

    private readonly SemaphoreSlim _createLock = new(1, 1);
    private string? _adminConnectionString;
    private string? _templateName;

    public async ValueTask InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__PlatformTest");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (Environment.GetEnvironmentVariable("PLATFORM_REQUIRE_DATABASE") == "1")
            {
                throw new InvalidOperationException(
                    "PLATFORM_REQUIRE_DATABASE=1 but ConnectionStrings__PlatformTest is not set: database tests must not be skipped here.");
            }

            return;
        }

        _adminConnectionString = connectionString;
        _templateName = $"platform_template_{Guid.NewGuid():N}";
        await ExecuteAsync(connectionString, $"CREATE DATABASE \"{_templateName}\"");

        await using var clusterLock = await LockClusterSetupAsync(connectionString);

        // Pooling off: CREATE DATABASE ... TEMPLATE fails while any connection to the template is open.
        var templateConnection = WithDatabase(connectionString, _templateName, pooling: false);
        var options = new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(templateConnection).Options;
        await using (var db = new PlatformDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        // Same code path as Platform.Migrator: if the SCRAM verifier were wrong, every runtime-role test would fail.
        await using (var owner = NpgsqlDataSource.Create(templateConnection))
        {
            await RuntimeRolePassword.SetAsync(owner, AppRolePassword, CancellationToken.None);
            // The admin host's login role (backoffice_app, V030), the same way, so the admin tests can connect as it.
            await RuntimeRolePassword.SetBackofficeAppAsync(owner, BackofficeRolePassword, CancellationToken.None);
            // The live monitor's read-only role (V355), so its tests can log in as it — still under the cluster setup lock.
            await RuntimeRolePassword.SetLiveMonitorReaderAsync(owner, LiveMonitorRolePassword, CancellationToken.None);
        }
    }

    /// <summary>
    /// Holds <see cref="ClusterSetupLockKey"/> until the returned connection is disposed (a session-level advisory lock
    /// ends with its session), so it is released even when the setup throws.
    /// </summary>
    private static async Task<NpgsqlConnection> LockClusterSetupAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock({ClusterSetupLockKey})", connection);
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    /// <summary>A fresh, migrated database for one test.</summary>
    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        if (_adminConnectionString is null || _templateName is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        var name = $"platform_test_{Guid.NewGuid():N}";
        await _createLock.WaitAsync();
        try
        {
            await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{name}\" TEMPLATE \"{_templateName}\"");
        }
        finally
        {
            _createLock.Release();
        }

        return new TestDatabase(
            name,
            _adminConnectionString,
            adminConnectionString: WithDatabase(_adminConnectionString, name, pooling: true),
            appConnectionString: AsAppRole(WithDatabase(_adminConnectionString, name, pooling: true)));
    }

    /// <summary>
    /// Runs every migration against a NEW, empty database of the test cluster, on the cluster as <paramref name="change"/>
    /// leaves it, then lets <paramref name="undo"/> restore it and drops the database; returns what the migration threw.
    /// For tests of what the migrations check about the cluster itself (roles are cluster-wide: they already exist here).
    /// The change, the migration and the undo all hold the cluster setup lock, as every fixture's own migration does: no
    /// other assembly's migration ever sees the cluster changed. Changed outside it, a membership given to platform_app for
    /// one test made the fixtures of the assemblies starting meanwhile refuse to migrate, and all their tests fail
    /// (2026-10-09: 628 at once).
    /// </summary>
    public async Task<Exception?> MigrateNewDatabaseWhileAsync(Func<NpgsqlDataSource, Task> change, Func<NpgsqlDataSource, Task> undo)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(undo);
        if (_adminConnectionString is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        var name = $"platform_migrate_{Guid.NewGuid():N}";
        await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{name}\"");
        await using var admin = NpgsqlDataSource.Create(_adminConnectionString);
        await using var clusterLock = await LockClusterSetupAsync(_adminConnectionString);
        try
        {
            await change(admin);
            try
            {
                var options = new DbContextOptionsBuilder<PlatformDbContext>()
                    .UseNpgsql(WithDatabase(_adminConnectionString, name, pooling: false))
                    .Options;
                await using var db = new PlatformDbContext(options);
                return await Record.ExceptionAsync(() => db.Database.MigrateAsync());
            }
            finally
            {
                await undo(admin);
            }
        }
        finally
        {
            await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
        }
    }

    /// <summary>
    /// A NEW database migrated only up to <paramref name="target"/>, handed to <paramref name="before"/> (as the owner) to
    /// hold rows of that time, then migrated to the latest and handed to <paramref name="after"/>; dropped at the end. For
    /// tests of what a migration does to rows that already exist.
    /// </summary>
    public async Task MigrateThroughAsync(string target, Func<NpgsqlDataSource, Task> before, Func<NpgsqlDataSource, Task> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (_adminConnectionString is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        var name = $"platform_through_{Guid.NewGuid():N}";
        await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{name}\"");
        var connectionString = WithDatabase(_adminConnectionString, name, pooling: false);
        try
        {
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(connectionString).Options;
            await using (var clusterLock = await LockClusterSetupAsync(_adminConnectionString))
            await using (var db = new PlatformDbContext(options))
            {
                await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(target);
            }

            await using (var owner = NpgsqlDataSource.Create(connectionString))
            {
                await before(owner);
            }

            await using (var clusterLock = await LockClusterSetupAsync(_adminConnectionString))
            await using (var db = new PlatformDbContext(options))
            {
                await db.Database.MigrateAsync();
            }

            await using (var owner = NpgsqlDataSource.Create(connectionString))
            {
                await after(owner);
            }
        }
        finally
        {
            await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
        }
    }

    /// <summary>
    /// A NEW database migrated only up to <paramref name="target"/>, handed to <paramref name="test"/> as its owner with
    /// the rest still to apply — for the tests of the migrator, which apply it their own way, beside sessions of their
    /// own. Dropped at the end. All of it holds the cluster setup lock, as every migration of the fixtures does.
    /// </summary>
    public async Task WithMigrationsPendingAfterAsync(string target, Func<NpgsqlDataSource, Task> test)
    {
        ArgumentNullException.ThrowIfNull(test);
        if (_adminConnectionString is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        var name = $"platform_pending_{Guid.NewGuid():N}";
        await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{name}\"");
        var connectionString = WithDatabase(_adminConnectionString, name, pooling: false);
        try
        {
            await using var clusterLock = await LockClusterSetupAsync(_adminConnectionString);
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(connectionString).Options;
            await using (var db = new PlatformDbContext(options))
            {
                await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(target);
            }

            await using var owner = NpgsqlDataSource.Create(connectionString);
            await test(owner);
        }
        finally
        {
            await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_adminConnectionString is not null && _templateName is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{_templateName}\" WITH (FORCE)");
        }

        _createLock.Dispose();
    }

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string WithDatabase(string connectionString, string database, bool pooling) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Database = database, Pooling = pooling }.ConnectionString;

    // Bounded pool: platform_app has a CONNECTION LIMIT, and test classes run in parallel.
    private static string AsAppRole(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Username = "platform_app",
            Password = AppRolePassword,
            MaxPoolSize = 20,
        }.ConnectionString;

    /// <summary>The admin host's login role (backoffice_app) against a test database — from its App connection string.</summary>
    public static string AsBackofficeRole(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Username = "backoffice_app",
            Password = BackofficeRolePassword,
            MaxPoolSize = 10,
        }.ConnectionString;
}
