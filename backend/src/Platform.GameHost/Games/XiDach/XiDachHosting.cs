using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// Xì Hoàng Gia in the game host (docs/THIET-KE-XI-HOANG-GIA.md §3): its store, the narrator that tells each socket its view, the driver that
/// runs the tables by the clock (a drain participant: the rounds are handed over before the sockets are told to go), and the game on the
/// host's cc30 socket — added BEFORE <see cref="Cc30Hosting.AddCc30"/>. Its switch, closed by V260, keeps every table shut until an operator
/// opens it. The store reads the lab gate from the configuration: while public sign-up is closed the admin's levers choose the dealer's
/// cards (docs/THIET-KE-XI-HOANG-GIA.md §18).
/// </summary>
internal static class XiDachHosting
{
    /// <summary>The platform's id of the version this host serves (V260's lease and switch rows).</summary>
    public const short GameId = 422;

    public static IServiceCollection AddXiDach(this IServiceCollection services)
    {
        // The guests (§19): the crowd's split between the games, read from the same configuration whichever game registers it first.
        services.TryAddSingleton(provider => CrowdUses.From(provider.GetRequiredService<IConfiguration>()));
        return services
            .AddSingleton(provider => new XiDachRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                GameId,
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<ILogger<XiDachRoundStore>>()))
            .AddSingleton<global::Games.XiDach.IRandomSource, global::Games.XiDach.CryptoRandomSource>()
            .AddSingleton(provider => XiDachBotOptions.FromConfiguration(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<XiDachGuests>()
            .AddSingleton<XiDachBotChatter>()
            .AddCc30Clock()
            .AddSingleton<XiDachNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XiDachNarrator>())
            .AddSingleton<XiDachDriver>()
            .AddHostedService(provider => provider.GetRequiredService<XiDachDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<XiDachDriver>())
            .AddSingleton(provider => new XiDachServices(
                provider.GetRequiredService<XiDachRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<XiDachNarrator>(),
                provider.GetRequiredService<global::Games.XiDach.IRandomSource>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, XiDachGame>();
    }
}
