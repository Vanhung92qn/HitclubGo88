using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// Classic's own parts (docs/cong/go88/HOP-DONG-AVIATOR.md), over the family parts its gid has (<see cref="AviatorHosting.AddAviatorVersion"/>):
/// its virtual table, and its jackpot, which its rules have, so its driver requires it under the gid. Every family part it holds is game
/// <see cref="ClassicRules.GameId"/>'s. Requires the realtime services: the database door.
/// </summary>
internal static class AviatorClassicHosting
{
    public static IServiceCollection AddAviatorClassic(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = ClassicRules.GameId;
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            // Its guests, shown betting while the switch is on (§5.8): the crowd's names, how many by the game's bot settings.
            .AddCrowdTimeline()
            .AddSingleton(AviatorClassicBotOptions.From(configuration))
            .AddSingleton<AviatorClassicCrowd>()
            .AddSingleton<AviatorClassicVirtualTable>()
            .AddHostedService<AviatorClassicCrowdRoster>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new AviatorClassicJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<AviatorClassicVirtualTable>(),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<AviatorHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<AviatorClassicJackpot>>()))
            // What its driver asks the jackpot at a take-off: its rules have one, so the driver requires it under the gid.
            .AddKeyedSingleton<IAviatorJackpotClose>(GameId, (provider, _) => provider.GetRequiredService<AviatorClassicJackpot>());
    }

    /// <summary>
    /// Classic's wire, on a host that speaks the generation-B clients' (docs/cong/go88/HOP-DONG-AVIATOR.md; SocketDialects.AddSimmsJson): its
    /// chat, kept as Tài Xỉu's under its gid, its narrator, its guests' chat, and its requests, which the gen-B zone table declares
    /// (<see cref="ZoneCommands.ForGenerationB"/>). Requires <see cref="AddAviatorClassic"/>: the family's parts under the gid, the jackpot.
    /// </summary>
    public static IServiceCollection AddAviatorClassicWire(this IServiceCollection services)
    {
        const short GameId = ClassicRules.GameId;
        return services
            .AddKeyedSingleton<ITaiXiuChat>(GameId, (provider, _) => new TaiXiuChatStore(provider.GetRequiredService<NpgsqlDataSource>(), GameId))
            .AddSingleton<AviatorClassicNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<AviatorClassicNarrator>())
            // Its guests' words in the chat, while the virtual table is on (§5.8).
            .AddHostedService<AviatorClassicGuestChatter>()
            .AddSingleton<AviatorClassicSubscribeCommand>()
            .AddSingleton<AviatorClassicUnsubscribeCommand>()
            .AddSingleton<AviatorClassicBetCommand>()
            .AddSingleton<AviatorClassicCashOutCommand>()
            .AddSingleton<AviatorClassicChatCommand>()
            .AddSingleton<AviatorClassicJackpotHistoryCommand>()
            .AddSingleton<AviatorClassicCommands>();
    }
}
