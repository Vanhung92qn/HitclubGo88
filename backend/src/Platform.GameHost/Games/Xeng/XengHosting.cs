using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// Xèng Tài Xỉu in the game host (docs/THIET-KE-XENG.md §3): its store, the round driver (a drain participant), the bet writer, the table and its
/// narrator, the virtual table and its guests' chat (§4.12, <see cref="XengBotOptions"/>, read NOW: a host with an invalid Xeng:Bots setting dies at
/// startup), and the game on the host's cc30 socket (<see cref="XengGame"/>; the socket itself is <see cref="Cc30Hosting"/>'s, added after every cc30
/// game). Requires the realtime services and the shared pieces it registers when they are not there (the switches, the cc30 clock, the crowd names'
/// split — <see cref="CrowdUses"/>, read from the same configuration whoever registers it first). No jackpot pool: JACKPOT is a line of the paytable
/// (§4.13).
/// </summary>
internal static class XengHosting
{
    public static IServiceCollection AddXeng(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.AddCrowdTimeline();
        services.TryAddSingleton(provider => new XengHistoryStore(
            provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<XengOptions>().GameId));
        return services
            .AddSingleton(XengOptions.TaiXiu)
            .AddSingleton(XengBotOptions.FromConfiguration(configuration))
            .AddSingleton<XengMetrics>()
            .AddSingleton<IXengRoundStore>(provider => new XengRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<XengOptions>().GameId,
                configuration))
            .AddCc30Clock()
            .AddSingleton(provider => new XengRoom(
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<XengOptions>().GameId,
                provider.GetService<BotChatTails>(),
                provider.GetService<IBotKnobs>()))
            .AddSingleton<XengCrowd>()
            .AddSingleton<XengVirtualTable>()
            .AddSingleton<XengBotChatter>()
            .AddSingleton<XengDriver>()
            .AddHostedService(provider => provider.GetRequiredService<XengDriver>())
            // Before the cc30 sockets' (AddCc30): the round is handed over first, then the sockets are told to go.
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<XengDriver>())
            .AddSingleton<XengBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<XengBetWriter>())
            .AddSingleton<XengNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XengNarrator>())
            .AddSingleton(provider => new XengServices(
                provider.GetRequiredService<IXengRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<XengRoom>(),
                provider.GetRequiredService<XengNarrator>(),
                provider.GetRequiredService<XengBetWriter>(),
                provider.GetRequiredService<Cc30Clock>(),
                provider.GetRequiredService<XengOptions>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, XengGame>();
    }
}
