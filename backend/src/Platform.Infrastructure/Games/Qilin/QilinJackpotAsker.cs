using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Qilin;

/// <summary>
/// Kỳ Lân's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-QILIN.md §11): the game's round taking bets now
/// — its close not yet passed on the database's clock — held FOR SHARE as a bet holds it, so the round's close waits for the ask and then
/// reads it. A gate, 0 to 6 (Games.Qilin.Gate). Written cancelled, with the reason, when the admin set the round's tile (an order waiting
/// for its close): the set result comes first (docs/THIET-KE-HU.md §7).
/// </summary>
public sealed class QilinJackpotAsker(NpgsqlDataSource dataSource, short game = 508) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [game];

    /// <summary>Eid 0 to 6: the seven gates.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? 7 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not the Qilin game this asker asks for.");
        }

        if (gate is < 0 or > 6)
        {
            return new JackpotAsked(null, "Kỳ Lân nổ hũ theo cửa: 0 Chẵn · 1 Lẻ · 2 Vàng · 3 Hồng · 4 Đỏ · 5 Tím · 6 Lam.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool forced;
        await using (var round = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn,
                   EXISTS (SELECT 1 FROM game.qilin_result_override AS o WHERE o.game_id = r.game_id AND o.round_id = r.id AND o.status = 1)
              FROM game.qilin_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)QilinRoundStatus.Open} AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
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
                return new JackpotAsked(null, "Kỳ Lân không có phiên đang nhận cược (giữa hai phiên, hoặc game đang đóng) — thử lại sau vài giây.");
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
