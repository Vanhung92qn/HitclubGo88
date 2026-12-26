using System.Data;
using Games.RussianRoulette;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>
/// Russian Roulette's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.4): the
/// game's round open now — betting not yet closed on the database's clock — held FOR SHARE as a bet request holds it (the round's close
/// waits for this ask, then reads it). Version 2 of the jackpot (docs/THIET-KE-HU.md §4): no wallet stops a pop — every wallet on the gate
/// shares it —, but a set result waiting for the round writes the ask cancelled at once, with the reason (the set result comes first,
/// contract §8.3).
/// <para>
/// 🔴 The gate a pop names is a CHAMBER, 1..6 (the lead's, 2026-12-27): the admin picks which chamber is live, the colour follows the hand
/// that fires first, and the pool is shared among the wallets on that chamber. The two gunmen's gates (10, 11) are refused with the reason,
/// as is 0.
/// </para>
/// </summary>
public sealed class RussianRouletteJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [RussianRouletteGame.GameId];

    /// <summary>A pop's gates are the chambers, 1..6; 0 and the gunmen's are no pop gate — the asker refuses them.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? Entries.FirstChamber + Entries.Chambers : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not Russian Roulette.");
        }

        if (!Entries.IsChamber(gate))
        {
            return new JackpotAsked(null, "Cò Quay Nga chỉ nổ hũ ở cửa viên đạn 1 đến 6.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long counter;
        bool forced;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.counter,
                   EXISTS (SELECT 1 FROM game.russianroulette_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1)
              FROM game.russianroulette_round AS r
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
                return new JackpotAsked(null, "Cò Quay Nga không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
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
