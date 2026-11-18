using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>Baccarat Long Bảo's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class BaccaratLongBaoHosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HOP-DONG-BACCARAT-LONG-BAO.md §7, family B): MORE than 50 000 to chat (the page
    /// refuses at <c>gold &lt;= 5e4</c>) and under 50 characters (it refuses a line of 50 or more as spam) — r002/C5BCLLB_ChatController.ts:
    /// 165-168; no word limit. Its id is the one the opening frame names (<see cref="BaccaratLongBaoWire.ChatRoomId"/>).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        global::Games.Baccarat.LongBao.BaccaratLongBaoRules.Id,
        BaccaratLongBaoWire.ChatRoomId,
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: 49));

    public static IServiceCollection AddBaccaratLongBao(this IServiceCollection services) => services
        .AddCrowdTimeline()
        .AddSingleton(provider => BaccaratLongBaoBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<BaccaratLongBaoCrowd>()
        .AddSingleton<BaccaratLongBaoVirtualTable>()
        .AddSingleton<BaccaratLongBaoVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<BaccaratLongBaoVirtualTop>())
        .AddHostedService<BaccaratLongBaoCrowdRoster>()
        .AddHostedService<BaccaratLongBaoBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, BaccaratLongBaoGame>();
}
