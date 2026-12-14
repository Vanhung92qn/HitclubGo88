using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What bounds a statement on a connection that died without a reset (review P5.6 round 3, D3-1): the pool's connect
/// timeout, and a command timeout of its own on each statement that must answer within seconds
/// (<see cref="BoundedStatements"/>). These tests pin the two settings where they are made; what they add up to on a dead
/// connection is measured — <see cref="DeadConnectionMeasurements"/> — not asserted: it is Npgsql's timeouts being waited
/// out, in seconds of real time.
/// </summary>
public sealed class BoundedStatementsTests(PostgresFixture fixture)
{
    /// <summary>The wait of a test for a statement to give up on its own: several times the longest of the timeouts it pins.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When the SERVER ends a statement of the two-second kind in these tests, and one of the five-second kind: far
    /// enough past the statement's own timeout that only a stalled test process could confuse the two, and short of
    /// the pool's thirty seconds. A statement that ends by the server's timeout (57014) was not bounded as it says —
    /// it carries a longer timeout, or none: told by the exception it ends with, not by a stopwatch.
    /// </summary>
    private static readonly TimeSpan ServerEndsQuick = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ServerEndsBalanceRead = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_pool_connects_within_three_seconds_unless_its_connection_string_says_otherwise()
    {
        const string Deployed = "Host=postgres;Database=platform;Username=platform_app;Password=secret;Maximum Pool Size=40;GSS Encryption Mode=Disable";

        var pooled = new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(Deployed));

