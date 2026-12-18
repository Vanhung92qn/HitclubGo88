using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.XocDia.SevenGates;

/// <summary>
/// "Hũ Phụng"'s part of an operator's ask from the worker (<see cref="IJackpotRoundAsker"/>; <c>jackpot-pop 2009 --gate 7</c>;
/// docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"): the Phoenix room's round open now — betting not yet closed on the database's clock —
/// held FOR SHARE as a bet request holds it (the round's close waits for this ask, then reads it). The ask is written on gate 7, "the
/// bowl's gate" (<see cref="XocDiaSevenGatesJackpotRoom.BowlGate"/>): the operator picks no gate, the close pops it on the gate of the
/// bowl as it ends — a set result (chỉnh cầu) comes first and stands, the ask follows the bowl it lays. Any other gate is refused with the
/// reason. Version 2 of the jackpot (docs/THIET-KE-HU.md §4): no wallet stops a pop — every wallet on the gate shares it —; nobody on the
/// gate, the close cancels the ask.
/// </summary>
public sealed class XocDiaSevenGatesJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [XocDiaSevenGatesJackpotRoom.GameId];

    /// <summary>The gates' ids go to 7, "the bowl's gate"; 0 to 6 are the client's gates — the asker refuses them.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? XocDiaSevenGatesJackpotRoom.BowlGate + 1 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not Xóc Đĩa 2009.");
        }

        if (gate != XocDiaSevenGatesJackpotRoom.BowlGate)
        {
            return new JackpotAsked(null, "Hũ Phụng chỉ nhận lệnh ở cửa 7 — cửa theo bát: ván nổ ở cửa của bát khi khoá.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.gn
              FROM game.xocdia_round AS r
             WHERE r.game_id = $1 AND r.room = $2 AND r.status = 1 AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = XocDiaSevenGatesJackpotRoom.Room });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Phòng Phụng không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
        }

        var asked = await JackpotStore.AskWithinAsync(connection, transaction, gameId, roundId, gn, gate, by, note, refusal: null, cancellationToken).ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
