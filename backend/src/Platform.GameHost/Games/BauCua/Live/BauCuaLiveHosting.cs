using Platform.GameHost.Games.Live.C5;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>Bầu Cua Live's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3).</summary>
internal static class BauCuaLiveHosting
{
    public static IServiceCollection AddBauCuaLive(this IServiceCollection services) => services
        .AddSingleton(provider => BauCuaLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<BauCuaLiveCrowd>()
        .AddSingleton<BauCuaLiveVirtualTable>()
        .AddHostedService<BauCuaLiveCrowdRoster>()
        .AddSingleton<IC5LiveGame, BauCuaLiveGame>();
}
