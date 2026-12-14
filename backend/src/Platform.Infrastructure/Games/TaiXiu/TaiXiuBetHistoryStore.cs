using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// A player's settled round, as the generation-B history shows it (docs/cong/go88/HOP-DONG-TAI-XIU.md §6): the side, the dice, the stake,
/// what the round gave back unmatched, what it paid, and the share of the round's jackpot pop the player was paid (0 when none). Or, where
/// the history shows them (Tài Xỉu MD5, HOP-DONG-TAI-XIU-MD5.md §8), a round refunded whole: no dice, its stake back, nothing paid.
/// </summary>
/// <param name="Dice">The dice the round showed; null for a round refunded whole.</param>
/// <param name="Payout">What the round paid (0 on a loss), never a net: the same column as Sunwin's 1009 <c>po</c>.</param>
/// <param name="JackpotWon">The player's share of the pop of this round, paid apart from the settlement (V577: a real player's share).</param>
public sealed record TaiXiuBetLine(long Sid, Side Side, Dice? Dice, long Stake, long Refund, long Payout, long JackpotWon, DateTimeOffset PlacedAt)
{
    /// <summary>What the round left the player with, less what it took: back unmatched, paid, the jackpot's share, less the stake.</summary>
    public long Net => Refund + Payout + JackpotWon - Stake;
}

/// <summary>
/// The generation-B history of a game of the Tài Xỉu family (the API's <c>bet_history_url</c>: <c>game_id=vgmn_100</c> for Tài Xỉu 100,
/// <c>vgmn_101</c> for Tài Xỉu MD5 2100): a player's ended rounds, newest first, a page at a time, and how many there are — the client
/// counts its pages from that number (SlotLSCView.ts:104-107).
/// <list type="bullet">
/// <item>Settled rounds, as Sunwin's 1009 reads them (<see cref="TaiXiuRoundStore.ReadBetHistoryAsync"/>).</item>
/// <item>Rounds refunded whole only where asked: Tài Xỉu MD5's cell hides its dice when the row has none (T106/LSCTXItemMD5.ts:35-59),
/// Tài Xỉu 100's has dice to show on every row. A round still taking bets or waiting to be paid is never shown.</item>
/// </list>
/// Read-only, as the runtime role; each statement bounded by <see cref="Statement"/>. Both read through ix_round_player_player
/// (player_id, round_id DESC, V006).
/// </summary>
public sealed class TaiXiuBetHistoryStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    /// <param name="gameId">The game whose rounds are read.</param>
    /// <param name="withRefunded">Whether rounds refunded whole are rows too (their stake back, no dice).</param>
    public async Task<(IReadOnlyList<TaiXiuBetLine> Items, long Count)> ReadPageAsync(
        short gameId, bool withRefunded, long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        long count;
        await using (var counted = dataSource.CreateCommand(
            $"""
            SELECT count(*)
              FROM game.round_player AS p
              JOIN game.round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND {Ended}
            """,
            Statement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            counted.Parameters.Add(Boolean(withRefunded));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        // The pop's share: a real player's row of game.jackpot_share (wallet), of a pop of this round that popped (status 2). A round
        // refunded whole has no position's outcome written (refund and payout are written at the close): its stake is what came back.
        var items = new List<TaiXiuBetLine>(take);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.sid, p.side, r.die1, r.die2, r.die3, p.stake,
                   CASE WHEN r.status = {(short)RoundStatus.Voided} THEN p.stake ELSE p.refund END,
                   CASE WHEN r.status = {(short)RoundStatus.Voided} THEN 0 ELSE p.payout END,
                   p.placed_at,
                   (SELECT coalesce(sum(s.won), 0)::bigint
                      FROM game.jackpot_pop AS k
                      JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.player_id = p.player_id AND s.wallet
                     WHERE k.game_id = r.game_id AND k.round_id = r.id AND k.status = 2)
              FROM game.round_player AS p
              JOIN game.round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND {Ended}
             ORDER BY p.round_id DESC
            OFFSET $4
             LIMIT $5
            """,
            Statement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Boolean(withRefunded));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new TaiXiuBetLine(
                reader.GetInt64(0),
                (Side)reader.GetInt16(1),
                reader.IsDBNull(2) ? null : new Dice(reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(9),
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return (items, count);
    }

    /// <summary>The rounds a history shows: settled, and refunded whole when <c>$3</c> asks for them.</summary>
    private static readonly string Ended =
        $"(r.status = {(short)RoundStatus.Settled} OR ($3 AND r.status = {(short)RoundStatus.Voided}))";

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
