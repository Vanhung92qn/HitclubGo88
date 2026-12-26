using System.Data;
using Games.HacHong;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.HacHong;

/// <summary>
/// Hắc Hồng's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/cong/go88/HOP-DONG-HAC-HONG.md §8.4): the game's round
/// open now — betting not yet closed on the database's clock — held FOR SHARE as a bet request holds it (the round's close waits for this
/// ask, then reads it). Version 2 of the jackpot (docs/THIET-KE-HU.md §4): no wallet stops a pop — every wallet on the entry shares it —,
/// but a set result waiting for the round writes the ask cancelled at once, with the reason (the set result comes first, contract §8.3).
/// <para>
/// 🔴 A pop lays a STRAIGHT FLUSH, so only a suit entry can be popped: 5 bích, 6 nhép, 7 rô, 8 cơ. Asked on one of the other five the
/// operator is refused with the reason — a straight flush would pay đen/đỏ, sảnh, thùng and one suit all at once, and the pool would be
/// shared to a gate the round did not single out.
/// </para>
/// </summary>
public sealed class HacHongJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [HacHongGame.GameId];

    /// <summary>The entries' ids go to 8; the asker refuses all but 5..8.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? Entries.Count : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not Hắc Hồng.");
        }

        if (!Entries.IsEntry(gate) || Entries.SuitOf((BetEntry)gate) is null)
        {
            return new JackpotAsked(null, "Hắc Hồng nổ hũ bằng một sảnh đồng chất, nên chỉ nổ được ở cửa chất: 5 bích, 6 nhép, 7 rô, 8 cơ.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long counter;
        bool forced;
        await using (var round = new NpgsqlCommand(
            """
            SELECT r.id, r.counter,
                   EXISTS (SELECT 1 FROM game.hachong_result_override AS o WHERE o.game_id = r.game_id AND o.status = 1)
              FROM game.hachong_round AS r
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
                return new JackpotAsked(null, "Hắc Hồng không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại trong ván sau.");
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
