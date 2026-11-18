using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// The classic Xóc Đĩa in the game host (docs/THIET-KE-XOC-DIA.md §12): its stores (rounds, chat) and bet writer under gid 9
/// (<see cref="XocDiaHosting.AddXocDiaVersion"/>), the six tables' round driver (a drain participant: it hands its lease over and
/// never voids), its virtual table and its guests' chat (off unless switched on, by switches of its own), the narrator, and the
/// game on zone "Simms" (<see cref="IHouseRoomGame"/>, which the socket reads at startup). Requires the realtime services
/// (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the jitter, the drain, the balances and the house
/// rooms. While game 9's switch is closed — as V027 brought it in — no table plays and every join is refused.
/// </summary>
internal static partial class XocDiaClassicHosting
{
    /// <summary>
    /// Whether the tables show the classic virtual table's guests and crowd: off unless set, the owner turns it on — and on only
    /// while the crowd's names set some aside for game 9 (<c>Crowd:Uses:9</c>, <see cref="CrowdUses"/>): its guests are those.
    /// The classic game's own switch: Tứ Linh's (<c>XocDia:Virtual:Enabled</c>) never turns it on or off.
    /// </summary>
    public const string VirtualEnabledKey = "XocDia:Classic:Virtual:Enabled";

    /// <summary>Whether the classic virtual table's guests talk (<see cref="XocDiaClassicBotChatter"/>): off unless set, and only with the table on.</summary>
    public const string VirtualChatEnabledKey = "XocDia:Classic:Virtual:ChatEnabled";

    /// <summary>The lines a table's guests may say a minute, all together: 0 to 600, Tài Xỉu's and Sicbo's number unless set.</summary>
    public const string VirtualChatPerMinuteKey = "XocDia:Classic:Virtual:ChatPerMinute";

    public static IServiceCollection AddXocDiaClassic(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; the classic game's driver and narrator read the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The crowd's names split between the games: Tài Xỉu registers the one split (AddTaiXiu); a host without it reads the same.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the tables' last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();

        return services
            .AddSingleton(XocDiaClassicOptions.Production)
            .AddSingleton<XocDiaClassicDriver>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaClassicDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<XocDiaClassicDriver>())
            // Its store, chat and bet writer, under gid 9 — the writer's hosted service after the driver's, as Tứ Linh's.
            .AddXocDiaVersion(XocDiaClassicOptions.GameId, (short)XocDiaClassicOptions.Production.Tables.Count)
            .AddSingleton(provider =>
            {
                var enabled = provider.GetRequiredService<IConfiguration>().GetValue<bool>(VirtualEnabledKey);
                // One name in one place at a time (owner, 2026-10-16): the guests are the crowd's names game 9 holds — none set
                // aside, the table stays off rather than show names the other games show.
                var table = new XocDiaClassicVirtualTable(
                    provider.GetRequiredService<XocDiaClassicOptions>(),
                    enabled,
                    provider.GetRequiredService<CrowdTimeline>(),
                    provider.GetRequiredService<BusinessCalendar>(),
                    provider.GetRequiredService<IBotKnobs>());
                // Said only once the split is known: with the bot settings in the database, a table made before their first read has no
                // names yet — it asks at each tick, and they come.
                if (enabled && provider.GetRequiredService<CrowdTimeline>().IsKnown && !table.Enabled)
                {
                    Log.NoNames(provider.GetRequiredService<ILogger<XocDiaClassicVirtualTable>>());
                }

                return table;
            })
            .AddSingleton(provider =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var chatOn = configuration.GetValue<bool>(VirtualChatEnabledKey);
                var perMinute = configuration.GetValue(VirtualChatPerMinuteKey, TaiXiuBotOptions.DefaultChatPerMinute);
                // The table's switch asked at each tick: whether it has names is the bot settings', read live.
                var table = provider.GetRequiredService<XocDiaClassicVirtualTable>();
                return new XocDiaClassicBotChatter(
                    () => table.Enabled,
                    chatOn,
                    perMinute is >= 0 and <= 600
                        ? perMinute
                        : throw new InvalidOperationException($"{VirtualChatPerMinuteKey} must be a whole number between 0 and 600; got '{perMinute}'."),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<XocDiaClassicBotChatter>>(),
                    provider.GetRequiredService<IBotKnobs>());
            })
            .AddSingleton<XocDiaClassicNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaClassicNarrator>())
            .AddSingleton<IHouseRoomGame, XocDiaClassicGame>();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa (classic)'s virtual table stays off: Crowd:Uses:9 sets no crowd name aside for game 9 — its guests are crowd names, one place at a time, and it shows none another game may show")]
        public static partial void NoNames(ILogger logger);
    }
}
