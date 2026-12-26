using System.Collections.Immutable;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's board of the gen-B Live tables' own jackpots (docs/THIET-KE-HU.md §13.10), connected as backoffice_app: read through
/// game.live_jackpot_admin_table (V811) — this role reads no round, bet or jackpot table itself. The pop itself is asked as every other
/// jackpot's is (<see cref="JackpotPopAdmin"/>).
/// </summary>
public sealed class LiveJackpotAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Live Tài Xỉu 2305: gates 1 Tài, 2 Xỉu (Games.TaiXiu.LiveBigSmall).</summary>
    public const short TaiXiuGameId = 2305;

    /// <summary>Live Xóc Đĩa 2306: gates 1..7 (Games.XocDia.LiveSevenGates).</summary>
    public const short XocDiaGameId = 2306;

    /// <summary>The live games with a jackpot of the portal's own: asked through one function (V811), each on its own gates.</summary>
    public static ImmutableArray<short> GameIds { get; } = [TaiXiuGameId, XocDiaGameId];

    /// <summary>How many gates a pop of the game can be asked on, 1 to this; 0 for a game that is none of these.</summary>
    public static int Gates(int gameId) => gameId switch { TaiXiuGameId => 2, XocDiaGameId => 7, _ => 0 };

    /// <summary>The board as the database says it, in JSON: the clock, the newest round, its real money per gate and its real bettors, the pool and its newest asks.</summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        if (Gates(gameId) == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No live game with a jackpot of the portal's own.");
        }

        await using var command = dataSource.CreateCommand("SELECT game.live_jackpot_admin_table($1)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException($"game.live_jackpot_admin_table answered nothing for game {gameId}.");
    }
}
