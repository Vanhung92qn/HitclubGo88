using System.Collections.Immutable;
using Games.Poker;
using Games.Poker.Aof;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>A lever that played on a hand (<c>game.poker_steer</c>): 1 set hand, 2 bias (the deal), 3 set winner, 4 auto lose (the close).</summary>
public enum PokerLever : short
{
    SetHand = 1,
    Bias = 2,
    SetWinner = 3,
    AutoLose = 4,
}

/// <summary>What a lever did to a hand: which, the order it applied, whether its wish was met, and how many draws it looked at.</summary>
public sealed record PokerSteer(PokerLever Lever, long? OrderId, bool Reached, int Candidates, string? Reason = null);

// The admin's levers on the cards (docs/THIET-KE-POKER-AOF.md §11), read and applied inside the deal's and the close's own transactions:
// an order applied moves 1 -> 2 there, conditionally, so the hand and its order commit together or not at all.
public sealed partial class PokerTableStore
{
    // Effective labels (coalesce(identity.player.label, kind), V034): the bias ranks these three; every other is "other".
    private const short TestLabel = 6;
    private const short BotLabel = 2;
    private const short VipLabel = 7;

    /// <summary>
    /// Whether the admin's levers play: the lab gate (sign-up closed), the host's to say. Off, every deal is the plain draw and every
    /// board too, whatever orders wait.
    /// </summary>
    public Func<bool> LeversOn { get; init; } = static () => false;

    // The holes of a deal: a person's pending set hand first (its row locked: a cancel waits for the deal), else the bias in its percent of
    // deals; the plain draw without either.
    private async Task<(ImmutableSortedDictionary<int, Hole> Holes, PokerSteer? Steer)> DealtHolesAsync(
        Sql sql, PokerSeatRow[] dealt, int[] seatNos, IShuffleSource cards, CancellationToken token)
    {
        if (!LeversOn())
        {
            return (AofDeck.Holes(seatNos, cards), null);
        }

        var people = dealt.Where(s => !s.Machine).Select(s => s.PlayerId).ToArray();
        await using (var read = sql(
            """
            SELECT id, player_id, wish, named FROM game.poker_hole_order
             WHERE game_id = $1 AND status = 1 AND player_id = ANY ($2)
             ORDER BY id
             LIMIT 1
               FOR UPDATE
            """))
        {
            read.Parameters.Add(Smallint(GameId));
            read.Parameters.Add(Bigints(dealt.Select(s => s.PlayerId)));
            await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                var seat = dealt.First(s => s.PlayerId == reader.GetInt64(1)).SeatNo;
                var wish = (AofHoleWish)reader.GetInt16(2);
                Hole? named = reader.IsDBNull(3) ? null : reader.GetFieldValue<short[]>(3) is [var first, var second] ? new Hole(new Card(first), new Card(second)) : null;
                var (holes, _) = AofDealSteering.Holes(seatNos, new AofHoleOrder(seat, wish, named), null, cards);
                return (holes, new PokerSteer(PokerLever.SetHand, id, true, wish == AofHoleWish.Named ? 1 : AofDealSteering.Candidates));
            }
        }

        if (people.Length == 0)
        {
            return (AofDeck.Holes(seatNos, cards), null);
        }

