using System.Data;
using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu.Classic;

/// <summary>
/// Tài Xỉu's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-HU.md §13.8, LAB ONLY): the round taking bets
/// now — its close not yet passed on the database's clock — held FOR SHARE as a bet batch holds it, so the round's close waits for the
/// ask and then reads it. A pop is asked on a side, the side's number: 1 Tài, 2 Xỉu. Written cancelled, with the reason, while a set
/// result waits for the next close (game.taixiu_result_override): the set result comes first (docs/THIET-KE-HU.md §7).
/// </summary>
public sealed class TaiXiuClassicJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [TaiXiuClassicGame.GameId];

    /// <summary>Gates 1 and 2 (eid 0 is no side and is refused with the reason).</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? 3 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not Tài Xỉu.");
        }

        if (gate is not ((int)Side.Tai or (int)Side.Xiu))
        {
            return new JackpotAsked(null, "Tài Xỉu nổ hũ theo cửa: 1 Tài (ra 6-6-6) · 2 Xỉu (ra 1-1-1).");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool forced;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.sid,
                   EXISTS (SELECT 1 FROM game.taixiu_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1)
              FROM game.round AS r
             WHERE r.game_id = $1 AND r.status = 1 AND r.closes_at > clock_timestamp()
             ORDER BY r.sid DESC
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
                return new JackpotAsked(null, "Tài Xỉu không có phiên đang nhận cược (giữa hai phiên, hoặc game đang đóng) — thử lại sau vài giây.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            forced = reader.GetBoolean(2);
        }

        var refusal = forced ? JackpotStore.Reasons.ForcedAtAsk(gn) : null;
        var asked = await JackpotStore.AskWithinAsync(connection, transaction, gameId, roundId, gn, gate, by, note, refusal, cancellationToken).ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
