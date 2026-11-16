using Games.Sicbo.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>Sicbo Live's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class SicboLiveHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family B): more than 50 000 to chat — the page
    /// stops at <c>gold &lt;= 50000</c> (r001/C5SBL_ChatController.ts:153) —, its input box's 100 (data/scene/c5-sicbo-livestream.scene
    /// <c>_maxLength</c>), no word limit. Its id is the one the opening frame names (<see cref="SicboLiveWire.ChatRoomId"/>).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        SicboLiveRules.Id,
        SicboLiveWire.ChatRoomId,
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: 100));

    public static IServiceCollection AddSicboLive(this IServiceCollection services) => services
        .AddSingleton(provider => SicboLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<SicboLiveCrowd>()
        .AddSingleton<SicboLiveVirtualTable>()
        .AddSingleton<SicboLiveVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<SicboLiveVirtualTop>())
        .AddSingleton<SicboLiveAudience>()
        .AddHostedService<SicboLiveCrowdRoster>()
        .AddHostedService<SicboLiveBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, SicboLiveGame>();
}
