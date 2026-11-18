using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>Baccarat Live's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class BaccaratLiveHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family B): MORE than 50 000 to chat (the
    /// page refuses at <c>gold &lt;= 5e4</c>, r002/C5BCL_ChatController.ts:157), its input box's 100 (scenes/c5_baccarat_livestream.scene,
    /// <c>cc.EditBox._maxLength</c>), no word limit. Its id is the one the opening frame names (<see cref="BaccaratLiveWire.ChatRoomId"/>).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        global::Games.Baccarat.Live.BaccaratLiveRules.Id,
        BaccaratLiveWire.ChatRoomId,
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: 100));

    public static IServiceCollection AddBaccaratLive(this IServiceCollection services) => services
        .AddSingleton(provider => BaccaratLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<BaccaratLiveCrowd>()
        .AddSingleton<BaccaratLiveVirtualTable>()
        // What the core asks, as our round closes, of the guests the table showed (a Sunwin pop shared with them; taken only once the
        // game's rules are a jackpot's) — drawn on every host as our round opens, a page open or not.
        .AddSingleton<ILiveShownStakes>(provider => provider.GetRequiredService<BaccaratLiveVirtualTable>())
        .AddHostedService<BaccaratLiveGuestFollower>()
        .AddSingleton<BaccaratLiveVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<BaccaratLiveVirtualTop>())
        .AddHostedService<BaccaratLiveCrowdRoster>()
        .AddHostedService<BaccaratLiveBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, BaccaratLiveGame>();
}
