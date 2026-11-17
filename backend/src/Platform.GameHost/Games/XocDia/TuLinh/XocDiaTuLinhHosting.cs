using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Xóc Đĩa Tứ Linh in the game host (docs/THIET-KE-XOC-DIA.md §3): its stores (rounds, chat) and bet writer under gid 14
/// (<see cref="XocDiaHosting.AddXocDiaVersion"/>), the four rooms' round driver (a
/// drain participant: it hands its lease over and never voids), the virtual table and its guests' chat, the
/// narrator, and the game on the Dual socket (<see cref="IDualGame"/>, which the gateway reads at startup). Requires the
/// realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>): the database door, the jitter, the drain and the
/// gateway.
/// </summary>
internal static partial class XocDiaTuLinhHosting
{
    /// <summary>
    /// Whether the rooms show the virtual table's guests and crowd (§4.12): off unless set, the owner turns it on — and on only
    /// while the crowd's names set some aside for game 14 (<c>Crowd:Uses:14</c>, <see cref="CrowdUses"/>): its guests are those.
    /// </summary>
    public const string VirtualEnabledKey = "XocDia:Virtual:Enabled";

    /// <summary>Whether the virtual table's guests talk (<see cref="XocDiaTuLinhBotChatter"/>): off unless set, and only with the table on.</summary>
    public const string VirtualChatEnabledKey = "XocDia:Virtual:ChatEnabled";

    /// <summary>The lines a room's guests may say a minute, all together: 0 to 600, Tài Xỉu's and Sicbo's number unless set.</summary>
    public const string VirtualChatPerMinuteKey = "XocDia:Virtual:ChatPerMinute";

    /// <summary>
    /// Whether the rooms' rankings show the virtual top's racers (<see cref="XocDiaTuLinhVirtualTop"/>): off unless set, and only with
    /// the table on and racers set aside for game 14 (<c>Crowd:Uses:14:Racers</c>) — a switch of its own, as Sicbo's and Bầu Cua's.
    /// </summary>
    public const string VirtualTopEnabledKey = "XocDia:Virtual:TopEnabled";

    public static IServiceCollection AddXocDiaTuLinh(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; Xóc Đĩa's driver reads the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The crowd's names split between the games: Tài Xỉu registers the one split (AddTaiXiu); a host without it reads the same.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the rooms' last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();

        // The shared jackpot core's store (LAB ONLY): whichever game with a jackpot comes first registers it.
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));

        return services
            .AddSingleton(XocDiaTuLinhOptions.Production)
            .AddSingleton<XocDiaTuLinhDriver>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaTuLinhDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<XocDiaTuLinhDriver>())
            // Its store, chat and bet writer, under gid 14 — the writer's hosted service where it always started, after the driver's.
            .AddXocDiaVersion(XocDiaTuLinhOptions.GameId, (short)XocDiaTuLinhOptions.AllRooms.Count)
            .AddSingleton(provider =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var enabled = configuration.GetValue<bool>(VirtualEnabledKey);
                // One name in one place at a time (owner, 2026-10-16): the guests are the crowd's names game 14 holds — none
                // set aside, the table stays off rather than show names the other games show.
                var uses = provider.GetRequiredService<CrowdTimeline>();
                var table = new XocDiaTuLinhVirtualTable(
                    provider.GetRequiredService<XocDiaTuLinhOptions>(), enabled, uses, provider.GetRequiredService<BusinessCalendar>(), provider.GetRequiredService<IBotKnobs>());
                // Said only once the split is known: with the bot settings in the database, a table made before their first read has no
                // names yet — it asks at each tick, and they come.
                if (enabled && uses.IsKnown && !table.Enabled)
                {
                    Log.NoNames(provider.GetRequiredService<ILogger<XocDiaTuLinhVirtualTable>>());
                }

                return table;
            })
            .AddSingleton(provider =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var chatOn = configuration.GetValue<bool>(VirtualChatEnabledKey);
                var perMinute = configuration.GetValue(VirtualChatPerMinuteKey, TaiXiuBotOptions.DefaultChatPerMinute);
                // The table's switch asked at each tick: whether it has names is the bot settings', read live.
                var table = provider.GetRequiredService<XocDiaTuLinhVirtualTable>();
                return new XocDiaTuLinhBotChatter(
                    () => table.Enabled,
                    chatOn,
                    perMinute is >= 0 and <= 600
                        ? perMinute
                        : throw new InvalidOperationException($"{VirtualChatPerMinuteKey} must be a whole number between 0 and 600; got '{perMinute}'."),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<XocDiaTuLinhBotChatter>>(),
                    provider.GetRequiredService<IBotKnobs>());
            })
            .AddSingleton(provider =>
            {
                var topOn = provider.GetRequiredService<IConfiguration>().GetValue<bool>(VirtualTopEnabledKey);
                var table = provider.GetRequiredService<XocDiaTuLinhVirtualTable>();
                var tableOn = table.Enabled;
                var top = new XocDiaTuLinhVirtualTop(
                    provider.GetRequiredKeyedService<IXocDiaRoundStore>(XocDiaTuLinhOptions.GameId),
                    provider.GetRequiredService<DatabaseWork>(),
                    provider.GetRequiredService<CrowdTimeline>(),
                    provider.GetRequiredService<BusinessCalendar>(),
                    () => table.Enabled,
                    topOn,
                    provider.GetRequiredService<IBotKnobs>());
                if (tableOn && topOn && !top.Enabled)
                {
                    Log.NoRacers(provider.GetRequiredService<ILogger<XocDiaTuLinhVirtualTop>>());
                }

                return top;
            })
            // The jackpot (LAB ONLY, docs/THIET-KE-HU.md model A): on only with its switch AND public sign-up closed.
            .AddSingleton(provider =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var (on, off) = JackpotSwitch.Read(configuration, XocDiaJackpotRoom.GameId);
                var logger = provider.GetRequiredService<ILogger<XocDiaTuLinhJackpot>>();
                if (on)
                {
                    Log.JackpotOn(logger);
                }
                else if (configuration.GetValue<bool>(JackpotSwitch.EnabledKey(XocDiaJackpotRoom.GameId)))
                {
                    Log.JackpotOff(logger, off!);
                }

                return new XocDiaTuLinhJackpot(on);
            })
            .AddSingleton<XocDiaTuLinhNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaTuLinhNarrator>())
            .AddSingleton<IDualGame, XocDiaTuLinhDualGame>();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa Tứ Linh's jackpot is ON — LAB ONLY: a number beside the game, popped only by an operator's ask in a round no wallet bet in, shared only to the virtual table's names (docs/THIET-KE-HU.md model A); public sign-up is closed")]
        public static partial void JackpotOn(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa Tứ Linh's jackpot stays off although switched on: {Why}")]
        public static partial void JackpotOff(ILogger logger, string why);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa's virtual table stays off: Crowd:Uses:14 sets no crowd name aside for game 14 — its guests are crowd names, one place at a time, and it shows none another game may show")]
        public static partial void NoNames(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa's virtual top stays off: Crowd:Uses:14:Racers sets no racer aside for game 14 — its racers are crowd names in no seat and among no guests that day")]
        public static partial void NoRacers(ILogger logger);
    }
}
