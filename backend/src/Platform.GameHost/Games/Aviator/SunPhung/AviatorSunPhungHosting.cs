using Npgsql;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// Sun Phung's own parts on the Sunwin gateway, over the family parts its gid has (<see cref="AviatorHosting.AddAviatorVersion"/>): the
/// narrator, its requests and the game itself on the gateway (<see cref="IDualGame"/>), its jackpot, and its virtual table, chat and top,
/// each off unless set (<see cref="AviatorSunPhungBotOptions"/>). Requires the realtime services: the database door, the balances, the
/// jitter, the gateway. Every family part it holds is game <see cref="AviatorSunPhungGame.GameId"/>'s.
/// </summary>
internal static class AviatorSunPhungHosting
{
    public static IServiceCollection AddAviatorSunPhung(this IServiceCollection services, IConfiguration configuration)
    {
        const short GameId = AviatorSunPhungGame.GameId;
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        // The crowd's places of every game and the bot settings (the first registration stands), and the chat rooms' tails: the room's last
        // lines kept across a deploy (with the bot settings in the database).
        services.AddCrowdTimeline();
        services.AddBotChatTails();
        return services
            .AddSingleton(AviatorSunPhungBotOptions.FromConfiguration(configuration))
            .AddSingleton<AviatorSunPhungCrowd>()
            .AddSingleton<AviatorSunPhungVirtualTable>()
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddSingleton(provider => new AviatorSunPhungJackpot(
                GameId,
                JackpotSwitch.Asked(configuration, GameId),
                JackpotSwitch.Read(configuration, GameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredKeyedService<AviatorHistoryStore>(GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<AviatorSunPhungVirtualTable>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<AviatorSunPhungJackpot>>()))
            // What its driver asks the jackpot at a take-off: its rules have one, so the driver requires it under the gid.
            .AddKeyedSingleton<IAviatorJackpotClose>(GameId, (provider, _) => provider.GetRequiredService<AviatorSunPhungJackpot>())
            .AddSingleton<AviatorSunPhungBotChatter>()
            .AddSingleton<AviatorSunPhungVirtualTop>()
            .AddSingleton<AviatorSunPhungNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<AviatorSunPhungNarrator>())
            .AddSingleton<AviatorSunPhungSubscribeCommand>()
            .AddSingleton<AviatorSunPhungUnsubscribeCommand>()
            .AddSingleton<AviatorSunPhungBetCommand>()
            .AddSingleton<AviatorSunPhungCashOutCommand>()
            .AddSingleton<AviatorSunPhungAutoCashOutCommand>()
            .AddSingleton<AviatorSunPhungHistoryCommand>()
            .AddSingleton<AviatorSunPhungTopCommand>()
            .AddSingleton<AviatorSunPhungJackpotHistoryCommand>()
            .AddSingleton<AviatorSunPhungChatCommand>()
            .AddSingleton<AviatorSunPhungBragCommand>()
            .AddSingleton<AviatorSunPhungChatHistoryCommand>()
            .AddSingleton<AviatorSunPhungPlayersCommand>()
            .AddSingleton<IDualGame, AviatorSunPhungXGame>();
    }
}
