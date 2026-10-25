using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Ledger;

public static class LedgerServiceCollectionExtensions
{
    /// <summary>Registers the PostgreSQL ledger and its outbox wake-up loop. Requires <c>AddPlatformDatabase</c>.</summary>
    public static IServiceCollection AddPlatformLedger(this IServiceCollection services)
    {
        services.AddSingleton<OutboxWakeUp>();
        services.AddHostedService(provider => provider.GetRequiredService<OutboxWakeUp>());
        services.AddSingleton<PostgresLedger>();
        services.AddSingleton<ILedger>(provider => provider.GetRequiredService<PostgresLedger>());
        services.AddSingleton<ILedgerAccounts>(provider => provider.GetRequiredService<PostgresLedger>());
        return services;
    }
}
