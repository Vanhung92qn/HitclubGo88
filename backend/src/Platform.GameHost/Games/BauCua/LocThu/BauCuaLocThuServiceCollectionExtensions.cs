using Platform.GameHost.Games.Dual;

namespace Platform.GameHost.Games.BauCua.LocThu;

internal static class BauCuaLocThuServiceCollectionExtensions
{
    /// <summary>
    /// Bầu Cua Lộc Thú in the game host (docs/THIET-KE-BAU-CUA.md, docs/HOP-DONG-DUAL.md): its store and history, the round
    /// as this host reads it, the bet writer, the round driver (a drain participant: it hands the round over when the host
    /// stops, never refunds it for that), its crowd and virtual table — under gid 16 (<see cref="BauCuaHosting.AddBauCuaVersion"/>)
    /// —, the narrator, the ranking, its requests, and the game itself on the Dual socket (<see cref="IDualGame"/>). Requires
    /// the realtime services (AddRealtimeEndpoints): the database door, the balances, the jitter, the Dual gateway. The game's
    /// switch (game-switch 16) decides whether rounds open.
    /// </summary>
    public static IServiceCollection AddBauCuaLocThu(this IServiceCollection services, IConfiguration configuration) =>
        services
            // Its own parts under gid 16, the hosted services where they always started: ahead of the narrator's.
            .AddBauCuaVersion(configuration, BauCuaLocThuOptions.Production, BauCuaBotOptions.Section, BauCuaLocThuOptions.ChatVoice)
            .AddSingleton<BauCuaLocThuNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<BauCuaLocThuNarrator>())
            .AddSingleton<BauCuaLocThuVirtualTop>()
            .AddSingleton<BauCuaLocThuTop>()
            .AddSingleton<BauCuaLocThuSubscribeCommand>()
            .AddSingleton<BauCuaLocThuUnsubscribeCommand>()
            .AddSingleton<BauCuaLocThuBetCommand>()
            .AddSingleton<BauCuaLocThuBetMultiCommand>()
            .AddSingleton<BauCuaLocThuBetHistoryCommand>()
            .AddSingleton<BauCuaLocThuTopCommand>()
            .AddSingleton<BauCuaLocThuJackpotHistoryCommand>()
            .AddSingleton<BauCuaLocThuChatCommand>()
            .AddSingleton<IDualGame, BauCuaLocThuDualGame>();
}
