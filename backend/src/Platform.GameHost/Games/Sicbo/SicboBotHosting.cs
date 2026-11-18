using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Sicbo;

internal static class SicboBotHosting
{
    /// <summary>
    /// Sicbo's bots — display-only (<see cref="SicboBotOptions"/>) — and house_capital's top-up, which runs whether they are on
    /// or not (<see cref="SicboBotDirector"/>). Call AFTER <see cref="SicboHosting.AddSicbo"/>: the top-up needs its driver.
    /// The bot fund is shared across games (Tài Xỉu registers it too), so it is TryAdd; so is the crowd names' split
    /// (<see cref="CrowdUses"/>, read from the same configuration whoever registers it first: the virtual top's racers).
    /// Reads <see cref="SicboBotOptions"/> NOW: a host with an invalid Bots setting dies at startup.
    /// </summary>
    public static IServiceCollection AddSicboBots(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<BotFund>();
        services.AddCrowdTimeline();
        return services
            .AddSingleton(SicboBotOptions.FromConfiguration(configuration))
            .AddSingleton<SicboBotDirector>()
            .AddHostedService(provider => provider.GetRequiredService<SicboBotDirector>());
    }
}