        Assert.Equal(3, pooled.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(3), DatabaseServiceCollectionExtensions.ConnectTimeout);
        // Nothing else moves: the statements that may take long keep Npgsql's thirty seconds.
        Assert.Equal(30, pooled.CommandTimeout);
        Assert.Equal(2_000, pooled.CancellationTimeout);
        Assert.False(pooled.NoResetOnClose);
        Assert.Equal(("postgres", "platform", "platform_app", "secret", 40), (pooled.Host, pooled.Database, pooled.Username, pooled.Password, pooled.MaxPoolSize));
        // Its own, when it names one — also when the one it names is Npgsql's default.
        Assert.Equal(7, new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(Deployed + ";Timeout=7")).Timeout);
        Assert.Equal(15, new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(Deployed + ";Timeout=15")).Timeout);
    }

    [Fact]
    public async Task Every_host_builds_its_pool_with_the_platforms_defaults()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = db.AppConnectionString })
            .Build();
        await using var services = new ServiceCollection().AddPlatformDatabase(configuration).BuildServiceProvider();

        var source = services.GetRequiredService<NpgsqlDataSource>();

        Assert.Equal(3, new NpgsqlConnectionStringBuilder(source.ConnectionString).Timeout);
        await using var command = source.CreateCommand("SELECT 1");
        Assert.Equal(1, await command.ExecuteScalarAsync(Ct));
    }

    /// <summary>
    /// The lease's three statements, the two reads of a driver's turn and the two reads of a game's switch give up after
    /// their own two seconds: here they wait behind a lock, with a token nobody cancels, on a pool that itself gives up
    /// nothing (no command timeout, no lock timeout) and whose SERVER ends a statement only after fifteen seconds — so
    /// what ends each of them is its own timeout, and a statement bounded at fifteen seconds or more, or not at all,
    /// ends differently: by the server's 57014, which is not what <see cref="AssertGaveUpAsync"/> takes (review P5.6
    /// round 4, D4-5: "within thirty seconds" let a statement bounded at twenty pass, and no test touched the switch's
    /// reads). A read that carries no timeout is still waiting when they have all ended.
    /// </summary>
    [Fact]
    public async Task The_lease_statements_the_reads_of_a_drivers_turn_and_the_switch_reads_give_up_after_their_own_two_seconds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        await world.OpenAsync(lease, Ct);
        await using var source = GivingUpOnlyWhenTheServerDoes(db, ServerEndsQuick);
        var store = new TaiXiuRoundStore(source, TestDatabase.LedgerOver(source), TimeProvider.System, TaiXiuClassicGame.GameId);
        var switches = new GameSwitchStore(source);
        Assert.Equal(TimeSpan.FromSeconds(2), TaiXiuRoundStore.QuickStatement);

        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockThem = new NpgsqlCommand("LOCK TABLE game.lease, game.round, game.game_switch IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockThem.ExecuteNonQueryAsync(Ct);
        }

        var unbounded = store.ReadHistoryAsync(10, Ct);
        Task[] bounded =
        [
            store.RenewLeaseAsync(lease, TimeSpan.FromSeconds(10), Ct),
            store.OfferLeaseAsync(lease, Ct),
            store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromSeconds(10), Ct),
            store.ReadLatestRoundAsync(Ct),
            store.ReadStandingAsync(Ct),
            switches.ReadAsync(TaiXiuClassicGame.GameId, Ct),
            switches.ReadStatusAsync(TaiXiuClassicGame.GameId, Ct),
        ];

        foreach (var statement in bounded)
        {
            await AssertGaveUpAsync(statement);
        }

        Assert.False(unbounded.IsCompleted, "A read without a timeout of its own was cut short.");
        await held.RollbackAsync(Ct);
        Assert.NotNull(await unbounded.WaitAsync(Patience, Ct));
        // Nothing was applied by the statements that gave up: the lease is as it was.
        var standing = await world.Store.ReadStandingAsync(Ct);
        Assert.True(standing.IsHeldAs(lease));
        Assert.False(standing.Offered);
    }

    /// <summary>The four reads of balances for a screen, the same way: five seconds of their own.</summary>
    [Fact]
    public async Task A_read_of_balances_gives_up_after_its_own_five_seconds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(10_000, Ct);
        await using var source = GivingUpOnlyWhenTheServerDoes(db, ServerEndsBalanceRead);
        var ledger = TestDatabase.LedgerOver(source);
        Assert.Equal(TimeSpan.FromSeconds(5), PostgresLedger.BalanceRead);

        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockThem = new NpgsqlCommand("LOCK TABLE ledger.account, ledger.entry IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockThem.ExecuteNonQueryAsync(Ct);
        }

        Task[] reads =
        [
            ledger.ReadPlayerBalancesAsync([player.Id], Ct),
            ledger.ReadPlayerBalancesTouchedByAsync(1, Ct),
            ledger.FindBalanceAsync(AccountKind.PlayerMain, player.Id, Ct),
            ledger.GetBalanceAsync(player.Main, Ct),
        ];

        foreach (var read in reads)
        {
            await AssertGaveUpAsync(read);
        }
    }

    /// <summary>
    /// A pool of the runtime role on which nothing gives up on the CLIENT's side by itself (no command timeout) nor for a
    /// lock (no lock timeout), and whose sessions the SERVER cuts a statement of after <paramref name="serverEnds"/> —
    /// with its own error, 57014 (the role's own settings are 5 s for a lock and 30 s for a statement).
    /// </summary>
    private static NpgsqlDataSource GivingUpOnlyWhenTheServerDoes(TestDatabase db, TimeSpan serverEnds) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString)
        {
            CommandTimeout = 0,
            Options = $"-c lock_timeout=0 -c statement_timeout={(long)serverEnds.TotalMilliseconds}",
        }.ConnectionString);

    /// <summary>
    /// The statement ended on its OWN timeout — as a failure a caller takes for "try again" — not on anything else: an
    /// NpgsqlException around a TimeoutException. The server's statement timeout ends a statement as a PostgresException
    /// (57014), which has no such inner exception.
    /// </summary>
    private static async Task AssertGaveUpAsync(Task statement)
    {
        var gaveUp = await Assert.ThrowsAnyAsync<NpgsqlException>(() => statement.WaitAsync(Patience, Ct));
        Assert.IsType<TimeoutException>(gaveUp.InnerException);
        Assert.True(DatabaseErrors.IsTransient(gaveUp));
    }
}
