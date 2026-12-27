using Games.Sicbo;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Sicbo in the game host (docs/THIET-KE-SICBO.md §4): its store, the round driver (a drain participant), the bet writer,
/// the table and its narrator, and the game on the host's cc30 socket (<see cref="SicboGame"/>; the socket itself is
/// <see cref="Cc30Hosting"/>'s, added after every cc30 game). Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the jitter, the sockets' cap and the drain.
/// </summary>
internal static class SicboHosting
{
    public static IServiceCollection AddSicbo(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddSingleton(SicboVariants.TaiPhu)
            .AddSingleton<SicboMetrics>()
            .AddSingleton<IRandomSource, CryptoRandomSource>()
            .AddSingleton<ISicboRoundStore>(provider => new SicboRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                SicboVariants.TaiPhuGameId,
                configuration))
            .TryAddGameSwitches()
            .AddCc30Clock()
            .AddSingleton(provider => new SicboRoom(
                provider.GetRequiredService<Cc30Clock>(),
                SicboVariants.TaiPhuGameId,
                SicboWire.ServiceId,
                SicboWire.TableId,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            // Their SicboBotOptions come from AddSicboBots.
            .AddSingleton(provider => new SicboCrowd(
                SicboVariants.TaiPhuGameId,
                provider.GetRequiredService<SicboBotOptions>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>()))
            .AddSingleton<SicboVirtualTable>()
            .AddSingleton<SicboBotChatter>()
            .AddSingleton<SicboDriver>()
            .AddHostedService(provider => provider.GetRequiredService<SicboDriver>())
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<SicboDriver>())
            .AddSingleton<SicboBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<SicboBetWriter>())
            .AddSingleton<SicboNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<SicboNarrator>())
            .AddSingleton(provider => new SicboServices(
                provider.GetRequiredService<ISicboRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<SicboRoom>(),
                provider.GetRequiredService<SicboNarrator>(),
                provider.GetRequiredService<SicboBetWriter>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<SicboVariant>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, SicboGame>();

    private static IServiceCollection TryAddGameSwitches(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; Sicbo's driver reads the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        return services;
    }
}
