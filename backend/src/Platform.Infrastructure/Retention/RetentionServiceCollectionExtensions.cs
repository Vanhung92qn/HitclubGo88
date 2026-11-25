using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Infrastructure.Retention;

public static class RetentionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the data retention and its daily schedule (settings from the <c>Retention</c> section; the schedule is OFF unless
    /// <c>Retention:ScheduleEnabled</c>). Requires <c>AddPlatformDatabase</c>, a <see cref="Platform.Core.Time.BusinessCalendar"/> and a
    /// <see cref="TimeProvider"/>.
    /// </summary>
    public static IServiceCollection AddDataRetention(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<RetentionOptions>().Bind(configuration.GetSection(RetentionOptions.SectionName));
        services.AddSingleton<DataRetention>();
        services.AddHostedService<RetentionService>();
        return services;
    }
}
