using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// Volta 313 on the game host (docs/THIET-KE-VOLTA.md §B.5.6): its routes (mapped by the core, <see cref="ILiveRoutes"/>), the board its pages
/// are told from, the display store the board reads, and its chat room "volta" (r001/VoltaConfig.ts:27) on the family's chat socket. Its rules are in LiveRulesCatalog; its one line is in LiveGameCatalog.
/// </summary>
internal static class VoltaClassicHosting
{
    public static IServiceCollection AddVoltaClassic(IServiceCollection services)
    {
        services.TryAddSingleton<VoltaMatchStore>();
        services.AddSingleton(new VoltaBoardGame(VoltaClassicRoutesGame));
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(VoltaBoard)))
        {
            // One board for every Volta version of the host (it reads each game registered), started and stopped by the host.
            services.AddSingleton<VoltaBoard>();
            services.AddHostedService(provider => provider.GetRequiredService<VoltaBoard>());
        }

        VoltaChatRoutes.Add(services, new VoltaChatRoom("volta", VoltaClassicRoutesGame), ChatRules);
        services.AddSingleton(provider => VoltaBotOptions.From(provider.GetRequiredService<IConfiguration>(), VoltaClassicRoutesGame, BotsSection));
        VoltaHosting.AddBots(services);
        return services.AddSingleton<ILiveRoutes, VoltaClassicRoutes>();
    }

    /// <summary>
    /// The room's rules, the page's own: 20.000 at least ("Số dư của bạn phải trên 20.000…", <c>gold &lt; 2e4</c> refused:
    /// r002/VoltaChatController.ts:58-64), 50 characters (the input box, volta.scene #437).
    /// </summary>
    public static readonly LivestreamChatRules ChatRules = new(LeastBalance: 20_000, MostLength: 50);

    /// <summary>The version's bot switches; the compose sets <c>Volta__Classic__Bots__Enabled</c> only (docs/THIET-KE-QUAN-LY-BOT.md §16.2).</summary>
    public const string BotsSection = "Volta:Classic:Bots";

    private const short VoltaClassicRoutesGame = global::Games.Volta.Classic.VoltaClassicRules.Id;
}
