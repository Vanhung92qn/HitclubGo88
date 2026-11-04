using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Reconciliation;

public static class ReconciliationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the ledger reconciler and the hosted job that runs it at startup and periodically (settings from the
    /// <c>Reconciliation</c> section). Requires <c>AddPlatformDatabase</c> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLedgerReconciliation(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ReconciliationOptions>().Bind(configuration.GetSection(ReconciliationOptions.SectionName));
        services.TryAddSingleton<OutboxMonitor>();
        services.AddSingleton<LedgerReconciler>();
        services.AddSingleton<ReconcileRunStore>();
        services.AddHostedService<ReconciliationService>();
        return services;
    }
}
