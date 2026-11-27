using System.Collections.Immutable;
using System.Globalization;
using Games.Chan;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Chan;

public sealed partial class ChanRoundStore
{
    // ---------------------------------------------------------------------------------------------------------------------
    // The deal: the hold of every seat into the round's escrow, the round's rows — one ledger transaction
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>hr</c>: the owner starts a round — two players or more, every other one ready, no round in play. Each wallet must cover the
    /// table's entry, read under the ledger's lock; the cap C comes from the smallest, each seat holds min(wallet, (n − 1) × C) in the
    /// round's escrow (docs/THIET-KE-CHAN.md §5). The hold, the round, its seats and the cleared ready marks are ONE transaction keyed
    /// <c>chan:hold:{round}</c>. The deck is shuffled by <paramref name="random"/> (cryptographic in production, CLAUDE.md rule 15).
    /// </summary>
    public async Task<(ChanAnswer Answer, long? RoundId)> StartAsync(long tableId, long playerId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        var seen = await ReadTableAsync(tableId, cancellationToken).ConfigureAwait(false);
        if (seen is null || seen.Table.ClosedAt is not null)
        {
            return (ChanAnswer.Refused(ChanRefusal.NoTable), null);
        }

        if (!CanStart(seen.Seats, seen.Round, playerId, seen.Clock.ToUnixTimeMilliseconds()))
        {
            return (ChanAnswer.Refused(ChanRefusal.CannotStart), null);
        }

        var players = seen.Seats.OrderBy(seat => seat.SeatNo).Select(seat => seat.PlayerId).ToImmutableArray();

        // A player the admin banned from the game is dealt nothing (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.5): its ready mark —
        // set, maybe, before the ban — is taken back, and the start refused; the table's rule for a seat not ready sends it away in time.
        if (await UnreadyBannedAsync(tableId, players, cancellationToken).ConfigureAwait(false))
        {
            return (ChanAnswer.Refused(ChanRefusal.CannotStart), null);
        }

        long roundId;
        await using (var draw = dataSource.CreateCommand("SELECT nextval('game.chan_round_id_seq')", QuickStatement))
        {
            roundId = (long)(await draw.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Length)
        {
            throw new InvalidOperationException($"Chan table {tableId}: a seated player has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var deck = Shuffle.Deck(random);
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"chan:hold:{round}"),
                    TransactionKind.TableHold,
                    new LedgerReference(LedgerReferenceKind.ChanRound, roundId),
                    $"chan hold round {round} table {tableId} players {string.Join(',', players)}",
                    [.. mains.Values, escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                        if (table is null || table.ClosedAt is not null)
                        {
                            throw new RefusedException(ChanRefusal.NoTable);
                        }

                        await CheckOpenAsync(sql, token).ConfigureAwait(false);
                        var seats = await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                        var live = await LiveRoundAsync(sql, tableId, token).ConfigureAwait(false);
                        if (live is not null || !CanStart(seats, null, playerId, 0) || !seats.OrderBy(seat => seat.SeatNo).Select(seat => seat.PlayerId).SequenceEqual(players))
                        {
                            throw new RefusedException(ChanRefusal.CannotStart);
                        }

                        // The ban again, under the table's lock and in the transaction that would take the holds: one set since the read above.
                        if (await AnyBannedAsync(sql, players, token).ConfigureAwait(false))
                        {
                            throw new RefusedException(ChanRefusal.CannotStart);
                        }

                        var wallets = players.Select(player => balances[mains[player]]).ToArray();
                        if (wallets.Any(wallet => wallet < table.Entry))
                        {
                            throw new RefusedException(ChanRefusal.NotEnoughMoney);
                        }

                        var cap = Settlement.Cap(wallets, table.Stake, table.EntryLeast, table.EntryMost);
                        var holds = wallets.Select(wallet => Settlement.Hold(wallet, players.Length, cap)).ToImmutableArray();
                        var (lastWinner, lastRight) = await ReadMemoryAsync(sql, tableId, token).ConfigureAwait(false);
                        var streaks = players.Select(player => lastRight && player == lastWinner).ToImmutableArray();
                        var owner = seats.OrderBy(seat => seat.JoinedAt).ThenBy(seat => seat.SeatId).First().PlayerId;
                        var drawer = players.IndexOf(lastWinner is { } winner && players.Contains(winner) ? winner : owner);

                        var startedMs = await ReadClockMsAsync(sql, token).ConfigureAwait(false);
                        var setup = new RoundSetup(players.Length, deck, drawer, streaks, table.Rule);
                        var started = Round.Start(setup, startedMs).Round;
                        await using (var insert = sql(
                            """
                            INSERT INTO game.chan_round (id, game_id, table_id, gn, rule, den_lang, stake, most_points, rake_bp, cap, player_ids,
                                                         holds, drawer, streaks, deck, started_at, started_ms, deadline)
                            VALUES ($1, $2, $3, nextval('game.chan_round_gn'), $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14,
                                    to_timestamp($15 / 1000.0), $15, to_timestamp($16 / 1000.0))
                            """))
                        {
                            insert.Parameters.Add(Bigint(roundId));
                            insert.Parameters.Add(Smallint(GameId));
                            insert.Parameters.Add(Bigint(tableId));
                            insert.Parameters.Add(Smallint((short)table.Rule));
                            insert.Parameters.Add(Smallint(table.DenLang));
                            insert.Parameters.Add(Bigint(table.Stake));
                            insert.Parameters.Add(Smallint(table.MostPoints));
                            insert.Parameters.Add(Smallint(RakeBasisPoints));
                            insert.Parameters.Add(Bigint(cap));
                            insert.Parameters.Add(Bigints(players));
                            insert.Parameters.Add(Bigints(holds));
                            insert.Parameters.Add(Smallint((short)drawer));
                            insert.Parameters.Add(Booleans(streaks));
                            insert.Parameters.Add(Smallints(deck.Select(card => (short)card.Id)));
                            insert.Parameters.Add(Bigint(startedMs));
                            insert.Parameters.Add(Bigint(started.NextDeadline!.Value));
                            await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        foreach (var (seat, place) in seats.OrderBy(seat => seat.SeatNo).Select((seat, place) => (seat, place)))
                        {
                            await using var insert = sql("INSERT INTO game.chan_round_seat (round_id, place, seat_no, player_id, hold) VALUES ($1, $2, $3, $4, $5)");
                            insert.Parameters.Add(Bigint(roundId));
                            insert.Parameters.Add(Smallint((short)place));
                            insert.Parameters.Add(Smallint(seat.SeatNo));
                            insert.Parameters.Add(Bigint(seat.PlayerId));
                            insert.Parameters.Add(Bigint(holds[place]));
                            await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await using (var clear = sql("UPDATE game.chan_seat SET ready = false, ready_at = NULL, watched_rounds = 0 WHERE table_id = $1 AND left_at IS NULL"))
                        {
                            clear.Parameters.Add(Bigint(tableId));
                            await clear.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                        var held = holds.Sum();
                        return players.Select((player, place) => new Posting(mains[player], -holds[place])).Where(posting => posting.Amount != 0)
                            .Append(new Posting(escrow, held));
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return (ChanAnswer.At(tableId), roundId);
        }
        catch (RefusedException refused)
        {
            return (ChanAnswer.Refused(refused.Refusal), null);
        }
    }

    /// <summary>
    /// The ready marks of the banned among <paramref name="players"/> at the table taken back: whether there were any. Done as every
    /// change of the table is — the table locked, then its seats, then its seq bumped: the clients see the seat not ready.
    /// </summary>
    private Task<bool> UnreadyBannedAsync(long tableId, ImmutableArray<long> players, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                if (await LockTableAsync(sql, tableId, token).ConfigureAwait(false) is null)
                {
                    return false;
                }

                bool any;
                await using (var unready = sql(
                    $"""
                    UPDATE game.chan_seat AS s SET ready = false, ready_at = NULL
                     WHERE s.table_id = $1 AND s.left_at IS NULL AND s.player_id = ANY ($2)
                       AND NOT {Identity.PlayerRestrictionSql.MayPlay("s.player_id", "$3")}
                    """))
                {
                    unready.Parameters.Add(Bigint(tableId));
                    unready.Parameters.Add(Bigints(players));
                    unready.Parameters.Add(Smallint(GameId));
                    any = await unready.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
                }

                if (any)
                {
                    await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                }

                return any;
            },
            cancellationToken);

    /// <summary>Whether any of <paramref name="players"/> is banned from the game, read in the caller's transaction.</summary>
    private async Task<bool> AnyBannedAsync(Sql sql, ImmutableArray<long> players, CancellationToken token)
    {
        await using var read = sql(
            $"SELECT EXISTS (SELECT 1 FROM unnest($1::bigint[]) AS v(player_id) WHERE NOT {Identity.PlayerRestrictionSql.MayPlay("v.player_id", "$2")})");
        read.Parameters.Add(new NpgsqlParameter { Value = players.ToArray(), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Bigint });
        read.Parameters.Add(Smallint(GameId));
        return await read.ExecuteScalarAsync(token).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// The owner may start: seated, two or more seats, every other seat ready, no round in play (one ended counts until settled), and the
    /// last round's results shown (<see cref="ChanRoundRead.ResultsOverAt"/>) — the client goes from its result phases to waiting only.
    /// </summary>
    public static bool CanStart(IReadOnlyList<ChanSeatRow> seats, ChanRoundRead? round, long playerId, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var owner = seats.OrderBy(seat => seat.JoinedAt).ThenBy(seat => seat.SeatId).FirstOrDefault();
        return owner?.PlayerId == playerId
               && seats.Count >= Round.MinSeats
               && seats.All(seat => seat.PlayerId == playerId || seat.Ready)
               && (round is null || round.ResultsOverAt(nowMs));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Moves and the clock
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A seat's move in the table's round in play: the round locked and replayed, the clocks already run out played by the machine
    /// first (recorded as the clock's move), then the move; a command id already applied is found and nothing is done again.
    /// </summary>
    public Task<ChanMoveResult> MoveAsync(long tableId, long playerId, string? commandId, Move move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (commandId is not null && !CommandIdShape().IsMatch(commandId))
        {
            // A command id V320 would refuse (ck_chan_move_command): a refusal the client is told, not a failure it sends again.
            return Task.FromResult(new ChanMoveResult(ChanMoveOutcome.Refused, Refusal.NotYourTurn, null, false));
        }

        return PlainAsync(
            async (sql, token) =>
            {
                if (await LiveRoundAsync(sql, tableId, token, lockIt: true).ConfigureAwait(false) is not { } roundId)
                {
                    return new ChanMoveResult(ChanMoveOutcome.NotPlaying, null, null, false);
                }

                if (commandId is not null)
                {
                    await using var seen = sql("SELECT 1 FROM game.chan_move WHERE round_id = $1 AND player_id = $2 AND command_id = $3");
                    seen.Parameters.Add(Bigint(roundId));
                    seen.Parameters.Add(Bigint(playerId));
                    seen.Parameters.Add(Text(commandId));
                    if (await seen.ExecuteScalarAsync(token).ConfigureAwait(false) is not null)
                    {
                        return new ChanMoveResult(ChanMoveOutcome.AlreadyApplied, null, roundId, false);
                    }
                }

                var read = (await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false))!;
                var place = read.PlaceOf(playerId);
                if (place < 0 || read.EndedAt is not null)
                {
                    return new ChanMoveResult(ChanMoveOutcome.NotPlaying, null, roundId, read.EndedAt is not null);
                }

                var now = Math.Max(await ReadClockMsAsync(sql, token).ConfigureAwait(false), LastAt(read));
                var round = read.Round;
                var moves = read.Moves.Count;
                if (round.NextDeadline <= now)
                {
                    var ticked = await StepAsync(sql, read, round, current => Round.Elapse(current, now), token).ConfigureAwait(false);
                    if (!ticked.Events.IsEmpty)
                    {
                        await AppendAsync(sql, roundId, ++moves, ChanMoveRow.ByClock, null, null, null, null, now, token).ConfigureAwait(false);
                        round = ticked.Round;
                    }
                }

                var step = await StepAsync(sql, read, round, current => Round.Apply(current, place, move, now), token).ConfigureAwait(false);
                if (step.Accepted)
                {
                    await AppendAsync(sql, roundId, ++moves, ChanMoveRow.ByPlayer, (short)place, playerId, commandId, MoveText.Format(move), now, token).ConfigureAwait(false);
                    round = step.Round;
                }

                if (moves != read.Moves.Count)
                {
                    await MovedAsync(sql, read, moves, round, token).ConfigureAwait(false);
                }

                var ended = round.Stage == Stage.Ended;
                return step.Accepted
                    ? new ChanMoveResult(ChanMoveOutcome.Applied, null, roundId, ended)
                    : new ChanMoveResult(ChanMoveOutcome.Refused, step.Refused, roundId, ended);
            },
            cancellationToken);
    }

    /// <summary>The driver's turn on a round: every clock run out by now played by the machine (one clock move). True when it moved.</summary>
    public Task<(bool Moved, bool Ended)> TickAsync(long roundId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using (var lockIt = sql("SELECT 1 FROM game.chan_round WHERE id = $1 AND status = 1 AND ended_at IS NULL FOR UPDATE"))
                {
                    lockIt.Parameters.Add(Bigint(roundId));
                    if (await lockIt.ExecuteScalarAsync(token).ConfigureAwait(false) is null)
                    {
                        return (false, false);
                    }
                }

                var read = (await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false))!;
                var now = Math.Max(await ReadClockMsAsync(sql, token).ConfigureAwait(false), LastAt(read));
                if (read.Round.NextDeadline is not { } due || due > now)
                {
                    return (false, false);
                }

                var ticked = await StepAsync(sql, read, read.Round, current => Round.Elapse(current, now), token).ConfigureAwait(false);
                if (ticked.Events.IsEmpty)
                {
                    return (false, false);
                }

                await AppendAsync(sql, roundId, read.Moves.Count + 1, ChanMoveRow.ByClock, null, null, null, null, now, token).ConfigureAwait(false);
                await MovedAsync(sql, read, read.Moves.Count + 1, ticked.Round, token).ConfigureAwait(false);
                return (true, ticked.Round.Stage == Stage.Ended);
            },
            cancellationToken);

    /// <summary>The rounds the driver must look at: in play with a clock run out, or ended and not yet settled.</summary>
    public async Task<IReadOnlyList<long>> ReadDueAsync(CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            """
            SELECT id FROM game.chan_round
             WHERE game_id = $1 AND status = 1 AND (ended_at IS NOT NULL OR deadline <= clock_timestamp())
             ORDER BY id
            """,
            QuickStatement);
        read.Parameters.Add(Smallint(GameId));
        var ids = new List<long>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private static long LastAt(ChanRoundRead read) => read.Moves.Count == 0 ? read.StartedMs : read.Moves[^1].AtMs;

    private static async Task AppendAsync(
        Sql sql, long roundId, int seq, short kind, short? place, long? playerId, string? commandId, string? move, long atMs, CancellationToken cancellationToken)
    {
        await using var insert = sql(
            "INSERT INTO game.chan_move (round_id, seq, kind, place, player_id, command_id, move, at_ms) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)");
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Integer(seq));
        insert.Parameters.Add(Smallint(kind));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = place is { } at ? at : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId is { } id ? id : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = commandId is null ? DBNull.Value : commandId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = move is null ? DBNull.Value : move });
        insert.Parameters.Add(Bigint(atMs));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The round's row follows its moves: their count (conditionally, from what was read), its next deadline, its end.</summary>
    private static async Task MovedAsync(Sql sql, ChanRoundRead read, int moves, Round round, CancellationToken cancellationToken)
    {
        var ended = round.Stage == Stage.Ended;
        await using (var update = sql(
            """
            UPDATE game.chan_round
               SET moves = $3,
                   deadline = CASE WHEN $4::bigint IS NULL THEN NULL ELSE to_timestamp($4 / 1000.0) END,
                   ended_at = CASE WHEN $5 THEN clock_timestamp() ELSE NULL END,
                   winner = $6
             WHERE id = $1 AND moves = $2 AND status = 1 AND ended_at IS NULL
            """))
        {
            update.Parameters.Add(Bigint(read.Id));
            update.Parameters.Add(Integer(read.Moves.Count));
            update.Parameters.Add(Integer(moves));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = ended || round.NextDeadline is not { } next ? DBNull.Value : next });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = ended });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = ended && round.Winner is { } winner ? (short)winner : DBNull.Value });
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Chan round {read.Id} moved under its lock: {read.Moves.Count} moves read.");
            }
        }

        await BumpAsync(sql, read.TableId, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement and the void: one ledger transaction each
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// An ended round's money (<see cref="Settlement"/>): the escrow pays each seat its hold and its net, the rake to the house — ONE
    /// transaction keyed <c>chan:settle:{round}</c>, with the round moved 1 → 2, its seats' results, and the table's memory (who won,
    /// whether the call was right). An escrow that does not hold the holds stops it (<see cref="ChanEscrowMismatchException"/>).
    /// False when the round is not ended or is settled already.
    /// </summary>
    public async Task<bool> SettleAsync(long roundId, CancellationToken cancellationToken)
    {
        var read = await PlainAsync((sql, token) => ReadRoundAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        if (read is not { Status: ChanRoundRead.Playing, EndedAt: not null } || read.Round.Stage != Stage.Ended)
        {
            return false;
        }

        var result = Settlement.Settle(read.Round, read.Terms, read.Cap, read.Holds);
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, read.PlayerIds, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        var applied = await ledger.PostWithinLockedAsync(
                IdempotencyKey.From($"chan:settle:{id}"),
                TransactionKind.Settle,
                new LedgerReference(LedgerReferenceKind.ChanRound, roundId),
                $"chan settle round {id} nets {string.Join(',', result.Net)} rakes {string.Join(',', result.Rake)}",
                [.. mains.Values, escrow, house],
                async (context, balances, token) =>
                {
                    Sql sql = context.CreateCommand;
                    await using (var settle = sql(
                        """
                        UPDATE game.chan_round SET status = 2, nets = $2, rakes = $3, settled_at = clock_timestamp()
                         WHERE id = $1 AND status = 1 AND ended_at IS NOT NULL
                        """))
                    {
                        settle.Parameters.Add(Bigint(roundId));
                        settle.Parameters.Add(Bigints(result.Net));
                        settle.Parameters.Add(Bigints(result.Rake));
                        if (await settle.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                        {
                            throw new InvalidOperationException($"Chan round {roundId} is not an ended round in play: it cannot be settled.");
                        }
                    }

                    var held = read.Holds.Sum();
                    if (balances[escrow] != held)
                    {
                        throw new ChanEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {held} held");
                    }

                    for (var place = 0; place < read.PlayerIds.Length; place++)
                    {
                        await using var seat = sql("UPDATE game.chan_round_seat SET net = $3, rake = $4 WHERE round_id = $1 AND place = $2");
                        seat.Parameters.Add(Bigint(roundId));
                        seat.Parameters.Add(Smallint((short)place));
                        seat.Parameters.Add(Bigint(result.Net[place]));
                        seat.Parameters.Add(Bigint(result.Rake[place]));
                        await seat.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    var round = read.Round;
                    long? winner = round.Winner is { } at ? read.PlayerIds[at] : null;
                    var right = round.Verdict is { Outcome: CallOutcome.Right };
                    await using (var memory = sql(
                        """
                        INSERT INTO game.chan_memory (table_id, last_winner_id, last_right, updated_at) VALUES ($1, $2, $3, clock_timestamp())
                        ON CONFLICT (table_id) DO UPDATE SET last_winner_id = EXCLUDED.last_winner_id, last_right = EXCLUDED.last_right,
                                                             updated_at = EXCLUDED.updated_at
                        """))
                    {
                        memory.Parameters.Add(Bigint(read.TableId));
                        memory.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = winner is { } player ? player : DBNull.Value });
                        memory.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = right });
                        await memory.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    // Seats that only watched this round count one more.
                    await using (var watched = sql(
                        "UPDATE game.chan_seat SET watched_rounds = watched_rounds + 1 WHERE table_id = $1 AND left_at IS NULL AND NOT (player_id = ANY ($2))"))
                    {
                        watched.Parameters.Add(Bigint(read.TableId));
                        watched.Parameters.Add(Bigints(read.PlayerIds));
                        await watched.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await BumpAsync(sql, read.TableId, token).ConfigureAwait(false);
                    var postings = new List<Posting> { new(escrow, -held) };
                    postings.AddRange(read.PlayerIds
                        .Select((player, place) => new Posting(mains[player], read.Holds[place] + result.Net[place]))
                        .Where(posting => posting.Amount != 0));
                    if (result.TotalRake > 0)
                    {
                        postings.Add(new Posting(house, result.TotalRake));
                    }

                    return postings;
                },
                cancellationToken)
            .ConfigureAwait(false);
        return applied.Status == PostingStatus.Applied;
    }

    /// <summary>
    /// A round in play given back: each seat's hold from the escrow to its wallet, the round moved 1 → 3 — one transaction keyed
    /// <c>chan:void:{round}</c>. Reads the round's row only, never replays its moves: a round its moves no longer replay (the rules changed
    /// under it, a record broken) can still be given back (the operator's <c>chan-void</c>, docs/THIET-KE-CHAN.md §5).
    /// </summary>
    public async Task<bool> VoidAsync(long roundId, CancellationToken cancellationToken)
    {
        var read = await PlainAsync((sql, token) => ReadHeldAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        if (read is not { Status: ChanRoundRead.Playing })
        {
            return false;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, read.PlayerIds, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        var applied = await ledger.PostWithinLockedAsync(
                IdempotencyKey.From($"chan:void:{id}"),
                TransactionKind.VoidRefund,
                new LedgerReference(LedgerReferenceKind.ChanRound, roundId),
                $"chan void round {id} holds {string.Join(',', read.Holds)}",
                [.. mains.Values, escrow],
                async (context, balances, token) =>
                {
                    Sql sql = context.CreateCommand;
                    await using (var voiding = sql("UPDATE game.chan_round SET status = 3, voided_at = clock_timestamp() WHERE id = $1 AND status = 1"))
                    {
                        voiding.Parameters.Add(Bigint(roundId));
                        if (await voiding.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                        {
                            throw new InvalidOperationException($"Chan round {roundId} is not in play: it cannot be voided.");
                        }
                    }

                    var held = read.Holds.Sum();
                    if (balances[escrow] != held)
                    {
                        throw new ChanEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {held} held");
                    }

                    await BumpAsync(sql, read.TableId, token).ConfigureAwait(false);
                    return read.PlayerIds.Select((player, place) => new Posting(mains[player], read.Holds[place]))
                        .Where(posting => posting.Amount != 0)
                        .Append(new Posting(escrow, -held));
                },
                cancellationToken)
            .ConfigureAwait(false);
        return applied.Status == PostingStatus.Applied;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading a round back
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What a void needs of a round, from its row alone: its table, status, players and holds.</summary>
    private sealed record HeldRound(long TableId, short Status, ImmutableArray<long> PlayerIds, ImmutableArray<long> Holds);

    private static async Task<HeldRound?> ReadHeldAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT table_id, status, player_ids, holds FROM game.chan_round WHERE id = $1");
        read.Parameters.Add(Bigint(roundId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new HeldRound(reader.GetInt64(0), reader.GetInt16(1), [.. reader.GetFieldValue<long[]>(2)], [.. reader.GetFieldValue<long[]>(3)])
            : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial System.Text.RegularExpressions.Regex CommandIdShape();

    private static async Task<long?> LiveRoundAsync(Sql sql, long tableId, CancellationToken cancellationToken, bool lockIt = false)
    {
        await using var read = sql($"SELECT id FROM game.chan_round WHERE table_id = $1 AND status = 1{(lockIt ? " FOR UPDATE" : string.Empty)}");
        read.Parameters.Add(Bigint(tableId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private static async Task<(long? Winner, bool Right)> ReadMemoryAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT last_winner_id, last_right FROM game.chan_memory WHERE table_id = $1");
        read.Parameters.Add(Bigint(tableId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (reader.IsDBNull(0) ? null : reader.GetInt64(0), reader.GetBoolean(1))
            : (null, false);
    }

    /// <summary>The settled rounds a player was dealt in, newest first: one page of them, and how many there are (the history popup's).</summary>
    public Task<(int Total, IReadOnlyList<ChanRoundRead> Rounds)> ReadPlayerHistoryAsync(long playerId, int offset, int limit, CancellationToken cancellationToken) =>
        PlainAsync<(int, IReadOnlyList<ChanRoundRead>)>(
            async (sql, token) =>
            {
                int total;
                await using (var count = sql(
                    """
                    SELECT count(*)::int FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id
                     WHERE s.player_id = $1 AND r.game_id = $2 AND r.status = 2
                    """))
                {
                    count.Parameters.Add(Bigint(playerId));
                    count.Parameters.Add(Smallint(GameId));
                    total = (int)(await count.ExecuteScalarAsync(token).ConfigureAwait(false))!;
                }

                var ids = new List<long>();
                await using (var read = sql(
                    """
                    SELECT r.id FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id
                     WHERE s.player_id = $1 AND r.game_id = $2 AND r.status = 2
                     ORDER BY r.id DESC OFFSET $3 LIMIT $4
                    """))
                {
                    read.Parameters.Add(Bigint(playerId));
                    read.Parameters.Add(Smallint(GameId));
                    read.Parameters.Add(Integer(offset));
                    read.Parameters.Add(Integer(limit));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        ids.Add(reader.GetInt64(0));
                    }
                }

                var rounds = new List<ChanRoundRead>();
                foreach (var id in ids)
                {
                    rounds.Add((await ReadRoundAsync(sql, id, token).ConfigureAwait(false))!);
                }

                return (total, rounds);
            },
            cancellationToken);

    /// <summary>A round with its moves, replayed: what <see cref="Round"/> was given, given again, in order.</summary>
    private static async Task<ChanRoundRead?> ReadRoundAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        long tableId, gn, cap, stake, startedMs;
        short status, rule, denLang, mostPoints, rakeBp, drawer;
        long[] players, holds;
        bool[] streaks;
        short[] deck, seatNos;
        DateTimeOffset startedAt;
        DateTimeOffset? endedAt;
        long[]? nets, rakes;
        ChanSteer? steer;
        await using (var read = sql(
            """
            SELECT r.table_id, r.gn, r.status, r.rule, r.den_lang, r.stake, r.most_points, r.rake_bp, r.cap, r.player_ids, r.holds, r.drawer,
                   r.streaks, r.deck, r.started_at, r.started_ms, r.ended_at, r.nets, r.rakes,
                   ARRAY(SELECT s.seat_no FROM game.chan_round_seat AS s WHERE s.round_id = r.id ORDER BY s.place),
                   st.lever, st.order_id, st.target_player, st.deck, st.fed, st.starved
              FROM game.chan_round AS r
              LEFT JOIN game.chan_steer AS st ON st.round_id = r.id
             WHERE r.id = $1
            """))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            tableId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            status = reader.GetInt16(2);
            rule = reader.GetInt16(3);
            denLang = reader.GetInt16(4);
            stake = reader.GetInt64(5);
            mostPoints = reader.GetInt16(6);
            rakeBp = reader.GetInt16(7);
            cap = reader.GetInt64(8);
            players = reader.GetFieldValue<long[]>(9);
            holds = reader.GetFieldValue<long[]>(10);
            drawer = reader.GetInt16(11);
            streaks = reader.GetFieldValue<bool[]>(12);
            deck = reader.GetFieldValue<short[]>(13);
            startedAt = reader.GetFieldValue<DateTimeOffset>(14);
            startedMs = reader.GetInt64(15);
            endedAt = reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16);
            nets = reader.IsDBNull(17) ? null : reader.GetFieldValue<long[]>(17);
            rakes = reader.IsDBNull(18) ? null : reader.GetFieldValue<long[]>(18);
            seatNos = reader.GetFieldValue<short[]>(19);
            steer = reader.IsDBNull(20) ? null : SteerOf(reader, 20);
        }

        var moves = new List<ChanMoveRow>();
        await using (var read = sql("SELECT seq, kind, place, player_id, command_id, move, at_ms FROM game.chan_move WHERE round_id = $1 ORDER BY seq"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                moves.Add(new ChanMoveRow(
                    reader.GetInt32(0), reader.GetInt16(1), reader.IsDBNull(2) ? null : reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetInt64(6)));
            }
        }

        var setup = SetupOf(players.Length, deck, drawer, streaks, (WinRule)rule, steer);
        var (opening, changes) = Replay(roundId, setup, startedMs, moves);
        var terms = new TableTerms(stake, mostPoints, denLang == 1, (WinRule)rule, rakeBp);
        return new ChanRoundRead(
            roundId, tableId, gn, status, terms, cap, [.. players], [.. seatNos], [.. holds], startedAt, startedMs, endedAt,
            nets is null ? [] : [.. nets], rakes is null ? [] : [.. rakes], moves, changes.Count == 0 ? opening : changes[^1].Round)
        {
            Opening = opening,
            Changes = changes,
            Steer = steer,
        };
    }

    /// <summary>
    /// A round's setup as it replays: the deck drawn at its start, or — a lever having played at its flip — the deck dealt and the stock
    /// policy chosen there (<c>game.chan_steer</c>). Nobody saw a card before the flip, so starting from them replays what everyone saw.
    /// </summary>
    public static RoundSetup SetupOf(int seats, short[] deck, short drawer, bool[] streaks, WinRule rule, ChanSteer? steer)
    {
        ArgumentNullException.ThrowIfNull(deck);
        ArgumentNullException.ThrowIfNull(streaks);
        return new RoundSetup(seats, steer?.Deck ?? [.. deck.Select(id => new Card(id))], drawer, [.. streaks], rule)
        {
            Policy = steer?.Policy ?? StockPolicy.None,
        };
    }

    /// <summary>A <c>game.chan_steer</c> row read from six columns starting at <paramref name="first"/>: lever, order, target, deck, fed, starved.</summary>
    public static ChanSteer SteerOf(NpgsqlDataReader reader, int first)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new ChanSteer(
            (ChanLever)reader.GetInt16(first),
            reader.IsDBNull(first + 1) ? null : reader.GetInt64(first + 1),
            reader.IsDBNull(first + 2) ? null : reader.GetInt64(first + 2),
            [.. reader.GetFieldValue<short[]>(first + 3).Select(id => new Card(id))],
            new StockPolicy(
                [.. reader.GetFieldValue<short[]>(first + 4).Select(seat => (int)seat)],
                [.. reader.GetFieldValue<short[]>(first + 5).Select(seat => (int)seat)]));
    }

    /// <summary>
    /// The round its setup and moves make, and what each move did: each recorded move must be accepted again, as when it was recorded.
    /// </summary>
    public static (Round Opening, IReadOnlyList<RoundChange> Changes) Replay(long roundId, RoundSetup setup, long startedMs, IEnumerable<ChanMoveRow> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var opening = Round.Start(setup, startedMs).Round;
        var round = opening;
        var changes = new List<RoundChange>();
        foreach (var move in moves)
        {
            var step = move.Kind == ChanMoveRow.ByPlayer
                ? Round.Apply(round, move.Place!.Value, MoveText.Parse(move.Move!), move.AtMs)
                : Round.Elapse(round, move.AtMs);
            if (!step.Accepted)
            {
                throw new InvalidOperationException($"Chan round {roundId}: recorded move {move.Seq} ({move.Move}) is refused on replay ({step.Refused}).");
            }

            changes.Add(step);
            round = step.Round;
        }

        return (opening, changes);
    }
}
