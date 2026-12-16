using Games.Aviator;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// Classic's own parts (docs/cong/go88/HOP-DONG-AVIATOR.md), over the family parts its gid has (<see cref="AviatorHosting.AddAviatorVersion"/>):
/// its jackpot, which its rules have, so its driver requires it under the gid. Every family part it holds is game
/// <see cref="AviatorVersions.ClassicGameId"/>'s. Requires the realtime services: the database door.
/// </summary>
internal static class AviatorClassicHosting
{
    public static IServiceCollection AddAviatorClassic(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = AviatorVersions.ClassicGameId;
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new AviatorClassicJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<AviatorHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<AviatorClassicJackpot>>()))
            // What its driver asks the jackpot at a take-off: its rules have one, so the driver requires it under the gid.
            .AddKeyedSingleton<IAviatorJackpotClose>(GameId, (provider, _) => provider.GetRequiredService<AviatorClassicJackpot>());
    }
}
