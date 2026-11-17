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
        services.TryAddSingleton<IBotKnobs>(NoKnobs.Instance);
        return services;
    }

    // A host built without the bot settings (a test of one game's services): every game keeps its own options.
    private sealed class NoKnobs : IBotKnobs
    {
        public static NoKnobs Instance { get; } = new();

        public Platform.Infrastructure.Bots.BotGameSettings? Now(short gameId) => null;

        public Platform.Infrastructure.Bots.BotGameSettings? OnDay(short gameId, DateOnly day, Platform.Core.Time.BusinessCalendar calendar) => null;
    }
}
