using Games.Blackjack;
using Npgsql;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Blackjack;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>
/// Blackjack in the game host (docs/THIET-KE-BLACKJACK.md §4): its store under gid 13, the driver (a drain participant: it offers its lease, and
/// voids nothing), the narrator, and the game on zone "Simms" (<see cref="IHouseRoomGame"/>, which the socket reads at startup). While game 13's
/// switch is closed — as V160 brought it in — no round opens and every join is refused.
/// </summary>
internal static class BlackjackHosting
{
    public static IServiceCollection AddBlackjack(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new BlackjackRoundStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<PostgresLedger>(), BlackjackWire.GameId))
            .AddSingleton<IRandomSource, CryptoRandomSource>()
            .AddSingleton<BlackjackDriver>()
            .AddHostedService(provider => provider.GetRequiredService<BlackjackDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<BlackjackDriver>())
            .AddSingleton<BlackjackNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<BlackjackNarrator>())
            .AddSingleton<IHouseRoomGame, BlackjackGame>();
}
