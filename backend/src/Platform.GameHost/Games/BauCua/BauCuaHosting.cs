using Games.BauCua;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What every Bầu Cua version has of its own in the host (CLAUDE.md, a game's family and its versions; docs/THIET-KE-BAU-CUA.md
/// §12, step 4): its rules and its virtual table's switches, its numbers, its round store and history, the round as this host
/// reads it, its bet writer, its round driver, its crowd, its virtual table and its guests' chat — each registered under the
/// version's gid, and NONE without a key, as Xóc Đĩa's (XocDiaHosting; the lead, 2026-10-16): a part of a version that forgot
/// its key fails at startup instead of being handed another version's store. A version's own types take theirs with
/// <c>[FromKeyedServices(gid)]</c>. What the versions share — the instruments, the draws' source, the switches' store, the
/// crowd's split — is registered once, by whichever version comes first.
/// </summary>
internal static class BauCuaHosting
{
    /// <summary>
    /// A version's own parts, under the gid of <paramref name="options"/>, its virtual table's switches read under
    /// <paramref name="botsSection"/> (<see cref="BauCuaBotOptions"/>), its guests speaking in its <paramref name="voice"/>. Its
    /// hosted services start in the order Lộc Thú's always did — the round view, the bet writer, the driver (a drain
    /// participant: it hands its round over, never refunds it for that) — ahead of the version's narrator, which the version
    /// registers next.
    /// </summary>
    public static IServiceCollection AddBauCuaVersion(
        this IServiceCollection services, IConfiguration configuration, BauCuaOptions options, string botsSection, BauCuaChatVoice voice)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(voice);
        var gameId = options.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            // Tài Xỉu registers the one store of the switches; Bầu Cua's drivers read the same.
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        // The crowd's names split between the games (Tài Xỉu registers the same, one for the host): the tables' guests and racers.
        services.AddCrowdTimeline();
        // The chat rooms' tails: the room's last lines kept across a deploy (with the bot settings in the database).
        services.AddBotChatTails();
        services.TryAddSingleton<BauCuaInstruments>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        // The jackpots' store (V031, docs/THIET-KE-HU.md model A): one for every game that has a jackpot.
        services.TryAddSingleton(provider => new JackpotStore(provider.GetRequiredService<NpgsqlDataSource>()));
        return services
            .AddKeyedSingleton(gameId, options)
            .AddKeyedSingleton(gameId, BauCuaBotOptions.FromConfiguration(configuration, botsSection))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaMetrics(provider.GetRequiredService<BauCuaInstruments>(), gameId))
            .AddKeyedSingleton<IBauCuaRoundStore>(gameId, (provider, _) => new BauCuaRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                gameId,
                configuration,
                options.Bonus,
                layout: options.Reels,
                luckyNumbers: options.DrawsLuckyNumber))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaRoundView(
                provider.GetRequiredKeyedService<IBauCuaRoundStore>(gameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<BauCuaRoundView>>()))
            // Not AddHostedService: it registers by TryAddEnumerable, which takes one hosted service an implementation type —
            // a second version's would never start.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BauCuaRoundView>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaBetWriter(
                provider.GetRequiredKeyedService<IBauCuaRoundStore>(gameId),
                provider.GetRequiredKeyedService<BauCuaOptions>(gameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<BauCuaMetrics>(gameId),
                provider.GetRequiredService<ILogger<BauCuaBetWriter>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BauCuaBetWriter>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaDriver(
                provider.GetRequiredKeyedService<IBauCuaRoundStore>(gameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<BauCuaOptions>(gameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<BauCuaMetrics>(gameId),
                provider.GetRequiredKeyedService<BauCuaJackpot>(gameId),
                provider.GetRequiredService<ILogger<BauCuaDriver>>()))
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<BauCuaDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<BauCuaDriver>(gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaCrowd(
                provider.GetRequiredKeyedService<BauCuaOptions>(gameId),
                provider.GetRequiredKeyedService<BauCuaBotOptions>(gameId),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>()))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaVirtualTable(
                provider.GetRequiredKeyedService<BauCuaCrowd>(gameId), provider.GetRequiredService<IBotKnobs>()))
            // The version's jackpot: on only with its switch on AND public sign-up explicitly closed (JackpotSwitch).
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaJackpot(
                gameId,
                JackpotSwitch.Asked(configuration, gameId),
                JackpotSwitch.Read(configuration, gameId),
                provider.GetRequiredService<JackpotStore>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<BauCuaVirtualTable>(gameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<BauCuaJackpot>>()))
            .AddKeyedSingleton(gameId, (provider, _) => new BauCuaBotChatter(
                provider.GetRequiredKeyedService<BauCuaBotOptions>(gameId),
                voice,
                options.Schedule.Start + options.Schedule.Betting + options.Schedule.Locked + options.Schedule.Reveal + options.Schedule.Finish,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<BauCuaBotChatter>>(),
                provider.GetRequiredService<IBotKnobs>(),
                gameId));
    }
}
