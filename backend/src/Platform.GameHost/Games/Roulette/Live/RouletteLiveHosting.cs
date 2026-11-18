using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>Roulette C5's parts on the game host — its ONE line in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.3, §2.7).</summary>
internal static class RouletteLiveHosting
{
    /// <summary>The longest line the page's chat box takes (scenes/c5_roullet.scene: its EditBox's <c>_maxLength</c>).</summary>
    public const int MostChatLength = 40;

    /// <summary>The longest word the page shows: a line with a longer one is dropped whole (r001/C5RoulletChatController.ts:109-113, 183-185, 233).</summary>
    public const int MostChatWordLength = 8;

    /// <summary>
    /// The page's chat room as its client checks a line (docs/HUONG-DAN-VIET-GAME-LIVE.md §2.7, family A): 50 001 to chat — the owner's rule
    /// for every C5 page (2026-11-17); the page's own 20 000 gate rises to 50 000 with client patch #53 (RL8) —, its input box's 40, no word
    /// over 8. Its id is the one the opening frame names (RouletteLiveWire.ChatRoomId).
    /// </summary>
    public static readonly LivestreamChatRoom ChatRoom = new(
        global::Games.Roulette.Live.RouletteLiveRules.Id,
        RouletteLiveWire.ChatRoomId,
        new LivestreamChatRules(LeastBalance: 50_001, MostLength: MostChatLength, MostWordLength: MostChatWordLength));

    /// <summary>
    /// The game's own types only (docs/HUONG-DAN-VIET-GAME-LIVE.md §6): the crowd's split (<c>CrowdTimeline</c>) and the bot knobs are the
    /// host's, registered once by the families' hostings and the bot settings — a core test takes out whatever this line adds.
    /// </summary>
    public static IServiceCollection AddRouletteLive(this IServiceCollection services) => services
        .AddSingleton(provider => RouletteLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
        .AddSingleton<RouletteLiveCrowd>()
        .AddSingleton<RouletteLiveVirtualTable>()
        .AddSingleton<RouletteLiveVirtualTop>()
        .AddSingleton<IC5VirtualRacers>(provider => provider.GetRequiredService<RouletteLiveVirtualTop>())
        .AddHostedService<RouletteLiveCrowdRoster>()
        .AddHostedService<RouletteLiveBotChatter>()
        .AddSingleton(ChatRoom)
        .AddSingleton<IC5LiveGame, RouletteLiveGame>();
}
