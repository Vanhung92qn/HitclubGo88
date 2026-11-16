using Games.RongHo.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>Rồng Hổ Live's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class RongHoLiveHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family C): 10 000 to chat — the page refuses
    /// under it (r000/C5_RHLChatViewController.ts:57) —, its input box's 100 (Scenes/c5_rongholive.scene:18801), no limit on a word. Its id is
    /// the one the bundle's CONFIG names (RongHoLiveWire.ChatRoomId).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        RongHoLiveRules.Id,
        RongHoLiveWire.ChatRoomId,
        new LivestreamChatRules(LeastBalance: 10_000, MostLength: 100, MostWordLength: null));

    public static IServiceCollection AddRongHoLive(this IServiceCollection services) => services
        .AddSingleton(provider => RongHoLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<RongHoLiveCrowd>()
        .AddSingleton<RongHoLiveVirtualTable>()
        .AddSingleton<RongHoLiveVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<RongHoLiveVirtualTop>())
        .AddSingleton<RongHoLiveAudience>()
        .AddHostedService<RongHoLiveCrowdRoster>()
        .AddHostedService<RongHoLiveBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, RongHoLiveGame>();
}
