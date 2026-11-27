using System.Collections.Immutable;
using System.Globalization;
using Games.Poker;
using Games.Poker.Aof;
using Npgsql;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>
/// A hand from its deal to its settlement (docs/THIET-KE-POKER-AOF.md §6–7, M3, M4, M8, M9). The deal, the moves, the closing move
/// no money: the blinds and the all-ins are written on the hand's seats; the table stacks move once, at the settlement, ONE ledger
/// transaction between the dealt seats' stacks and the house's rake, worked out again from the stored cards and moves.
/// </summary>
public sealed partial class PokerTableStore
{
    private const string HandColumns =
        """
        h.id, h.game_id, h.table_id, h.gn, h.status, h.small_blind, h.big_blind, h.rake_bp, h.button, h.small_blind_seat, h.big_blind_seat,
        h.opened_at, h.dealt_at, h.acting_from, h.turn_seat, h.turn_ends_at, h.closed_at, h.showdown, h.board, h.result_at, h.finish_at,
        h.confirm_at, h.ends_at, h.settled_at, h.collected, h.rake
        """;

    private const string HandSeatColumns =
        """
        hs.seat_no, hs.seat_id, hs.player_id, hs.machine, hs.chips, hs.hole, hs.committed, hs.action, hs.move_no, hs.acted_at, hs.odds_deal,
        hs.odds_show, hs.odds_flop, hs.odds_turn, hs.odds_river, hs.won, hs.rake, hs.net, hs.chips_after
        """;

    /// <summary>
    /// M3, the driver: a hand dealt at the table — the lease held, the game open, the table's last hand over (its end passed), and two
    /// sittings or more bought in, not sitting out, not leaving, with at least the level's buy-in on their stack, one of them a person's
    /// (read under the table's lock: no money command of the table can move a stack meanwhile). The button, the holes and the chances shown at the deal come
    /// from <paramref name="cards"/> and <paramref name="odds"/>. The hand's id, or null when none was due.
    /// </summary>
    public Task<long?> DealAsync(PokerLease lease, long tableId, IShuffleSource cards, IShuffleSource odds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(odds);
        return DealOrNoneAsync(lease, tableId, cards, odds, cancellationToken);
    }

    private async Task<long?> DealOrNoneAsync(PokerLease lease, long tableId, IShuffleSource cards, IShuffleSource odds, CancellationToken cancellationToken)
    {
        try
        {
            return await DealWithinAsync(lease, tableId, cards, odds, cancellationToken).ConfigureAwait(false);
        }
        catch (TransitionRefusedException)
        {
            // A set hand cancelled under the deal: nothing was dealt; the next tick deals again with what is there then.
            return null;
        }
    }

    /// <summary>The players of these sittings the admin banned from the game, read in the deal's transaction.</summary>
    private async Task<HashSet<long>> BannedAsync(Sql sql, PokerSeatRow[] seats, CancellationToken token)
    {
        var banned = new HashSet<long>();
        if (seats.Length == 0)
        {
            return banned;
        }

        await using var read = sql(
            $"SELECT v.player_id FROM unnest($1::bigint[]) AS v(player_id) WHERE NOT {Identity.PlayerRestrictionSql.MayPlay("v.player_id", "$2", "clock_timestamp()")}");
        read.Parameters.Add(new NpgsqlParameter { Value = seats.Select(s => s.PlayerId).ToArray(), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Bigint });
        read.Parameters.Add(Smallint(GameId));
        await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            banned.Add(reader.GetInt64(0));
        }

