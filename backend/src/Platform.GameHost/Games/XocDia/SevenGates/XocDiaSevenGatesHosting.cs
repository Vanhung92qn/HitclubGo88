using System.Globalization;
using Games.XocDia;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The generation-B Xóc Đĩa (2009, SevenGates; docs/cong/go88/HOP-DONG-XOC-DIA.md) in the game host, every part of it under 2009 —
/// keyed services. Its tables are its own: its options (<see cref="XocDiaSevenGatesOptions.For"/>), its round driver
/// (<see cref="XocDiaSevenGatesDriver"/>, a drain participant), its virtual table and its guests' chat; its stores and bet writer are
/// the family's (<see cref="XocDiaHosting.AddXocDiaVersion"/>). Its narrator and game speak the generation-B wire
/// (<see cref="XocDiaSevenGatesNarrator"/>, <see cref="XocDiaSevenGatesGame"/>). Its virtual table — guests in the four house rooms,
/// none at the players' tables — and its guests' chat are registered under 2009 behind the version's master switch
/// (<see cref="BotsEnabledKey"/>, compose's <c>XocDia__SevenGates__Bots__Enabled</c>; docs/THIET-KE-QUAN-LY-BOT.md §16.2): off unless set.
/// Everything else — how many guests, how often they bet, their chat and its pace — is 2009's row of the bot settings (V802), read where
/// it is used. While 2009's switch is closed — as V585 brought it in — no table plays and every join is refused. "Hũ Phụng", the Phoenix room's
/// jackpot (<see cref="XocDiaSevenGatesJackpot"/>), is under 2009 too: on only with its switch (<c>Jackpot:Games:2009:Enabled</c>, compose's
/// <c>Jackpot__Games__2009__Enabled</c>) on AND public sign-up explicitly closed (<see cref="JackpotSwitch"/>).
/// Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>).
/// </summary>
internal static class XocDiaSevenGatesHosting
{
    /// <summary>Whether 2009's house rooms show the virtual table's guests and crowd, and its guests talk: the master switch, off unless set.</summary>
    public const string BotsEnabledKey = "XocDia:SevenGates:Bots:Enabled";

    /// <summary>
    /// The lines a room's guests may say a minute without bot settings (a host that has not read them yet shows no guest anyway): with them,
    /// the row's <c>chat_per_hour</c>.
    /// </summary>
    public const int DefaultChatPerMinute = 10;

    /// <summary>The version: all seven gates (<see cref="XocDiaVariants.SevenGates"/>), its rows brought in by V585, its virtual table's switch its own.</summary>
    public static XocDiaSevenGatesVersion Version { get; } = new(
        XocDiaVariants.SevenGates,
        "Xóc Đĩa (seven gates)",
        "V585",
        BotsEnabledKey);

    public static IServiceCollection AddXocDiaSevenGates(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; this game's driver and narrator read the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.AddCrowdTimeline();
        services.AddBotChatTails();
        services.AddVirtualTablesShown();

        var version = Version;
        var gameId = version.GameId;
        var options = XocDiaSevenGatesOptions.For(version);
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));

        // Every hosted service by AddSingleton, never AddHostedService (TryAddEnumerable takes one hosted service a type: a second
        // version's driver would be of the same type).
        return services
            .AddKeyedSingleton(gameId, options)
            // The Phoenix room's jackpot: on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                return new XocDiaSevenGatesJackpot(
                    JackpotSwitch.Asked(configuration, gameId),
                    JackpotSwitch.Read(configuration, gameId),
                    provider.GetRequiredService<JackpotStore>(),
                    provider.GetRequiredService<ILogger<XocDiaSevenGatesJackpot>>());
            })
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesDriver>(
                provider,
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesJackpot>(gameId)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            .AddXocDiaVersion(gameId, (short)options.Tables.Count)
            // The master switch read as a boolean, so that a word that is not one stops the host.
            .AddKeyedSingleton(gameId, (provider, _) => new XocDiaSevenGatesVirtualTable(
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                provider.GetRequiredService<IConfiguration>().GetValue<bool>(version.BotsEnabledKey),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                // The table asked at each tick — its switch, and whether the bot settings give it names —: off, its guests say nothing. On,
                // its chat is the row's chat_on and chat_per_hour.
                var table = provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(gameId);
                return new XocDiaSevenGatesBotChatter(
                    gameId,
                    () => table.Enabled,
                    chatOn: true,
                    DefaultChatPerMinute,
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<ILogger<XocDiaSevenGatesBotChatter>>(),
                    provider.GetRequiredService<IBotKnobs>(),
                    provider.GetRequiredKeyedService<XocDiaSevenGatesJackpot>(gameId).On);
            })
            // The chat writers' names its 102 carries (dn), read for the writers not seated on this host.
            .AddSingleton<IXocDiaSevenGatesNames>(provider => new XocDiaSevenGatesNameStore(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var narrator = ActivatorUtilities.CreateInstance<XocDiaSevenGatesNarrator>(
                    provider,
                    provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                    provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                    provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                    provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(gameId),
                    provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(gameId),
                    provider.GetRequiredKeyedService<XocDiaSevenGatesJackpot>(gameId));

                // The house rooms alone have guests: what they show, for the admin page.
                var shown = provider.GetRequiredService<VirtualTablesShown>();
                for (var room = XocDiaSevenGatesWire.FirstHouseRoom; room < XocDiaSevenGatesWire.Rooms; room++)
                {
                    var table = room;
                    shown.Track(gameId, table.ToString(CultureInfo.InvariantCulture), () => narrator.VirtualShown(table));
                }

                return narrator;
            })
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesNarrator>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesGame>(
                provider,
                provider.GetRequiredKeyedService<XocDiaSevenGatesNarrator>(gameId),
                provider.GetRequiredKeyedService<XocDiaBetWriter>(gameId),
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesJackpot>(gameId)))
            .AddSingleton<IHouseRoomGame>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesGame>(gameId));
    }
}
