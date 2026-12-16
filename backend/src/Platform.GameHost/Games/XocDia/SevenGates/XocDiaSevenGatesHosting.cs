using Games.XocDia;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The generation-B Xóc Đĩa (2009, SevenGates; docs/cong/go88/HOP-DONG-XOC-DIA.md) in the game host, every part of it under 2009 —
/// keyed services, beside Sunwin's classic version (gid 9) and none of its parts handed to it. Its tables are its own: its options
/// (<see cref="XocDiaSevenGatesOptions.For"/>), its round driver (<see cref="XocDiaSevenGatesDriver"/>, a drain participant), its
/// virtual table and its guests' chat; its stores and bet writer are the family's (<see cref="XocDiaHosting.AddXocDiaVersion"/>).
/// Its narrator and game speak the generation-B wire (<see cref="XocDiaSevenGatesNarrator"/>, <see cref="XocDiaSevenGatesGame"/>) —
/// copied from the classic version's (commit bde4baa9), which stays Sunwin's alone. The virtual table and its guests' chat are
/// registered under 2009 with switches of their own, and stay OFF: the seven-gate table has no crowd curve of its own nor lines for
/// Sấp Đôi yet — its switch set, the table stays off and the host says why. While 2009's switch is closed — as V585 brought it in — no table plays and every join is refused.
/// Requires the realtime services (<see cref="RealtimeEndpoints.AddRealtimeEndpoints"/>).
/// </summary>
internal static partial class XocDiaSevenGatesHosting
{
    /// <summary>Whether 2009's tables would show a virtual table's guests and crowd. Read, and refused: the table stays off (see the class).</summary>
    public const string VirtualEnabledKey = "XocDia:SevenGates:Virtual:Enabled";

    /// <summary>Whether 2009's guests would talk: off, with the table.</summary>
    public const string VirtualChatEnabledKey = "XocDia:SevenGates:Virtual:ChatEnabled";

    /// <summary>The lines 2009's guests would say a minute: 0 to 600.</summary>
    public const string VirtualChatPerMinuteKey = "XocDia:SevenGates:Virtual:ChatPerMinute";

    /// <summary>The version: all seven gates (<see cref="XocDiaVariants.SevenGates"/>), its rows brought in by V585, its virtual table's switches its own.</summary>
    public static XocDiaSevenGatesVersion Version { get; } = new(
        XocDiaVariants.SevenGates,
        "Xóc Đĩa (seven gates)",
        "V585",
        VirtualEnabledKey,
        VirtualChatEnabledKey,
        VirtualChatPerMinuteKey);

    public static IServiceCollection AddXocDiaSevenGates(this IServiceCollection services)
    {
        // Tài Xỉu registers the one store of the switches; this game's driver and narrator read the same.
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.AddCrowdTimeline();
        services.AddBotChatTails();

        var version = Version;
        var gameId = version.GameId;
        var options = XocDiaSevenGatesOptions.For(version);

        // Every hosted service by AddSingleton, never AddHostedService (TryAddEnumerable takes one hosted service a type: the classic
        // version's driver is of the same type).
        return services
            .AddKeyedSingleton(gameId, options)
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesDriver>(
                provider,
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesDriver>(gameId))
            .AddXocDiaVersion(gameId, (short)options.Tables.Count)
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                // Read as the classic version reads its own, so that a word that is not a boolean stops the host all the same.
                if (configuration.GetValue<bool>(version.VirtualEnabledKey))
                {
                    Log.VirtualTableRefused(provider.GetRequiredService<ILogger<XocDiaSevenGatesVirtualTable>>(), version.Name, version.VirtualEnabledKey);
                }

                return new XocDiaSevenGatesVirtualTable(
                    provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                    enabled: false,
                    provider.GetRequiredService<CrowdTimeline>(),
                    provider.GetRequiredService<BusinessCalendar>(),
                    provider.GetRequiredService<IBotKnobs>());
            })
            .AddKeyedSingleton(gameId, (provider, _) =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var chatOn = configuration.GetValue<bool>(version.VirtualChatEnabledKey);
                var perMinute = configuration.GetValue(version.VirtualChatPerMinuteKey, TaiXiuBotOptions.DefaultChatPerMinute);
                // The table's switch asked at each tick: off, its guests say nothing.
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
            // The chat writers' names its 102 carries (dn), read for the writers not seated on this host.
            .AddSingleton<IXocDiaSevenGatesNames>(provider => new XocDiaSevenGatesNameStore(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesNarrator>(
                provider,
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesVirtualTable>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesBotChatter>(gameId)))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesNarrator>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => ActivatorUtilities.CreateInstance<XocDiaSevenGatesGame>(
                provider,
                provider.GetRequiredKeyedService<XocDiaSevenGatesNarrator>(gameId),
                provider.GetRequiredKeyedService<XocDiaBetWriter>(gameId),
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredKeyedService<IXocDiaChat>(gameId),
                provider.GetRequiredKeyedService<XocDiaSevenGatesOptions>(gameId)))
            .AddSingleton<IHouseRoomGame>(provider => provider.GetRequiredKeyedService<XocDiaSevenGatesGame>(gameId));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "{Game}'s virtual table stays off though {Key} is set: the seven-gate table has no crowd curve nor guests' lines of its own yet")]
        public static partial void VirtualTableRefused(ILogger logger, string game, string key);
    }
}
