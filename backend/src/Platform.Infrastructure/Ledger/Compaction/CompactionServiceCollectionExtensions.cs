using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Ledger.Compaction;

public static class CompactionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the ledger compactor and its daily schedule (settings from the <c>Compaction</c> section; the schedule is
    /// OFF unless <c>Compaction:ScheduleEnabled</c>; paused on the page "Tác vụ nền", it skips its turns:
    /// <see cref="BackgroundTaskStore"/>). Requires <c>AddPlatformDatabase</c>, <c>AddLedgerReconciliation</c>, a
    /// <see cref="Platform.Core.Time.BusinessCalendar"/> and a <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddLedgerCompaction(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CompactionOptions>().Bind(configuration.GetSection(CompactionOptions.SectionName));
        services.AddSingleton<LedgerCompactor>();
        services.TryAddSingleton<BackgroundTaskStore>();
        services.AddHostedService<CompactionService>();
        return services;
    }
}
