using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>Tài Xỉu Jackpot's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class TaiXiuC5JackpotHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family C): above 20 000 to chat — the page stops at
    /// <c>gold &lt;= 20000</c> (r000/C5TXJP_ChatViewController.ts:55, r003/C5TXJP_Define.ts:108) —, its input box's 150 (scene c5_taixiujackpot,
    /// <c>Node_EditBoxChat</c>), no word length. Its id is the page's (<see cref="TaiXiuC5JackpotWire.ChatRoomId"/>).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        TaiXiuC5JackpotRules.Gid,
        TaiXiuC5JackpotWire.ChatRoomId,
        // owner 2026-11-17: every C5 game needs 50 001 (> 50 000) to chat; the server refuses under it now, the page's own > 20 000 gate rises to 50 000 in the client patch.
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: 150));

    public static IServiceCollection AddTaiXiuC5Jackpot(this IServiceCollection services) => services
        .AddSingleton(provider => TaiXiuC5JackpotBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<TaiXiuC5JackpotCrowd>()
        .AddSingleton<TaiXiuC5JackpotVirtualTable>()
        // What the core's close asks of the guests shown (a Sunwin pop shared with them, owner 2026-11-18); the core takes it only once 327's
        // rules are a jackpot's (LiveHosting), and each round is drawn as it opens on every host, the lease's among them.
        .AddSingleton<ILiveShownStakes>(provider => provider.GetRequiredService<TaiXiuC5JackpotVirtualTable>())
        .AddHostedService<TaiXiuC5JackpotGuestFollower>()
        .AddSingleton<TaiXiuC5JackpotVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<TaiXiuC5JackpotVirtualTop>())
        .AddHostedService<TaiXiuC5JackpotCrowdRoster>()
        .AddHostedService<TaiXiuC5JackpotBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, TaiXiuC5JackpotGame>();
}
