using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.BanCa;

/// <summary>
/// Bắn Cá's jackpot as the lobby's icon shows it (<c>/api100/gameapi/public/jackpot/all</c>): the icon has one label and the game
/// two jackpots, so it shows the larger of Hũ Rồng (room 3) and Hũ Thiềm Thừ (room 4) — owner 2026-11-08. For display only: a
/// decision about money reads the account under its lock (<see cref="BanCaSessionStore"/>). Read failures throw: nothing is shown in
/// place of what could not be read.
/// </summary>
public sealed class BanCaJackpotReader(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Version <paramref name="gameId"/>'s largest jackpot while its switch is open, null while it is closed — of every jackpot of its rooms,
    /// the gods' two of Hải Thần's room 4 among them (BanCaGame.JackpotOwnerOf: owner by game, pot and room). A room's pool not seeded
    /// yet shows its seed, as Trên Dưới's and the cc30 slots' icons do: every host seeds both pools as soon as the switch is open, and a
    /// room's first desk seeds its pool before any shot can feed or pop it (<see cref="BanCaSessionStore.SeedJackpotAsync"/>).
    /// </summary>
    public async Task<long?> ReadIconPoolAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT max(coalesce(nullif(a.balance, 0), j.seed))
              FROM game.banca_jackpot AS j
              LEFT JOIN ledger.account AS a ON a.kind = $1 AND a.owner_id = $2 + j.pot_kind * 1000 + j.room_kind
             WHERE j.game_id = $3 AND EXISTS (SELECT 1 FROM game.game_switch AS sw WHERE sw.game_id = $3 AND sw.open)
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.JackpotReal });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = BanCaGame.JackpotOwnerBaseOf(gameId) });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long amount ? amount : null;
    }
}
