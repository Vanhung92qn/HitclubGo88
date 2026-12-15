using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Reconciliation;

public static class ReconciliationServiceCollectionExtensions
{
    /// <summary>The key of the reconciliation's own pool in the container (<see cref="ReconciliationConnectionString"/>).</summary>
    public const string PoolKey = "reconciliation";

    /// <summary>
    /// Registers the ledger reconciler, on a pool of its own (<see cref="ReconciliationConnectionString"/>), and the hosted job that
    /// runs it at startup and periodically (settings from the <c>Reconciliation</c> section) — its first run after the statistics'
    /// supplement of the worker's start (<see cref="StatisticsSupplementAtStart"/>, on the platform's pool). Requires <c>AddPlatformDatabase</c> and a
    /// <see cref="TimeProvider"/>. A missing connection string stops the host at startup.
    /// </summary>
    public static IServiceCollection AddLedgerReconciliation(this IServiceCollection services, IConfiguration configuration) =>
        services.AddLedgerReconciliation(configuration, LedgerReconciler.StatementTimeout);

    /// <summary>
    /// As <see cref="AddLedgerReconciliation(IServiceCollection, IConfiguration)"/>, for the operator's catch-up (the worker's
    /// reconcile-catch-up, <see cref="CatchUpReconciliation"/>): its reconciler's statements, on its pool and on the server, may run
    /// <see cref="LedgerReconciler.CatchUpLimit"/>. For a one-shot command alone, which starts no hosted service: the periodic job
    /// registered beside would run with it.
    /// </summary>
    public static IServiceCollection AddLedgerCatchUp(this IServiceCollection services, IConfiguration configuration) =>
        services.AddLedgerReconciliation(configuration, LedgerReconciler.CatchUpLimit);

    private static IServiceCollection AddLedgerReconciliation(this IServiceCollection services, IConfiguration configuration, TimeSpan statementTimeout)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var connectionString = configuration.GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.");

        services.AddOptions<ReconciliationOptions>().Bind(configuration.GetSection(ReconciliationOptions.SectionName));
        services.TryAddSingleton<OutboxMonitor>();
        var pooled = ReconciliationConnectionString(connectionString, statementTimeout);
        services.AddKeyedSingleton(PoolKey, (_, _) => NpgsqlDataSource.Create(pooled));
        // Every block's sets, for now: step C has each block register its own (AddReconciliationCheckSet, AddReconciliationNoticeSet).
        foreach (var set in ReconciliationCatalog.CheckSets())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(set));
        }

        foreach (var set in ReconciliationCatalog.NoticeSets())
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(set));
        }

        services.AddSingleton(provider => new LedgerReconciler(
            provider.GetRequiredKeyedService<NpgsqlDataSource>(PoolKey),
            provider.GetRequiredService<OutboxMonitor>(),
            provider.GetRequiredService<IOptions<ReconciliationOptions>>(),
            provider.GetRequiredService<ILogger<LedgerReconciler>>(),
            provider.GetRequiredService<TimeProvider>(),
            statementTimeout: statementTimeout,
            checks: provider.GetServices<IReconciliationCheckSet>(),
            notices: provider.GetServices<IReconciliationNoticeSet>()));
        services.AddSingleton<ReconcileRunStore>();
        // The periodic job runs it before its first run: every rolled-up day read with its table-stack rounds, those the release
        // before V505 rolled up included.
        services.AddSingleton<StatisticsSupplementAtStart>();
        services.AddHostedService<ReconciliationService>();
        return services;
    }

    /// <summary>
    /// Registers a block's check set (<see cref="IReconciliationCheckSet"/>) with the reconciliation: its runs run the sets in the order
    /// they were registered. A type registered twice is registered once.
    /// </summary>
    public static IServiceCollection AddReconciliationCheckSet<TSet>(this IServiceCollection services)
        where TSet : class, IReconciliationCheckSet
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReconciliationCheckSet, TSet>());
        return services;
    }

    /// <summary>
    /// Registers a block's notice set (<see cref="IReconciliationNoticeSet"/>): its runs read the notice sets in the order they were
    /// registered. A type registered twice is registered once.
    /// </summary>
    public static IServiceCollection AddReconciliationNoticeSet<TSet>(this IServiceCollection services)
        where TSet : class, IReconciliationNoticeSet
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReconciliationNoticeSet, TSet>());
        return services;
    }

    /// <summary>
    /// The connection string of the reconciliation's own pool: the platform's
    /// (<see cref="DatabaseServiceCollectionExtensions.WithPlatformDefaults"/>), with <see cref="LedgerReconciler.StatementTimeout"/>
    /// for its command timeout in place of Npgsql's thirty seconds — which every other pool keeps — and at most
    /// <see cref="MostConnections"/> connections. One connection at a time, a run every few minutes: nothing else borrows from it.
    /// </summary>
    public static string ReconciliationConnectionString(string connectionString) =>
        ReconciliationConnectionString(connectionString, LedgerReconciler.StatementTimeout);

    /// <summary>As <see cref="ReconciliationConnectionString(string)"/>, with <paramref name="statementTimeout"/> (whole seconds) for its command timeout.</summary>
    public static string ReconciliationConnectionString(string connectionString, TimeSpan statementTimeout)
    {
        if (statementTimeout < TimeSpan.FromSeconds(1) || statementTimeout.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(statementTimeout), statementTimeout, "a command timeout is whole seconds, at least one");
        }

        var builder = new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(connectionString))
        {
            CommandTimeout = checked((int)statementTimeout.TotalSeconds),
            MaxPoolSize = MostConnections,
        };
        return builder.ConnectionString;
    }

    /// <summary>
    /// The reconciliation's pool holds no more than this: a run takes one connection at a time. Inheriting the platform's 40, it counted
    /// for 40 of the runtime role's 180 connections on paper (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #12) — during a deploy's change of
    /// colour, every pool together came to 224.
    /// </summary>
    public const int MostConnections = 2;
}
