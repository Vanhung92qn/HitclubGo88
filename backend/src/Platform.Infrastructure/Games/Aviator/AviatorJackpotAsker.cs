using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>
/// Aviator's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-AVIATOR.md §17): the game's round taking bets
/// now — its close not yet passed on the database's clock — held FOR SHARE as a bet holds it, so the round's close waits for the ask
/// and its take-off then reads it. One gate, 0: a pop is every bet of the round. Written cancelled, with the reason, when the admin
/// set the round's crash (an order waiting for its take-off): the set result comes first (docs/THIET-KE-HU.md §7).
/// </summary>
public sealed class AviatorJackpotAsker(NpgsqlDataSource dataSource, short game) : IJackpotRoundAsker
{
    /// <summary>The one game asked for: its gid, which the caller names (the family takes none for granted).</summary>
    public IReadOnlyCollection<short> Games { get; } = [game > 0 ? game : throw new ArgumentOutOfRangeException(nameof(game), game, "A game id is positive.")];

    /// <summary>One gate: 0.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? 1 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not the Aviator game this asker asks for.");
        }

        if (gate != AviatorRoundStore.JackpotGate)
        {
            return new JackpotAsked(null, "Aviator chỉ nổ hũ ở cửa 0: mọi cược của phiên.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool forced;
        await using (var round = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn,
                   EXISTS (SELECT 1 FROM game.aviator_crash_order AS o WHERE o.game_id = r.game_id AND o.round_id = r.id AND o.status = 1)
              FROM game.aviator_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)AviatorRoundStatus.Open} AND r.closes_at > clock_timestamp()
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
                return new JackpotAsked(null, "Aviator không có phiên đang nhận cược (giữa hai phiên, hoặc game đang đóng) — thử lại sau vài giây.");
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
