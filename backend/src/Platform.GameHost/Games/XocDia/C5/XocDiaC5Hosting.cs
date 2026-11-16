using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>What a C5 version of Xóc Đĩa registers on the game host — called by each version's ONE line in LiveGameCatalog.</summary>
internal static class XocDiaC5Hosting
{
    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family A): 20 000 to chat
    /// (r001/C5XDLChatController.ts:230), the version's input box (321: 60, 329: 128), no word over 8 (r001/C5XDLChatController.ts:111, 233).
    /// Its id is the one the opening frame names.
    /// </summary>
    public static LivestreamChatRoom ChatRoomOf(XocDiaC5Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new LivestreamChatRoom(
            table.GameId,
            table.ChatRoomId,
            new LivestreamChatRules(LeastBalance: 20_000, MostLength: table.ChatMostLength, MostWordLength: MostWordLength));
    }

    /// <summary>The longest word the page shows in its chat: a line with a longer one is dropped (r001/C5XDLChatController.ts:111, 184).</summary>
    public const int MostWordLength = 8;

    public static IServiceCollection Add<TVersion>(IServiceCollection services)
        where TVersion : IXocDiaC5Version => services
        .AddSingleton(provider => XocDiaC5BotOptions<TVersion>.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<XocDiaC5Crowd<TVersion>>()
        .AddSingleton<XocDiaC5VirtualTable<TVersion>>()
        .AddSingleton<XocDiaC5VirtualTop<TVersion>>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<XocDiaC5VirtualTop<TVersion>>())
        .AddSingleton<XocDiaC5Audience<TVersion>>()
        .AddHostedService<XocDiaC5CrowdRoster<TVersion>>()
        .AddHostedService<XocDiaC5BotChatter<TVersion>>()
        .AddSingleton(ChatRoomOf(TVersion.Table))
        .AddSingleton<IC5LiveGame, XocDiaC5Game<TVersion>>();
}
