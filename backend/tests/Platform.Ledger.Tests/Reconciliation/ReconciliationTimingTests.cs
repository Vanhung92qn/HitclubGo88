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
    private static readonly string[] NotChecks = ["counts", "ClosedSwitchSql", "OrphanEscrowNoticeSql", "Cc30SlotWaitingNoticeSql", "SlotDayMissingNoticeSql", "BanCaIdleNoticeSql",
                                                     "MoneyAdjustmentWaitingNoticeSql", "CollectSunwinAndTheRulesApartAsync", "CollectJackpotNotStartedAsync"];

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
            Enum.GetNames<ReconciliationCheck>().Where(name => name != nameof(ReconciliationCheck.LedgerVisible)).Concat(NotChecks).Order(StringComparer.Ordinal),
            timed.Order(StringComparer.Ordinal));
        Assert.Equal("1", lines.Single(m => m.Groups["check"].Value == "counts").Groups["rows"].Value);

        var run = Assert.Single(log.Records, r => RunLine().IsMatch(r.Message));
        var said = RunLine().Match(run.Message);
        Assert.Equal(timed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), said.Groups["checks"].Value);
        Assert.Equal(LedgerReconciler.SlowestNamed, said.Groups["slowest"].Value.Split(", ").Length);
        Assert.True(long.Parse(said.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture) >= lines.Max(m => long.Parse(m.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        // The test's own pool keeps Npgsql's thirty seconds; the server's limit is the run's transaction's own (the runtime role has
        // thirty seconds), as the server reads it back.
        Assert.Equal(("30", "2min"), (said.Groups["command"].Value, said.Groups["server"].Value));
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

        await services.GetRequiredService<LedgerReconciler>().RunAsync(Ct);

        var said = RunLine().Match(Assert.Single(log.Records, r => RunLine().IsMatch(r.Message)).Message);
        Assert.Equal(("120", "2min"), (said.Groups["command"].Value, said.Groups["server"].Value));
        Assert.Equal(120, new NpgsqlConnectionStringBuilder(services.GetRequiredKeyedService<NpgsqlDataSource>(ReconciliationServiceCollectionExtensions.PoolKey).ConnectionString).CommandTimeout);
        Assert.Equal(30, new NpgsqlConnectionStringBuilder(services.GetRequiredService<NpgsqlDataSource>().ConnectionString).CommandTimeout);
    }

    [Fact]
    public void The_reconciliations_connection_string_is_the_platforms_with_two_minutes_a_command()
    {
        const string Deployed = "Host=postgres;Database=platform;Username=platform_app;Password=secret;Maximum Pool Size=40;GSS Encryption Mode=Disable";

        var own = new NpgsqlConnectionStringBuilder(ReconciliationServiceCollectionExtensions.ReconciliationConnectionString(Deployed));
        var platforms = new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(Deployed));

        Assert.Equal(TimeSpan.FromMinutes(2), LedgerReconciler.StatementTimeout);
        Assert.Equal((120, 30), (own.CommandTimeout, platforms.CommandTimeout));
        // Nothing else moves: the same server, role, pool size and connect timeout.
        Assert.True(own.Remove("Command Timeout"));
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

    [GeneratedRegex(@"^Reconciliation timing: the run took (?<ms>\d+) ms over (?<checks>\d+) checks, the slowest (?<slowest>.+); a statement may run (?<command>\d+) s on its connection and (?<server>\S+) on the server$")]
    private static partial Regex RunLine();
}
