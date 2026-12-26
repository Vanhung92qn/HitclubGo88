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
    /// How long <see cref="DropDatabaseAsync"/> lets a drop wait before it counts as hung: seven times the longest drop a full
    /// GameHost run made (41.7 s; see there).
    /// </summary>
    internal static readonly TimeSpan DropBound = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Advisory-lock key held while a fixture changes CLUSTER-wide state: migrations alter the platform_app role, and the
    /// fixture sets its password. Several test assemblies share one cluster and run at once (the ledger and the identity
    /// tests); two concurrent ALTER ROLE of one role fail with XX000 "tuple concurrently updated", and every test of the
    /// losing assembly fails with it. Taken in the base database, which every assembly connects to.
    /// </summary>
    internal const long ClusterSetupLockKey = 0x504C_4154_464F_524D;

    /// <summary>
    /// How long a fixture waits for <see cref="ClusterSetupLockKey"/>. The holder may be migrating a database from empty to
    /// any migration (a migrate-through test, an assembly's template), which takes a minute and more on a loaded machine;
    /// under Npgsql's default command timeout (30 s) the waiter failed instead: two migrate-through tests run side by side,
    /// the one that waited went red with "Timeout during reading attempt" in this lock (2026-12-14, Bắn Cá B2b), its own
    /// test never run. Finite, never 0 (Npgsql's "no timeout"): a lock that is never let go fails a test after this wait,
    /// named, instead of stalling the run. A constant in whole seconds, no remaining time computed, so it cannot round to 0.
    /// </summary>
    internal static readonly TimeSpan ClusterSetupLockWait = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _createLock = new(1, 1);
    private string? _adminConnectionString;
    private string? _templateName;
    private string? _readOnlyName;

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
    /// ends with its session), so it is released even when the setup throws. Waits for it at most
    /// <see cref="ClusterSetupLockWait"/>; past that the call fails, saying so.
    /// </summary>
    private static async Task<NpgsqlConnection> LockClusterSetupAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock({ClusterSetupLockKey})", connection)
            {
                CommandTimeout = (int)ClusterSetupLockWait.TotalSeconds,
            };
            await command.ExecuteNonQueryAsync();
            return connection;
        }
        catch (NpgsqlException e) when (e.InnerException is TimeoutException)
        {
            await connection.DisposeAsync();
            throw new TimeoutException(
                $"Waited {ClusterSetupLockWait} for the cluster setup lock ({ClusterSetupLockKey}): another fixture's setup or migrate-through held it all that time.",
                e);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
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
    /// The migrated database every test of the run shares that only READS what the migrations left: a list of grants, a row a case. A
    /// database of its own for each case cost seconds of the whole cluster's time: the 162 cases of BackofficeSchemaTests took eleven
    /// minutes on a loaded machine (2026-12-26). Made at the first call, dropped with the template. Its sessions are read only, so a test
    /// that writes fails here instead of changing what the next one reads; that one takes <see cref="CreateDatabaseAsync"/>.
    /// </summary>
    public async Task<TestDatabase> ReadOnlyDatabaseAsync()
    {
        if (_adminConnectionString is null || _templateName is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        await _createLock.WaitAsync();
        try
        {
            if (_readOnlyName is null)
            {
                var name = $"platform_readonly_{Guid.NewGuid():N}";
                await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{name}\" TEMPLATE \"{_templateName}\"");
                _readOnlyName = name;
            }
        }
        finally
        {
            _createLock.Release();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(WithDatabase(_adminConnectionString, _readOnlyName, pooling: true))
        {
            Options = "-c default_transaction_read_only=on",
        }.ConnectionString;
        return new TestDatabase(
            _readOnlyName,
            _adminConnectionString,
            adminConnectionString: connectionString,
            appConnectionString: AsAppRole(connectionString),
            dropOnDispose: false);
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
            await DropDatabaseAsync(_adminConnectionString, name);
        }
    }

    /// <summary>
    /// A NEW database migrated only up to <paramref name="target"/>, handed to <paramref name="before"/> (as the owner) to
    /// hold rows of that time, then migrated to <paramref name="end"/> — the latest when none is given — and handed to
    /// <paramref name="after"/>; then, when <paramref name="atLatest"/> is given, migrated to the latest and handed to it; dropped at
    /// the end. For tests of what a migration does to rows that already exist; a test of a migration that a later one changes again
    /// names that migration as its end, so that it keeps testing what it was written for.
    /// <para>
    /// <paramref name="atLatest"/> is where such a test reconciles. The reconciliation is code of the end of the stream: its catalog
    /// (<c>ReconciliationCatalog.CheckSets</c>) reads the tables of every game the code has, so a game added after <paramref name="end"/>
    /// makes it read a table that is not there yet (42P01) — every test that reconciled at its migration's own end failed so once the
    /// first game after it came in (Bát Môn's round table, 2026-12-17). Run at the latest, it reads the schema it was written for,
    /// over the rows the migration under test left.
    /// </para>
    /// </summary>
    public async Task MigrateThroughAsync(
        string target,
        Func<NpgsqlDataSource, Task> before,
        Func<NpgsqlDataSource, Task> after,
        string? end = null,
        Func<NpgsqlDataSource, Task>? atLatest = null)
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
                if (end is null)
                {
                    await db.Database.MigrateAsync();
                }
                else
                {
                    await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(end);
                }
            }

            await using (var owner = NpgsqlDataSource.Create(connectionString))
            {
                await after(owner);
            }

            if (atLatest is not null)
            {
                await using (var clusterLock = await LockClusterSetupAsync(_adminConnectionString))
                await using (var db = new PlatformDbContext(options))
                {
                    await db.Database.MigrateAsync();
                }

                await using (var owner = NpgsqlDataSource.Create(connectionString))
                {
                    await atLatest(owner);
                }
            }
        }
        finally
        {
            await DropDatabaseAsync(_adminConnectionString, name);
        }
    }

    /// <summary>
    /// <see cref="MigrateThroughAsync(string, Func{NpgsqlDataSource, Task}, Func{NpgsqlDataSource, Task}, string?, Func{NpgsqlDataSource, Task}?)"/>
    /// with a test's whole database at each end — the runtime role's ledger beside the owner — so that <paramref name="before"/> plays through
    /// the stores on the schema the migrations up to <paramref name="target"/> left, <paramref name="after"/> on what the rest made of it, up to
    /// <paramref name="end"/> (the latest when none is given), and <paramref name="atLatest"/>, when given, on the latest: where the test
    /// reconciles (why: <see cref="MigrateThroughAsync(string, Func{NpgsqlDataSource, Task}, Func{NpgsqlDataSource, Task}, string?, Func{NpgsqlDataSource, Task}?)"/>).
    /// The database is dropped once, at the end.
    /// </summary>
    public Task MigrateThroughWithStoresAsync(
        string target,
        Func<TestDatabase, Task> before,
        Func<TestDatabase, Task> after,
        string? end = null,
        Func<TestDatabase, Task>? atLatest = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return MigrateThroughAsync(
            target,
            owner => WithStoresAsync(owner, before),
            owner => WithStoresAsync(owner, after),
            end,
            atLatest is null ? null : owner => WithStoresAsync(owner, atLatest));
    }

    private async Task WithStoresAsync(NpgsqlDataSource owner, Func<TestDatabase, Task> test)
    {
        var name = new NpgsqlConnectionStringBuilder(owner.ConnectionString).Database!;
        await using var db = new TestDatabase(
            name,
            _adminConnectionString!,
            adminConnectionString: WithDatabase(_adminConnectionString!, name, pooling: true),
            appConnectionString: AsAppRole(WithDatabase(_adminConnectionString!, name, pooling: true)),
            dropOnDispose: false);
        await test(db);
    }

    /// <summary>
    /// A NEW database migrated only up to <paramref name="target"/>, handed to <paramref name="test"/> as its owner with
    /// the rest still to apply — for the tests of the migrator, which apply it their own way, beside sessions of their
    /// own. Dropped at the end. All of it holds the cluster setup lock, as every migration of the fixtures does.
    /// </summary>
    public Task WithMigrationsPendingAfterAsync(string target, Func<NpgsqlDataSource, Task> test)
    {
        ArgumentNullException.ThrowIfNull(target);
        return WithPendingAsync(target, test);
    }

    /// <summary>
    /// A NEW, empty database — no migration applied, no history table — handed to <paramref name="test"/> as its owner, for the tests of
    /// the migrator on a database it makes from nothing. Dropped at the end; all of it under the cluster setup lock, as
    /// <see cref="WithMigrationsPendingAfterAsync"/>.
    /// </summary>
    public Task WithNewDatabaseAsync(Func<NpgsqlDataSource, Task> test) => WithPendingAsync(target: null, test);

    private async Task WithPendingAsync(string? target, Func<NpgsqlDataSource, Task> test)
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
            if (target is not null)
            {
                var options = new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(connectionString).Options;
                await using var db = new PlatformDbContext(options);
                await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(target);
            }

            await using var owner = NpgsqlDataSource.Create(connectionString);
            await test(owner);
        }
        finally
        {
            await DropDatabaseAsync(_adminConnectionString, name);
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> holding the cluster setup lock, as every migration of the fixtures does — for a test that changes a
    /// role the migrations alter, even in a transaction it rolls back: the role's row it updates meanwhile is one a fixture's migration may
    /// update at the same time (XX000 "tuple concurrently updated", for the fixture).
    /// </summary>
    public async Task WithClusterSetupLockAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_adminConnectionString is null)
        {
            Assert.Skip("No PostgreSQL configured: set ConnectionStrings__PlatformTest to run database tests.");
        }

        await using var clusterLock = await LockClusterSetupAsync(_adminConnectionString);
        await action();
    }

    public async ValueTask DisposeAsync()
    {
        if (_adminConnectionString is not null && _templateName is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await DropDatabaseAsync(_adminConnectionString, _templateName);
            if (_readOnlyName is not null)
            {
                await DropDatabaseAsync(_adminConnectionString, _readOnlyName);
            }
        }

        _createLock.Dispose();
    }

    /// <summary>
    /// Drops a database of the test cluster, its sessions ended first (FORCE). PostgreSQL makes a DROP DATABASE force a checkpoint
    /// of the whole cluster and wait for it, then wait until every backend, the checkpointer among them, has let go of the dropped
    /// files: how long it takes is the cluster's, set by everything the tests running beside it wrote, never by the test whose
    /// database it is. Under Npgsql's default command timeout (30 s) a full GameHost run on the Windows test cluster had 23 drops
    /// cancelled in that wait (2026-12-13), each red in the cleanup of a test that had passed and each leaving its database behind,
    /// marked invalid (81 such in the cluster that day). In the next full run, under this bound, a once-a-second sample saw 488
    /// drops: half waited 11.9 s or more, 29 over 30 s, the longest 41.7 s; none failed and no database was left invalid.
    /// <see cref="DropBound"/> is no test's wait: it only makes a drop that hangs fail instead of stalling the run.
    /// </summary>
    internal static async Task DropDatabaseAsync(string connectionString, string name)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection)
        {
            CommandTimeout = (int)DropBound.TotalSeconds,
        };
        await command.ExecuteNonQueryAsync();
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
