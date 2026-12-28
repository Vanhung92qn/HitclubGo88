using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// What a run says about its own time (2026-11-07: a run after the Bắn Cá deploy was cut at thirty seconds and no line said where):
/// one line a check, once, then the run's — its slowest checks and what its statements were allowed, as its connection and its server
/// say it; a run that stops says in which check. And the reconciliation's own pool: two minutes a statement, every other pool thirty
/// seconds.
/// </summary>
public sealed partial class ReconciliationTimingTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What the run times besides its checks: the counts it opens with, and the notices it ends with.</summary>
    private static readonly string[] NotChecks = ["counts", "ClosedSwitchSql", "OrphanEscrowNoticeSql", "SlotDayMissingNoticeSql", "BanCaIdleNoticeSql",
                                                     "MoneyAdjustmentWaitingNoticeSql", "WindowNoticeSql", "CollectSunwinAndTheRulesApartAsync", "CollectJackpotNotStartedAsync",
                                                     "LivestreamBetsAfterARefundedResultNoticeSql", "LivestreamBetsAfterTheLockNoticeSql", "Cc30SlotWaitingNoticeSql"];

    [Fact]
    public async Task A_run_times_each_check_once_then_names_its_slowest_and_what_its_statements_were_allowed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions()), log);

        await reconciler.RunAsync(Ct);

        var lines = log.Records.Select(r => CheckLine().Match(r.Message)).Where(m => m.Success).ToList();
        var timed = lines.Select(m => m.Groups["check"].Value).ToList();
        Assert.All(log.Records.Where(r => r.Message.StartsWith("Reconciliation timing: ", StringComparison.Ordinal)), r => Assert.Equal(LogLevel.Information, r.Level));
        // Every check the run makes, each once: LedgerVisible alone is no statement of its own (the counts answer it).
        Assert.Equal(timed.Count, timed.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            reconciler.Checks.Select(check => check.Name).Where(name => name != nameof(ReconciliationCheck.LedgerVisible)).Concat(NotChecks).Order(StringComparer.Ordinal),
            timed.Order(StringComparer.Ordinal));
        Assert.Equal("1", lines.Single(m => m.Groups["check"].Value == "counts").Groups["rows"].Value);

        var run = Assert.Single(log.Records, r => RunLine().IsMatch(r.Message));
        var said = RunLine().Match(run.Message);
        Assert.Equal(timed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), said.Groups["checks"].Value);
        Assert.Equal(LedgerReconciler.SlowestNamed, said.Groups["slowest"].Value.Split(", ").Length);
        Assert.True(long.Parse(said.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture) >= lines.Max(m => long.Parse(m.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        // The test's own pool keeps Npgsql's thirty seconds; the server's limit is the run's transaction's own (the runtime role has
        // thirty seconds), as the server reads it back — and so are its memory to sort or hash, its JIT and its one process a statement (the
        // server's defaults are 4 MB, on and 2). A portal's Postgres has 512 MB, 64 of them shared: what a parallel hash join needs.
        Assert.Equal(("30", "2min"), (said.Groups["command"].Value, said.Groups["server"].Value));
        Assert.Equal((LedgerReconciler.WorkMem, LedgerReconciler.Jit), (said.Groups["workmem"].Value, said.Groups["jit"].Value));
        Assert.Equal(("16MB", "off"), (LedgerReconciler.WorkMem, LedgerReconciler.Jit));
        Assert.Equal("0", said.Groups["workers"].Value);
        // The timing comes before the verdict, which stays the run's last line.
        Assert.StartsWith("Reconciliation clean", log.Records[^1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reconciliation_runs_on_its_own_pool_whose_statements_may_take_two_minutes_and_no_other_pool_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = db.AppConnectionString })
            .Build();
        var log = new RecordingLogger<LedgerReconciler>();
        await using var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ILogger<LedgerReconciler>>(log)
            .AddPlatformDatabase(configuration)
            .AddLedgerReconciliation(configuration)
            .BuildServiceProvider();

        // The container hands the reconciler every set of the catalog, in the catalog's order: handed none, it would run the ledger's own
        // checks alone — the sets' are no fallback of a container's.
        var reconciler = services.GetRequiredService<LedgerReconciler>();
        var catalog = ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets());
        Assert.Equal(catalog.Checks, reconciler.Checks);
        Assert.Equal(catalog.CheckSets.Select(set => set.Name), services.GetServices<IReconciliationCheckSet>().Select(set => set.Name));
        Assert.Equal(catalog.NoticeSets.Select(set => set.Name), services.GetServices<IReconciliationNoticeSet>().Select(set => set.Name));

        await reconciler.RunAsync(Ct);

        var said = RunLine().Match(Assert.Single(log.Records, r => RunLine().IsMatch(r.Message)).Message);
        Assert.Equal(("120", "2min", "16MB", "off"), (said.Groups["command"].Value, said.Groups["server"].Value, said.Groups["workmem"].Value, said.Groups["jit"].Value));
        var own = new NpgsqlConnectionStringBuilder(services.GetRequiredKeyedService<NpgsqlDataSource>(ReconciliationServiceCollectionExtensions.PoolKey).ConnectionString);
        var platforms = new NpgsqlConnectionStringBuilder(services.GetRequiredService<NpgsqlDataSource>().ConnectionString);
        Assert.Equal((120, 2), (own.CommandTimeout, own.MaxPoolSize));
        Assert.Equal((30, new NpgsqlConnectionStringBuilder(db.AppConnectionString).MaxPoolSize), (platforms.CommandTimeout, platforms.MaxPoolSize));

        // The server's settings outside the run are the server's own: the run's are its transaction's alone.
        await using var after = await services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        await using var read = new NpgsqlCommand("SELECT current_setting('work_mem'), current_setting('jit'), current_setting('max_parallel_workers_per_gather')", after);
        await using var reader = await read.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.NotEqual(LedgerReconciler.WorkMem, reader.GetString(0));
        Assert.Equal("on", reader.GetString(1));
        Assert.NotEqual("0", reader.GetString(2));
    }

    /// <summary>
    /// A block's sets reach the reconciler through the container (step C: each block registers its own): one set registered after the
    /// catalog is in its checks, last, and the run reads it and a notice set registered so. A reconciler handed no sets falls back to the
    /// catalog — the test above cannot tell that from one handed the container's; this one can.
    /// </summary>
    [Fact]
    public async Task A_set_a_block_registers_runs_after_the_catalog_s()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = db.AppConnectionString })
            .Build();
        var log = new RecordingLogger<LedgerReconciler>();
        await using var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ILogger<LedgerReconciler>>(log)
            .AddPlatformDatabase(configuration)
            .AddLedgerReconciliation(configuration)
            .AddReconciliationCheckSet<ProbeCheckSet>()
            .AddReconciliationNoticeSet<ProbeNoticeSet>()
            .BuildServiceProvider();
        var reconciler = services.GetRequiredService<LedgerReconciler>();
        var catalog = ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets());

        Assert.Equal(catalog.Checks.Append(ProbeCheckSet.Probe), reconciler.Checks);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean);
        var timed = log.Records.Select(r => CheckLine().Match(r.Message)).Where(m => m.Success).Select(m => m.Groups["check"].Value).ToList();
        Assert.Contains(ProbeCheckSet.Probe.Name, timed);
        Assert.Contains(ProbeNoticeSet.Label, timed);
    }

    private sealed class ProbeCheckSet : IReconciliationCheckSet
    {
        public static readonly ReconciliationCheck Probe = new("ProbeOfABlock");

        public string Name => "ProbeOfABlock";

        public ReconciliationClaims Claims => ReconciliationClaims.None;

        public IReadOnlyList<ReconciliationStep> Checks { get; } =
            [new SqlCheck(Probe, "SELECT NULL::bigint, NULL::text, 0::bigint WHERE false LIMIT $1")];
    }

    private sealed class ProbeNoticeSet : IReconciliationNoticeSet
    {
        public const string Label = "ProbeNoticeOfABlock";

        public string Name => "ProbeNoticeOfABlock";

        public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
            [new SqlNotice(Label, "SELECT NULL::bigint, NULL::text WHERE false LIMIT $1")];
    }

    /// <summary>
    /// The operator's catch-up (step M5c, the worker's reconcile-catch-up): its reconciler's own pool and transaction allow its limit, an
    /// hour and forty minutes — and the periodic runs keep their two minutes (the test above, on AddLedgerReconciliation).
    /// </summary>
    [Fact]
    public async Task The_catch_up_runs_on_its_own_pool_whose_statements_may_take_its_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = db.AppConnectionString })
            .Build();
        var log = new RecordingLogger<LedgerReconciler>();
        await using var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ILogger<LedgerReconciler>>(log)
            .AddPlatformDatabase(configuration)
            .AddLedgerCatchUp(configuration)
            .BuildServiceProvider();
        var reconciler = services.GetRequiredService<LedgerReconciler>();

        await reconciler.RunAsync(Ct);

        Assert.Equal((TimeSpan.FromMinutes(100), LedgerReconciler.CatchUpLimit), (LedgerReconciler.CatchUpLimit, reconciler.StatementLimit));
        var said = RunLine().Match(Assert.Single(log.Records, r => RunLine().IsMatch(r.Message)).Message);
        Assert.Equal(("6000", "100min", "16MB", "off"), (said.Groups["command"].Value, said.Groups["server"].Value, said.Groups["workmem"].Value, said.Groups["jit"].Value));
        var own = new NpgsqlConnectionStringBuilder(services.GetRequiredKeyedService<NpgsqlDataSource>(ReconciliationServiceCollectionExtensions.PoolKey).ConnectionString);
        Assert.Equal((6000, 2), (own.CommandTimeout, own.MaxPoolSize));
    }

    /// <summary>A command timeout of 0 is no limit to Npgsql: below a second, or not whole, a limit is refused, not rounded.</summary>
    [Fact]
    public void A_reconcilers_limit_below_a_second_or_not_whole_is_refused()
    {
        const string Deployed = "Host=postgres;Database=platform;Username=platform_app;Password=secret";

        Assert.Throws<ArgumentOutOfRangeException>(() => ReconciliationServiceCollectionExtensions.ReconciliationConnectionString(Deployed, TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReconciliationServiceCollectionExtensions.ReconciliationConnectionString(Deployed, TimeSpan.FromMilliseconds(1500)));
        Assert.Equal(1, new NpgsqlConnectionStringBuilder(ReconciliationServiceCollectionExtensions.ReconciliationConnectionString(Deployed, TimeSpan.FromSeconds(1))).CommandTimeout);
    }

    [Fact]
    public void The_reconciliations_connection_string_is_the_platforms_with_two_minutes_a_command()
    {
        const string Deployed = "Host=postgres;Database=platform;Username=platform_app;Password=secret;Maximum Pool Size=40;GSS Encryption Mode=Disable";

        var own = new NpgsqlConnectionStringBuilder(ReconciliationServiceCollectionExtensions.ReconciliationConnectionString(Deployed));
        var platforms = new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(Deployed));

        Assert.Equal(TimeSpan.FromMinutes(2), LedgerReconciler.StatementTimeout);
        Assert.Equal((120, 30), (own.CommandTimeout, platforms.CommandTimeout));
        // One run, one connection: two at most (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #12), where the platform's pools keep forty.
        Assert.Equal((2, 40), (own.MaxPoolSize, platforms.MaxPoolSize));
        // Nothing else moves: the same server, role and connect timeout.
        Assert.True(own.Remove("Command Timeout"));
        Assert.True(own.Remove("Maximum Pool Size"));
        Assert.True(platforms.Remove("Maximum Pool Size"));
        Assert.True(own.EquivalentTo(platforms), $"{own} against {platforms}");
    }

    [Fact]
    public async Task A_run_that_stops_in_a_check_says_which_and_still_throws()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions()), log);

        // The second check reads the compacted entries; the owner holds them, and the run is given one second.
        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockThem = new NpgsqlCommand("LOCK TABLE ledger.compaction_account IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockThem.ExecuteNonQueryAsync(Ct);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reconciler.RunAsync(patience.Token));

        var timed = log.Records.Select(r => CheckLine().Match(r.Message)).Where(m => m.Success).Select(m => m.Groups["check"].Value).ToList();
        Assert.Equal(["counts", nameof(ReconciliationCheck.BalancesSumToZeroPerAsset)], timed);
        Assert.Single(log.Records, r => r.Message.StartsWith(
            $"Reconciliation timing: the run stopped in {nameof(ReconciliationCheck.BalanceEqualsSumOfEntries)}, ", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Records, r => RunLine().IsMatch(r.Message) || r.Message.Contains("clean", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^Reconciliation timing: (?<check>\S+) took (?<ms>\d+) ms, (?<rows>\d+) rows$")]
    private static partial Regex CheckLine();

    [GeneratedRegex(@"^Reconciliation timing: the run took (?<ms>\d+) ms over (?<checks>\d+) checks, the slowest (?<slowest>.+); a statement may run (?<command>\d+) s on its connection and (?<server>\S+) on the server, with (?<workmem>\S+) to sort or hash, JIT (?<jit>\S+) and (?<workers>\d+) parallel workers$")]
    private static partial Regex RunLine();
}
