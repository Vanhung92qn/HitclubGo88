using Platform.GameHost.Games.Dual;

namespace Platform.GameHost.Games.RongHo;

internal static class RongHoServiceCollectionExtensions
{
    /// <summary>
    /// Rồng Hổ in the game host (docs/THIET-KE-RONG-HO.md, docs/HOP-DONG-RONG-HO.md): its store and history, the round as this
    /// host reads it, the bet writer, the round driver (a drain participant: it hands the round over when the host stops, never
    /// refunds it for that), its crowd and virtual table — under gid 507 (<see cref="RongHoHosting.AddRongHoParts"/>) —, the
    /// narrator, the ranking, its requests, and the game itself on the Dual gateway (<see cref="IDualGame"/>). Requires the
    /// realtime services (AddRealtimeEndpoints): the database door, the balances, the jitter, the Dual gateway. The game's switch
    /// (game-switch 507) decides whether rounds open.
    /// </summary>
    public static IServiceCollection AddRongHo(this IServiceCollection services, IConfiguration configuration) =>
        services
            // Its own parts under gid 507, the hosted services ahead of the narrator's.
            .AddRongHoParts(configuration, RongHoGame.Production, RongHoBotOptions.Section, RongHoGame.ChatVoice)
            .AddSingleton<RongHoNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<RongHoNarrator>())
            .AddSingleton<RongHoVirtualTop>()
            .AddSingleton<RongHoTop>()
            .AddSingleton<RongHoSubscribeCommand>()
            .AddSingleton<RongHoUnsubscribeCommand>()
            .AddSingleton<RongHoBetCommand>()
            .AddSingleton<RongHoBetMultiCommand>()
            .AddSingleton<RongHoBetHistoryCommand>()
            .AddSingleton<RongHoTopCommand>()
            .AddSingleton<RongHoJackpotHistoryCommand>()
            .AddSingleton<RongHoChatCommand>()
            .AddSingleton<RongHoChatHistoryCommand>()
            .AddSingleton<IDualGame, RongHoDualGame>();
}
