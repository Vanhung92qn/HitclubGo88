using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// Chắn in the game host (docs/THIET-KE-CHAN.md §2, §7): its store, the narrator that tells each socket its frames, the driver that runs
/// the tables by the clock (a drain participant: the lease is offered before the sockets are told to go), and the game on the host's cc30
/// socket — added BEFORE <see cref="Cc30Hosting.AddCc30"/>. Its switch, closed by V320, keeps every table shut until an operator opens it.
/// </summary>
internal static class ChanHosting
{
    /// <summary>The platform's id of the game (V320's lease and switch rows).</summary>
    public const short GameId = 408;

    public static IServiceCollection AddChan(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new ChanRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                GameId)
            {
                // The admin's levers play only while the lab is closed (docs/THIET-KE-CHAN.md §15), as for every game.
                LeversOn = () => IdentityOptions.RegistrationClosed(provider.GetRequiredService<IConfiguration>()),
                Random = provider.GetRequiredService<global::Games.Chan.IRandomSource>(),
            })
            .AddSingleton<global::Games.Chan.IRandomSource, global::Games.Chan.CryptoRandomSource>()
            .AddSingleton<ChanNarrator>()
            // The card bots' reserve: the card tables' own on a host that has them, read the same way here otherwise (as Trên Dưới's bots).
            .AddSingleton(provider => new ChanBots(
                provider.GetRequiredService<ChanRoundStore>(),
                provider.GetService<ICardBotReserve>()
                    ?? new CardBotReserveStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()),
                provider.GetRequiredService<global::Games.Chan.IRandomSource>(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<ChanBots>>()))
            .AddHostedService(provider => provider.GetRequiredService<ChanNarrator>())
            .AddSingleton<ChanDriver>()
            .AddHostedService(provider => provider.GetRequiredService<ChanDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<ChanDriver>())
            .AddSingleton(provider => new ChanServices(
                provider.GetRequiredService<ChanRoundStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<ChanNarrator>(),
                provider.GetRequiredService<global::Games.Chan.IRandomSource>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, ChanGame>();
}
