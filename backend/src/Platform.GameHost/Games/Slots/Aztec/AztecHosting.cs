using Games.Slots;
using Games.Slots.Aztec;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Slots.Aztec;

/// <summary>
/// Kho Báu Aztec in the game host: the cc30 slot family's session store — the SAME one every other version of the family
/// uses, added with TryAdd so a portal serving both has one — and the game's own C6 transport. 🔴 It does NOT go through
/// <see cref="Cc30SlotHosting.AddCc30Slots"/>: that adds a cc30 game and a jackpot pump, and 635 is played over the C6 wire
/// and has no pool. Added before the C6 frame (<see cref="C6Hosting.AddC6"/>), as every C6 game is.
/// </summary>
internal static class AztecHosting
{
    public static IServiceCollection AddAztec(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(provider => new Cc30SlotHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton(provider => new Cc30SlotStepBalances(provider.GetRequiredService<NpgsqlDataSource>()));
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        services.TryAddSingleton(provider => new Cc30SlotSessionStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<BusinessCalendar>(),
            new CryptoRandomSource(),
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<ILogger<Cc30SlotSessionStore>>()));
        return services
            .AddSingleton(provider => new AztecC6Services(
                provider.GetRequiredService<Cc30SlotSessionStore>(),
                provider.GetRequiredService<Cc30SlotHistoryStore>(),
                provider.GetRequiredService<Cc30SlotStepBalances>(),
                provider.GetRequiredService<IGameSwitches>(),
                provider.GetRequiredService<ILedgerAccounts>(),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredService<C6Sockets>(),
                provider.GetRequiredService<TimeProvider>(),
                // The idle board a player with no session is opened on: drawn, shown and thrown away, no money on it — and
                // drawn with the same source as a paid spin all the same (CLAUDE.md §3.2.15).
                new CryptoRandomSource(),
                provider.GetService<PlayerRestrictions>()))
            .AddSingleton<IC6Game, AztecC6Game>();
    }

    /// <summary>The gid, for the portal table's arm.</summary>
    public static short GameId => AztecGame.Gid;
}
