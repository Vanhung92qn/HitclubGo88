using System.Data;
using Games.TamHoa;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.TamHoa;

/// <summary>
/// Tam Hoa's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/cong/go88/HOP-DONG-TAM-HOA.md §8.4): the game's round open
/// now — betting not yet closed on the database's clock — held FOR SHARE as a bet request holds it (the round's close waits for this ask,
/// then reads it). Version 2 of the jackpot (docs/THIET-KE-HU.md §4): no wallet stops a pop — every wallet on the gate shares it —, but a
/// set result waiting for the round writes the ask cancelled at once, with the reason (the set result comes first, contract §8.3). A gate
/// is the client's eid, 1 red, 2 green, 3 blue: 0 is refused with the reason, as Rồng Hổ's asker refuses it.
/// </summary>
public sealed class TamHoaJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [TamHoaGame.GameId];

    /// <summary>The gates' ids go to 3; 0 is no gate — the asker refuses it.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? Wheel.First + Wheel.Gates : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not Tam Hoa.");
        }

        if (!Wheel.IsGate(gate))
        {
            return new JackpotAsked(null, "Tam Hoa chỉ nổ hũ ở cửa 1 đến cửa 3.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long counter;
        bool forced;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.counter,
                   EXISTS (SELECT 1 FROM game.tamhoa_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1)
              FROM game.tamhoa_round AS r
             WHERE r.game_id = $1 AND r.status = 1 AND r.closes_at > clock_timestamp()
             ORDER BY r.counter DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Tam Hoa không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
            }

            roundId = reader.GetInt64(0);
            counter = reader.GetInt64(1);
            forced = reader.GetBoolean(2);
        }

        var refusal = forced ? JackpotStore.Reasons.ForcedAtAsk(counter) : null;
        var asked = await JackpotStore.AskWithinAsync(connection, transaction, gameId, roundId, counter, gate, by, note, refusal, cancellationToken).ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
