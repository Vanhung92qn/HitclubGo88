using Games.Aviator;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// Aviator in the game host (docs/THIET-KE-AVIATOR.md, docs/HOP-DONG-AVIATOR.md; CLAUDE.md, a game's family and its versions): every
/// version of <see cref="AviatorVersions"/> has its own options, numbers, store, history and round driver, each registered under its
/// gid and NONE without a key, as Bầu Cua's (BauCuaHosting): a part of a version that forgot its key fails at startup instead of being
/// handed another version's store. A version's own types take theirs with <c>[FromKeyedServices(gid)]</c>. What the versions share —
/// the instruments, the switches' store — is registered once, by whichever version comes first.
/// </summary>
internal static class AviatorHosting
{
    /// <summary>
    /// Every version's family parts — its driver runs on every host, and each game's switch decides whether its rounds open — then each
    /// version's own: Sun Phung's wire on the Sunwin gateway (<see cref="AviatorSunPhungHosting"/>), Classic's jackpot
    /// (<see cref="AviatorClassicHosting"/>).
    /// </summary>
    public static IServiceCollection AddAviator(this IServiceCollection services, IConfiguration configuration)
    {
        foreach (var gameId in AviatorVersions.All)
        {
            services.AddAviatorVersion(configuration, AviatorOptions.Of(gameId));
        }

        return services.AddAviatorSunPhung(configuration).AddAviatorClassic(configuration);
    }

    /// <summary>
    /// A version's own family parts, under the gid of <paramref name="options"/>: its options, its draws' source, its numbers, its round
    /// store and history, and its round driver (a drain participant: it hands the round over when the host stops, and refunds it only with
    /// nobody to take it). A version whose rules have a jackpot must register its <see cref="IAviatorJackpotClose"/> under its gid; one
    /// without hands its driver none.
    /// </summary>
    public static IServiceCollection AddAviatorVersion(this IServiceCollection services, IConfiguration configuration, AviatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);
        var gameId = options.GameId;
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IGameSwitches)))
        {
            services.AddSingleton<IGameSwitches, GameSwitchStore>();
        }

        services.TryAddSingleton<AviatorInstruments>();
        return services
            .AddKeyedSingleton(gameId, options)
            .AddKeyedSingleton<IRandomSource>(gameId, (_, _) => new CryptoRandomSource())
            .AddKeyedSingleton(gameId, (provider, _) => new AviatorMetrics(provider.GetRequiredService<AviatorInstruments>(), gameId))
            .AddKeyedSingleton<IAviatorRoundStore>(gameId, (provider, _) => new AviatorRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                gameId,
                provider.GetRequiredKeyedService<AviatorOptions>(gameId).Version,
                configuration,
                provider.GetRequiredService<ILogger<AviatorRoundStore>>()))
            .AddKeyedSingleton(gameId, (provider, _) => new AviatorHistoryStore(provider.GetRequiredService<NpgsqlDataSource>(), gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new AviatorDriver(
                provider.GetRequiredKeyedService<IAviatorRoundStore>(gameId),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredKeyedService<AviatorOptions>(gameId),
                provider.GetRequiredKeyedService<IRandomSource>(gameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<AviatorMetrics>(gameId),
                provider.GetRequiredService<ILogger<AviatorDriver>>(),
                // 🔴 Required when the version's rules have a jackpot: a version that forgot to register it does not start.
                provider.GetRequiredKeyedService<AviatorOptions>(gameId).Version.Jackpot is null
                    ? null
                    : provider.GetRequiredKeyedService<IAviatorJackpotClose>(gameId)))
            // Not AddHostedService: it registers by TryAddEnumerable, which takes one hosted service an implementation type — a second
            // version's driver would never start. The drain participant is not keyed: the host's drain asks every one.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<AviatorDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<AviatorDriver>(gameId));
    }
}
