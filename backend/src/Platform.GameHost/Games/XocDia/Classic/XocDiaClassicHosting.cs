using Games.XocDia;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// A version of the classic Xóc Đĩa in the game host (docs/THIET-KE-XOC-DIA.md §12), every part of it under the version's gid —
/// keyed services, so that two versions run side by side and no part of one is handed another's: its options, its stores (rounds,
/// chat) and bet writer (<see cref="XocDiaHosting.AddXocDiaVersion"/>), the six tables' round driver (a drain participant: it hands
/// its lease over and never voids), its virtual table and its guests' chat (off unless switched on, by switches of the version's
/// own), the narrator, and the game on zone "Simms" (<see cref="IHouseRoomGame"/>, which the socket reads at startup). Requires the
/// realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the jitter, the drain, the
/// balances and the house rooms. While the version's switch is closed — as its migration brought it in — no table plays and every
/// join is refused. Its options, round driver, virtual table and guests' chat are the six tables' parts of 2009
/// (<see cref="XocDiaSevenGatesOptions"/>, <see cref="XocDiaSevenGatesDriver"/>, <see cref="XocDiaSevenGatesVirtualTable"/>,
/// <see cref="XocDiaSevenGatesBotChatter"/>), each its own instance under its own gid.
/// </summary>
internal static partial class XocDiaClassicHosting
{
    /// <summary>
    /// Whether the tables show the classic virtual table's guests and crowd: off unless set, the owner turns it on — and on only
    /// while the crowd's names set some aside for game 9 (<c>Crowd:Uses:9</c>, <see cref="CrowdUses"/>): its guests are those.
    /// The classic game's own switch: Tứ Linh's (<c>XocDia:Virtual:Enabled</c>) never turns it on or off.
    /// </summary>
    public const string VirtualEnabledKey = "XocDia:Classic:Virtual:Enabled";

    /// <summary>Whether the classic virtual table's guests talk (<see cref="XocDiaSevenGatesBotChatter"/>): off unless set, and only with the table on.</summary>
    public const string VirtualChatEnabledKey = "XocDia:Classic:Virtual:ChatEnabled";

    /// <summary>The lines a table's guests may say a minute, all together: 0 to 600, Tài Xỉu's and Sicbo's number unless set.</summary>
    public const string VirtualChatPerMinuteKey = "XocDia:Classic:Virtual:ChatPerMinute";

    /// <summary>Sunwin's classic game, the client's gid 9: six gates, its rows brought in by V027.</summary>
    public static XocDiaSevenGatesVersion Version { get; } = new(
        XocDiaVariants.Classic,
        "Xóc Đĩa (classic)",
        "V027",
        VirtualEnabledKey,
        VirtualChatEnabledKey,
        VirtualChatPerMinuteKey);

    /// <summary>
    /// Sunwin's classic game (<see cref="Version"/>) at the six tables, one per stake of the create-table popup
    /// (<see cref="XocDiaClassicWire.Stakes"/>) and in its order (owner, 2026-10-16: fixed tables, "Tạo bàn" and "Chơi nhanh" join
    /// one), each table's first chip its own, as the chip panel needs (<see cref="XocDiaClassicWire.ChipSlots"/>).
    /// </summary>
    public static XocDiaSevenGatesOptions Options { get; } = XocDiaSevenGatesOptions.For(Version);

    public static IServiceCollection AddXocDiaClassic(this IServiceCollection services, XocDiaSevenGatesVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        // Tài Xỉu registers the one store of the switches; the classic game's driver and narrator read the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The crowd's names split between the games: Tài Xỉu registers the one split (AddTaiXiu); a host without it reads the same.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the tables' last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();

        var gameId = version.GameId;
        var options = XocDiaSevenGatesOptions.For(version);

        // Every hosted service by AddSingleton, never AddHostedService: that one registers by TryAddEnumerable, which takes one
        // hosted service an implementation type — a second version's driver and narrator would never start.
        return services
            .AddKeyedSingleton(gameId, options)
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesDriver>(
                provider,
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            // Its store, chat and bet writer, under its gid — the writer's hosted service after the driver's, as Tứ Linh's.
            .AddXocDiaVersion(gameId, (short)options.Tables.Count)
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var enabled = provider.GetRequiredService<IConfiguration>().GetValue<bool>(version.VirtualEnabledKey);
                // One name in one place at a time (owner, 2026-10-16): the guests are the crowd's names the version's gid holds —
                // none set aside, the table stays off rather than show names the other games show.
                var table = new XocDiaSevenGatesVirtualTable(
                    provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                    enabled,
                    provider.GetRequiredService<CrowdTimeline>(),
                    provider.GetRequiredService<BusinessCalendar>(),
                    provider.GetRequiredService<IBotKnobs>());
                // Said only once the split is known: with the bot settings in the database, a table made before their first read has no
                // names yet — it asks at each tick, and they come.
                if (enabled && provider.GetRequiredService<CrowdTimeline>().IsKnown && !table.Enabled)
                {
                    Log.NoNames(provider.GetRequiredService<ILogger<XocDiaSevenGatesVirtualTable>>(), version.Name, gameId);
                }

                return table;
            })
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var chatOn = configuration.GetValue<bool>(version.VirtualChatEnabledKey);
                var perMinute = configuration.GetValue(version.VirtualChatPerMinuteKey, TaiXiuBotOptions.DefaultChatPerMinute);
                // The table's switch asked at each tick: whether it has names is the bot settings', read live.
                var table = provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(gameId);
                return new XocDiaSevenGatesBotChatter(
                    gameId,
                    () => table.Enabled,
                    chatOn,
                    perMinute is >= 0 and <= 600
                        ? perMinute
                        : throw new InvalidOperationException($"{version.VirtualChatPerMinuteKey} must be a whole number between 0 and 600; got '{perMinute}'."),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<XocDiaSevenGatesBotChatter>>(),
                    provider.GetRequiredService<IBotKnobs>());
            })
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaClassicNarrator>(
                provider,
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(gameId)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaClassicNarrator>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaClassicGame>(
                provider,
                provider.GetRequiredKeyedService<XocDiaClassicNarrator>(gameId),
                provider.GetRequiredKeyedService<XocDiaBetWriter>(gameId),
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId)))
            .AddSingleton<IHouseRoomGame>(provider => provider.GetRequiredKeyedService<XocDiaClassicGame>(gameId));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}'s virtual table stays off: Crowd:Uses:{GameId} sets no crowd name aside for game {GameId} — its guests are crowd names, one place at a time, and it shows none another game may show")]
        public static partial void NoNames(ILogger logger, string game, short gameId);
    }
}
