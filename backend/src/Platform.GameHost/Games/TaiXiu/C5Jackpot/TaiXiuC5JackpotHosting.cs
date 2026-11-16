using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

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
        new LivestreamChatRules(LeastBalance: 20_001, MostLength: 150));

    public static IServiceCollection AddTaiXiuC5Jackpot(this IServiceCollection services) => services
        .AddSingleton(provider => TaiXiuC5JackpotBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<TaiXiuC5JackpotCrowd>()
        .AddSingleton<TaiXiuC5JackpotVirtualTable>()
        .AddSingleton<TaiXiuC5JackpotVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<TaiXiuC5JackpotVirtualTop>())
        .AddSingleton<TaiXiuC5JackpotAudience>()
        .AddHostedService<TaiXiuC5JackpotCrowdRoster>()
        .AddHostedService<TaiXiuC5JackpotBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, TaiXiuC5JackpotGame>();
}
