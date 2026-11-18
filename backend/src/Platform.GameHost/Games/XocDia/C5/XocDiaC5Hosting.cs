using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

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
            // owner 2026-11-17: every C5 game needs 50 001 (> 50 000) to chat; the server refuses under it now, the page's own 20 000 gate rises to 50 000 in the client patch.
            new LivestreamChatRules(LeastBalance: 50_001, MostLength: table.ChatMostLength, MostWordLength: MostWordLength));
    }

    /// <summary>The longest word the page shows in its chat: a line with a longer one is dropped (r001/C5XDLChatController.ts:111, 184).</summary>
    public const int MostWordLength = 8;

    public static IServiceCollection Add<TVersion>(IServiceCollection services)
        where TVersion : IXocDiaC5Version
    {
        services
            .AddSingleton(provider => XocDiaC5BotOptions<TVersion>.From(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<XocDiaC5Crowd<TVersion>>()
            .AddSingleton<XocDiaC5VirtualTable<TVersion>>()
            .AddSingleton<XocDiaC5VirtualTop<TVersion>>()
            .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<XocDiaC5VirtualTop<TVersion>>())
            .AddHostedService<XocDiaC5CrowdRoster<TVersion>>()
            .AddHostedService<XocDiaC5BotChatter<TVersion>>()
            .AddSingleton(ChatRoomOf(TVersion.Table))
            .AddSingleton<IC5LiveGame, XocDiaC5Game<TVersion>>();
        if (TVersion.Table.Jackpot)
        {
            // Xóc Đĩa Jackpot's pop is shared with the guests its table showed (the owner, 2026-11-18: as 305/306): the core asks the table
            // at each close — once the version's rules are jackpot rules (its part B); before, the core ignores it —, and every host draws
            // each round's plan as it opens, not when a page first asks, so whichever host holds the lease can say.
            services
                .AddSingleton<ILiveShownStakes>(provider => provider.GetRequiredService<XocDiaC5VirtualTable<TVersion>>())
                .AddHostedService<XocDiaC5GuestFollower<TVersion>>();
        }

        return services;
    }
}