        short percent;
        short[] ranks;
        await using (var bias = sql("SELECT percent, rank_test, rank_bot, rank_vip, rank_other FROM game.poker_deal_bias WHERE game_id = $1"))
        {
            bias.Parameters.Add(Smallint(GameId));
            await using var reader = await bias.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
            {
                return (AofDeck.Holes(seatNos, cards), null);
            }

            percent = reader.GetInt16(0);
            ranks = [reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)];
        }

        if (percent <= 0 || cards.NextBelow(100) >= percent)
        {
            return (AofDeck.Holes(seatNos, cards), null);
        }

        var labels = new Dictionary<long, short>();
        await using (var read = sql("SELECT id, coalesce(label, kind) FROM identity.player WHERE id = ANY ($1)"))
        {
            read.Parameters.Add(Bigints(dealt.Select(s => s.PlayerId)));
            await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                labels[reader.GetInt64(0)] = reader.GetInt16(1);
            }
        }

        var bySeat = dealt.ToDictionary(
            s => (int)s.SeatNo,
            s => (int)(labels.GetValueOrDefault(s.PlayerId) switch { TestLabel => ranks[0], BotLabel => ranks[1], VipLabel => ranks[2], _ => ranks[3] }));
        var (biased, steered) = AofDealSteering.Holes(seatNos, null, bySeat, cards);
        return (biased, steered ? new PokerSteer(PokerLever.Bias, null, true, 1) : null);
    }

    // The deal's lever written with it: its order applied (locked above, so it moves), its log line.
    private static async Task WriteDealSteerAsync(Sql sql, long handId, PokerSteer steer, CancellationToken token)
    {
        if (steer.OrderId is { } orderId)
        {
            await using var apply = sql("UPDATE game.poker_hole_order SET status = 2, hand_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
            apply.Parameters.Add(Bigint(orderId));
            apply.Parameters.Add(Bigint(handId));
            if (await apply.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await LogSteerAsync(sql, handId, steer, token).ConfigureAwait(false);
    }

    private static async Task LogSteerAsync(Sql sql, long handId, PokerSteer steer, CancellationToken token)
    {
        await using var log = sql("INSERT INTO game.poker_steer (hand_id, lever, order_id, reached, candidates) VALUES ($1, $2, $3, $4, $5)");
        log.Parameters.Add(Bigint(handId));
        log.Parameters.Add(Smallint((short)steer.Lever));
        log.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = (object?)steer.OrderId ?? DBNull.Value });
        log.Parameters.Add(Boolean(steer.Reached));
        log.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer, Value = steer.Candidates });
        await log.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    /// <summary>The close's levers, read before its transaction: the hand's pending set winner, and the game's auto-lose percent.</summary>
    private sealed record CloseLevers(long? WinnerOrder, long? WinnerPlayer, int AutoLosePercent)
    {
        public static readonly CloseLevers None = new(null, null, 0);
    }

    private Task<CloseLevers> ReadCloseLeversAsync(long handId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                long? order = null;
                long? player = null;
                await using (var read = sql("SELECT id, player_id FROM game.poker_winner_order WHERE hand_id = $1 AND status = 1"))
                {
                    read.Parameters.Add(Bigint(handId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    if (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        (order, player) = (reader.GetInt64(0), reader.GetInt64(1));
                    }
                }

                await using var percent = sql("SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)");
                percent.Parameters.Add(Smallint(GameId));
                var autoLose = Convert.ToInt32(await percent.ExecuteScalarAsync(token).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                return new CloseLevers(order, player, autoLose);
            },
            cancellationToken);

    // The board of a closing hand: a pending set winner first (its order is applied either way — met or not, or no showdown to meet it
    // at), else the auto-lose dial where people and bots meet at a showdown; the plain draw without either. Only the board is chosen:
    // every seat decided before it.
    private static (ImmutableArray<Card> Board, PokerSteer? Steer) Board(
        PokerHandRow seen, AofHand played, CloseLevers levers, IShuffleSource source)
    {
        var holes = seen.Seats.ToDictionary(s => (int)s.SeatNo, s => s.Hole);
        var showdown = played.Showdown;
        if (levers.WinnerOrder is { } orderId)
        {
            var seat = seen.SeatOfPlayer(levers.WinnerPlayer!.Value)?.SeatNo;
            if (!showdown || seat is null)
            {
                return (showdown ? AofDeck.Board(holes.Values, source) : [], new PokerSteer(PokerLever.SetWinner, orderId, false, 1, "Không so bài."));
            }

            if (AofBoardSteering.WonBy(played, holes, seat.Value, source) is { } won)
            {
                return (won, new PokerSteer(PokerLever.SetWinner, orderId, true, AofBoardSteering.Candidates));
            }

            return (AofDeck.Board(holes.Values, source), new PokerSteer(PokerLever.SetWinner, orderId, false, AofBoardSteering.Candidates, "Không bảng nào cho người này thắng."));
        }

        if (!showdown)
        {
            return ([], null);
        }

        var machines = played.Contenders.Where(s => seen.SeatOf((short)s).Machine).ToHashSet();
        if (levers.AutoLosePercent > 0 && machines.Count > 0 && machines.Count < played.Contenders.Length
            && (levers.AutoLosePercent >= 100 || source.NextBelow(100) < levers.AutoLosePercent)
            && AofBoardSteering.BestFor(played, holes, machines, seen.RakeBasisPoints, source) is { } best)
        {
            return (best, new PokerSteer(PokerLever.AutoLose, null, true, AofBoardSteering.Candidates));
        }

        return (AofDeck.Board(holes.Values, source), null);
    }

    // The close's lever written with it: the order applied (still pending, or the close is tried again with what is there now), its log.
    private static async Task WriteCloseSteerAsync(Sql sql, long handId, PokerSteer steer, CancellationToken token)
    {
        if (steer.OrderId is { } orderId)
        {
            await using var apply = sql(
                "UPDATE game.poker_winner_order SET status = 2, applied_at = clock_timestamp(), reached = $2, reason = $3 WHERE id = $1 AND status = 1");
            apply.Parameters.Add(Bigint(orderId));
            apply.Parameters.Add(Boolean(steer.Reached));
            apply.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = (object?)steer.Reason ?? DBNull.Value });
            if (await apply.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await LogSteerAsync(sql, handId, steer, token).ConfigureAwait(false);
    }
}
