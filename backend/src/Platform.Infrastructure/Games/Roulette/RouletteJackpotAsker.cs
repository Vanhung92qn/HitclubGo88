using System.Data;
using Games.Roulette;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Roulette;

/// <summary>
/// Roulette's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-ROULETTE.md §4.15): the game's round open now — betting not yet closed on the database's clock — held FOR SHARE as a bet batch holds it
/// (the round's close waits for this ask, then reads it), and whether it can pop: written cancelled, with the reason, when a wallet already holds a stake on the asked gate or the admin set a number. Only a number's straight
/// gate pops, the number + 1 (1 to 37); any other gate is refused with the reason.
/// </summary>
public sealed class RouletteJackpotAsker(NpgsqlDataSource dataSource, short game = 427) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [game];

    /// <summary>The ask's gates go to 37; 0 is refused here.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? Wheel.Pockets + 1 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not the Roulette game this asker asks for.");
        }

        if (gate is < 1 or > Wheel.Pockets)
        {
            return new JackpotAsked(null, "Roulette chỉ nổ hũ ở cửa một số: cửa 1 (số 0) đến cửa 37 (số 36).");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool walletOnGate;
        bool forced;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.gn,
                   EXISTS (SELECT 1 FROM game.roulette_round_gate AS g WHERE g.round_id = r.id AND g.gate = $2 AND g.stake > 0),
                   EXISTS (SELECT 1 FROM game.roulette_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1)
              FROM game.roulette_round AS r
             WHERE r.game_id = $1 AND r.status = 1 AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Roulette không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            walletOnGate = reader.GetBoolean(2);
            forced = reader.GetBoolean(3);
        }

        var refusal = walletOnGate ? JackpotStore.Reasons.WalletOnGateAtAsk(gn) : forced ? JackpotStore.Reasons.ForcedAtAsk(gn) : null;
        var asked = await JackpotStore.AskWithinAsync(connection, transaction, gameId, roundId, gn, gate, by, note, refusal, cancellationToken).ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
