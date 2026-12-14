using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;
using Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// A player's settled round, as the generation-B history shows it (docs/cong/go88/HOP-DONG-TAI-XIU.md §6): the side, the dice, the stake,
/// what the round gave back unmatched, what it paid, and the share of the round's jackpot pop the player was paid (0 when none).
/// </summary>
/// <param name="Payout">What the round paid (0 on a loss), never a net: the same column as Sunwin's 1009 <c>po</c>.</param>
/// <param name="JackpotWon">The player's share of the pop of this round, paid apart from the settlement (V577: a real player's share).</param>
public sealed record TaiXiuBetLine(long Sid, Side Side, Dice Dice, long Stake, long Refund, long Payout, long JackpotWon, DateTimeOffset PlacedAt)
{
    /// <summary>What the round left the player with, less what it took: back unmatched, paid, the jackpot's share, less the stake.</summary>
    public long Net => Refund + Payout + JackpotWon - Stake;
}

/// <summary>
/// The generation-B history of Tài Xỉu (the API's <c>bet_history_url</c>, <c>game_id=vgmn_100</c>): a player's settled rounds, newest
/// first, a page at a time, and how many there are — the client counts its pages from that number (SlotLSCView.ts:104-107). Settled
/// rounds only, as Sunwin's 1009 reads them (<see cref="TaiXiuRoundStore.ReadBetHistoryAsync"/>): a refunded round has no dice to show.
/// Read-only, as the runtime role; each statement bounded by <see cref="Statement"/>. Both read through ix_round_player_player
/// (player_id, round_id DESC, V006).
/// </summary>
public sealed class TaiXiuBetHistoryStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    public async Task<(IReadOnlyList<TaiXiuBetLine> Items, long Count)> ReadPageAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        long count;
        await using (var counted = dataSource.CreateCommand(
            $"""
            SELECT count(*)
              FROM game.round_player AS p
              JOIN game.round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)RoundStatus.Settled}
            """,
            Statement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(TaiXiuClassicGame.GameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        // The pop's share: a real player's row of game.jackpot_share (wallet), of a pop of this round that popped (status 2).
        var items = new List<TaiXiuBetLine>(take);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.sid, p.side, r.die1, r.die2, r.die3, p.stake, p.refund, p.payout, p.placed_at,
                   (SELECT coalesce(sum(s.won), 0)::bigint
                      FROM game.jackpot_pop AS k
                      JOIN game.jackpot_share AS s ON s.pop_id = k.id AND s.player_id = p.player_id AND s.wallet
                     WHERE k.game_id = r.game_id AND k.round_id = r.id AND k.status = 2)
              FROM game.round_player AS p
              JOIN game.round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)RoundStatus.Settled}
             ORDER BY p.round_id DESC
            OFFSET $3
             LIMIT $4
            """,
            Statement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(TaiXiuClassicGame.GameId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new TaiXiuBetLine(
                reader.GetInt64(0),
                (Side)reader.GetInt16(1),
                new Dice(reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(9),
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return (items, count);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