        return banned;
    }

    private Task<long?> DealWithinAsync(PokerLease lease, long tableId, IShuffleSource cards, IShuffleSource odds, CancellationToken cancellationToken) =>
        PlainAsync<long?>(
            async (sql, token) =>
            {
                var table = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (table is not { Open: true } || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false) || !await SwitchOpenAsync(sql, token).ConfigureAwait(false))
                {
                    return null;
                }

                await using (var last = sql("SELECT status, ends_at > clock_timestamp() FROM game.poker_hand WHERE table_id = $1 ORDER BY id DESC LIMIT 1"))
                {
                    last.Parameters.Add(Bigint(tableId));
                    await using var reader = await last.ExecuteReaderAsync(token).ConfigureAwait(false);
                    if (await reader.ReadAsync(token).ConfigureAwait(false) && (reader.GetInt16(0) != (short)PokerHandStatus.Settled || reader.GetBoolean(1)))
                    {
                        return null;
                    }
                }

                var dealt = (await ReadOpenSeatsAsync(sql, tableId, token).ConfigureAwait(false))
                    .Where(s => s.BoughtIn && !s.SittingOut && !s.LeaveAfterHand && s.Stack >= table.Level.MinAmount)
                    .ToArray();

                // A person the admin banned from the game is dealt no hand (part B2 §4.5), read in this transaction: the driver's read of
                // the sittings due to end may be a moment older than the ban.
                var banned = await BannedAsync(sql, dealt, token).ConfigureAwait(false);
                dealt = [.. dealt.Where(s => !banned.Contains(s.PlayerId))];

                // A table of bots alone deals nothing (THIET-KE §10): they sit there waiting for a person, never play each other.
                if (dealt.Length < Deal.MinimumPlayers || dealt.All(s => s.Machine))
                {
                    return null;
                }

                var seatNos = dealt.Select(s => (int)s.SeatNo).ToArray();
                var button = AofSetup.NextButton(seatNos, table.Button, cards);
                var setup = new AofSetup(dealt.ToDictionary(s => (int)s.SeatNo, s => s.Stack), table.Level.SmallBlind, button);
                var hand = AofHand.Start(setup);
                var (holes, steer) = await DealtHolesAsync(sql, dealt, seatNos, cards, token).ConfigureAwait(false);
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                var dealtAt = clock + AofClock.Blinds;
                var actingFrom = dealtAt + AofClock.Dealing;

                long handId;
                await using (var insert = sql(
                    """
                    INSERT INTO game.poker_hand (game_id, table_id, gn, rules_version, small_blind, big_blind, rake_bp, button, small_blind_seat,
                                                 big_blind_seat, opened_at, dealt_at, acting_from, turn_seat, turn_ends_at, steered)
                    VALUES ($1, $2, nextval('game.poker_hand_gn'), $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)
                    RETURNING id
                    """))
                {
                    insert.Parameters.Add(Smallint(GameId));
                    insert.Parameters.Add(Bigint(tableId));
                    insert.Parameters.Add(Smallint(RulesVersion));
                    insert.Parameters.Add(Bigint(setup.SmallBlind));
                    insert.Parameters.Add(Bigint(setup.BigBlind));
                    insert.Parameters.Add(Smallint(table.Level.RakeBasisPoints));
                    insert.Parameters.Add(Smallint((short)button));
                    insert.Parameters.Add(Smallint((short)setup.SmallBlindSeat));
                    insert.Parameters.Add(Smallint((short)setup.BigBlindSeat));
                    insert.Parameters.Add(At(clock));
                    insert.Parameters.Add(At(dealtAt));
                    insert.Parameters.Add(At(actingFrom));
                    insert.Parameters.Add(SmallintOrNull(hand.TurnSeat is { } turn ? (short)turn : null));
                    insert.Parameters.Add(AtOrNull(hand.TurnSeat is null ? null : actingFrom + AofClock.Turn));
                    insert.Parameters.Add(Boolean(steer is not null));
                    handId = (long)(await insert.ExecuteScalarAsync(token).ConfigureAwait(false))!;
                }

                foreach (var sitting in dealt)
                {
                    var hole = holes[sitting.SeatNo];
                    var share = AofOdds.AtDeal(hole, dealt.Length - 1, AofOdds.DealDraws, odds);
                    await using var seat = sql(
                        """
                        INSERT INTO game.poker_hand_seat (hand_id, seat_no, seat_id, player_id, machine, chips, hole, committed, odds_deal)
                        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
                        """);
                    seat.Parameters.Add(Bigint(handId));
                    seat.Parameters.Add(Smallint(sitting.SeatNo));
                    seat.Parameters.Add(Bigint(sitting.Id));
                    seat.Parameters.Add(Bigint(sitting.PlayerId));
                    seat.Parameters.Add(Boolean(sitting.Machine));
                    seat.Parameters.Add(Bigint(sitting.Stack));
                    seat.Parameters.Add(Cards(hole.Cards));
                    seat.Parameters.Add(Bigint(hand.SeatOf(sitting.SeatNo).Committed));
                    seat.Parameters.Add(Smallint(Thousandths(share)));
                    await seat.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                if (steer is not null)
                {
                    await WriteDealSteerAsync(sql, handId, steer, token).ConfigureAwait(false);
                }

                // The hand is the table's newest (latest_hand_id, V502): what the driver's look reads, by key.
                await using (var moved = sql("UPDATE game.poker_table SET dealt = dealt + 1, button = $2, seq = seq + 1, latest_hand_id = $3 WHERE id = $1"))
                {
                    moved.Parameters.Add(Bigint(tableId));
                    moved.Parameters.Add(Smallint((short)button));
                    moved.Parameters.Add(Bigint(handId));
                    await moved.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                return handId;
            },
            cancellationToken);

    /// <summary>
    /// M4, <c>player-allin</c> / <c>player-fold</c>: the player's seat moves — its turn, before its time runs out (the database's clock),
    /// once. The same command again is done, nothing more (<c>game.poker_action</c>); another move of a seat that moved already is
    /// <see cref="PokerRefusal.NotYourTurn"/> (the client's <c>0047</c>).
    /// </summary>
    public Task<PokerAnswer> ActAsync(long tableId, long playerId, string commandId, AofMove move, CancellationToken cancellationToken)
    {
        if (!IsCommandId(commandId) || move is not (AofMove.AllIn or AofMove.Fold))
        {
            return Task.FromResult(PokerAnswer.Refused(PokerRefusal.BadRequest));
        }

        return CommandAsync(
            async (sql, token) =>
            {
                if (await LockTableAsync(sql, tableId, token).ConfigureAwait(false) is null)
                {
                    return PokerAnswer.Refused(PokerRefusal.BadRequest);
                }

                // The same command again — looked up before the hand's state is asked: the move it made may have closed the hand. The same
                // command with another move is refused, never taken for the first (CLAUDE.md rule 3).
                await using (var again = sql(
                    """
                    SELECT a.action FROM game.poker_action AS a
                     WHERE a.hand_id IN (SELECT h.id FROM game.poker_hand AS h WHERE h.table_id = $1 ORDER BY h.id DESC LIMIT 2)
                       AND a.player_id = $2 AND a.command_id = $3
                    """))
                {
                    again.Parameters.Add(Bigint(tableId));
                    again.Parameters.Add(Bigint(playerId));
                    again.Parameters.Add(Text(commandId));
                    if (await again.ExecuteScalarAsync(token).ConfigureAwait(false) is short made)
                    {
                        return made == (short)move ? PokerAnswer.Done : PokerAnswer.Refused(PokerRefusal.BadRequest);
                    }
                }

                var (hand, clock) = await ReadLiveHandAsync(sql, tableId, token).ConfigureAwait(false);
                if (hand is not { Status: PokerHandStatus.Acting } || hand.SeatOfPlayer(playerId) is not { } mine)
                {
                    return PokerAnswer.Refused(PokerRefusal.NotYourTurn);
                }

                if (hand.TurnSeat != mine.SeatNo || hand.TurnEndsAt is not { } ends || clock >= ends || clock < hand.ActingFrom)
                {
                    return PokerAnswer.Refused(PokerRefusal.NotYourTurn);
                }

                await using (var record = sql("INSERT INTO game.poker_action (hand_id, player_id, command_id, action) VALUES ($1, $2, $3, $4)"))
                {
                    record.Parameters.Add(Bigint(hand.Id));
                    record.Parameters.Add(Bigint(playerId));
                    record.Parameters.Add(Text(commandId));
                    record.Parameters.Add(Smallint((short)move));
                    await record.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await MoveAsync(sql, hand, mine.SeatNo, move == AofMove.AllIn ? AofAction.AllIn : AofAction.Fold, clock, token).ConfigureAwait(false);
                return PokerAnswer.Done;
            },
            cancellationToken);
    }

    /// <summary>
    /// The driver: the seat to act ran out of time — folded by the machine and sat out (A10, Q8: not dealt in until it comes back). False
    /// when its time has not run out, it moved meanwhile, or the lease is not held.
    /// </summary>
    public Task<bool> TimeOutAsync(PokerLease lease, long tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                if (await LockTableAsync(sql, tableId, token).ConfigureAwait(false) is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var (hand, clock) = await ReadLiveHandAsync(sql, tableId, token).ConfigureAwait(false);
                if (hand is not { Status: PokerHandStatus.Acting, TurnSeat: { } turn, TurnEndsAt: { } ends } || clock < ends)
                {
                    return false;
                }

                await MoveAsync(sql, hand, turn, AofAction.TimedOut, clock, token).ConfigureAwait(false);
                await using var sitOut = sql("UPDATE game.poker_seat SET sitting_out_since = $2 WHERE id = $1 AND left_at IS NULL AND sitting_out_since IS NULL");
                sitOut.Parameters.Add(Bigint(hand.SeatOf(turn).SeatId));
                sitOut.Parameters.Add(At(clock));
                await sitOut.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    // The seat's move written, and the turn passed on: the next seat with something to decide, or nobody (the driver closes the hand).
    private static async Task MoveAsync(Sql sql, PokerHandRow hand, short seatNo, AofAction action, DateTimeOffset clock, CancellationToken cancellationToken)
    {
        var played = hand.Replay();
        var next = action switch
        {
            AofAction.AllIn => played.Act(seatNo, AofMove.AllIn),
            AofAction.Fold => played.Act(seatNo, AofMove.Fold),
            _ => played.TurnSeat == seatNo ? played.TimeOut() : throw new TransitionRefusedException(),
        };
        var moveNo = (short)(hand.Seats.Count(s => s.MoveNo is not null) + 1);
        await using (var seat = sql(
            "UPDATE game.poker_hand_seat SET action = $3, move_no = $4, acted_at = $5, committed = $6 WHERE hand_id = $1 AND seat_no = $2 AND action = 0"))
        {
            seat.Parameters.Add(Bigint(hand.Id));
            seat.Parameters.Add(Smallint(seatNo));
            seat.Parameters.Add(Smallint((short)action));
            seat.Parameters.Add(Smallint(moveNo));
            seat.Parameters.Add(At(clock));
            seat.Parameters.Add(Bigint(next.SeatOf(seatNo).Committed));
            if (await seat.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await using (var turn = sql("UPDATE game.poker_hand SET turn_seat = $2, turn_ends_at = $3 WHERE id = $1 AND status = 1 AND turn_seat = $4"))
        {
            turn.Parameters.Add(Bigint(hand.Id));
            turn.Parameters.Add(SmallintOrNull(next.TurnSeat is { } n ? (short)n : null));
            turn.Parameters.Add(AtOrNull(next.TurnSeat is null ? null : clock + AofClock.Turn));
            turn.Parameters.Add(Smallint(seatNo));
            if (await turn.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await BumpAsync(sql, hand.TableId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// M8, the driver: a hand nobody acts in any more closes (1 → 2). At a showdown the board is drawn from the cards no hole holds and
    /// the chances shown are worked out (§4.4) — before the transaction, from what is fixed once the hand is closed; the transaction then
    /// writes them only if the hand is still where it was read. The phases after it are stamped from the database's clock.
    /// </summary>
    public async Task<bool> CloseAsync(PokerLease lease, long handId, IShuffleSource board, IShuffleSource odds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(odds);
        var seen = await ReadHandAsync(handId, cancellationToken).ConfigureAwait(false);
        if (seen is not { Status: PokerHandStatus.Acting, TurnSeat: null })
        {
            return false;
        }

        var played = seen.Replay();
        if (!played.IsClosed)
        {
            throw new InvalidOperationException($"Poker hand {handId}: nobody is to act, but its moves leave seat {played.TurnSeat} to act.");
        }

        var showdown = played.Showdown;
        var levers = LeversOn() ? await ReadCloseLeversAsync(handId, cancellationToken).ConfigureAwait(false) : CloseLevers.None;
        var (turned, steer) = Board(seen, played, levers, board);
        var chances = showdown ? Chances(seen, played, turned, odds) : ImmutableDictionary<int, (short, short, short, short)>.Empty;
        try
        {
            return await PlainAsync(
                    async (sql, token) =>
                    {
                        if (await LockTableAsync(sql, seen.TableId, token).ConfigureAwait(false) is null)
                        {
                            return false;
                        }

                        var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                        var ending = AofClock.Ending(clock, showdown);
                        await using (var close = sql(
                            $"""
                            UPDATE game.poker_hand
                               SET status = 2, closed_at = $4, showdown = $5, board = $6, result_at = $7, finish_at = $8, confirm_at = $9, ends_at = $10,
                                   steered = steered OR $11
                             WHERE id = $3 AND status = 1 AND turn_seat IS NULL AND {HeldBy()}
                            """))
                        {
                            AddLease(close, lease);
                            close.Parameters.Add(Bigint(handId));
                            close.Parameters.Add(At(ending.ShowdownAt));
                            close.Parameters.Add(Boolean(showdown));
                            close.Parameters.Add(showdown ? Cards(turned) : new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Smallint, Value = DBNull.Value });
                            close.Parameters.Add(AtOrNull(ending.ResultAt));
                            close.Parameters.Add(At(ending.FinishAt));
                            close.Parameters.Add(At(ending.ConfirmAt));
                            close.Parameters.Add(At(ending.EndsAt));
                            close.Parameters.Add(Boolean(steer is { Reached: true }));
                            if (await close.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        if (steer is not null)
                        {
                            await WriteCloseSteerAsync(sql, handId, steer, token).ConfigureAwait(false);
                        }

                        foreach (var (seatNo, (show, flop, turn, river)) in chances)
                        {
                            await using var write = sql(
                                "UPDATE game.poker_hand_seat SET odds_show = $3, odds_flop = $4, odds_turn = $5, odds_river = $6 WHERE hand_id = $1 AND seat_no = $2");
                            write.Parameters.Add(Bigint(handId));
                            write.Parameters.Add(Smallint((short)seatNo));
                            write.Parameters.Add(Smallint(show));
                            write.Parameters.Add(Smallint(flop));
                            write.Parameters.Add(Smallint(turn));
                            write.Parameters.Add(Smallint(river));
                            await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await BumpAsync(sql, seen.TableId, token).ConfigureAwait(false);
                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TransitionRefusedException)
        {
            return false;
        }
    }

    // The chances of the seats still in, in thousandths: when the holes turn (no board), then on the flop, the turn and the river.
    private static ImmutableDictionary<int, (short Show, short Flop, short Turn, short River)> Chances(
        PokerHandRow hand, AofHand played, ImmutableArray<Card> board, IShuffleSource odds)
    {
        SeatHole[] shown = [.. played.Contenders.Select(seat => new SeatHole(seat, hand.SeatOf((short)seat).Hole))];
        var show = AofOdds.AtShowdown(shown, AofOdds.ShowdownDraws, odds);
        var flop = AofOdds.OnBoard(shown, board[..3]);
        var turn = AofOdds.OnBoard(shown, board[..4]);
        var river = AofOdds.OnBoard(shown, board);
        return shown.ToImmutableDictionary(
            s => s.Seat,
            s => (Thousandths(show[s.Seat]), Thousandths(flop[s.Seat]), Thousandths(turn[s.Seat]), Thousandths(river[s.Seat])));
    }

    /// <summary>
    /// M9, the driver, right after the close: the hand settles (2 → 3) — ONE ledger transaction (<c>pk:settle:{hand}</c>) moving each dealt
    /// seat's stack by its net and the rake to the house; worked out again by <see cref="AofSettlement"/> from the stored holes, board and
    /// moves. Every dealt stack must hold exactly the chips it was dealt with (nothing may move it between the deal and now), or nothing
    /// is paid (<see cref="PokerStackMismatchException"/>). A hand that moves no chip at all settles in a plain transaction.
    /// </summary>
    public async Task<bool> SettleAsync(PokerLease lease, long handId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var seen = await ReadHandAsync(handId, cancellationToken).ConfigureAwait(false);
        if (seen is not { Status: PokerHandStatus.Closed })
        {
            return false;
        }

        var outcome = OutcomeOf(seen);
        try
        {
            if (outcome.Seats.All(s => s.Net == 0) && outcome.Rake == 0)
            {
                return await PlainAsync(
                        async (sql, token) =>
                        {
                            await WriteSettlementAsync(sql, lease, handId, null, token).ConfigureAwait(false);
                            return true;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var stacks = new Dictionary<long, AccountId>();
            foreach (var seat in seen.Seats)
            {
                stacks[seat.PlayerId] = await ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, seat.PlayerId, cancellationToken).ConfigureAwait(false);
            }

            var house = await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, cancellationToken).ConfigureAwait(false);
            var id = handId.ToString(CultureInfo.InvariantCulture);
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"pk:settle:{id}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.PokerHand, handId),
                    $"poker settle hand {id}",
                    [.. stacks.Values, house],
                    async (context, balances, token) =>
                    {
                        var (hand, settled) = await WriteSettlementAsync(context.CreateCommand, lease, handId, stacks.Count, token).ConfigureAwait(false);
                        var postings = new List<Posting>();
                        foreach (var seat in hand.Seats)
                        {
                            var stack = stacks.TryGetValue(seat.PlayerId, out var account) ? account : throw new TransitionRefusedException();
                            if (balances[stack] != seat.Chips)
                            {
                                throw new PokerStackMismatchException(handId, $"seat {seat.SeatNo}'s stack holds {balances[stack]} for the {seat.Chips} it was dealt with");
                            }

                            postings.Add(new Posting(stack, settled.Outcome.ResultOf(seat.SeatNo).Net));
                        }

                        postings.Add(new Posting(house, settled.Rake));
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (TransitionRefusedException)
        {
            return false;
        }
    }

    // The hand moved to settled and its seats' results written, under the table's lock and the lease; the outcome worked out again from
    // what is stored. The seats read must be those whose stacks were locked (expected: their count) — otherwise the hand changed since.
    private async Task<(PokerHandRow Hand, AofOutcome Outcome)> WriteSettlementAsync(Sql sql, PokerLease lease, long handId, int? lockedStacks, CancellationToken cancellationToken)
    {
        var hand = await ReadHandAsync(sql, handId, cancellationToken).ConfigureAwait(false) ?? throw new TransitionRefusedException();
        if (await LockTableAsync(sql, hand.TableId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new TransitionRefusedException();
        }

        hand = await ReadHandAsync(sql, handId, cancellationToken).ConfigureAwait(false) ?? throw new TransitionRefusedException();
        if (hand.Status != PokerHandStatus.Closed || (lockedStacks is { } count && count != hand.Seats.Length))
        {
            throw new TransitionRefusedException();
        }

        var outcome = OutcomeOf(hand);

        // A set winner ordered after the close read its levers (the admin's function saw the hand still acting): never met, and said so.
        await using (var late = sql(
            "UPDATE game.poker_winner_order SET status = 2, applied_at = clock_timestamp(), reached = false, reason = $2 WHERE hand_id = $1 AND status = 1"))
        {
            late.Parameters.Add(Bigint(handId));
            late.Parameters.Add(Text("Lệnh tới sau khi ván đóng."));
            await late.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var settle = sql(
            $"""
            UPDATE game.poker_hand SET status = 3, settled_at = clock_timestamp(), collected = $4, rake = $5
             WHERE id = $3 AND status = 2 AND {HeldBy()}
            """))
        {
            AddLease(settle, lease);
            settle.Parameters.Add(Bigint(handId));
            settle.Parameters.Add(Bigint(outcome.Collected));
            settle.Parameters.Add(Bigint(outcome.Rake));
            if (await settle.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        foreach (var result in outcome.Seats)
        {
            await using var write = sql(
                "UPDATE game.poker_hand_seat SET won = $3, rake = $4, net = $5, chips_after = $6 WHERE hand_id = $1 AND seat_no = $2 AND net IS NULL");
            write.Parameters.Add(Bigint(handId));
            write.Parameters.Add(Smallint((short)result.Seat));
            write.Parameters.Add(Bigint(result.Won));
            write.Parameters.Add(Bigint(result.RakePaid));
            write.Parameters.Add(Bigint(result.Net));
            write.Parameters.Add(Bigint(result.ChipsAfter));
            if (await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Poker hand {handId}: seat {result.Seat} took no result.");
            }
        }

        await BumpAsync(sql, hand.TableId, cancellationToken).ConfigureAwait(false);
        return (hand, outcome);
    }

    /// <summary>A closed hand's money by <see cref="AofSettlement"/>, from its stored holes, board and moves.</summary>
    public static AofOutcome OutcomeOf(PokerHandRow hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        return AofSettlement.Settle(hand.Replay(), hand.Seats.ToDictionary(s => (int)s.SeatNo, s => s.Hole), hand.Board, hand.RakeBasisPoints);
    }

    /// <summary>A hand with its seats; null when it is not one of this game's.</summary>
    public Task<PokerHandRow?> ReadHandAsync(long handId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => ReadHandAsync(sql, handId, token), cancellationToken);

    /// <summary>The table's last hand — live or the one just settled — and the database's clock.</summary>
    public Task<(PokerHandRow? Hand, DateTimeOffset Clock)> ReadLastHandAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => ReadLiveHandAsync(sql, tableId, token), cancellationToken);

    private async Task<(PokerHandRow? Hand, DateTimeOffset Clock)> ReadLiveHandAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        long? handId;
        await using (var last = sql("SELECT id FROM game.poker_hand WHERE table_id = $1 ORDER BY id DESC LIMIT 1"))
        {
            last.Parameters.Add(Bigint(tableId));
            handId = await last.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
        }

        var clock = await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false);
        return (handId is { } id ? await ReadHandAsync(sql, id, cancellationToken).ConfigureAwait(false) : null, clock);
    }

    private async Task<PokerHandRow?> ReadHandAsync(Sql sql, long handId, CancellationToken cancellationToken)
    {
        var seats = ImmutableArray.CreateBuilder<PokerHandSeatRow>();
        await using (var readSeats = sql($"SELECT {HandSeatColumns} FROM game.poker_hand_seat AS hs WHERE hs.hand_id = $1 ORDER BY hs.seat_no"))
        {
            readSeats.Parameters.Add(Bigint(handId));
            await using var reader = await readSeats.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var hole = reader.GetFieldValue<short[]>(5);
                seats.Add(new PokerHandSeatRow(
                    reader.GetInt16(0),
                    reader.GetInt64(1),
                    reader.GetInt64(2),
                    reader.GetBoolean(3),
                    reader.GetInt64(4),
                    new Hole(new Card(hole[0]), new Card(hole[1])),
                    reader.GetInt64(6),
                    (AofAction)reader.GetInt16(7),
                    reader.IsDBNull(8) ? null : reader.GetInt16(8),
                    AtOrNull(reader, 9),
                    reader.GetInt16(10),
                    ShortOrNull(reader, 11),
                    ShortOrNull(reader, 12),
                    ShortOrNull(reader, 13),
                    ShortOrNull(reader, 14),
                    LongOrNull(reader, 15),
                    LongOrNull(reader, 16),
                    LongOrNull(reader, 17),
                    LongOrNull(reader, 18)));
            }
        }

        await using var read = sql($"SELECT {HandColumns} FROM game.poker_hand AS h WHERE h.id = $1 AND h.game_id = $2");
        read.Parameters.Add(Bigint(handId));
        read.Parameters.Add(Smallint(GameId));
        await using var row = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new PokerHandRow(
            row.GetInt64(0),
            row.GetInt16(1),
            row.GetInt64(2),
            row.GetInt64(3),
            (PokerHandStatus)row.GetInt16(4),
            row.GetInt64(5),
            row.GetInt64(6),
            row.GetInt16(7),
            row.GetInt16(8),
            row.GetInt16(9),
            row.GetInt16(10),
            row.GetFieldValue<DateTimeOffset>(11),
            row.GetFieldValue<DateTimeOffset>(12),
            row.GetFieldValue<DateTimeOffset>(13),
            ShortOrNull(row, 14),
            AtOrNull(row, 15),
            AtOrNull(row, 16),
            row.IsDBNull(17) ? null : row.GetBoolean(17),
            row.IsDBNull(18) ? [] : [.. row.GetFieldValue<short[]>(18).Select(code => new Card(code))],
            AtOrNull(row, 19),
            AtOrNull(row, 20),
            AtOrNull(row, 21),
            AtOrNull(row, 22),
            AtOrNull(row, 23),
            LongOrNull(row, 24),
            LongOrNull(row, 25),
            seats.ToImmutable());
    }

    /// <summary>A share as thousandths, 0 to 1000.</summary>
    private static short Thousandths(double share) => (short)Math.Clamp(Math.Round(share * 1000, MidpointRounding.AwayFromZero), 0, 1000);

    private static short? ShortOrNull(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt16(ordinal);

    private static long? LongOrNull(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
}
