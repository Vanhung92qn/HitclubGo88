using System.Globalization;
using Games.CoUp;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>What happened when the driver tried to open a round.</summary>
public enum CoUpStart
{
    /// <summary>The round is open: ten stakes of each player in its escrow, the table preparing.</summary>
    Started = 1,

    /// <summary>The table was not where it was seen (or the lease not held): nothing written.</summary>
    NotDue = 2,

    /// <summary>A wallet could not hold ten stakes: nothing taken, that player sent away, the table waits again.</summary>
    ShortOfMoney = 3,
}

public sealed partial class CoUpStore
{
    private const string RoundColumns =
        """
        r.id, r.table_id, r.gn, r.red_player, r.black_player, r.stake, r.bank_ms, r.turn_ms, r.speed_rate, r.status, r.started_at, r.turn_at, r.ply,
        r.red_bank_ms, r.black_bank_ms, r.offer_by, r.offer_at, r.red_offered, r.black_offered, r.offer_answer, r.offer_answer_at, r.ended_at,
        r.winner, r.reason, r.gainer, r.amount, r.rake, r.table_money, r.capture_money, r.check_money, r.red_capture_net, r.protected, r.check_detail
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening a round: ten stakes of each player into its escrow (docs/THIET-KE-CO-UP.md §7)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the table's round once both players confirmed (phase 9) or both play again (phase 6): ONE ledger transaction moves ten
    /// stakes of each wallet into the round's escrow, writes the round with its freshly shuffled arrangement and moves the table to
    /// "preparing". The round's id, number, first mover and arrangement are drawn before the transaction, outside its retries — the
    /// idempotency key names the id; a second try under a new id meets the table's live round (unique) and writes nothing.
    /// </summary>
    public async Task<CoUpStart> StartRoundAsync(CoUpLease lease, long tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (table, seats, id, gn) = await PlainAsync(
                async (sql, token) =>
                {
                    var read = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                    IReadOnlyList<CoUpSeatRow> open = read is null ? Array.Empty<CoUpSeatRow>() : await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                    await using var next = sql("SELECT nextval('game.coup_round_id'), nextval('game.coup_round_gn')");
                    await using var reader = await next.ExecuteReaderAsync(token).ConfigureAwait(false);
                    await reader.ReadAsync(token).ConfigureAwait(false);
                    return (read, open, reader.GetInt64(0), reader.GetInt64(1));
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (table is null || seats.Count != 2 || !ReadyToStart(table, seats))
        {
            return CoUpStart.NotDue;
        }

        var players = seats.Select(s => s.PlayerId).ToArray();
        var red = table.NextRed is { } next && players.Contains(next) ? next : players[random.NextBelow(2)];
        var black = players.Single(p => p != red);
        var mains = await MainsOfAsync(players, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, id, cancellationToken).ConfigureAwait(false);
        var held = checked(10 * table.Stake);
        var round = id.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"coup:start:{round}"),
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.CoUpRound, id),
                    $"coup start round {round} gn {gn} table {tableId} red {red} black {black} stake {table.Stake} holds {held} each",
                    [mains[red], mains[black], escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var locked = await LockTableAsync(sql, tableId, token).ConfigureAwait(false) ?? throw new TransitionRefusedException();
                        var now = await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                        if (!await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false)
                            || locked.Phase != table.Phase || now.Count != 2 || !now.Select(s => s.PlayerId).Order().SequenceEqual(players.Order())
                            || !ReadyToStart(locked, now))
                        {
                            throw new TransitionRefusedException();
                        }

                        // A player the admin banned from the game opens no round (part B2 §4.5: a rematch needs no command of it), read
                        // here, under the table's lock, in the transaction that would take its stakes.
                        var banned = await BannedAsync(sql, players, token).ConfigureAwait(false);
                        if (banned.Length > 0)
                        {
                            throw new ShortOfMoneyException(banned, CoUpLeave.Banned);
                        }

                        var short_ = players.Where(p => balances[mains[p]] < held).ToArray();
                        if (short_.Length > 0)
                        {
                            throw new ShortOfMoneyException(short_);
                        }

                        if (balances[escrow] != 0)
                        {
                            throw new CoUpEscrowMismatchException(id, $"a new round's escrow holds {balances[escrow]}");
                        }

                        // The arrangement is chosen here, under the table's lock and in the start's transaction: the admin's levers (§11)
                        // may play on it, and an order they apply moves with the round or not at all.
                        var (arrangement, rigging) = await ChooseArrangementAsync(sql, tableId, red, black, token).ConfigureAwait(false);
                        var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                        var rules = locked.Clock;
                        await using (var insert = sql(
                            """
                            INSERT INTO game.coup_round (id, game_id, table_id, gn, red_player, black_player, stake, bank_ms, turn_ms, speed_rate,
                                                         arrangement, started_at, turn_at, red_bank_ms, black_bank_ms)
                            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $8, $8)
                            """))
                        {
                            insert.Parameters.Add(Bigint(id));
                            insert.Parameters.Add(Smallint(GameId));
                            insert.Parameters.Add(Bigint(tableId));
                            insert.Parameters.Add(Bigint(gn));
                            insert.Parameters.Add(Bigint(red));
                            insert.Parameters.Add(Bigint(black));
                            insert.Parameters.Add(Bigint(locked.Stake));
                            insert.Parameters.Add(Bigint(rules.BankMs));
                            insert.Parameters.Add(Bigint(rules.TurnMs));
                            insert.Parameters.Add(Smallint((short)rules.SpeedRate));
                            insert.Parameters.Add(Text(arrangement.Encode()));
                            insert.Parameters.Add(At(clock));
                            insert.Parameters.Add(At(clock + CoUpTiming.Prepare));
                            await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        if (rigging is not null)
                        {
                            await WriteRiggingAsync(sql, id, rigging, clock, token).ConfigureAwait(false);
                        }

                        if (await ChooseGiveAsync(sql, red, black, token).ConfigureAwait(false) is { } giver)
                        {
                            await WriteRiggingAsync(sql, id, new CoUpRigging(CoUpLever.Give, null, giver, null), clock, token).ConfigureAwait(false);
                        }

                        await using (var seated = sql("UPDATE game.coup_seat SET confirmed = false, rematch = 0 WHERE table_id = $1 AND left_at IS NULL"))
                        {
                            seated.Parameters.Add(Bigint(tableId));
                            await seated.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await SetPhaseAsync(sql, tableId, CoUpPhase.Preparing, clock, clock + CoUpTiming.Prepare, token).ConfigureAwait(false);
                        return [new Posting(mains[red], -held), new Posting(mains[black], -held), new Posting(escrow, 2 * held)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return CoUpStart.Started;
        }
        catch (TransitionRefusedException)
        {
            return CoUpStart.NotDue;
        }
        catch (ShortOfMoneyException shortOf)
        {
            // Nothing was taken (the transaction rolled back): whoever cannot hold ten stakes is sent away, the other waits again — only
            // while this driver still holds the lease and the table stands where it was read. A driver that took the lease meanwhile may
            // have opened the round from it (the wallet topped up): its seats are not this one's to clear (review 2026-11-07, L2).
            var reason = shortOf.Reason ?? (table.Phase == CoUpPhase.Finished ? CoUpLeave.NoMoneyToReplay : CoUpLeave.NoMoneyToStart);
            await PlainAsync(
                    async (sql, token) =>
                    {
                        var locked = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                        if (locked is not null && locked.Phase == table.Phase
                            && await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                        {
                            var now = await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                            var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                            await LeaveSeatsAsync(sql, locked, now, shortOf.Players, reason, clock, token).ConfigureAwait(false);
                        }

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return CoUpStart.ShortOfMoney;
        }
    }

    /// <summary>Those of <paramref name="players"/> the admin banned from the game, read in the caller's transaction.</summary>
    private async Task<long[]> BannedAsync(Sql sql, long[] players, CancellationToken token)
    {
        await using var read = sql(
            $"SELECT v.player_id FROM unnest($1::bigint[]) AS v(player_id) WHERE NOT {Identity.PlayerRestrictionSql.MayPlay("v.player_id", "$2", "clock_timestamp()")} ORDER BY 1");
        read.Parameters.Add(new NpgsqlParameter { Value = players, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Bigint });
        read.Parameters.Add(Smallint(GameId));
        var banned = new List<long>();
        await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            banned.Add(reader.GetInt64(0));
        }

        return [.. banned];
    }

    // A round opens from phase 9 when both confirmed, from phase 6 when both play again.
    private static bool ReadyToStart(CoUpTableRow table, IReadOnlyList<CoUpSeatRow> seats) => table.Phase switch
    {
        CoUpPhase.Confirming => seats.All(s => s.Confirmed),
        CoUpPhase.Finished => seats.All(s => s.Rematch == 1),
        _ => false,
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // Playing: a move, a draw offer and its answer, resigning, leaving the match
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A move (<c>client-down-chess-request</c>): checked against the clock (the database's) and the rules on the round rebuilt from its
    /// arrangement and its moves, then written with the round in ONE transaction. A command sent again (the same id) is answered with
    /// the move it played. A move that ends the round writes the result and its money in the same UPDATE; the money moves at the
    /// settlement.
    /// </summary>
    public Task<CoUpAnswer> PlayAsync(long playerId, Move move, string commandId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        return CommandAsync(
            async (sql, token) =>
            {
                var (table, _, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                var (round, truth) = await LockLiveRoundAsync(sql, table.Id, token).ConfigureAwait(false);
                if (round?.Moves.FirstOrDefault(m => m.PlayerId == playerId && m.CommandId == commandId) is { } already)
                {
                    return new CoUpAnswer(null, table.Id, already);
                }

                if (round is null || await PlayedTableAsync(sql, table, round, clock, token).ConfigureAwait(false) is not { } current)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                table = current;

                var side = round.SideOf(playerId) ?? throw new RefusedException(CoUpRefusal.NotSeated);
                if (side != round.ToMove)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.NotYourTurn);
                }

                var elapsed = Milliseconds(clock - round.TurnAt);
                var bank = round.BankOf(side);
                if (CoUpClock.IsOut(bank, elapsed, round.Clock))
                {
                    return CoUpAnswer.Refused(CoUpRefusal.TimedOut);
                }

                var game = Round.Replay(truth!, round.Moves.Select(m => m.Move));
                var result = game.Play(side, move, truth!);
                if (result.Played is not { } played)
                {
                    return CoUpAnswer.Refused(result.Refused switch
                    {
                        Refusal.NotYourTurn => CoUpRefusal.NotYourTurn,
                        Refusal.PerpetualCheck => CoUpRefusal.PerpetualCheck,
                        Refusal.PerpetualChase => CoUpRefusal.PerpetualChase,
                        Refusal.Over => CoUpRefusal.WrongPhase,
                        _ => CoUpRefusal.Illegal,
                    });
                }

                var bankAfter = CoUpClock.BankAfter(bank, elapsed, round.Clock);
                var payout = played.End is { } end ? CoUpPayout.Of(round.Stake, end, game.Captures, game.Board) : null;

                // The other side moving answers its pending offer: no (owner 2026-11-07, Q8).
                var declines = round.OfferBy is { } offerer && offerer != playerId;
                await WriteRoundAsync(
                        sql,
                        round,
                        $"ply = ply + 1, turn_at = $3, {(side == Side.Red ? "red_bank_ms" : "black_bank_ms")} = $4{(declines ? DeclineOffer : string.Empty)}",
                        [At(clock), Bigint(bankAfter)],
                        played.End,
                        payout,
                        clock,
                        token)
                    .ConfigureAwait(false);

                var row = new CoUpMoveRow(played.Ply, playerId, commandId, played.From, played.To, played.Kind, played.Flipped, played.Captured,
                    played.CapturedHidden, played.Status, clock, CoUpClock.Spent(elapsed, round.Clock), bankAfter);
                await using (var insert = sql(
                    """
                    INSERT INTO game.coup_move (round_id, ply, player_id, command_id, from_sq, to_sq, kind, flipped, captured, captured_hidden, status,
                                                played_at, spent_ms, bank_after_ms)
                    VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)
                    """))
                {
                    insert.Parameters.Add(Bigint(round.Id));
                    insert.Parameters.Add(Integer(row.Ply));
                    insert.Parameters.Add(Bigint(playerId));
                    insert.Parameters.Add(Text(commandId));
                    insert.Parameters.Add(Smallint((short)row.From));
                    insert.Parameters.Add(Smallint((short)row.To));
                    insert.Parameters.Add(Smallint((short)row.Kind));
                    insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = row.Flipped });
                    insert.Parameters.Add(SmallintOrNull(row.Captured is { } c ? (short)c : null));
                    insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = row.CapturedHidden });
                    insert.Parameters.Add(Smallint((short)row.Status));
                    insert.Parameters.Add(At(clock));
                    insert.Parameters.Add(Bigint(row.SpentMs));
                    insert.Parameters.Add(Bigint(row.BankAfterMs));
                    await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return new CoUpAnswer(null, table.Id, row);
            },
            cancellationToken);
    }

    /// <summary>"Cầu hoà" (<c>client-xin-hoa-request</c>): once a round, by a side that lost five pieces, while no offer waits.</summary>
    public Task<CoUpAnswer> OfferDrawAsync(long playerId, CancellationToken cancellationToken) =>
        PlayingCommandAsync(
            playerId,
            async (sql, table, round, _, clock, side, token) =>
            {
                if (round.OfferBy is not null || round.Offered(side) || round.Lost(side) < Round.DrawOfferAfterLosses)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.NotAllowed);
                }

                await WriteRoundAsync(
                        sql,
                        round,
                        $"offer_by = $3, offer_at = $4, {(side == Side.Red ? "red_offered" : "black_offered")} = true, offer_answer = NULL, offer_answer_at = NULL",
                        [Bigint(playerId), At(clock)],
                        null,
                        null,
                        clock,
                        token)
                    .ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>The answer to the other side's offer (<c>client-confirm-xin-hoa-request</c>): yes ends the round drawn (CH), no clears it.</summary>
    public Task<CoUpAnswer> AnswerDrawAsync(long playerId, bool accept, CancellationToken cancellationToken) =>
        PlayingCommandAsync(
            playerId,
            async (sql, table, round, truth, clock, side, token) =>
            {
                if (round.OfferBy != round.PlayerOf(side.Other()))
                {
                    return CoUpAnswer.Refused(CoUpRefusal.NotAllowed);
                }

                if (!accept)
                {
                    await WriteRoundAsync(sql, round, DeclineOffer.TrimStart(',', ' '), [], null, null, clock, token).ConfigureAwait(false);
                    return CoUpAnswer.At(table.Id);
                }

                var game = Round.Replay(truth, round.Moves.Select(m => m.Move));
                game.AgreeDraw();
                var payout = CoUpPayout.Of(round.Stake, game.End!, game.Captures, game.Board);
                await WriteRoundAsync(sql, round, "offer_by = NULL, offer_at = NULL, offer_answer = 1, offer_answer_at = $3", [At(clock)], game.End, payout, clock, token)
                    .ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>"Xin thua" (<c>client-xin-thua-request</c>): the round ends, the other side wins ten stakes.</summary>
    public Task<CoUpAnswer> ResignAsync(long playerId, CancellationToken cancellationToken) =>
        ForfeitAsync(playerId, EndReason.Resign, cancellationToken);

    /// <summary>The player's login ended mid-round (owner 2026-11-07, Q10): "bỏ đấu", the other side wins ten stakes.</summary>
    public Task<CoUpAnswer> AbandonAsync(long playerId, CancellationToken cancellationToken) =>
        ForfeitAsync(playerId, EndReason.Abandon, cancellationToken);

    private Task<CoUpAnswer> ForfeitAsync(long playerId, EndReason reason, CancellationToken cancellationToken) =>
        PlayingCommandAsync(
            playerId,
            async (sql, table, round, truth, clock, side, token) =>
            {
                var game = Round.Replay(truth, round.Moves.Select(m => m.Move));
                if (reason == EndReason.Abandon)
                {
                    game.Abandon(side);
                }
                else
                {
                    game.Resign(side);
                }

                var payout = CoUpPayout.Of(round.Stake, game.End!, game.Captures, game.Board);
                await WriteRoundAsync(sql, round, "offer_by = NULL, offer_at = NULL", [], game.End, payout, clock, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>
    /// The side to move ran out of time (the driver, on the database's clock): the round ends (HG), that side's bank emptied. A move that
    /// came first moved the ply, and this writes nothing — exactly one of the two wins the race (CLAUDE.md rule 18).
    /// </summary>
    public Task<bool> TimeOutAsync(CoUpLease lease, long tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                if (await LockTableAsync(sql, tableId, token).ConfigureAwait(false) is null
                    || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var (round, truth) = await LockLiveRoundAsync(sql, tableId, token).ConfigureAwait(false);
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                if (round is not { Status: CoUpRoundStatus.Playing } || clock < round.TurnAt)
                {
                    return false;
                }

                var side = round.ToMove;
                if (!CoUpClock.IsOut(round.BankOf(side), Milliseconds(clock - round.TurnAt), round.Clock))
                {
                    return false;
                }

                var game = Round.Replay(truth!, round.Moves.Select(m => m.Move));
                game.TimeOut(side);
                var payout = CoUpPayout.Of(round.Stake, game.End!, game.Captures, game.Board);
                await WriteRoundAsync(sql, round, $"{(side == Side.Red ? "red_bank_ms" : "black_bank_ms")} = 0, offer_by = NULL, offer_at = NULL", [], game.End, payout, clock, token)
                    .ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <summary>A draw offer left unanswered for <see cref="CoUpTiming.OfferKept"/> is cleared — a "no" (the driver).</summary>
    public Task<bool> ExpireOfferAsync(CoUpLease lease, long tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return PlainAsync(
            async (sql, token) =>
            {
                if (await LockTableAsync(sql, tableId, token).ConfigureAwait(false) is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return false;
                }

                var (round, _) = await LockLiveRoundAsync(sql, tableId, token).ConfigureAwait(false);
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                if (round is not { Status: CoUpRoundStatus.Playing, OfferAt: { } at } || clock - at < CoUpTiming.OfferKept)
                {
                    return false;
                }

                await WriteRoundAsync(sql, round, DeclineOffer.TrimStart(',', ' '), [], null, null, clock, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Settling and voiding: ONE ledger transaction each
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The ended round is paid (2 → 3), ONE ledger transaction (CLAUDE.md rule 4): the escrow gives up the twenty stakes it holds; each
    /// player gets back ten stakes plus what the round says it won or minus what it lost; the house takes the rake. The money is worked
    /// out again from the stored moves and arrangement and must be what the round wrote when it ended; the escrow must hold exactly
    /// twenty stakes — otherwise nothing is paid (the brake). The table shows the result and asks for a rematch.
    /// </summary>
    public async Task<bool> SettleAsync(CoUpLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var players = await PlainAsync((sql, token) => ReadRoundPlayersAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        if (players is null)
        {
            return false;
        }

        var mains = await MainsOfAsync([players.Value.Red, players.Value.Black], cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"coup:settle:{id}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.CoUpRound, roundId),
                    $"coup settle round {id}",
                    [mains[players.Value.Red], mains[players.Value.Black], escrow, house],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await LockTableAsync(sql, players.Value.TableId, token).ConfigureAwait(false) ?? throw new TransitionRefusedException();
                        await using (var move = sql(
                            $"UPDATE game.coup_round SET status = 3, settled_at = clock_timestamp() WHERE id = $3 AND status = 2 AND {HeldBy()}"))
                        {
                            AddLease(move, lease);
                            move.Parameters.Add(Bigint(roundId));
                            if (await move.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        var (round, truth) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                        var result = round.Result ?? throw new InvalidOperationException($"Co Up round {roundId} is settled without a result.");
                        var again = PayoutOf(round, truth, result);
                        if (again.Gainer != result.Gainer || again.Amount != result.Amount || again.Rake != result.Rake)
                        {
                            throw new InvalidOperationException(
                                $"Co Up round {roundId}: its moves pay {again.Gainer}/{again.Amount}/{again.Rake}, it wrote {result.Gainer}/{result.Amount}/{result.Rake}.");
                        }

                        var held = checked(10 * round.Stake);
                        if (balances[escrow] != 2 * held)
                        {
                            throw new CoUpEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {2 * held}");
                        }

                        var postings = new List<Posting> { new(escrow, -2 * held) };
                        foreach (var side in new[] { Side.Red, Side.Black })
                        {
                            var back = held + result.Net(side);
                            if (back != 0)
                            {
                                postings.Add(new Posting(mains[round.PlayerOf(side)], back));
                            }
                        }

                        if (result.Rake > 0)
                        {
                            postings.Add(new Posting(house, result.Rake));
                        }

                        // The loser moves first next time; after a draw the other player does (the rules image LC3).
                        var nextRed = result.Winner switch
                        {
                            Side.Red => round.BlackPlayer,
                            Side.Black => round.RedPlayer,
                            _ => round.BlackPlayer,
                        };
                        var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                        await using (var seats = sql(
                            "UPDATE game.coup_seat SET rematch = CASE WHEN auto_rematch THEN 1 ELSE 0 END, ready = false, confirmed = false WHERE table_id = $1 AND left_at IS NULL"))
                        {
                            seats.Parameters.Add(Bigint(table.Id));
                            await seats.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await using (var next = sql("UPDATE game.coup_table SET next_red = $2, seq = seq + 1 WHERE id = $1"))
                        {
                            next.Parameters.Add(Bigint(table.Id));
                            next.Parameters.Add(Bigint(nextRed));
                            await next.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await SetPhaseAsync(sql, table.Id, CoUpPhase.Result, clock, clock + CoUpTiming.Result, token).ConfigureAwait(false);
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

    /// <summary>
    /// Voids a round that is played or ended but not paid (an operator's order — the brake's way out): ONE ledger transaction gives each
    /// player its ten stakes back; the table waits again. Nobody wins, nobody pays a rake.
    /// </summary>
    public async Task<bool> VoidAsync(long roundId, CancellationToken cancellationToken)
    {
        var players = await PlainAsync((sql, token) => ReadRoundPlayersAsync(sql, roundId, token), cancellationToken).ConfigureAwait(false);
        if (players is null)
        {
            return false;
        }

        var mains = await MainsOfAsync([players.Value.Red, players.Value.Black], cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var id = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"coup:void:{id}"),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.CoUpRound, roundId),
                    $"coup void round {id}",
                    [mains[players.Value.Red], mains[players.Value.Black], escrow],
                    async (context, balances, token) =>
                    {
                        Sql sql = context.CreateCommand;
                        var table = await LockTableAsync(sql, players.Value.TableId, token).ConfigureAwait(false);
                        await using (var move = sql("UPDATE game.coup_round SET status = 4, voided_at = clock_timestamp() WHERE id = $1 AND status IN (1, 2)"))
                        {
                            move.Parameters.Add(Bigint(roundId));
                            if (await move.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        var (round, _) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                        var held = checked(10 * round.Stake);
                        if (balances[escrow] != 2 * held)
                        {
                            throw new CoUpEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {2 * held}");
                        }

                        if (table is not null)
                        {
                            var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                            await ArrangeWaitingAsync(sql, table with { Phase = CoUpPhase.Result }, await ReadSeatsAsync(sql, table.Id, token).ConfigureAwait(false),
                                clock, restart: true, token).ConfigureAwait(false);
                        }

                        return [new Posting(escrow, -2 * held), new Posting(mains[round.RedPlayer], held), new Posting(mains[round.BlackPlayer], held)];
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

    /// <summary>The money of a round worked out again from what is stored (its moves, its arrangement, its end).</summary>
    internal static Payout PayoutOf(CoUpRoundRow round, Arrangement truth, CoUpResult result)
    {
        var game = Round.Replay(truth, round.Moves.Select(m => m.Move));
        if (game.End is null)
        {
            switch (result.Reason)
            {
                case EndReason.Resign:
                    game.Resign(result.Winner!.Value.Other());
                    break;
                case EndReason.Timeout:
                    game.TimeOut(result.Winner!.Value.Other());
                    break;
                case EndReason.Abandon:
                    game.Abandon(result.Winner!.Value.Other());
                    break;
                case EndReason.AgreedDraw:
                    game.AgreeDraw();
                    break;
                default:
                    throw new InvalidOperationException($"Co Up round {round.Id} ended by {result.Reason} but its moves do not end it.");
            }
        }

        if (game.End != new RoundEnd(result.Winner, result.Reason))
        {
            throw new InvalidOperationException($"Co Up round {round.Id}: its moves end it {game.End}, it wrote {result.Winner}/{result.Reason}.");
        }

        return CoUpPayout.Of(round.Stake, game.End, game.Captures, game.Board);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers: rounds
    // ---------------------------------------------------------------------------------------------------------------------

    private const string DeclineOffer = ", offer_by = NULL, offer_at = NULL, offer_answer = 2, offer_answer_at = clock_timestamp()";

    private delegate Task<CoUpAnswer> PlayingWork(Sql sql, CoUpTableRow table, CoUpRoundRow round, Arrangement truth, DateTimeOffset clock, Side side, CancellationToken cancellationToken);

    /// <summary>A command of a player of the table's live, played round: the table and the round locked, the player's side found.</summary>
    private Task<CoUpAnswer> PlayingCommandAsync(long playerId, PlayingWork work, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, _, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                var (round, truth) = await LockLiveRoundAsync(sql, table.Id, token).ConfigureAwait(false);
                if (round is null || await PlayedTableAsync(sql, table, round, clock, token).ConfigureAwait(false) is not { } current)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                table = current;

                var side = round.SideOf(playerId) ?? throw new RefusedException(CoUpRefusal.NotSeated);
                return await work(sql, table, round, truth!, clock, side, token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// The table as a command of its live round sees it, or null when that round is not being played: its phase is Playing — or still
    /// Preparing past the round's first turn (turn_at), the driver late, which the command then moves on as the driver would, in its own
    /// transaction. The bank of the side to move runs from turn_at: refused meanwhile, a player would lose time it could not use
    /// (review 2026-11-07, L1).
    /// </summary>
    private static async Task<CoUpTableRow?> PlayedTableAsync(Sql sql, CoUpTableRow table, CoUpRoundRow? round, DateTimeOffset clock,
        CancellationToken cancellationToken)
    {
        if (round is not { Status: CoUpRoundStatus.Playing } || clock < round.TurnAt)
        {
            return null;
        }

        if (table.Phase == CoUpPhase.Playing)
        {
            return table;
        }

        if (table.Phase != CoUpPhase.Preparing)
        {
            return null;
        }

        await SetPhaseAsync(sql, table.Id, CoUpPhase.Playing, clock, null, cancellationToken).ConfigureAwait(false);
        return table with { Phase = CoUpPhase.Playing, PhaseAt = clock, PhaseUntil = null, Seq = table.Seq + 1 };
    }

    /// <summary>
    /// The round moved forward from the state it was read in (status 1, its ply): one row or the command is refused (the round moved
    /// meanwhile). An end writes status 2, the result and the money in the same UPDATE.
    /// </summary>
    private static async Task WriteRoundAsync(Sql sql, CoUpRoundRow round, string assignments, NpgsqlParameter[] values, RoundEnd? end, Payout? payout,
        DateTimeOffset clock, CancellationToken cancellationToken)
    {
        var ending = end is null ? string.Empty
            : $"""
              , status = 2, ended_at = ${values.Length + 3}, winner = ${values.Length + 4}, reason = ${values.Length + 5}, gainer = ${values.Length + 6},
                amount = ${values.Length + 7}, rake = ${values.Length + 8}, table_money = ${values.Length + 9}, capture_money = ${values.Length + 10},
                check_money = ${values.Length + 11}, red_capture_net = ${values.Length + 12}, protected = ${values.Length + 13}, check_detail = ${values.Length + 14}
              """;
        var set = assignments.Length == 0 ? ending.TrimStart(',', ' ', '\n', '\r') : assignments + ending;
        await using var update = sql($"UPDATE game.coup_round SET {set} WHERE id = $1 AND status = 1 AND ply = $2");
        update.Parameters.Add(Bigint(round.Id));
        update.Parameters.Add(Integer(round.Ply));
        foreach (var value in values)
        {
            update.Parameters.Add(value);
        }

        if (end is not null)
        {
            var paid = payout ?? throw new ArgumentNullException(nameof(payout));
            update.Parameters.Add(At(clock));
            update.Parameters.Add(SmallintOrNull(end.Winner is { } w ? (short)w : null));
            update.Parameters.Add(Smallint((short)end.Reason));
            update.Parameters.Add(SmallintOrNull(paid.Gainer is { } g ? (short)g : null));
            update.Parameters.Add(Bigint(paid.Amount));
            update.Parameters.Add(Bigint(paid.Rake));
            update.Parameters.Add(Bigint(paid.TableMoney));
            update.Parameters.Add(Bigint(paid.CaptureMoney));
            update.Parameters.Add(Bigint(paid.CheckMoney));
            update.Parameters.Add(Bigint(paid.RedCaptureNet));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = paid.Protected });
            update.Parameters.Add(TextOrNull(paid.Check?.Describe()));
        }

        if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new RefusedException(CoUpRefusal.WrongPhase);
        }

        // The round's table row is locked already by the caller: its seq says what changed.
        await using var bump = sql("UPDATE game.coup_table SET seq = seq + 1 WHERE id = $1");
        bump.Parameters.Add(Bigint(round.TableId));
        await bump.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The table's live round (status 1 or 2) locked, with its arrangement and its moves; nulls when none.</summary>
    private static async Task<(CoUpRoundRow? Round, Arrangement? Truth)> LockLiveRoundAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        long? id;
        await using (var find = sql("SELECT id FROM game.coup_round WHERE table_id = $1 AND status IN (1, 2) FOR UPDATE"))
        {
            find.Parameters.Add(Bigint(tableId));
            id = await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
        }

        if (id is null)
        {
            return (null, null);
        }

        var (round, truth) = await ReadRoundAsync(sql, id.Value, cancellationToken).ConfigureAwait(false);
        return (round, truth);
    }

    /// <summary>A round with its arrangement — the only read of the secret (§9): the store's own use, never handed to a narrator.</summary>
    private static async Task<(CoUpRoundRow Round, Arrangement Truth)> ReadRoundAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {RoundColumns}, r.arrangement FROM game.coup_round AS r WHERE r.id = $1");
        read.Parameters.Add(Bigint(roundId));
        CoUpRoundRow head;
        string arrangement;
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Co Up round {roundId} is gone.");
            }

            head = ReadRoundHead(reader);
            arrangement = reader.GetString(33);
        }

        return (head with { Moves = await ReadMovesAsync(sql, roundId, cancellationToken).ConfigureAwait(false) }, Arrangement.Parse(arrangement));
    }

    /// <summary>The table's newest round as anyone may see it — without its arrangement.</summary>
    private static async Task<CoUpRoundRow?> ReadNewestRoundAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {RoundColumns} FROM game.coup_round AS r WHERE r.table_id = $1 ORDER BY r.id DESC LIMIT 1");
        read.Parameters.Add(Bigint(tableId));
        CoUpRoundRow? head;
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            head = await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRoundHead(reader) : null;
        }

        return head is null ? null : head with { Moves = await ReadMovesAsync(sql, head.Id, cancellationToken).ConfigureAwait(false) };
    }

    private static async Task<IReadOnlyList<CoUpMoveRow>> ReadMovesAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            """
            SELECT ply, player_id, command_id, from_sq, to_sq, kind, flipped, captured, captured_hidden, status, played_at, spent_ms, bank_after_ms
              FROM game.coup_move WHERE round_id = $1 ORDER BY ply
            """);
        read.Parameters.Add(Bigint(roundId));
        var moves = new List<CoUpMoveRow>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            moves.Add(new CoUpMoveRow(
                reader.GetInt32(0), reader.GetInt64(1), reader.GetString(2), reader.GetInt16(3), reader.GetInt16(4), (PieceKind)reader.GetInt16(5),
                reader.GetBoolean(6), reader.IsDBNull(7) ? null : (PieceKind)reader.GetInt16(7), reader.GetBoolean(8), (MoveStatus)reader.GetInt16(9),
                reader.GetFieldValue<DateTimeOffset>(10), reader.GetInt64(11), reader.GetInt64(12)));
        }

        return moves;
    }

    private static CoUpRoundRow ReadRoundHead(NpgsqlDataReader reader)
    {
        CoUpResult? result = reader.IsDBNull(21)
            ? null
            : new CoUpResult(
                reader.GetFieldValue<DateTimeOffset>(21),
                reader.IsDBNull(22) ? null : (Side)reader.GetInt16(22),
                (EndReason)reader.GetInt16(23),
                reader.IsDBNull(24) ? null : (Side)reader.GetInt16(24),
                reader.GetInt64(25),
                reader.GetInt64(26),
                reader.GetInt64(27),
                reader.GetInt64(28),
                reader.GetInt64(29),
                reader.GetInt64(30),
                reader.GetBoolean(31),
                reader.IsDBNull(32) ? null : reader.GetString(32));
        return new CoUpRoundRow(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            new ClockRules(reader.GetInt64(6), reader.GetInt64(7), reader.GetInt16(8)),
            (CoUpRoundStatus)reader.GetInt16(9),
            reader.GetFieldValue<DateTimeOffset>(10),
            reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetInt32(12),
            reader.GetInt64(13),
            reader.GetInt64(14),
            reader.IsDBNull(15) ? null : reader.GetInt64(15),
            reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16),
            reader.GetBoolean(17),
            reader.GetBoolean(18),
            reader.IsDBNull(19) ? null : reader.GetInt16(19),
            reader.IsDBNull(20) ? null : reader.GetFieldValue<DateTimeOffset>(20),
            result,
            []);
    }

    private static async Task<(long TableId, long Red, long Black)?> ReadRoundPlayersAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT table_id, red_player, black_player FROM game.coup_round WHERE id = $1");
        read.Parameters.Add(Bigint(roundId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2))
            : null;
    }

    private async Task<bool> LeaseHeldAsync(Sql sql, CoUpLease lease, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {HeldBy()}");
        AddLease(command, lease);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private async Task<IReadOnlyDictionary<long, AccountId>> MainsOfAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        var wanted = players.Distinct().ToArray();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, wanted, cancellationToken).ConfigureAwait(false);
        return mains.Count == wanted.Length
            ? mains
            : throw new InvalidOperationException($"Co Up: players without a main account: {string.Join(", ", wanted.Where(p => !mains.ContainsKey(p)))}.");
    }

    /// <summary>
    /// A wallet could not hold ten stakes when the round was to open — or, with <paramref name="reason"/>, a player banned from the game: the
    /// transaction rolls back, nothing taken, and they are sent away for that reason.
    /// </summary>
    private sealed class ShortOfMoneyException(IReadOnlyCollection<long> players, CoUpLeave? reason = null)
        : Exception($"{(reason is null ? "Short of ten stakes" : $"Sent away ({reason})")}: {string.Join(", ", players)}.")
    {
        public IReadOnlyCollection<long> Players { get; } = players;

        public CoUpLeave? Reason { get; } = reason;
    }
}
