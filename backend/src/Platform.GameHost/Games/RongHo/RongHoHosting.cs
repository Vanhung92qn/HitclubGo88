using Games.RongHo;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What every Rồng Hổ version has of its own in the host (CLAUDE.md, a game's family and its versions; docs/THIET-KE-RONG-HO.md
/// §12, step 4): its rules and its virtual table's switches, its numbers, its round store and history, the round as this host
/// reads it, its bet writer, its round driver, its crowd, its virtual table and its guests' chat — each registered under the
/// version's gid, and NONE without a key, as Xóc Đĩa's (XocDiaHosting; the lead, 2026-10-16): a part of a version that forgot
/// its key fails at startup instead of being handed another version's store. A version's own types take theirs with
/// <c>[FromKeyedServices(gid)]</c>. What the versions share — the instruments, the draws' source, the switches' store, the
/// crowd's split — is registered once, by whichever version comes first.
/// </summary>
internal static class RongHoHosting
{
    /// <summary>
    /// A version's own parts, under the gid of <paramref name="options"/>, its virtual table's switches read under
    /// <paramref name="botsSection"/> (<see cref="RongHoBotOptions"/>), its guests speaking in its <paramref name="voice"/>. Its
    /// hosted services start in the order Rồng Hổ's always did — the round view, the bet writer, the driver (a drain
    /// participant: it hands its round over, never refunds it for that) — ahead of the version's narrator, which the version
    /// registers next.
    /// </summary>
    public static IServiceCollection AddRongHoParts(
        this IServiceCollection services, IConfiguration configuration, RongHoOptions options, string botsSection, RongHoChatVoice voice)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(voice);
        var gameId = options.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            // Tài Xỉu registers the one store of the switches; Rồng Hổ's drivers read the same.
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The crowd's names split between the games (Tài Xỉu registers the same, one for the host): the tables' guests and racers.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the room's last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        services.TryAddSingleton<RongHoInstruments>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        // The shared jackpot core's store (LAB ONLY): whichever game with a jackpot comes first registers it.
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            .AddKeyedSingleton(gameId, options)
            .AddKeyedSingleton(gameId, RongHoBotOptions.FromConfiguration(configuration, botsSection))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoMetrics(provider.GetRequiredService<RongHoInstruments>(), gameId))
            .AddKeyedSingleton<IRongHoRoundStore>(gameId, (provider, _) => new RongHoRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                gameId,
                configuration))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoRoundView(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(gameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RongHoRoundView>>()))
            // Not AddHostedService: it registers by TryAddEnumerable, which takes one hosted service an implementation type —
            // a second version's would never start.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RongHoRoundView>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoBetWriter(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(gameId),
                provider.GetRequiredKeyedService<RongHoOptions>(gameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<RongHoMetrics>(gameId),
                provider.GetRequiredService<ILogger<RongHoBetWriter>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RongHoBetWriter>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoDriver(
                provider.GetRequiredKeyedService<IRongHoRoundStore>(gameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<RongHoOptions>(gameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<RongHoMetrics>(gameId),
                provider.GetRequiredKeyedService<RongHoJackpot>(gameId),
                provider.GetRequiredService<ILogger<RongHoDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<RongHoDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<RongHoDriver>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoCrowd(
                provider.GetRequiredKeyedService<RongHoOptions>(gameId),
                provider.GetRequiredKeyedService<RongHoBotOptions>(gameId),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>()))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoVirtualTable(
                provider.GetRequiredKeyedService<RongHoCrowd>(gameId), provider.GetRequiredService<IBotKnobs>()))
            // The game's jackpot (model A, LAB ONLY): on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoJackpot(
                gameId,
                JackpotSwitch.Asked(configuration, gameId),
                JackpotSwitch.Read(configuration, gameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<RongHoVirtualTable>(gameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RongHoJackpot>>()))
            .AddKeyedSingleton(gameId, (provider, _) => new RongHoBotChatter(
                provider.GetRequiredKeyedService<RongHoBotOptions>(gameId),
                voice,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RongHoBotChatter>>(),
                provider.GetRequiredService<IBotKnobs>(),
                gameId));
    }
}
