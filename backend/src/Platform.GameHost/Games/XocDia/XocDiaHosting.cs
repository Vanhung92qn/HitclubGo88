using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// What every Xóc Đĩa version has of its own in the host (CLAUDE.md, a game's family and its versions): its round store, its
/// chat store and its bet writer, each registered under the version's gid — keyed services, and NONE without a key, so that
/// a part of a version that forgot its key fails at startup instead of being handed another version's store (the lead,
/// 2026-10-16). The parts take theirs with <c>[FromKeyedServices(gid)]</c>. What the versions share — the numbers
/// (<see cref="XocDiaMetrics"/>) and the draws' source — is registered once, by whichever version comes first.
/// </summary>
internal static class XocDiaHosting
{
    /// <summary>A version's own parts, under its <paramref name="gameId"/>: its store over its <paramref name="rooms"/>, its chat, its bet writer.</summary>
    public static IServiceCollection AddXocDiaVersion(this IServiceCollection services, short gameId, short rooms)
    {
        services.TryAddSingleton<XocDiaMetrics>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        return services
            .AddKeyedSingleton<IXocDiaRoundStore>(gameId, (provider, _) => new XocDiaRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                gameId,
                rooms,
                provider.GetService<IConfiguration>()))
            .AddKeyedSingleton<IXocDiaChat>(gameId, (provider, _) => new XocDiaChatStore(provider.GetRequiredService<NpgsqlDataSource>(), gameId))
            .AddKeyedSingleton(gameId, (provider, _) => new XocDiaBetWriter(
                provider.GetRequiredKeyedService<IXocDiaRoundStore>(gameId),
                provider.GetRequiredService<RetryJitter>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<XocDiaMetrics>(),
                provider.GetRequiredService<ILogger<XocDiaBetWriter>>()))
            // Not AddHostedService: it registers by TryAddEnumerable, which takes one hosted service an implementation type —
            // a second version's writer would never start.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XocDiaBetWriter>(gameId));
    }
}
