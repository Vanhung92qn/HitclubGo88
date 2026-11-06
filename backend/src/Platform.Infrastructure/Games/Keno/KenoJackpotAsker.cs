using System.Data;
using System.Globalization;
using Games.Keno;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>
/// Keno's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-KENO.md §4.15): <c>jackpot-pop 415 --gate 6</c> asks JP6, <c>--gate 8</c>
/// JP8 — the gate is the tier, the ask goes to the tier's pool (<see cref="KenoJackpots.PoolOf"/>) and the command waits on it as on any. The game's
/// round open now — betting not yet closed on the database's clock — held FOR SHARE as a ticket order holds it (the round's close waits for this ask,
/// then reads it). Written cancelled, with the reason, when the admin set the next result; refused, nothing written, when the round has an ask of either
/// tier that stands (one pop a round). No wallet refuses it: version 2, the real players share a pop.
/// </summary>
public sealed class KenoJackpotAsker(NpgsqlDataSource dataSource, short game = 415) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [game];

    /// <summary>The ask's gates go to 8, the larger tier; any but 6 and 8 is refused here.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? (int)JackpotTier.Eight + 1 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not the Keno game this asker asks for.");
        }

        if (KenoJackpots.TierOfSize(gate) is not { } tier)
        {
            return new JackpotAsked(null, "Keno nổ hũ theo bậc: --gate 6 (JP6, vé 6 số) hoặc --gate 8 (JP8, vé 8 số).");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool forced;
        long? otherTier;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.gn,
                   EXISTS (SELECT 1 FROM game.keno_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1),
                   (SELECT k.id FROM game.jackpot_pop AS k WHERE k.game_id = $2 AND k.round_id = r.id AND k.status IN (1, 2))
              FROM game.keno_round AS r
             WHERE r.game_id = $1 AND r.status = 1 AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = KenoJackpots.PoolOf(gameId, Other(tier)) });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Keno không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            forced = reader.GetBoolean(2);
            otherTier = reader.IsDBNull(3) ? null : reader.GetInt64(3);
        }

        if (otherTier is { } standing)
        {
            return new JackpotAsked(
                null,
                string.Create(CultureInfo.InvariantCulture, $"Ván #{gn} đã có lệnh nổ JP{(int)Other(tier)} #{standing} — mỗi ván một lệnh nổ."));
        }

        var asked = await JackpotStore.AskWithinAsync(
                connection, transaction, KenoJackpots.PoolOf(gameId, tier), roundId, gn, gate, by, note, forced ? JackpotStore.Reasons.ForcedAtAsk(gn) : null, cancellationToken)
            .ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }

    private static JackpotTier Other(JackpotTier tier) => tier == JackpotTier.Six ? JackpotTier.Eight : JackpotTier.Six;
}
