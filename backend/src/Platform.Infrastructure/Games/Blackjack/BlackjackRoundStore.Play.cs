using System.Collections.Immutable;
using System.Globalization;
using Games.Blackjack;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Blackjack;

/// <summary>A round from its open to its end: the bets, the deal, the moves, the settlement, the void (docs/THIET-KE-BLACKJACK.md §6, M1–M10).</summary>
public sealed partial class BlackjackRoundStore
{
    // What the wire numbers a player's state (BlackJack_PlayerState, AloneBlackjackPlayerView.ts:22-32).
    private const int StateHit = 2;
    private const int StateStand = 3;
    private const int StateDoubleDown = 4;
    private const int StateSplit = 5;

    /// <summary>What a turn lasts past the client's bar when its hand changes: the cards move before the bar starts (…FullScreenGameView.ts:1147-1166).</summary>
    private static readonly TimeSpan HandChange = TimeSpan.FromSeconds(2);

    /// <summary>What a turn lasts past the client's bar after a split: both hands are dealt before it starts (:1558-1561).</summary>
    private static readonly TimeSpan SplitAnimation = TimeSpan.FromSeconds(3);

    // ---------------------------------------------------------------------------------------------------------------------
    // Open and close
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a round at the room: under the lease, the game's switch open, someone seated and alive — or the room that always plays
    /// (<see cref="AlwaysPlaying"/>) — no live round, and the last one's results over. False when any is not so. Its betting window starts
    /// here, and the 1000 is told in the same transaction. The same statement makes the round the room's newest
    /// (<c>blackjack_room.latest_round_id</c>, V500), what <see cref="LookAtRoomsAsync"/> reads.
    /// </summary>
    public Task<bool> OpenAsync(BlackjackLease lease, short room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                await using (var insert = sql(
                    $"""
                    WITH opened AS (
                        INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at)
                        SELECT $3, $4, coalesce((SELECT max(p.gn) FROM game.blackjack_round AS p WHERE p.game_id = $3), 0) + 1, rm.stake,
                               clock_timestamp() + $5 * interval '1 millisecond', clock_timestamp() + $5 * interval '1 millisecond'
                          FROM game.blackjack_room AS rm
                         WHERE rm.game_id = $3 AND rm.room = $4
                           AND {HeldBy()}
                           AND {GameSwitchStore.IsOpen("$3")}
                           AND ($4 = {AlwaysPlaying}
                                OR EXISTS (SELECT 1 FROM game.blackjack_seat AS s
                                            WHERE s.game_id = $3 AND s.room = $4 AND s.left_at IS NULL
                                              AND s.last_seen_at > clock_timestamp() - $6 * interval '1 millisecond'))
                           AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS o
                                            WHERE o.game_id = $3 AND o.room = $4
                                              AND (o.status NOT IN ({(short)BlackjackRoundStatus.Settled}, {(short)BlackjackRoundStatus.Voided}) OR o.ends_at > clock_timestamp()))
                        RETURNING id, game_id, room)
                    UPDATE game.blackjack_room AS rm SET latest_round_id = opened.id
                      FROM opened
                     WHERE rm.game_id = opened.game_id AND rm.room = opened.room
                    """))
                {
                    AddLeaseNoGame(insert, lease);
                    insert.Parameters.Add(Smallint(GameId));
                    insert.Parameters.Add(Smallint(room));
                    insert.Parameters.Add(Bigint(Milliseconds(BlackjackClock.Betting)));
                    insert.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                    if (await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    {
                        return false;
                    }
                }

                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.BettingOpened) { Milliseconds = Milliseconds(BlackjackClock.Betting) }, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <summary>Betting is over (1 → 2): under the room's row every bet in flight has committed or will be refused. No money moves.</summary>
    public Task<bool> CloseBettingAsync(BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                await using var command = sql(
                    $"""
                    UPDATE game.blackjack_round AS r SET status = {(short)BlackjackRoundStatus.Dealing}, closed_at = clock_timestamp()
                     WHERE r.id = $3 AND r.status = {(short)BlackjackRoundStatus.Betting} AND r.phase_ends_at <= clock_timestamp() AND {HeldBy()}
                    """);
                AddLeaseNoGame(command, lease);
                command.Parameters.Add(Bigint(roundId));
                return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1;
            },
            cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (M1, M2)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A main bet or a pair bet: from the wallet into the round's escrow, under the round's betting and the table's limits. The same request again is applied once.</summary>
    public async Task<BlackjackAnswer> PlaceBetAsync(BlackjackBetOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var main = await MainOfAsync(order.PlayerId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, order.RoundId, cancellationToken).ConfigureAwait(false);
        var round = order.RoundId.ToString(CultureInfo.InvariantCulture);
        var player = order.PlayerId.ToString(CultureInfo.InvariantCulture);
        var kind = order.TargetId is null ? "bet" : "pair";
        var key = IdempotencyKey.From($"bj:{kind}:{round}:{player}:{order.RequestId:N}");
        var intent = $"blackjack {kind} round {round} player {player} amount {order.Amount} on {order.TargetId}";
        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.BlackjackRound, order.RoundId),
                    intent,
                    [main, escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        await LockRoomAsync(sql, order.Room, token).ConfigureAwait(false);
                        var seat = await SeatOfAsync(sql, order.Room, order.PlayerId, token).ConfigureAwait(false)
                            ?? throw new RefusedException(BlackjackRefusal.NotInRound);

                        long stake;
                        await using (var read = sql(
                            $"""
                            SELECT r.stake FROM game.blackjack_round AS r
                             WHERE r.id = $1 AND r.game_id = $2 AND r.room = $3 AND r.status = {(short)BlackjackRoundStatus.Betting} AND r.phase_ends_at > clock_timestamp()
                            """))
                        {
                            read.Parameters.Add(Bigint(order.RoundId));
                            read.Parameters.Add(Smallint(GameId));
                            read.Parameters.Add(Smallint(order.Room));
                            stake = await read.ExecuteScalarAsync(token).ConfigureAwait(false) is long found
                                ? found
                                : throw new RefusedException(BlackjackRefusal.WrongPhase);
                        }

                        var (placed, held) = await ReadBetsOfAsync(sql, order.RoundId, order.PlayerId, token).ConfigureAwait(false);
                        var escrowed = await ReadBettingEscrowAsync(sql, order.RoundId, token).ConfigureAwait(false);
                        if (balances[escrow] != escrowed)
                        {
                            throw new BlackjackEscrowMismatchException(order.RoundId, $"the escrow holds {balances[escrow]} for {escrowed} staked");
                        }

                        var limits = new TableLimits(stake);
                        var gold = balances[main];
                        if (order.TargetId is { } target)
                        {
                            var (targetBet, _) = await ReadBetsOfAsync(sql, order.RoundId, target, token).ConfigureAwait(false);
                            var onTarget = await ReadPairAsync(sql, order.RoundId, order.PlayerId, target, token).ConfigureAwait(false);
                            if (limits.CheckPair(placed > 0, targetBet > 0, onTarget, order.Amount) is { } refusal)
                            {
                                throw new RefusedException(Of(refusal));
                            }

                            if (gold < order.Amount)
                            {
                                throw new RefusedException(BlackjackRefusal.InsufficientFunds);
                            }

                            await WritePairAsync(sql, order, token).ConfigureAwait(false);
                            await TellAsync(
                                sql,
                                order.Room,
                                new BlackjackTold(BlackjackToldKind.PairPlaced)
                                {
                                    PlayerId = order.PlayerId,
                                    TargetId = target,
                                    Total = await ReadPairTotalAsync(sql, order.RoundId, target, token).ConfigureAwait(false),
                                    Gold = gold - order.Amount,
                                    Amount = order.Amount,
                                },
                                token).ConfigureAwait(false);
                        }
                        else
                        {
                            if (limits.CheckBet(placed, order.Amount) is { } refusal)
                            {
                                throw new RefusedException(Of(refusal));
                            }

                            if (gold < order.Amount)
                            {
                                throw new RefusedException(BlackjackRefusal.InsufficientFunds);
                            }

                            await using (var write = sql(
                                """
                                INSERT INTO game.blackjack_round_player (round_id, player_id, seat, bet, stake)
                                VALUES ($1, $2, $3, $4, $4)
                                ON CONFLICT (round_id, player_id) DO UPDATE SET bet = blackjack_round_player.bet + $4, stake = blackjack_round_player.stake + $4
                                """))
                            {
                                write.Parameters.Add(Bigint(order.RoundId));
                                write.Parameters.Add(Bigint(order.PlayerId));
                                write.Parameters.Add(Smallint(seat));
                                write.Parameters.Add(Bigint(order.Amount));
                                await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                            }

                            await TellAsync(
                                sql,
                                order.Room,
                                new BlackjackTold(BlackjackToldKind.BetPlaced) { PlayerId = order.PlayerId, Total = placed + order.Amount, Gold = gold - order.Amount },
                                token).ConfigureAwait(false);
                        }

                        return [new Posting(main, -order.Amount), new Posting(escrow, order.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return BlackjackAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return BlackjackAnswer.Refused(refused.Refusal);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The deal (M3)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Deals the frozen bets (2 → 3, or → 5 for a dealer's blackjack under an up ten-valued card, told by the 1012 alone) and ends the pair
    /// bets, all one transaction. Nobody bet: the round ends here with no money and no card, and the seats that sat it out count it.
    /// False when the round is not there to deal.
    /// </summary>
    public async Task<bool> DealAsync(BlackjackLease lease, long roundId, short room, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);

        // Which accounts to lock, read before and outside the transaction — frozen since the close, and read again inside.
        var (bets, pairs) = await PlainAsync(
            async (sql, token) => (await ReadSeatBetsAsync(sql, roundId, token).ConfigureAwait(false), await ReadPairBetsAsync(sql, roundId, token).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);

        try
        {
            if (bets.Count == 0)
            {
                return await PlainAsync((sql, token) => EndWithoutBetsAsync(sql, lease, roundId, room, token), cancellationToken).ConfigureAwait(false);
            }

            if (pairs.Count == 0)
            {
                await PlainAsync(
                    async (sql, token) =>
                    {
                        var outcome = await WriteDealAsync(sql, lease, roundId, room, random, null, token).ConfigureAwait(false);
                        if (outcome.Pairs.Length != 0)
                        {
                            throw new LockListOutdatedException();
                        }

                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
                return true;
            }

            var mains = await MainsOfAsync(bets.Select(bet => bet.PlayerId), cancellationToken).ConfigureAwait(false);
            var escrow = await ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
            var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            var round = roundId.ToString(CultureInfo.InvariantCulture);
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"bj:deal:{round}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.BlackjackRound, roundId),
                    $"blackjack deal round {round}",
                    [.. mains.Values, escrow, house],
                    async (context, balances, token) =>
                    {
                        var money = new DealMoney(mains, balances, escrow);
                        var outcome = await WriteDealAsync(context.CreateCommand, lease, roundId, room, random, money, token).ConfigureAwait(false);
                        var staked = outcome.Pairs.Sum(pair => pair.Amount);
                        var returned = outcome.Pairs.Sum(pair => pair.Returned);
                        var postings = new List<Posting> { new(escrow, -staked) };
                        postings.AddRange(outcome.Pairs.Where(pair => pair.Returned > 0).GroupBy(pair => pair.BettorId).Select(won => new Posting(mains[won.Key], won.Sum(pair => pair.Returned))));
                        if (staked != returned)
                        {
                            postings.Add(new Posting(house, staked - returned));
                        }

                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    private async Task<DealOutcome> WriteDealAsync(Sql sql, BlackjackLease lease, long roundId, short room, IRandomSource random, DealMoney? money, CancellationToken cancellationToken)
    {
        await LockRoomAsync(sql, room, cancellationToken).ConfigureAwait(false);
        var bets = await ReadSeatBetsAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        var pairBets = await ReadPairBetsAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        if (money is not null && (bets.Any(bet => !money.Mains.ContainsKey(bet.PlayerId)) || pairBets.Count == 0))
        {
            throw new LockListOutdatedException();
        }

        if (money is null && pairBets.Count != 0)
        {
            throw new LockListOutdatedException();
        }

        if (money is not null)
        {
            var escrowed = bets.Sum(bet => bet.Bet) + pairBets.Sum(bet => bet.Amount);
            if (money.Balances[money.Escrow] != escrowed)
            {
                throw new BlackjackEscrowMismatchException(roundId, $"the escrow holds {money.Balances[money.Escrow]} for {escrowed} staked");
            }
        }

        var dealt = Round.Deal(bets, pairBets, random);
        var round = dealt.Round;
        var status = round.Phase == RoundPhase.Finished ? BlackjackRoundStatus.DealerTurn : BlackjackRoundStatus.Checking;
        var entries = bets.Count + 1;
        await using (var move = sql(
            $"""
            UPDATE game.blackjack_round AS r
               SET status = $3, dealer_cards = $4, deal_told = $5,
                   phase_ends_at = clock_timestamp() + $6 * interval '1 millisecond'
             WHERE r.id = $7 AND r.status = {(short)BlackjackRoundStatus.Dealing} AND {HeldBy()}
            """))
        {
            AddLeaseNoGame(move, lease);
            move.Parameters.Add(Smallint((short)status));
            move.Parameters.Add(Cards(round.Dealer));
            move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = status == BlackjackRoundStatus.Checking });
            move.Parameters.Add(Bigint(Milliseconds(BlackjackClock.Checking(entries))));
            move.Parameters.Add(Bigint(roundId));
            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        foreach (var seat in round.Seats)
        {
            await WriteHandsAsync(sql, roundId, seat, cancellationToken).ConfigureAwait(false);
        }

        foreach (var pair in dealt.Pairs)
        {
            await using var write = sql("UPDATE game.blackjack_pair_bet SET won = $4, returned = $5 WHERE round_id = $1 AND bettor_id = $2 AND target_id = $3");
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigint(pair.BettorId));
            write.Parameters.Add(Bigint(pair.TargetId));
            write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = pair.Won });
            write.Parameters.Add(Bigint(pair.Returned));
            await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var won in dealt.Pairs.Where(pair => pair.Returned > 0).GroupBy(pair => pair.BettorId))
        {
            await using var write = sql("UPDATE game.blackjack_round_player SET returned = returned + $3 WHERE round_id = $1 AND player_id = $2");
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigint(won.Key));
            write.Parameters.Add(Bigint(won.Sum(pair => pair.Returned)));
            await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await CountIdleAsync(sql, room, bets.Select(bet => bet.PlayerId), cancellationToken).ConfigureAwait(false);

        if (status == BlackjackRoundStatus.Checking)
        {
            await TellAsync(
                sql,
                room,
                new BlackjackTold(BlackjackToldKind.Dealt)
                {
                    // 🔴 The up card alone: the hole card goes in no row of what is told until the settlement.
                    DealerCards = [round.DealerUp.Code],
                    Entries = [.. round.Seats.Select(seat => DealtEntry(seat, dealt.Pairs, money))],
                    Milliseconds = Milliseconds(BlackjackClock.CheckingBar),
                },
                cancellationToken).ConfigureAwait(false);
        }

        return dealt;
    }

    private static BlackjackToldEntry DealtEntry(SeatState seat, ImmutableArray<PairResult> pairs, DealMoney? money)
    {
        var won = pairs.Where(pair => pair.BettorId == seat.PlayerId && pair.Won).ToArray();
        var returned = won.Sum(pair => pair.Returned);
        return new BlackjackToldEntry(seat.PlayerId)
        {
            Hand = ToldHand(seat.Hands[0]),
            Gold = returned > 0 ? money!.Balances[money.Mains[seat.PlayerId]] + returned : null,
            WonPairsOn = won.Length > 0 ? [.. won.Select(pair => pair.TargetId)] : null,
            // What it won beyond its stakes: the chips the client throws from the dealer (…FullScreenGameView.ts:1072-1084).
            PairWinnings = won.Length > 0 ? returned - won.Sum(pair => pair.Amount) : null,
        };
    }

    private async Task<bool> EndWithoutBetsAsync(Sql sql, BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        await LockRoomAsync(sql, room, cancellationToken).ConfigureAwait(false);
        await using (var move = sql(
            $"""
            UPDATE game.blackjack_round AS r
               SET status = {(short)BlackjackRoundStatus.Settled}, settled_at = clock_timestamp(), ends_at = clock_timestamp()
             WHERE r.id = $3 AND r.status = {(short)BlackjackRoundStatus.Dealing} AND {HeldBy()}
               AND NOT EXISTS (SELECT 1 FROM game.blackjack_round_player AS p WHERE p.round_id = r.id)
            """))
        {
            AddLeaseNoGame(move, lease);
            move.Parameters.Add(Bigint(roundId));
            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await CountIdleAsync(sql, room, [], cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>A round is over its betting: who bet starts counting again; who sat out counts one more, and at the limit (Q8) is told to go, and goes.</summary>
    private async Task CountIdleAsync(Sql sql, short room, IEnumerable<long> bettors, CancellationToken cancellationToken)
    {
        var tooIdle = new List<long>();
        await using (var count = sql(
            """
            UPDATE game.blackjack_seat
               SET idle_rounds = CASE WHEN player_id = ANY ($3) THEN 0 ELSE idle_rounds + 1 END
             WHERE game_id = $1 AND room = $2 AND left_at IS NULL
            RETURNING player_id, idle_rounds
            """))
        {
            count.Parameters.Add(Smallint(GameId));
            count.Parameters.Add(Smallint(room));
            count.Parameters.Add(Bigints(bettors));
            await using var reader = await count.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetInt32(1) >= IdleRoundsKept)
                {
                    tooIdle.Add(reader.GetInt64(0));
                }
            }
        }

        foreach (var player in tooIdle)
        {
            await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Dismissed) { PlayerId = player, Words = IdleWords }, cancellationToken).ConfigureAwait(false);
            await EndSeatAsync(sql, room, player, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Moves (M4–M8)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A player's move. Hit and Stand are no money: a plain transaction. The rest are the ledger's transaction, keyed by what they are —
    /// one insurance, one surrender, one split a seat — so one sent again is applied once. A double is <see cref="DoubleDownAsync"/>.
    /// </summary>
    public Task<BlackjackAnswer> MoveAsync(long roundId, short room, long playerId, MoveKind move, IRandomSource random, CancellationToken cancellationToken)
    {
        if (move == MoveKind.DoubleDown)
        {
            throw new ArgumentException("A double says which hand it is: DoubleDownAsync.", nameof(move));
        }

        return ApplyMoveAsync(roundId, room, playerId, move, 1, random, cancellationToken);
    }

    /// <summary>
    /// A double of hand <paramref name="handNo"/>, keyed by it: one double a hand. 🔴 The caller reads the hand ONCE (<see cref="ReadTurnHandAsync"/>) and sends that same
    /// number again when the outcome is not known: a double that did commit has moved the turn to the second hand of a split, and read again it is a new key — a second
    /// double the player never asked for, on the other hand.
    /// </summary>
    public Task<BlackjackAnswer> DoubleDownAsync(long roundId, short room, long playerId, short handNo, IRandomSource random, CancellationToken cancellationToken) =>
        ApplyMoveAsync(roundId, room, playerId, MoveKind.DoubleDown, handNo, random, cancellationToken);

    /// <summary>The number of the hand the round's turn is on (1 or 2); the first with no turn. What a double is told to be about, read before the first try.</summary>
    public async Task<short> ReadTurnHandAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT coalesce(turn_hand, 0)::smallint FROM game.blackjack_round WHERE id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short hand
            ? (short)(hand + 1)
            : throw new InvalidOperationException($"Blackjack has no round {roundId}.");
    }

    private async Task<BlackjackAnswer> ApplyMoveAsync(long roundId, short room, long playerId, MoveKind move, short handNo, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        try
        {
            if (move is MoveKind.Hit or MoveKind.Stand)
            {
                await PlainAsync(
                    async (sql, token) =>
                    {
                        await ApplyAsync(sql, roundId, room, playerId, move, random, null, null, token).ConfigureAwait(false);
                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
                return BlackjackAnswer.Done;
            }

            var main = await MainOfAsync(playerId, cancellationToken).ConfigureAwait(false);
            var escrow = await ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
            var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            var round = roundId.ToString(CultureInfo.InvariantCulture);
            var player = playerId.ToString(CultureInfo.InvariantCulture);
            var keyed = $"bj:{move.ToString().ToLowerInvariant()}:{round}:{player}:{handNo}";
            var charged = move is MoveKind.Insurance or MoveKind.DoubleDown or MoveKind.Split;
            AccountId[] toLock = charged ? [main, escrow] : [main, escrow, house];
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From(keyed),
                    charged ? TransactionKind.Bet : TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.BlackjackRound, roundId),
                    $"blackjack {move} round {round} player {player} hand {handNo}",
                    toLock,
                    async (context, balances, token) =>
                    {
                        var money = new MoveMoney(balances[main], balances[escrow]);
                        var result = await ApplyAsync(context.CreateCommand, roundId, room, playerId, move, random, money, handNo, token).ConfigureAwait(false);
                        var postings = new List<Posting>();
                        if (result.Charged > 0)
                        {
                            postings.Add(new Posting(main, -result.Charged));
                            postings.Add(new Posting(escrow, result.Charged));
                        }

                        if (result.Released > 0)
                        {
                            postings.Add(new Posting(escrow, -result.Released));
                            postings.Add(new Posting(main, result.Paid));
                            if (result.Released != result.Paid)
                            {
                                postings.Add(new Posting(house, result.Released - result.Paid));
                            }
                        }

                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return BlackjackAnswer.Done;
        }
        catch (RefusedException refused)
        {
            return BlackjackAnswer.Refused(refused.Refusal);
        }
    }

    /// <summary>The driver: the turn's clock ran out and the seat stands, whoever is at it (Q7). False when the round is not there or the clock has not run out.</summary>
    public async Task<bool> StandForTurnAsync(BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return await PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                var (head, round) = await LoadAsync(sql, roundId, token).ConfigureAwait(false);
                if (head.Status != BlackjackRoundStatus.Playing || !head.PhaseDue)
                {
                    return false;
                }

                var player = round.TurnPlayer ?? throw new InvalidOperationException($"Blackjack round {roundId} is playing with nobody's turn.");
                var result = round.StandForTurn();
                await WriteMoveAsync(sql, head, round, result, player, MoveKind.Stand, null, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The checking bar is over, or nobody is left to wait for: a dealer's blackjack ends the round (→ 5, told by the 1012); otherwise the
    /// first turn (→ 4, the 1004) or, nobody having anything to do, the dealer's. The insurance is lost by then if the dealer has none: its
    /// money stays in the escrow until the settlement.
    /// </summary>
    public Task<bool> EndCheckingAsync(BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                var (head, round) = await LoadAsync(sql, roundId, token).ConfigureAwait(false);
                if (head.Status != BlackjackRoundStatus.Checking || !(head.PhaseDue || round.CheckingIsOver))
                {
                    return false;
                }

                var after = round.EndChecking();
                await WriteRoundAsync(sql, head, after, StatusOf(after), lastMove: null, BlackjackClock.Turn + BlackjackClock.TurnMargin, token).ConfigureAwait(false);
                if (after.TurnPlayer is { } player)
                {
                    await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.TurnChanged) { TurnPlayer = player }, token).ConfigureAwait(false);
                }

                return true;
            },
            cancellationToken);
    }

    private async Task<MoveResult> ApplyAsync(Sql sql, long roundId, short room, long playerId, MoveKind move, IRandomSource random, MoveMoney? money, short? handNo, CancellationToken cancellationToken)
    {
        await LockRoomAsync(sql, room, cancellationToken).ConfigureAwait(false);
        var (head, round) = await LoadAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        if (head.Room != room || head.Status is not (BlackjackRoundStatus.Checking or BlackjackRoundStatus.Playing))
        {
            throw new RefusedException(BlackjackRefusal.WrongPhase);
        }

        // A double keyed for one hand is that hand's or it is refused: the key says which money it is.
        if (move == MoveKind.DoubleDown && (round.Turn is not { } turn || turn.HandIndex + 1 != handNo))
        {
            throw new RefusedException(round.TurnPlayer == playerId ? BlackjackRefusal.NotAllowed : BlackjackRefusal.NotYourTurn);
        }

        var result = round.Apply(playerId, move, random);
        if (result.Refusal is { } refusal)
        {
            throw new RefusedException(refusal switch
            {
                MoveRefusal.WrongPhase => BlackjackRefusal.WrongPhase,
                MoveRefusal.NotInRound => BlackjackRefusal.NotInRound,
                MoveRefusal.NotYourTurn => BlackjackRefusal.NotYourTurn,
                _ => BlackjackRefusal.NotAllowed,
            });
        }

        if (money is { } held)
        {
            if (held.Escrow != round.OpenStake)
            {
                throw new BlackjackEscrowMismatchException(roundId, $"the escrow holds {held.Escrow} for {round.OpenStake} staked");
            }

            if (held.Main < result.Charged)
            {
                throw new RefusedException(BlackjackRefusal.InsufficientFunds);
            }
        }

        await WriteMoveAsync(sql, head, round, result, playerId, move, money, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>A move applied: its rows, and what the table is told (docs/HOP-DONG-BLACKJACK.md §6).</summary>
    private async Task WriteMoveAsync(Sql sql, Head head, Round before, MoveResult result, long playerId, MoveKind move, MoveMoney? money, CancellationToken cancellationToken)
    {
        var after = result.Round;
        var seatIndex = IndexOf(after, playerId);
        var seat = after.Seats[seatIndex];
        var gold = money is { } held ? held.Main - result.Charged + result.Paid : (long?)null;
        var entry = EntryOf(seat) with { Gold = gold };
        var seatEnded = after.Phase != before.Phase || after.Turn?.SeatIndex != seatIndex;
        var status = StatusOf(after);

        // The round's next turn lasts from now when it changed hands.
        var nextTurn = BlackjackClock.Turn + BlackjackClock.TurnMargin;
        if (move == MoveKind.Split)
        {
            nextTurn += SplitAnimation;
        }
        else if (after.Turn?.SeatIndex == seatIndex && after.Turn != before.Turn)
        {
            nextTurn += HandChange;
        }

        var keepsClock = after.Turn == before.Turn && move != MoveKind.Split;
        var state = move switch
        {
            MoveKind.Hit => StateHit,
            MoveKind.Stand => StateStand,
            MoveKind.DoubleDown => StateDoubleDown,
            MoveKind.Split => StateSplit,
            _ => (int?)null,
        };
        var last = entry with { State = state };

        // What the settlement tells as fP: the seat's last move, when it ended the whole round's play.
        var endsPlay = status == BlackjackRoundStatus.DealerTurn && before.Phase == RoundPhase.Playing;
        await WriteHandsOfAsync(sql, head.Id, before, after, seatIndex, result, cancellationToken).ConfigureAwait(false);
        await WriteRoundAsync(sql, head, after, status, endsPlay ? last : null, keepsClock ? null : nextTurn, cancellationToken).ConfigureAwait(false);

        var room = head.Room;
        switch (move)
        {
            case MoveKind.Insurance:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.InsuranceBought) { PlayerId = playerId, Total = seat.Insurance, Gold = gold }, cancellationToken).ConfigureAwait(false);
                return;

            case MoveKind.Surrender:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Surrendered) { PlayerId = playerId, Amount = result.Paid, Net = result.Paid - result.Released, Gold = gold }, cancellationToken).ConfigureAwait(false);
                return;

            case MoveKind.EvenMoney:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.EvenMoney) { PlayerId = playerId, Amount = result.Paid - result.Released, Gold = gold }, cancellationToken).ConfigureAwait(false);
                return;

            case MoveKind.DoubleDown:
                // The money and the card; when the seat is through, the next frame says so too (…FullScreenGameView.ts:1464-1472).
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Doubled) { Entry = entry }, cancellationToken).ConfigureAwait(false);
                break;

            case MoveKind.Split when !seatEnded:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Split) { Entry = entry }, cancellationToken).ConfigureAwait(false);
                return;

            case MoveKind.Hit when !seatEnded:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Hit) { Entry = entry with { State = StateHit } }, cancellationToken).ConfigureAwait(false);
                return;

            case MoveKind.Stand when !seatEnded:
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.StoodFirstHand) { PlayerId = playerId }, cancellationToken).ConfigureAwait(false);
                return;
        }

        if (!seatEnded)
        {
            return;
        }

        if (after.TurnPlayer is { } next)
        {
            await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.TurnChanged) { Last = last, TurnPlayer = next }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteHandsOfAsync(Sql sql, long roundId, Round before, Round after, int seatIndex, MoveResult result, CancellationToken cancellationToken)
    {
        var seat = after.Seats[seatIndex];
        if (seat.Hands != before.Seats[seatIndex].Hands)
        {
            await WriteHandsAsync(sql, roundId, seat, cancellationToken).ConfigureAwait(false);
        }

        await using var player = sql(
            """
            UPDATE game.blackjack_round_player
               SET insurance = $3, exit = $4, stake = stake + $5, returned = returned + $6
             WHERE round_id = $1 AND player_id = $2
            """);
        player.Parameters.Add(Bigint(roundId));
        player.Parameters.Add(Bigint(seat.PlayerId));
        player.Parameters.Add(Bigint(seat.Insurance));
        player.Parameters.Add(Smallint((short)seat.Exit));
        player.Parameters.Add(Bigint(result.Charged));
        player.Parameters.Add(Bigint(result.Paid));
        if (await player.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Blackjack round {roundId} has no row for player {seat.PlayerId}.");
        }
    }

    private static async Task WriteHandsAsync(Sql sql, long roundId, SeatState seat, CancellationToken cancellationToken)
    {
        for (var index = 0; index < seat.Hands.Length; index++)
        {
            var hand = seat.Hands[index];
            await using var write = sql(
                """
                INSERT INTO game.blackjack_hand (round_id, player_id, hand_no, cards, bet, done)
                VALUES ($1, $2, $3, $4, $5, $6)
                ON CONFLICT (round_id, player_id, hand_no)
                DO UPDATE SET cards = excluded.cards, bet = excluded.bet, done = excluded.done, doubled = $7
                """);
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigint(seat.PlayerId));
            write.Parameters.Add(Smallint((short)(index + 1)));
            write.Parameters.Add(Cards(hand.Cards));
            write.Parameters.Add(Bigint(hand.Bet));
            write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = hand.Done });
            write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = hand.Doubled });
            await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The round's row moved on, by a condition on the status it was read at (CLAUDE.md rule 18). <paramref name="phase"/> null: its clock runs on.</summary>
    private static async Task WriteRoundAsync(Sql sql, Head head, Round after, BlackjackRoundStatus status, BlackjackToldEntry? lastMove, TimeSpan? phase, CancellationToken cancellationToken)
    {
        await using var command = sql(
            """
            UPDATE game.blackjack_round
               SET status = $3, turn_seat = $4, turn_hand = $5,
                   phase_ends_at = CASE WHEN $6::bigint IS NULL THEN phase_ends_at ELSE clock_timestamp() + $6::bigint * interval '1 millisecond' END,
                   last_move = coalesce($7::jsonb, last_move)
             WHERE id = $1 AND status = $2
            """);
        command.Parameters.Add(Bigint(head.Id));
        command.Parameters.Add(Smallint((short)head.Status));
        command.Parameters.Add(Smallint((short)status));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = after.Turn is { } seat ? (short)seat.SeatIndex : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = after.Turn is { } hand ? (short)hand.HandIndex : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = phase is { } lasting ? Milliseconds(lasting) : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = lastMove is null ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(lastMove, Json) });
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Blackjack round {head.Id} is not at {head.Status} under the room's lock.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement (M9)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The dealer plays and the round is paid, one transaction: its cards, each hand's result, the escrow out to the wallets and the house
    /// (5 → 6), and the 1012 — the one frame that shows the hole card. The escrow must hold exactly what the hands say, or nothing is paid.
    /// </summary>
    public async Task<bool> SettleAsync(BlackjackLease lease, long roundId, short room, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        var seen = await PlainAsync(
            async (sql, token) =>
            {
                var (head, round) = await LoadAsync(sql, roundId, token).ConfigureAwait(false);
                return head.Status == BlackjackRoundStatus.DealerTurn ? round : null;
            },
            cancellationToken).ConfigureAwait(false);
        if (seen is null)
        {
            return false;
        }

        try
        {
            var inRound = seen.Seats.Where(seat => seat.Exit == SeatExit.None).Select(seat => seat.PlayerId).ToArray();
            if (inRound.Length == 0)
            {
                await PlainAsync(
                    async (sql, token) =>
                    {
                        await WriteSettlementAsync(sql, lease, roundId, room, random, null, token).ConfigureAwait(false);
                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
                return true;
            }

            var mains = await MainsOfAsync(inRound, cancellationToken).ConfigureAwait(false);
            var escrow = await ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
            var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            var id = roundId.ToString(CultureInfo.InvariantCulture);
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"bj:settle:{id}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.BlackjackRound, roundId),
                    $"blackjack settle round {id}",
                    [.. mains.Values, escrow, house],
                    async (context, balances, token) =>
                    {
                        var money = new DealMoney(mains, balances, escrow);
                        var settled = await WriteSettlementAsync(context.CreateCommand, lease, roundId, room, random, money, token).ConfigureAwait(false);
                        var postings = new List<Posting> { new(escrow, -settled.Staked) };
                        postings.AddRange(settled.Seats.Where(seat => seat.Returned > 0).Select(seat => new Posting(mains[seat.PlayerId], seat.Returned)));
                        if (settled.HouseNet != 0)
                        {
                            postings.Add(new Posting(house, settled.HouseNet));
                        }

                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    private async Task<RoundSettlement> WriteSettlementAsync(Sql sql, BlackjackLease lease, long roundId, short room, IRandomSource random, DealMoney? money, CancellationToken cancellationToken)
    {
        await LockRoomAsync(sql, room, cancellationToken).ConfigureAwait(false);
        var (head, round) = await LoadAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        if (head.Status != BlackjackRoundStatus.DealerTurn)
        {
            throw new TransitionRefusedException();
        }

        var final = round.Phase == RoundPhase.DealerTurn ? round.PlayDealer(random) : round;
        var settled = Settlement.Of(final);
        if (money is not null)
        {
            if (settled.Seats.Any(seat => !money.Mains.ContainsKey(seat.PlayerId)))
            {
                throw new LockListOutdatedException();
            }

            if (money.Balances[money.Escrow] != settled.Staked)
            {
                throw new BlackjackEscrowMismatchException(roundId, $"the escrow holds {money.Balances[money.Escrow]} for {settled.Staked} staked");
            }
        }
        else if (settled.Staked != 0)
        {
            throw new LockListOutdatedException();
        }

        var lastMover = head.LastMove?.PlayerId;
        var entries = new List<BlackjackToldEntry>();
        BlackjackToldEntry? last = null;
        var pairs = head.DealTold ? [] : await ReadPairResultsAsync(sql, roundId, cancellationToken).ConfigureAwait(false);
        foreach (var seat in settled.Seats)
        {
            var sign = Math.Sign(seat.HandsReturned - seat.HandsBet);
            var entry = new BlackjackToldEntry(seat.PlayerId)
            {
                Gold = money!.Balances[money.Mains[seat.PlayerId]] + seat.Returned,
                Returned = seat.Returned,
                Net = seat.Returned - seat.HandsBet,
                Result = sign,
            };
            if (!head.DealTold)
            {
                // A round told by its 1012 alone: the client deals it first (…FullScreenGameView.ts:338-352).
                var state = final.Seats[IndexOf(final, seat.PlayerId)];
                var won = pairs.Where(pair => pair.BettorId == seat.PlayerId && pair.Won).ToArray();
                entry = entry with
                {
                    Hand = ToldHand(state.Hands[0]),
                    WonPairsOn = won.Length > 0 ? [.. won.Select(pair => pair.TargetId)] : null,
                    PairWinnings = won.Length > 0 ? won.Sum(pair => pair.Returned - pair.Amount) : null,
                };
            }

            if (seat.PlayerId == lastMover)
            {
                last = entry with { Hand = head.LastMove!.Hand, SecondHand = head.LastMove.SecondHand, State = head.LastMove.State };
            }
            else
            {
                entries.Add(entry);
            }

            for (var index = 0; index < seat.Hands.Length; index++)
            {
                await using var write = sql("UPDATE game.blackjack_hand SET result = $4, returned = $5 WHERE round_id = $1 AND player_id = $2 AND hand_no = $3");
                write.Parameters.Add(Bigint(roundId));
                write.Parameters.Add(Bigint(seat.PlayerId));
                write.Parameters.Add(Smallint((short)(index + 1)));
                write.Parameters.Add(Smallint((short)seat.Hands[index].Result));
                write.Parameters.Add(Bigint(seat.Hands[index].Returned));
                await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var player = sql("UPDATE game.blackjack_round_player SET returned = returned + $3 WHERE round_id = $1 AND player_id = $2");
            player.Parameters.Add(Bigint(roundId));
            player.Parameters.Add(Bigint(seat.PlayerId));
            player.Parameters.Add(Bigint(seat.Returned));
            await player.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The seats of a round told by its 1012 alone are all dealt there, and the last move's cards are the only ones that may still fly.
        var lastMoveCards = head.LastMove?.State switch
        {
            StateHit => 1,
            StateSplit => 3,
            _ => 0,
        };
        var lasting = BlackjackClock.Results(final.Dealer.Length, lastMoveCards, head.DealTold ? null : final.Seats.Length + 1);
        await using (var move = sql(
            $"""
            UPDATE game.blackjack_round AS r
               SET status = {(short)BlackjackRoundStatus.Settled}, dealer_cards = $3, settled_at = clock_timestamp(),
                   ends_at = clock_timestamp() + $4 * interval '1 millisecond', phase_ends_at = clock_timestamp() + $4 * interval '1 millisecond'
             WHERE r.id = $5 AND r.status = {(short)BlackjackRoundStatus.DealerTurn} AND {HeldBy()}
            """))
        {
            AddLeaseNoGame(move, lease);
            move.Parameters.Add(Cards(final.Dealer));
            move.Parameters.Add(Bigint(Milliseconds(lasting)));
            move.Parameters.Add(Bigint(roundId));
            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await TellAsync(
            sql,
            room,
            new BlackjackTold(BlackjackToldKind.Finished) { DealerCards = [.. final.Dealer.Select(card => card.Code)], Entries = entries, Last = last },
            cancellationToken).ConfigureAwait(false);
        return settled;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The void (M10)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Freezes a live round to void (→ 7): no command applies any more. For a round that cannot be played on (§6): the driver gives it up, or a person.</summary>
    public Task<bool> FreezeForVoidAsync(BlackjackLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                // Its turn at the room, as every command: a bet under way is in the rows the void reads, and none comes after.
                await using (var room = sql("SELECT room FROM game.blackjack_round WHERE id = $1"))
                {
                    room.Parameters.Add(Bigint(roundId));
                    if (await room.ExecuteScalarAsync(token).ConfigureAwait(false) is not short found)
                    {
                        return false;
                    }

                    await LockRoomAsync(sql, found, token).ConfigureAwait(false);
                }

                await using var command = sql(
                    $"""
            UPDATE game.blackjack_round AS r SET status = {(short)BlackjackRoundStatus.Voiding}, turn_seat = NULL, turn_hand = NULL, closed_at = coalesce(r.closed_at, clock_timestamp())
             WHERE r.id = $3 AND r.status NOT IN ({(short)BlackjackRoundStatus.Settled}, {(short)BlackjackRoundStatus.Voiding}, {(short)BlackjackRoundStatus.Voided}) AND {HeldBy()}
            """);
                AddLeaseNoGame(command, lease);
                command.Parameters.Add(Bigint(roundId));
                return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1;
            },
            cancellationToken);
    }

    /// <summary>
    /// A frozen round's refund (7 → 8): exactly what still stands in it comes back from the escrow; what is done — a surrender, even money,
    /// a pair bet ended at the deal — stays done. The escrow must hold exactly that, or nothing moves.
    /// </summary>
    public async Task<bool> VoidAsync(BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var open = await PlainAsync((sql, token) => ReadOpenStakesAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        var players = open.Where(player => player.Value > 0).Select(player => player.Key).ToArray();

        try
        {
            if (players.Length == 0)
            {
                return await PlainAsync(
                    async (sql, token) =>
                    {
                        await WriteVoidAsync(sql, lease, roundId, room, token).ConfigureAwait(false);
                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            var mains = await MainsOfAsync(players, cancellationToken).ConfigureAwait(false);
            var escrow = await ledger.EnsureAccountAsync(AccountKind.BlackjackRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
            var id = roundId.ToString(CultureInfo.InvariantCulture);
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"bj:void:{id}"),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.BlackjackRound, roundId),
                    $"blackjack void round {id}",
                    [.. mains.Values, escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        await WriteVoidAsync(sql, lease, roundId, room, token).ConfigureAwait(false);
                        var stakes = await ReadOpenStakesAsync(sql, roundId, token).ConfigureAwait(false);
                        var refunds = stakes.Where(stake => stake.Value > 0).ToArray();
                        if (refunds.Any(stake => !mains.ContainsKey(stake.Key)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var total = refunds.Sum(stake => stake.Value);
                        if (balances[escrow] != total)
                        {
                            throw new BlackjackEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {total} staked");
                        }

                        foreach (var (player, amount) in refunds)
                        {
                            await using var write = sql("UPDATE game.blackjack_round_player SET returned = returned + $3 WHERE round_id = $1 AND player_id = $2");
                            write.Parameters.Add(Bigint(roundId));
                            write.Parameters.Add(Bigint(player));
                            write.Parameters.Add(Bigint(amount));
                            await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        var postings = refunds.Select(stake => new Posting(mains[stake.Key], stake.Value)).ToList();
                        postings.Add(new Posting(escrow, -total));
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    private async Task WriteVoidAsync(Sql sql, BlackjackLease lease, long roundId, short room, CancellationToken cancellationToken)
    {
        await LockRoomAsync(sql, room, cancellationToken).ConfigureAwait(false);
        await using (var move = sql(
            $"""
            UPDATE game.blackjack_round AS r
               SET status = {(short)BlackjackRoundStatus.Voided}, voided_at = clock_timestamp(), ends_at = clock_timestamp()
             WHERE r.id = $3 AND r.status = {(short)BlackjackRoundStatus.Voiding} AND {HeldBy()}
            """))
        {
            AddLeaseNoGame(move, lease);
            move.Parameters.Add(Bigint(roundId));
            if (await move.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new TransitionRefusedException();
            }
        }

        await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Voided) { Words = VoidWords }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What still stands in a round, by player: before the deal its bets on the table; after it, the hands and the insurance of whoever has not left.</summary>
    private static async Task<Dictionary<long, long>> ReadOpenStakesAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        var open = new Dictionary<long, long>();
        await using var command = sql(
            """
            SELECT p.player_id,
                   CASE WHEN p.exit <> 0 THEN 0
                        WHEN EXISTS (SELECT 1 FROM game.blackjack_hand AS h WHERE h.round_id = p.round_id)
                             THEN (SELECT coalesce(sum(h.bet), 0) FROM game.blackjack_hand AS h WHERE h.round_id = p.round_id AND h.player_id = p.player_id) + p.insurance
                        ELSE p.bet + p.pair_staked END::bigint
              FROM game.blackjack_round_player AS p
             WHERE p.round_id = $1
            """);
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            open[reader.GetInt64(0)] = reader.GetInt64(1);
        }

        return open;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading a round
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<(Head Head, Round Round)> LoadAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        Head head;
        ImmutableArray<Card> dealer;
        short? turnSeat;
        short? turnHand;
        await using (var read = sql(
            """
            SELECT r.id, r.room, r.status, r.phase_ends_at <= clock_timestamp(), r.deal_told, r.dealer_cards, r.turn_seat, r.turn_hand, r.last_move::text
              FROM game.blackjack_round AS r WHERE r.id = $1 AND r.game_id = $2
            """))
        {
            read.Parameters.Add(Bigint(roundId));
            read.Parameters.Add(Smallint(GameId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new RefusedException(BlackjackRefusal.WrongPhase);
            }

            head = new Head(
                reader.GetInt64(0),
                reader.GetInt16(1),
                (BlackjackRoundStatus)reader.GetInt16(2),
                reader.GetBoolean(3),
                reader.GetBoolean(4),
                reader.IsDBNull(8) ? null : System.Text.Json.JsonSerializer.Deserialize<BlackjackToldEntry>(reader.GetString(8), Json));
            dealer = [.. reader.GetFieldValue<short[]>(5).Select(card => new Card(card))];
            turnSeat = reader.IsDBNull(6) ? null : reader.GetInt16(6);
            turnHand = reader.IsDBNull(7) ? null : reader.GetInt16(7);
        }

        var hands = new Dictionary<long, List<PlayedHand>>();
        await using (var read = sql("SELECT player_id, cards, bet, doubled, done FROM game.blackjack_hand WHERE round_id = $1 ORDER BY player_id, hand_no"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var player = reader.GetInt64(0);
                if (!hands.TryGetValue(player, out var list))
                {
                    hands[player] = list = [];
                }

                list.Add(new PlayedHand([.. reader.GetFieldValue<short[]>(1).Select(card => new Card(card))], reader.GetInt64(2), reader.GetBoolean(3), reader.GetBoolean(4)));
            }
        }

        var seats = ImmutableArray.CreateBuilder<SeatState>();
        await using (var read = sql("SELECT seat, player_id, insurance, exit FROM game.blackjack_round_player WHERE round_id = $1 ORDER BY seat"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var player = reader.GetInt64(1);
                seats.Add(new SeatState(reader.GetInt16(0), player, reader.GetInt64(2), (SeatExit)reader.GetInt16(3), hands.TryGetValue(player, out var theirs) ? [.. theirs] : []));
            }
        }

        var phase = head.Status switch
        {
            BlackjackRoundStatus.Checking => RoundPhase.Checking,
            BlackjackRoundStatus.Playing => RoundPhase.Playing,
            BlackjackRoundStatus.DealerTurn when !Hand.IsBlackjack(dealer) => RoundPhase.DealerTurn,
            _ => RoundPhase.Finished,
        };
        var turn = turnSeat is { } seatIndex && turnHand is { } handIndex ? new TurnAt(seatIndex, handIndex) : null;
        return (head, new Round(phase, dealer, seats.ToImmutable(), turn));
    }

    private static async Task<List<SeatBet>> ReadSeatBetsAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        var bets = new List<SeatBet>();
        await using var command = sql("SELECT seat, player_id, bet FROM game.blackjack_round_player WHERE round_id = $1 ORDER BY seat");
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new SeatBet(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2)));
        }

        return bets;
    }

    private static async Task<List<PairBet>> ReadPairBetsAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        var bets = new List<PairBet>();
        await using var command = sql("SELECT bettor_id, target_id, amount FROM game.blackjack_pair_bet WHERE round_id = $1 ORDER BY bettor_id, target_id");
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PairBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
        }

        return bets;
    }

    private static async Task<List<PairResult>> ReadPairResultsAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        var results = new List<PairResult>();
        await using var command = sql("SELECT bettor_id, target_id, amount, coalesce(won, false), coalesce(returned, 0) FROM game.blackjack_pair_bet WHERE round_id = $1 ORDER BY bettor_id, target_id");
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PairResult(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetBoolean(3), reader.GetInt64(4)));
        }

        return results;
    }

    private async Task<short?> SeatOfAsync(Sql sql, short room, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT seat FROM game.blackjack_seat WHERE game_id = $1 AND room = $2 AND player_id = $3 AND left_at IS NULL");
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short seat ? seat : null;
    }

    private static async Task<(long Bet, long Pair)> ReadBetsOfAsync(Sql sql, long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT bet, pair_staked FROM game.blackjack_round_player WHERE round_id = $1 AND player_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.GetInt64(0), reader.GetInt64(1)) : (0, 0);
    }

    private static async Task<long> ReadBettingEscrowAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT coalesce(sum(bet + pair_staked), 0)::bigint FROM game.blackjack_round_player WHERE round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long total ? total : throw new InvalidOperationException($"Blackjack round {roundId}: no stakes read.");
    }

    private static async Task<long> ReadPairAsync(Sql sql, long roundId, long bettorId, long targetId, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT amount FROM game.blackjack_pair_bet WHERE round_id = $1 AND bettor_id = $2 AND target_id = $3");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(bettorId));
        command.Parameters.Add(Bigint(targetId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long amount ? amount : 0;
    }

    private static async Task<long> ReadPairTotalAsync(Sql sql, long roundId, long targetId, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT coalesce(sum(amount), 0)::bigint FROM game.blackjack_pair_bet WHERE round_id = $1 AND target_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(targetId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long total ? total : throw new InvalidOperationException($"Blackjack round {roundId}: no pair total read.");
    }

    private static async Task WritePairAsync(Sql sql, BlackjackBetOrder order, CancellationToken cancellationToken)
    {
        await using (var pair = sql(
            """
            INSERT INTO game.blackjack_pair_bet (round_id, bettor_id, target_id, amount) VALUES ($1, $2, $3, $4)
            ON CONFLICT (round_id, bettor_id, target_id) DO UPDATE SET amount = blackjack_pair_bet.amount + $4
            """))
        {
            pair.Parameters.Add(Bigint(order.RoundId));
            pair.Parameters.Add(Bigint(order.PlayerId));
            pair.Parameters.Add(Bigint(order.TargetId!.Value));
            pair.Parameters.Add(Bigint(order.Amount));
            await pair.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var player = sql("UPDATE game.blackjack_round_player SET pair_staked = pair_staked + $3, stake = stake + $3 WHERE round_id = $1 AND player_id = $2");
        player.Parameters.Add(Bigint(order.RoundId));
        player.Parameters.Add(Bigint(order.PlayerId));
        player.Parameters.Add(Bigint(order.Amount));
        if (await player.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Blackjack round {order.RoundId}: a pair bet from player {order.PlayerId}, who has no row.");
        }
    }

    private async Task<AccountId> MainOfAsync(long playerId, CancellationToken cancellationToken) =>
        (await MainsOfAsync([playerId], cancellationToken).ConfigureAwait(false))[playerId];

    private async Task<IReadOnlyDictionary<long, AccountId>> MainsOfAsync(IEnumerable<long> players, CancellationToken cancellationToken)
    {
        var wanted = players.Distinct().ToArray();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, wanted, cancellationToken).ConfigureAwait(false);
        return mains.Count == wanted.Length
            ? mains
            : throw new InvalidOperationException($"Blackjack: players without a main account: {string.Join(", ", wanted.Where(player => !mains.ContainsKey(player)))}.");
    }

    private static BlackjackRoundStatus StatusOf(Round round) => round.Phase switch
    {
        RoundPhase.Checking => BlackjackRoundStatus.Checking,
        RoundPhase.Playing => BlackjackRoundStatus.Playing,
        _ => BlackjackRoundStatus.DealerTurn,
    };

    private static int IndexOf(Round round, long playerId)
    {
        for (var index = 0; index < round.Seats.Length; index++)
        {
            if (round.Seats[index].PlayerId == playerId)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Player {playerId} has no seat in the round.");
    }

    private static BlackjackToldEntry EntryOf(SeatState seat) => new(seat.PlayerId)
    {
        Hand = ToldHand(seat.Hands[0]),
        SecondHand = seat.IsSplit ? ToldHand(seat.Hands[1]) : null,
    };

    private static BlackjackToldHand ToldHand(PlayedHand hand) => new([.. hand.Cards.Select(card => card.Code)], hand.Bet, hand.Done);

    private static BlackjackRefusal Of(BetRefusal refusal) => refusal switch
    {
        BetRefusal.NotAMultiple => BlackjackRefusal.NotAMultiple,
        BetRefusal.OverLimit => BlackjackRefusal.OverLimit,
        BetRefusal.NoMainBet => BlackjackRefusal.NoMainBet,
        _ => BlackjackRefusal.TargetHasNoBet,
    };

    private static NpgsqlParameter Cards(IEnumerable<Card> cards) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = cards.Select(card => (short)card.Code).ToArray() };

    /// <summary>The lease holds, read by this store's game in the statement; parameters $1 holder and $2 epoch.</summary>
    private string HeldBy() =>
        $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {GameId} AND held.holder_id = $1 AND held.epoch = $2 AND held.expires_at > clock_timestamp())
        """;

    private static void AddLeaseNoGame(NpgsqlCommand command, BlackjackLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
    }

    /// <summary>
    /// The room whose rounds run with nobody at it (docs/THIET-KE-BLACKJACK.md §7): every other room's only while someone sits there. The
    /// rollout's probe asks every open game with a lease whether it moves (deploy/scripts/game-probe.py), and this says yes for as long
    /// as a driver is there: a round with no bet is a row, no money and no card.
    /// </summary>
    public const short AlwaysPlaying = 0;

    /// <summary>Rounds a seat may sit out in a row (owner 2026-11-01, Q8).</summary>
    public const int IdleRoundsKept = 5;

    /// <summary>What a seat that sat out too long is told (Q12).</summary>
    public const string IdleWords = "Bạn đã rời bàn vì không đặt cược nhiều ván.";

    /// <summary>What a voided round's table is told.</summary>
    public const string VoidWords = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền cược của bạn đã được hoàn lại.";

    /// <summary>A round as a command reads it under the locks.</summary>
    private sealed record Head(long Id, short Room, BlackjackRoundStatus Status, bool PhaseDue, bool DealTold, BlackjackToldEntry? LastMove);

    /// <summary>The locked balances of a transaction of several players.</summary>
    private sealed record DealMoney(IReadOnlyDictionary<long, AccountId> Mains, IReadOnlyDictionary<AccountId, long> Balances, AccountId Escrow);

    /// <summary>The locked balances of one player's move.</summary>
    private readonly record struct MoveMoney(long Main, long Escrow);
}
