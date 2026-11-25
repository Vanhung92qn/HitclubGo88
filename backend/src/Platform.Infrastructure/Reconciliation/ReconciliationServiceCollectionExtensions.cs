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
    public static IServiceCollection AddLedgerReconciliation(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var connectionString = configuration.GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.");

        services.AddOptions<ReconciliationOptions>().Bind(configuration.GetSection(ReconciliationOptions.SectionName));
        services.TryAddSingleton<OutboxMonitor>();
        var pooled = ReconciliationConnectionString(connectionString);
        services.AddKeyedSingleton(PoolKey, (_, _) => NpgsqlDataSource.Create(pooled));
        services.AddSingleton(provider => new LedgerReconciler(
            provider.GetRequiredKeyedService<NpgsqlDataSource>(PoolKey),
            provider.GetRequiredService<OutboxMonitor>(),
            provider.GetRequiredService<IOptions<ReconciliationOptions>>(),
            provider.GetRequiredService<ILogger<LedgerReconciler>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ReconcileRunStore>();
        // The periodic job runs it before its first run: every rolled-up day read with its table-stack rounds, those the release
        // before V505 rolled up included.
        services.AddSingleton<StatisticsSupplementAtStart>();
        services.AddHostedService<ReconciliationService>();
        return services;
    }

    /// <summary>
    /// The connection string of the reconciliation's own pool: the platform's
    /// (<see cref="DatabaseServiceCollectionExtensions.WithPlatformDefaults"/>), with <see cref="LedgerReconciler.StatementTimeout"/>
    /// for its command timeout in place of Npgsql's thirty seconds — which every other pool keeps — and at most
    /// <see cref="MostConnections"/> connections. One connection at a time, a run every few minutes: nothing else borrows from it.
    /// </summary>
    public static string ReconciliationConnectionString(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(connectionString))
        {
            CommandTimeout = checked((int)LedgerReconciler.StatementTimeout.TotalSeconds),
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
