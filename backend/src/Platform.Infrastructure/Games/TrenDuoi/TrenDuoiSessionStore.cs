using System.Globalization;
using Games.TrenDuoi;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>
/// Trên Dưới's sessions in the database (docs/THIET-KE-TREN-DUOI.md §5–7). A session IS its row: the next card and the
/// deadline included, so nothing is lost with a socket or a host. Every move is an UPDATE conditional on the step it leaves,
/// checked to touch one row (CLAUDE.md rule 18), in the same database transaction as its money
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>): the session's escrow holds exactly its credit, always.
/// </summary>
/// <remarks>
/// <para>
/// A decision is made from a read of the row OUTSIDE the transaction, then holds only if the row still stands at that step:
/// what the step leaves, the cards and the credit, can change only with the step (V180's trigger). A move that finds it gone
/// rolls back and is told <see cref="TrenDuoiUnserved.Stale"/>.
/// </para>
/// <para>
/// Two moves of one step race on the row (a guess and the game's guess at the deadline, a stop and either): each has its own
/// idempotency key — guessing the other way, or by another hand, is another movement — and the row's lock decides. The key
/// only says that one attempt of one movement never applies twice.
/// </para>
/// <para>
/// 🔴 No method returns the next card. A step's frame is built from <see cref="TrenDuoiStep"/>, which has none.
/// </para>
/// </remarks>
public sealed partial class TrenDuoiSessionStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    BusinessCalendar calendar,
    TimeProvider time,
    IRandomSource randomSource,
    TrenDuoiOptions options,
    ILogger<TrenDuoiSessionStore> logger)
{
    private const int UnknownOutcomeAttempts = 3;

    private static readonly TimeSpan UnknownOutcomePause = TimeSpan.FromMilliseconds(200);

    private readonly ITrenDuoiCardLever _lever = NoLever.Instance;

    /// <summary>What may steer a step's card (the admin's levers, §9): none unless given.</summary>
    public TrenDuoiSessionStore(
        NpgsqlDataSource dataSource,
        PostgresLedger ledger,
        BusinessCalendar calendar,
        TimeProvider time,
        IRandomSource randomSource,
        TrenDuoiOptions options,
        ILogger<TrenDuoiSessionStore> logger,
        ITrenDuoiCardLever lever)
        : this(dataSource, ledger, calendar, time, randomSource, options, logger)
    {
        _lever = lever;
    }

    public TrenDuoiOptions Options => options;

    private static long JackpotOwner(long stake) => TrenDuoiOptions.JackpotOwnerBase + stake;

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a session: the first card and the next one are drawn, and ONE ledger transaction takes the stake into the session's
    /// escrow with the session's row, the house adding the stake's share to its jackpot. Refused, nothing is written. A player
    /// with an open session gets <see cref="TrenDuoiOpenRefusal.AlreadyOpen"/> (a repeat of the frame just served,
    /// <see cref="TrenDuoiOpenRefusal.Repeated"/>): the partial unique index decides between two at once.
    /// </summary>
    /// <param name="popOrder">
    /// The admin's pending order that a bot pop this stake's jackpot (V183, §16), which the session takes in its own transaction:
    /// its collecting guesses are shown an ace until the third. Only for a bot (identity.player.kind = 2, read in the transaction)
    /// while the levers act (the lab gate): otherwise <see cref="TrenDuoiOpenRefusal.NotAllowed"/>; an order gone, cancelled or of
    /// another stake is <see cref="TrenDuoiOpenRefusal.PopOrderGone"/>. Nothing is written either way.
    /// </param>
    public async Task<TrenDuoiOpen> OpenAsync(long playerId, long loginId, long stake, Guid watch, CancellationToken cancellationToken, long? popOrder = null)
    {
        if (!SessionRules.IsStake(stake))
        {
            return new TrenDuoiOpen(null, TrenDuoiOpenRefusal.NotAStake);
        }

        if (popOrder is not null && !_lever.Steers)
        {
            return new TrenDuoiOpen(null, TrenDuoiOpenRefusal.NotAllowed);
        }

        if (await ReadOpenAgeAsync(playerId, watch, cancellationToken).ConfigureAwait(false) is { } repeated)
        {
            return new TrenDuoiOpen(null, repeated ? TrenDuoiOpenRefusal.Repeated : TrenDuoiOpenRefusal.AlreadyOpen);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(playerId, out var main))
        {
            throw new InvalidOperationException($"Player {playerId} has no main account.");
        }

        var (seed, basisPoints) = await EnsureSeededAsync(stake, cancellationToken).ConfigureAwait(false);
        var contribution = SessionRules.Contribution(stake, basisPoints);

        var id = await NextSessionIdAsync(cancellationToken).ConfigureAwait(false);
        var first = Card.Draw(randomSource);
        var next = Card.Draw(randomSource);
        var auto = SessionRules.AutoDirection(first, randomSource);
        var state = SessionRules.Open(stake, first);
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        var now = time.GetUtcNow();
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"td:bet:{id}"));
        var intent = string.Create(CultureInfo.InvariantCulture, $"{playerId}|{loginId}|{stake}|{first.Code}|{next.Code}|{(short)auto}|{watch:N}|{seed}|{contribution}|{popOrder}");

        try
        {
            await WithSameKeyAsync(
                    ct => ledger.PostWithinAsync(
                        key,
                        TransactionKind.Bet,
                        new LedgerReference(LedgerReferenceKind.TrenDuoiSession, id),
                        intent,
                        async (context, inner) =>
                        {
                            await EnsureLiveAsync(context, loginId, playerId, now, inner).ConfigureAwait(false);
                            if (popOrder is { } order)
                            {
                                await TakePopOrderAsync(context, order, id, playerId, stake, inner).ConfigureAwait(false);
                            }

                            await InsertSessionAsync(context, id, playerId, loginId, stake, state, next, auto, watch, day, popOrder, inner).ConfigureAwait(false);
                            var escrow = await context.EnsureAccountAsync(AccountKind.TrenDuoiSessionEscrow, id, inner).ConfigureAwait(false);
                            var house = await context.EnsureAccountAsync(AccountKind.HouseCapital, null, inner).ConfigureAwait(false);
                            var pool = await context.EnsureAccountAsync(AccountKind.JackpotReal, JackpotOwner(stake), inner).ConfigureAwait(false);
                            return
                            [
                                new Posting(main, -stake),
                                new Posting(escrow, stake),
                                new Posting(house, -contribution),
                                new Posting(pool, contribution),
                            ];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OpenRefusedException refused)
        {
            return new TrenDuoiOpen(null, refused.Refusal);
        }
        catch (InsufficientFundsException)
        {
            return new TrenDuoiOpen(null, TrenDuoiOpenRefusal.InsufficientFunds);
        }
        catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_trenduoi_session_open" })
        {
            // Two at once: the other's session is the player's session.
            return new TrenDuoiOpen(null, TrenDuoiOpenRefusal.AlreadyOpen);
        }

        return new TrenDuoiOpen(
            new TrenDuoiOpened(id, stake, first.Code, Paytable.Paid(stake, first, Direction.Up), Paytable.Paid(stake, first, Direction.Down)),
            TrenDuoiOpenRefusal.None);
    }

    /// <summary>
    /// The numbers of a stake's jackpot, its account seeded from the house the first time: a jackpot that was ever seeded
    /// never holds zero, for a pop seeds it again in the same transaction. Sent twice at once, the key applies once.
    /// </summary>
    public async Task<(long Seed, int BasisPoints)> EnsureSeededAsync(long stake, CancellationToken cancellationToken)
    {
        long seed;
        int basisPoints;
        await using (var settings = dataSource.CreateCommand("SELECT j.seed, j.contribute_bp FROM game.trenduoi_jackpot AS j WHERE j.stake = $1"))
        {
            settings.Parameters.Add(Bigint(stake));
            await using var reader = await settings.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Stake {stake} has no jackpot row.");
            }

            seed = reader.GetInt64(0);
            basisPoints = reader.GetInt32(1);
        }

        if (await ledger.FindBalanceAsync(AccountKind.JackpotReal, JackpotOwner(stake), cancellationToken).ConfigureAwait(false) is null or 0)
        {
            var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            var pool = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, JackpotOwner(stake), cancellationToken).ConfigureAwait(false);
            var command = LedgerCommand.Create(
                IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"td:seed:{stake}")),
                TransactionKind.Transfer,
                [new Posting(house, -seed), new Posting(pool, seed)]);
            await WithSameKeyAsync(ct => ledger.PostAsync(command, ct), cancellationToken).ConfigureAwait(false);
        }

        return (seed, basisPoints);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Guessing
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player's guess: only from the socket that holds the session, and never within <see cref="TrenDuoiOptions.Quiet"/> of
    /// the last step (the same frame twice). <paramref name="seenStep"/> is the step that socket was last told: a guess names no
    /// step on the wire, so one sent as the game guessed at the deadline would otherwise land on a card nobody has seen.
    /// </summary>
    public async Task<TrenDuoiGuess> GuessAsync(long sessionId, long playerId, Guid watch, Direction direction, int seenStep, CancellationToken cancellationToken)
    {
        if (await ReadRowAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { } row || row.PlayerId != playerId)
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }

        if (row.Status != TrenDuoiStatus.Open)
        {
            // A repeat only of what this socket was answered: another socket has no answer on its way.
            return new TrenDuoiGuess(null, row.WithinQuiet && row.Watch == watch ? TrenDuoiUnserved.Repeated : TrenDuoiUnserved.Stale);
        }

        if (row.Watch != watch)
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }

        if (row.WithinQuiet)
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Repeated);
        }

        if (row.Step != seenStep)
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }

        if (!Paytable.CanGuess(row.Current, direction))
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.NotAllowed);
        }

        if (SessionRules.AtCeiling(row.Credit, row.Current, options.MaxCredit))
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.AtCeiling);
        }

        return await TakeStepAsync(row, direction, watch, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// One step of <paramref name="row"/> by the player (<paramref name="watch"/> given) or by the game. Null watch: the game's
    /// guess, which the step's deadline must have passed for. The card is the one stored, unless a lever shows another.
    /// </summary>
    private async Task<TrenDuoiGuess> TakeStepAsync(SessionRow row, Direction direction, Guid? watch, CancellationToken cancellationToken)
    {
        var shown = await _lever.ChooseAsync(row.PlayerId, row.Current, row.Next, direction, row.PopOrder is not null && !row.JackpotWon, cancellationToken).ConfigureAwait(false);
        var outcome = SessionRules.Guess(new SessionState(row.Current, row.Credit, row.Aces, row.JackpotWon), direction, shown.Card);
        var nextCard = Card.Draw(randomSource);
        var nextDirection = SessionRules.AutoDirection(outcome.Card, randomSource);
        var delta = outcome.Credit - row.Credit;
        var stepNumber = row.Step + 1;
        var hand = watch is null ? 'm' : 'p';
        var reference = new LedgerReference(LedgerReferenceKind.TrenDuoiSession, row.Id);

        // A tie, or a credit too small to move: no money, no ledger transaction — one transaction of its own.
        if (delta == 0 && !outcome.HitJackpot)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var moved = await MoveAsync(
                    sql => new NpgsqlCommand(sql, connection, transaction),
                    row,
                    direction,
                    shown,
                    outcome,
                    nextCard,
                    nextDirection,
                    null,
                    watch,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!moved)
            {
                return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new TrenDuoiGuess(StepOf(row, outcome, null), TrenDuoiUnserved.None);
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.TrenDuoiSessionEscrow, row.Id, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var accounts = new List<AccountId> { escrow, house };
        AccountId main = default;
        AccountId pool = default;
        long seed = 0;
        if (outcome.HitJackpot)
        {
            var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [row.PlayerId], cancellationToken).ConfigureAwait(false);
            main = mains[row.PlayerId];
            (seed, _) = await EnsureSeededAsync(row.Stake, cancellationToken).ConfigureAwait(false);
            pool = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, JackpotOwner(row.Stake), cancellationToken).ConfigureAwait(false);
            accounts.Add(main);
            accounts.Add(pool);
        }

        var key = IdempotencyKey.From(string.Create(
            CultureInfo.InvariantCulture, $"td:step:{row.Id}:{stepNumber}:{(direction == Direction.Up ? 'u' : 'd')}:{hand}"));
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"{row.Step}|{row.Credit}|{outcome.Card.Code}|{(short)outcome.Result}|{outcome.Credit}|{outcome.HitJackpot}|{shown.Steered}|{shown.OverrideId}|{nextCard.Code}|{(short)nextDirection}");
        long? jackpot = null;

        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Settle,
                        reference,
                        intent,
                        accounts,
                        async (context, balances, inner) =>
                        {
                            // The work may run again: nothing of a run survives it.
                            jackpot = null;
                            var postings = new List<Posting>();
                            if (delta != 0)
                            {
                                postings.Add(new Posting(house, -delta));
                                postings.Add(new Posting(escrow, delta));
                            }

                            if (outcome.HitJackpot)
                            {
                                var pays = balances[pool];
                                if (pays <= 0)
                                {
                                    throw new LedgerInvariantViolationException($"The jackpot of stake {row.Stake} holds {pays}: every seeded jackpot holds its seed.");
                                }

                                jackpot = pays;
                                postings.Add(new Posting(pool, -pays));
                                postings.Add(new Posting(main, pays));
                                postings.Add(new Posting(house, -seed));
                                postings.Add(new Posting(pool, seed));
                            }

                            if (!await MoveAsync(context.CreateCommand, row, direction, shown, outcome, nextCard, nextDirection, jackpot, watch, inner).ConfigureAwait(false))
                            {
                                throw new StaleSessionException();
                            }

                            return postings;
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            return posted.Status == PostingStatus.Applied
                ? new TrenDuoiGuess(StepOf(row, outcome, jackpot), TrenDuoiUnserved.None)
                : new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }
        catch (StaleSessionException)
        {
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }
        catch (IdempotencyConflictException ex)
        {
            // Another attempt of this very move applied first (two hosts' sweeps of one session draw their next cards apart): its
            // result stands, and is what the row now says. Never compensated.
            LogConflict(logger, row.Id, stepNumber, ex.AppliedTransactionId);
            return new TrenDuoiGuess(null, TrenDuoiUnserved.Stale);
        }
    }

    /// <summary>
    /// The step's writes, by whichever transaction carries it: the row moves only from the step it was read at — by the socket
    /// that holds it after the quiet time, or by the game after the deadline — and the step's row is added. False: it did not
    /// stand there any more, and nothing was written.
    /// </summary>
    private async Task<bool> MoveAsync(
        Func<string, NpgsqlCommand> commandOf,
        SessionRow row,
        Direction direction,
        ShownCard shown,
        GuessOutcome outcome,
        Card nextCard,
        Direction nextDirection,
        long? jackpot,
        Guid? watch,
        CancellationToken cancellationToken)
    {
        var whose = watch is null
            ? "clock_timestamp() >= s.deadline_at + $12 * interval '1 millisecond'"
            : "s.watch_token = $11 AND clock_timestamp() >= s.last_step_at + $12 * interval '1 millisecond'";
        await using (var update = commandOf(
            $"""
            UPDATE game.trenduoi_session AS s
               SET step = s.step + 1,
                   status = $3,
                   credit = $4,
                   current_card = $5,
                   next_card = $6,
                   auto_dir = $7,
                   aces = $8,
                   jackpot_won = coalesce($9, s.jackpot_won),
                   last_step_at = clock_timestamp(),
                   deadline_at = clock_timestamp() + $10 * interval '1 millisecond',
                   ended_at = CASE WHEN $3 = {(short)TrenDuoiStatus.Open} THEN NULL ELSE clock_timestamp() END
             WHERE s.id = $1 AND s.step = $2 AND s.status = {(short)TrenDuoiStatus.Open} AND {whose}
            """))
        {
            update.Parameters.Add(Bigint(row.Id));
            update.Parameters.Add(Integer(row.Step));
            update.Parameters.Add(Smallint((short)(outcome.Ended ? TrenDuoiStatus.Lost : TrenDuoiStatus.Open)));
            update.Parameters.Add(Bigint(outcome.Credit));
            update.Parameters.Add(Smallint((short)outcome.Card.Code));
            update.Parameters.Add(Smallint((short)nextCard.Code));
            update.Parameters.Add(Smallint((short)nextDirection));
            update.Parameters.Add(Smallint((short)outcome.Aces));
            update.Parameters.Add(NullableBigint(jackpot));
            update.Parameters.Add(Bigint(Milliseconds(options.Turn)));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = watch is { } token ? token : DBNull.Value });
            update.Parameters.Add(Bigint(Milliseconds(watch is null ? options.SweepMargin : options.Quiet)));
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await using var step = commandOf(
            """
            INSERT INTO game.trenduoi_step (session_id, step, direction, drawn_card, card, steered, auto, jackpot, credit_before, credit_after)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
            """);
        step.Parameters.Add(Bigint(row.Id));
        step.Parameters.Add(Integer(row.Step + 1));
        step.Parameters.Add(Smallint((short)direction));
        step.Parameters.Add(Smallint((short)row.Next.Code));
        step.Parameters.Add(Smallint((short)shown.Card.Code));
        step.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = shown.Steered });
        step.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = watch is null });
        step.Parameters.Add(NullableBigint(jackpot));
        step.Parameters.Add(Bigint(row.Credit));
        step.Parameters.Add(Bigint(outcome.Credit));
        await step.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        // A card the admin set is used once: another guess that read it, at the same time, finds it gone.
        if (shown.OverrideId is { } overrideId)
        {
            await using var applied = commandOf(
                "UPDATE game.trenduoi_result_override SET status = 2, session_id = $2, step = $3, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
            applied.Parameters.Add(Bigint(overrideId));
            applied.Parameters.Add(Bigint(row.Id));
            applied.Parameters.Add(Integer(row.Step + 1));
            return await applied.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        return true;
    }

    private TrenDuoiStep StepOf(SessionRow row, GuessOutcome outcome, long? jackpot) => new(
        row.Id,
        row.Stake,
        outcome.Card.Code,
        outcome.Credit,
        outcome.Ended ? 0 : Paytable.Paid(outcome.Credit, outcome.Card, Direction.Up),
        outcome.Ended ? 0 : Paytable.Paid(outcome.Credit, outcome.Card, Direction.Down),
        outcome.Ended,
        jackpot,
        !outcome.Ended && SessionRules.AtCeiling(outcome.Credit, outcome.Card, options.MaxCredit),
        row.Step + 1);

    // ---------------------------------------------------------------------------------------------------------------------
    // Stopping
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player's stop, "LƯỢT MỚI": ONE ledger transaction pays the credit out of the escrow, with the row's move. The client
    /// offers it from the second card (TrenDuoiGameView.ts:326). Sent again just after, it pays nothing and is answered with
    /// nothing. <paramref name="seenStep"/> as for a guess: a stop pays what the player saw, or it is told the game.
    /// </summary>
    public async Task<TrenDuoiStop> StopAsync(long sessionId, long playerId, Guid watch, int seenStep, CancellationToken cancellationToken)
    {
        if (await ReadRowAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { } row || row.PlayerId != playerId)
        {
            return new TrenDuoiStop(null, TrenDuoiUnserved.Stale);
        }

        if (row.Status != TrenDuoiStatus.Open)
        {
            return new TrenDuoiStop(null, row.Status == TrenDuoiStatus.Stopped && row.StoppedJustNow && row.Watch == watch ? TrenDuoiUnserved.Repeated : TrenDuoiUnserved.Stale);
        }

        if (row.Watch != watch || row.Step != seenStep)
        {
            return new TrenDuoiStop(null, TrenDuoiUnserved.Stale);
        }

        return row.Step == 0
            ? new TrenDuoiStop(null, TrenDuoiUnserved.NotAllowed)
            : await PayOutAsync(row, watch, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TrenDuoiStop> PayOutAsync(SessionRow row, Guid? watch, CancellationToken cancellationToken)
    {
        var hand = watch is null ? 'm' : 'p';

        // A credit floored to nothing has no money to move.
        if (row.Credit == 0)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (!await EndAsync(sql => new NpgsqlCommand(sql, connection, transaction), row, watch, cancellationToken).ConfigureAwait(false))
            {
                return new TrenDuoiStop(null, TrenDuoiUnserved.Stale);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new TrenDuoiStop(0, TrenDuoiUnserved.None);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [row.PlayerId], cancellationToken).ConfigureAwait(false);
        var main = mains[row.PlayerId];
        var escrow = await ledger.EnsureAccountAsync(AccountKind.TrenDuoiSessionEscrow, row.Id, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"td:stop:{row.Id}:{row.Step}:{hand}"));
        var intent = string.Create(CultureInfo.InvariantCulture, $"{row.Step}|{row.Credit}");
        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.TrenDuoiSession, row.Id),
                        intent,
                        [escrow, main],
                        async (context, _, inner) =>
                        {
                            if (!await EndAsync(context.CreateCommand, row, watch, inner).ConfigureAwait(false))
                            {
                                throw new StaleSessionException();
                            }

                            return (IEnumerable<Posting>)[new Posting(escrow, -row.Credit), new Posting(main, row.Credit)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            return posted.Status == PostingStatus.Applied
                ? new TrenDuoiStop(row.Credit, TrenDuoiUnserved.None)
                : new TrenDuoiStop(null, TrenDuoiUnserved.Stale);
        }
        catch (StaleSessionException)
        {
            return new TrenDuoiStop(null, TrenDuoiUnserved.Stale);
        }
    }

    /// <summary>The row of a stop: from the step it was read at, by the socket that holds it, or by the game after the deadline.</summary>
    private async Task<bool> EndAsync(Func<string, NpgsqlCommand> commandOf, SessionRow row, Guid? watch, CancellationToken cancellationToken)
    {
        var whose = watch is null ? "clock_timestamp() >= s.deadline_at + $3 * interval '1 millisecond'" : "s.watch_token = $4";
        await using var update = commandOf(
            $"""
            UPDATE game.trenduoi_session AS s
               SET status = {(short)TrenDuoiStatus.Stopped}, ended_at = clock_timestamp()
             WHERE s.id = $1 AND s.step = $2 AND s.status = {(short)TrenDuoiStatus.Open} AND {whose}
            """);
        update.Parameters.Add(Bigint(row.Id));
        update.Parameters.Add(Integer(row.Step));
        update.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = watch is { } token ? token : DBNull.Value });
        return await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The time running out
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The open sessions whose time ran out, oldest first: what a sweep of a host goes through.</summary>
    public async Task<IReadOnlyList<long>> ReadDueAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.id
              FROM game.trenduoi_session AS s
             WHERE s.status = {(short)TrenDuoiStatus.Open} AND s.deadline_at + $1 * interval '1 millisecond' <= clock_timestamp()
             ORDER BY s.deadline_at
             LIMIT $2
            """);
        command.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        command.Parameters.Add(Integer(limit));
        var due = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            due.Add(reader.GetInt64(0));
        }

        return due;
    }

    /// <summary>
    /// The game's move on a session whose time ran out (the rules image): the guess stored with the card showing — or, the arrows
    /// locked at the ceiling, a stop. False when there is nothing to do any more: the player, or another host, moved first.
    /// </summary>
    public async Task<bool> TimeOutAsync(long sessionId, CancellationToken cancellationToken)
    {
        if (await ReadRowAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { Status: TrenDuoiStatus.Open, IsDue: true } row)
        {
            return false;
        }

        if (SessionRules.AtCeiling(row.Credit, row.Current, options.MaxCredit))
        {
            return (await PayOutAsync(row, null, cancellationToken).ConfigureAwait(false)).Unserved == TrenDuoiUnserved.None;
        }

        return (await TakeStepAsync(row, row.AutoDirection, null, cancellationToken).ConfigureAwait(false)).Unserved == TrenDuoiUnserved.None;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The admin's amount for a jackpot
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Carries out the admin's pending amounts (V182; docs/THIET-KE-TREN-DUOI.md §9): ONE ledger transaction moves the difference
    /// between the house and the jackpot, with the order's row. The money never moves anywhere else; a second host finds the
    /// order gone. Returns how many were carried out.
    /// </summary>
    public async Task<int> ApplyJackpotOrdersAsync(CancellationToken cancellationToken)
    {
        var orders = new List<(long Id, long Stake, long Amount)>();
        await using (var pending = dataSource.CreateCommand("SELECT o.id, o.stake, o.amount FROM game.trenduoi_jackpot_order AS o WHERE o.status = 1 ORDER BY o.id"))
        await using (var reader = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                orders.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        var done = 0;
        foreach (var (id, stake, amount) in orders)
        {
            await EnsureSeededAsync(stake, cancellationToken).ConfigureAwait(false);
            var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            var pool = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, JackpotOwner(stake), cancellationToken).ConfigureAwait(false);
            var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"td:jar:{id}:{amount}"));
            try
            {
                var posted = await WithSameKeyAsync(
                        ct => ledger.PostWithinLockedAsync(
                            key,
                            TransactionKind.Transfer,
                            null,
                            string.Create(CultureInfo.InvariantCulture, $"{id}|{stake}|{amount}"),
                            [house, pool],
                            async (context, balances, inner) =>
                            {
                                var moved = amount - balances[pool];
                                await using var update = context.CreateCommand(
                                    "UPDATE game.trenduoi_jackpot_order SET status = 2, moved = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1 AND amount = $3");
                                update.Parameters.Add(Bigint(id));
                                update.Parameters.Add(Bigint(moved));
                                update.Parameters.Add(Bigint(amount));
                                if (await update.ExecuteNonQueryAsync(inner).ConfigureAwait(false) != 1 || moved == 0)
                                {
                                    // Gone, changed, or nothing to move: no ledger transaction. An order that holds already is closed below.
                                    throw new StaleSessionException();
                                }

                                return (IEnumerable<Posting>)[new Posting(house, -moved), new Posting(pool, moved)];
                            },
                            ct),
                        cancellationToken)
                    .ConfigureAwait(false);
                done += posted.Status == PostingStatus.Applied ? 1 : 0;
            }
            catch (StaleSessionException)
            {
                await using var close = dataSource.CreateCommand(
                    $"""
                    UPDATE game.trenduoi_jackpot_order AS o
                       SET status = 2, moved = 0, done_at = clock_timestamp()
                      FROM ledger.account AS a
                     WHERE o.id = $1 AND o.status = 1 AND o.amount = $2
                       AND a.kind = {(short)AccountKind.JackpotReal} AND a.owner_id = {TrenDuoiOptions.JackpotOwnerBase} + o.stake AND a.balance = o.amount
                    """);
                close.Parameters.Add(Bigint(id));
                close.Parameters.Add(Bigint(amount));
                await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return done;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player's open session as a socket asking for the game (1500) is shown it — and that socket holds it from now on, in
    /// one statement: only what was shown may be guessed on. Null: no open session.
    /// </summary>
    public async Task<TrenDuoiView?> ClaimAsync(long playerId, Guid watch, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var claim = new NpgsqlCommand(
            $"""
            UPDATE game.trenduoi_session AS s
               SET watch_token = $2
             WHERE s.player_id = $1 AND s.status = {(short)TrenDuoiStatus.Open}
            RETURNING s.id, s.stake, s.credit, s.current_card, s.step,
                      greatest(0, ceil(extract(epoch FROM s.deadline_at - clock_timestamp()))::bigint * 1000)
            """,
            connection);
        claim.Parameters.Add(Bigint(playerId));
        claim.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = watch });
        long id;
        long stake;
        long credit;
        Card current;
        int step;
        long remaining;
        await using (var reader = await claim.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            id = reader.GetInt64(0);
            stake = reader.GetInt64(1);
            credit = reader.GetInt64(2);
            current = new Card(reader.GetInt16(3));
            step = reader.GetInt32(4);
            remaining = reader.GetInt64(5);
        }

        var cards = new List<int>(step + 1);
        await using var steps = new NpgsqlCommand("SELECT t.card FROM game.trenduoi_step AS t WHERE t.session_id = $1 ORDER BY t.step", connection);
        steps.Parameters.Add(Bigint(id));
        await using (var reader = await steps.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cards.Add(reader.GetInt16(0));
            }
        }

        return new TrenDuoiView(
            id,
            stake,
            credit,
            cards,
            Paytable.Paid(credit, current, Direction.Up),
            Paytable.Paid(credit, current, Direction.Down),
            remaining,
            SessionRules.AtCeiling(credit, current, options.MaxCredit),
            step);
    }

    /// <summary>
    /// The five jackpots, smallest stake first: the balance of each account — the seed for one not seeded yet, so the client's
    /// list (which must hold all five the first time, TrenDuoiGameView.ts:486-513) is whole from the first read.
    /// </summary>
    public async Task<IReadOnlyList<TrenDuoiPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT j.stake, coalesce(nullif(a.balance, 0), j.seed)
              FROM game.trenduoi_jackpot AS j
              LEFT JOIN ledger.account AS a ON a.kind = {(short)AccountKind.JackpotReal} AND a.owner_id = {TrenDuoiOptions.JackpotOwnerBase} + j.stake
             ORDER BY j.stake
            """);
        var pools = new List<TrenDuoiPool>(5);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new TrenDuoiPool(reader.GetInt64(0), reader.GetInt64(1)));
        }

        return pools;
    }

    /// <summary>
    /// Where the sessions held by these sockets stand, the newest of each player, ended too (for <paramref name="endedWithin"/>):
    /// what a host compares with what it told them, whoever moved them — another host's sweep included.
    /// </summary>
    public async Task<IReadOnlyList<TrenDuoiPosition>> ReadPositionsAsync(IReadOnlyCollection<Guid> watches, TimeSpan endedWithin, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.player_id, s.watch_token, s.id, s.status, s.step, s.stake, s.credit, t.card, t.jackpot
              FROM game.trenduoi_session AS s
              JOIN game.trenduoi_step AS t ON t.session_id = s.id AND t.step = s.step
             WHERE s.watch_token = ANY($1)
               AND (s.status = {(short)TrenDuoiStatus.Open} OR s.ended_at > clock_timestamp() - $2 * interval '1 millisecond')
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = watches.ToArray() });
        command.Parameters.Add(Bigint(Milliseconds(endedWithin)));
        var positions = new List<TrenDuoiPosition>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var status = (TrenDuoiStatus)reader.GetInt16(3);
            var card = new Card(reader.GetInt16(7));
            var credit = reader.GetInt64(6);
            var lost = status == TrenDuoiStatus.Lost;
            var step = new TrenDuoiStep(
                reader.GetInt64(2),
                reader.GetInt64(5),
                card.Code,
                credit,
                lost ? 0 : Paytable.Paid(credit, card, Direction.Up),
                lost ? 0 : Paytable.Paid(credit, card, Direction.Down),
                lost,
                reader.IsDBNull(8) ? null : reader.GetInt64(8),
                !lost && SessionRules.AtCeiling(credit, card, options.MaxCredit),
                reader.GetInt32(4));
            positions.Add(new TrenDuoiPosition(reader.GetInt64(0), reader.GetGuid(1), step.SessionId, status, step.Number, step, credit));
        }

        return positions;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The row
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<SessionRow?> ReadRowAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.player_id, s.stake, s.status, s.step, s.credit, s.current_card, s.next_card, s.auto_dir, s.aces,
                   s.jackpot_won IS NOT NULL, s.watch_token,
                   clock_timestamp() < coalesce(s.ended_at, s.last_step_at) + $2 * interval '1 millisecond',
                   s.ended_at IS NOT NULL AND clock_timestamp() < s.ended_at + $3 * interval '1 millisecond',
                   clock_timestamp() >= s.deadline_at + $4 * interval '1 millisecond',
                   s.pop_order
              FROM game.trenduoi_session AS s
             WHERE s.id = $1
            """);
        command.Parameters.Add(Bigint(sessionId));
        command.Parameters.Add(Bigint(Milliseconds(options.Quiet)));
        command.Parameters.Add(Bigint(Milliseconds(options.StopRepeated)));
        command.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SessionRow(
                sessionId,
                reader.GetInt64(0),
                reader.GetInt64(1),
                (TrenDuoiStatus)reader.GetInt16(2),
                reader.GetInt32(3),
                reader.GetInt64(4),
                new Card(reader.GetInt16(5)),
                new Card(reader.GetInt16(6)),
                (Direction)reader.GetInt16(7),
                reader.GetInt16(8),
                reader.GetBoolean(9),
                reader.GetGuid(10),
                reader.GetBoolean(11),
                reader.GetBoolean(12),
                reader.GetBoolean(13),
                reader.IsDBNull(14) ? null : reader.GetInt64(14))
            : null;
    }

    /// <summary>
    /// The player's open session, if any: whether this very socket opened it within the quiet time (the same frame twice) —
    /// another socket's click has no answer on its way, and is shown the session. Null: none.
    /// </summary>
    private async Task<bool?> ReadOpenAgeAsync(long playerId, Guid watch, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.watch_token = $3 AND clock_timestamp() < s.started_at + $2 * interval '1 millisecond'
              FROM game.trenduoi_session AS s
             WHERE s.player_id = $1 AND s.status = {(short)TrenDuoiStatus.Open}
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Bigint(Milliseconds(options.Quiet)));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = watch });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is bool repeated ? repeated : null;
    }

    private async Task<long> NextSessionIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.trenduoi_session_id_seq')");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task EnsureLiveAsync(LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var login = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")})
            """);
        login.Parameters.Add(Bigint(loginId));
        login.Parameters.Add(Bigint(playerId));
        login.Parameters.Add(Timestamp(now));
        login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            throw new OpenRefusedException(TrenDuoiOpenRefusal.SessionEnded);
        }
    }

    /// <summary>
    /// The admin's pop order, taken by the session that opens for it, in the session's transaction: a bot's only, the order pending
    /// and of this stake. Two sessions for one order: the second finds it taken.
    /// </summary>
    private static async Task TakePopOrderAsync(LedgerTransactionContext context, long order, long sessionId, long playerId, long stake, CancellationToken cancellationToken)
    {
        await using (var bot = context.CreateCommand("SELECT p.kind = 2 FROM identity.player AS p WHERE p.id = $1"))
        {
            bot.Parameters.Add(Bigint(playerId));
            if (await bot.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new OpenRefusedException(TrenDuoiOpenRefusal.NotAllowed);
            }
        }

        await using var take = context.CreateCommand(
            "UPDATE game.trenduoi_pop_order SET status = 2, session_id = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1 AND stake = $3");
        take.Parameters.Add(Bigint(order));
        take.Parameters.Add(Bigint(sessionId));
        take.Parameters.Add(Bigint(stake));
        if (await take.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new OpenRefusedException(TrenDuoiOpenRefusal.PopOrderGone);
        }
    }

    private async Task InsertSessionAsync(
        LedgerTransactionContext context,
        long id,
        long playerId,
        long loginId,
        long stake,
        SessionState state,
        Card next,
        Direction auto,
        Guid watch,
        DateOnly day,
        long? popOrder,
        CancellationToken cancellationToken)
    {
        await using (var insert = context.CreateCommand(
            $"""
            INSERT INTO game.trenduoi_session (id, game_id, player_id, login_id, stake, credit, current_card, next_card, auto_dir, aces, watch_token, deadline_at, business_day, pop_order)
            SELECT $1, {TrenDuoiOptions.GameId}, $2, $3, $4, $4, $5, $6, $7, $8, $9, clock_timestamp() + $10 * interval '1 millisecond', $11, $12
             WHERE {GameSwitchStore.IsOpen(TrenDuoiOptions.GameId.ToString(CultureInfo.InvariantCulture))}
            """))
        {
            insert.Parameters.Add(Bigint(id));
            insert.Parameters.Add(Bigint(playerId));
            insert.Parameters.Add(Bigint(loginId));
            insert.Parameters.Add(Bigint(stake));
            insert.Parameters.Add(Smallint((short)state.Current.Code));
            insert.Parameters.Add(Smallint((short)next.Code));
            insert.Parameters.Add(Smallint((short)auto));
            insert.Parameters.Add(Smallint((short)state.Aces));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = watch });
            insert.Parameters.Add(Bigint(Milliseconds(options.Turn)));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
            insert.Parameters.Add(NullableBigint(popOrder));
            if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new OpenRefusedException(TrenDuoiOpenRefusal.Closed);
            }
        }

        await using var step = context.CreateCommand(
            "INSERT INTO game.trenduoi_step (session_id, step, direction, drawn_card, card, credit_before, credit_after) VALUES ($1, 0, 0, $2, $2, $3, $3)");
        step.Parameters.Add(Bigint(id));
        step.Parameters.Add(Smallint((short)state.Current.Code));
        step.Parameters.Add(Bigint(stake));
        await step.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The ledger's "retry with the SAME key" (<see cref="ILedger"/>; CLAUDE.md rule 10): a few times, the same request. Still
    /// not known: the exception goes to the caller, who tells the player nothing happened that it does not know of, and reads
    /// the session — the row is the only thing that says whether the move applied.
    /// </summary>
    private async Task<PostingResult> WithSameKeyAsync(Func<CancellationToken, Task<PostingResult>> post, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await post(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < UnknownOutcomeAttempts && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                await Task.Delay(UnknownOutcomePause, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static long Milliseconds(TimeSpan span) => (long)span.TotalMilliseconds;

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter NullableBigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trên Dưới session {SessionId} step {Step}: another attempt of this move applied first, under its own draw of the next card (transaction {TransactionId}); that one stands")]
    private static partial void LogConflict(ILogger logger, long sessionId, int step, long transactionId);

    /// <summary>A session as a decision reads it. Inside this store only: it holds the next card.</summary>
    private sealed record SessionRow(
        long Id,
        long PlayerId,
        long Stake,
        TrenDuoiStatus Status,
        int Step,
        long Credit,
        Card Current,
        Card Next,
        Direction AutoDirection,
        int Aces,
        bool JackpotWon,
        Guid Watch,
        bool WithinQuiet,
        bool StoppedJustNow,
        bool IsDue,
        long? PopOrder);

    /// <summary>The session no longer stands where the decision read it: the work rolls back, the ledger applies nothing.</summary>
    private sealed class StaleSessionException : Exception;

    /// <summary>The session was refused before it wrote anything: the work rolls back, the ledger applies nothing.</summary>
    private sealed class OpenRefusedException(TrenDuoiOpenRefusal refusal) : Exception($"The session was refused: {refusal}.")
    {
        public TrenDuoiOpenRefusal Refusal { get; } = refusal;
    }

    private sealed class NoLever : ITrenDuoiCardLever
    {
        public static readonly NoLever Instance = new();

        public bool Steers => false;

        public Task<ShownCard> ChooseAsync(long playerId, Card current, Card stored, Direction direction, bool pop, CancellationToken cancellationToken) =>
            Task.FromResult(new ShownCard(stored, false));
    }
}

/// <summary>The card a guess shows: the one stored, unless a lever steered it (the step's row says so).</summary>
public readonly record struct ShownCard(Card Card, bool Steered, long? OverrideId = null);

/// <summary>
/// The admin's levers on a step's card (docs/THIET-KE-TREN-DUOI.md §9). The stored card never changes: a lever shows another in
/// its place. Failing to read a lever means the stored card (CLAUDE.md rule 16): its implementation never throws for that.
/// </summary>
public interface ITrenDuoiCardLever
{
    /// <summary>Whether the levers act at all: only while public sign-up is closed (the lab gate). A bot's pop needs them.</summary>
    bool Steers { get; }

    /// <param name="pop">The session was opened for the admin's order that a bot pop the jackpot, and has not popped it yet.</param>
    Task<ShownCard> ChooseAsync(long playerId, Card current, Card stored, Direction direction, bool pop, CancellationToken cancellationToken);
}
