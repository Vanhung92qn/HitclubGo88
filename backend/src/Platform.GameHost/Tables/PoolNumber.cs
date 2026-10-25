using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// A pool number: what the lobby answers a stake tile with (<c>ri.rid</c> of cmd 313 / 308) and the client sends back in
/// its JoinRoom — "any table of this game, this stake and this size", or "a new one". The table server matches it into a
/// table and answers with the table's OWN id, so no reservation ever crosses two processes (docs/THIET-KE-P6.md §5.8).
/// </summary>
/// <remarks>
/// The client only carries the number: how it is built is this server's alone (docs/HOP-DONG-TIEN-LEN.md §2.3). It lives
/// from <see cref="TableWire.FirstPoolNumber"/> up — a table's own id is always below — and stays under 2^31:
/// <c>first + (((game × 64 + stake index) × 16 + seats) × 2 + new)</c>. The stake is named by its place in the game's
/// list of stakes, so a number can never name a stake the game does not serve.
/// </remarks>
/// <param name="StakeIndex">The stake's place in <see cref="TableRules.Stakes"/>, from 0.</param>
/// <param name="CreateNew">The "create a table" popup: a new, public table whatever tables wait.</param>
internal readonly record struct PoolNumber(int GameId, int StakeIndex, int Seats, bool CreateNew)
{
    private const int MostGames = 4_096;
    private const int MostStakes = 64;
    private const int MostSeats = 16;

    /// <summary>The number as the client carries it.</summary>
    public long Encode()
    {
        if (GameId is < 0 or >= MostGames || StakeIndex is < 0 or >= MostStakes || Seats is < 0 or >= MostSeats)
        {
            throw new InvalidOperationException($"A pool of game {GameId}, stake #{StakeIndex}, {Seats} seats has no number.");
        }

        return TableWire.FirstPoolNumber + (((((long)GameId * MostStakes) + StakeIndex) * MostSeats + Seats) * 2) + (CreateNew ? 1 : 0);
    }

    /// <summary>Reads a number a client sent: false for anything <see cref="Encode"/> does not produce.</summary>
    public static bool TryDecode(long number, out PoolNumber pool)
    {
        pool = default;
        var packed = number - TableWire.FirstPoolNumber;
        if (packed is < 0 or >= (long)MostGames * MostStakes * MostSeats * 2)
        {
            return false;
        }

        var createNew = (packed & 1) == 1;
        packed >>= 1;
        pool = new PoolNumber((int)(packed / (MostStakes * MostSeats)), (int)(packed / MostSeats % MostStakes), (int)(packed % MostSeats), createNew);
        return true;
    }
}
