using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>Bầu Cua Live's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class BauCuaLiveHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family A): 20 000 to chat
    /// (r001/C5BCLChatController.ts:232), its input box's 100 (scenes/c5baucualive.scene:16094), no word over 8
    /// (r001/C5BCLChatController.ts:111, 233). Its id is the one the opening frame names (BauCuaLiveWire.ChatRoomId).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        global::Games.BauCua.Live.BauCuaLiveRules.Id,
        BauCuaLiveWire.ChatRoomId,
        // owner 2026-11-17: every C5 game needs 50 001 (> 50 000) to chat; the server refuses under it now, the page's own 20 000 gate rises to 50 000 in the client patch.
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: BauCuaLiveChatComposer.MostLength, MostWordLength: BauCuaLiveChatComposer.MostWordLength));

    public static IServiceCollection AddBauCuaLive(this IServiceCollection services) => services
        .AddSingleton(provider => BauCuaLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<BauCuaLiveCrowd>()
        .AddSingleton<BauCuaLiveVirtualTable>()
        .AddSingleton<BauCuaLiveVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<BauCuaLiveVirtualTop>())
        .AddSingleton<BauCuaLiveAudience>()
        .AddHostedService<BauCuaLiveCrowdRoster>()
        .AddHostedService<BauCuaLiveBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, BauCuaLiveGame>();
}
