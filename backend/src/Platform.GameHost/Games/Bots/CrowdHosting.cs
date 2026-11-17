using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The one registration of the crowd's split (<see cref="CrowdTimeline"/>) every game that shows crowd names asks for — whoever
/// registers it first, the same object for all (docs/THIET-KE-QUAN-LY-BOT.md §5).
/// </summary>
internal static class CrowdHosting
{
    public static IServiceCollection AddCrowdTimeline(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<CrowdTimeline>(provider => CrowdUses.From(provider.GetRequiredService<IConfiguration>()));
        return services;
    }
}
