using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.CoUp;

/// <summary>
/// Cờ Úp in the game host (docs/THIET-KE-CO-UP.md §3): its store (the arrangement drawn by the operating system's cryptographic
/// generator), the narrator that tells each socket its view, the driver that runs the tables by the clock (a drain participant), and
/// the game on the host's cc30 socket — added BEFORE <see cref="Cc30Hosting.AddCc30"/>. Its switch, closed by V330, keeps every table
/// shut until an operator opens it.
/// </summary>
internal static class CoUpHosting
{
    /// <summary>The platform's id of the version this host serves (V330's lease and switch rows).</summary>
    public const short GameId = 402;

    public static IServiceCollection AddCoUp(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new CoUpStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                GameId,
                new global::Games.CoUp.CryptoRandomSource())
            {
                // The admin's levers play only while the lab is closed (docs/THIET-KE-CO-UP.md §11), as for every game.
                LeversOn = () => IdentityOptions.RegistrationClosed(provider.GetRequiredService<IConfiguration>()),
            })
            .AddCc30Clock()
            .AddSingleton<CoUpNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<CoUpNarrator>())
            .AddSingleton<CoUpDriver>()
            .AddHostedService(provider => provider.GetRequiredService<CoUpDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<CoUpDriver>())
            .AddHostedService<CoUpBotDirector>()
            .AddSingleton(provider => new CoUpServices(
                provider.GetRequiredService<CoUpStore>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<CoUpNarrator>(),
                provider.GetRequiredService<TimeProvider>()))
            .AddSingleton<ICc30Game, CoUpGame>();
}
