using Games.XiDach;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What every Xì Dách version has of its own in the host (CLAUDE.md, a game's family and its versions; docs/cong/THIET-KE-XI-DACH-DOI-B.md
/// §3.2–3.3): its store, its guests' switches, its guests, their chat, its virtual top and the driver that runs its tables by the clock —
/// each registered under the version's gid, and NONE without a key, as Bầu Cua's (BauCuaHosting): a part of a version that forgot its key
/// fails at startup instead of being handed another version's store. What the versions share — the draws' source, the cc30 clock, the
/// crowd's split — is registered once, by whichever version comes first. A version's switch, closed by its migration (V260 for 422), keeps
/// every table shut until an operator opens it. The store reads the lab gate from the configuration: while public sign-up is closed the
/// admin's levers choose the dealer's cards (docs/THIET-KE-XI-HOANG-GIA.md §18).
/// </summary>
internal static class XiDachHosting
{
    /// <summary>
    /// A version's own parts, under the gid of <paramref name="variant"/>, its guests' switches read under <paramref name="botsSection"/>
    /// (<see cref="XiDachBotOptions"/>). The version registers its narrator first, under its gid as an <see cref="IXiDachNarrator"/>
    /// too: its hosted service then starts before the driver's (a drain participant: it hands its rounds over, never refunds them for
    /// that), as Xì Hoàng Gia's always did.
    /// </summary>
    public static IServiceCollection AddXiDachVersion(this IServiceCollection services, XiDachVariant variant, string botsSection)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentException.ThrowIfNullOrEmpty(botsSection);
        var gameId = variant.GameId;

        // The guests (§19): the crowd's split between the games, read from the same configuration whichever game registers it first.
        services.AddCrowdTimeline();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        return services
            .AddCc30Clock()
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                gameId,
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<ILogger<XiDachRoundStore>>()))
            .AddKeyedSingleton(gameId, (provider, _) => XiDachBotOptions.FromConfiguration(provider.GetRequiredService<IConfiguration>(), botsSection))
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachGuests(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                gameId,
                provider.GetRequiredKeyedService<XiDachBotOptions>(gameId),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachBotChatter(
                provider.GetRequiredKeyedService<XiDachBotOptions>(gameId),
                gameId,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<XiDachBotChatter>>(),
                provider.GetService<IBotKnobs>()))
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachVirtualTop(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                gameId,
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetRequiredKeyedService<XiDachBotOptions>(gameId)))
            .AddKeyedSingleton(gameId, (provider, _) => new XiDachDriver(
                provider.GetRequiredKeyedService<XiDachRoundStore>(gameId),
                provider.GetRequiredService<IRandomSource>(),
                provider.GetRequiredKeyedService<IXiDachNarrator>(gameId),
                provider.GetRequiredKeyedService<XiDachGuests>(gameId),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<XiDachDriver>>()))
            // Not AddHostedService: it registers by TryAddEnumerable, which takes one hosted service an implementation type — a second
            // version's would never start.
            .AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<XiDachDriver>(gameId))
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredKeyedService<XiDachDriver>(gameId));
    }
}
