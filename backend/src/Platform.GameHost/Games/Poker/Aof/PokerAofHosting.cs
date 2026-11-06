using Games.Poker;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Poker;
using Platform.Infrastructure.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// Poker AOF in the game host (docs/THIET-KE-POKER-AOF.md §3): its store, the narrator that tells each socket its view, the driver that runs
/// the tables by the clock (a drain participant: the hands are handed over before the sockets are told to go), and the game on the host's
/// cc30 socket — added BEFORE <see cref="Cc30Hosting.AddCc30"/>. Its switch, closed by V310, keeps every table shut until an operator opens it.
/// </summary>
internal static class PokerAofHosting
{
    /// <summary>The platform's id of the version this host serves (V310's levels, lease and switch rows).</summary>
    public const short GameId = 426;

    public static IServiceCollection AddPokerAof(this IServiceCollection services) =>
        services
            .AddSingleton(provider =>
            {
                // The admin's levers play only while the lab is closed (sign-up closed), as at every game (docs/TINH-NANG-CHO-PHEP.md).
                var configuration = provider.GetRequiredService<IConfiguration>();
                return new PokerTableStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<PostgresLedger>(), GameId)
                {
                    LeversOn = () => IdentityOptions.RegistrationClosed(configuration),
                };
            })
            .AddCc30Clock()
            .AddSingleton<PokerAofNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<PokerAofNarrator>())
            .AddSingleton(provider => new PokerAofBots(
                provider.GetRequiredService<PokerTableStore>(),
                provider.GetService<ICardBotReserve>()
                    ?? new CardBotReserveStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()),
                new CryptoShuffleSource(),
                provider.GetRequiredService<BusinessCalendar>().TimeZone,
                provider.GetRequiredService<ILogger<PokerAofBots>>()))
            .AddSingleton(provider => new PokerAofDriver(
                provider.GetRequiredService<PokerTableStore>(),
                new CryptoShuffleSource(),
                provider.GetRequiredService<PokerAofNarrator>(),
                provider.GetRequiredService<PokerAofBots>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<PokerAofDriver>>()))
            .AddHostedService(provider => provider.GetRequiredService<PokerAofDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<PokerAofDriver>())
            .AddSingleton(provider => new PokerAofServices(
                provider.GetRequiredService<PokerTableStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<PokerAofNarrator>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, PokerAofGame>();
}
