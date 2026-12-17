using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Tables;

// The card tables' second money model, the TABLE STACK (docs/THIET-KE-VI-BAN.md, approved 2026-10-26; V050): a seat's
// chips are its player's table stack, across rounds. Five money moves, each ONE database transaction:
//   T1 the buy-in        main → stack: a ledger transaction under the sitting's n-th key (BuyInAsync);
//   T2 the deal          NO posting: the round and each seat's chips at the deal, written under the stacks' locks (HoldAsync);
//   T3 the settlement    ONE ledger transaction between the stacks of the round's seats and the rake (SettleAsync) — or,
//                        when no chip moves at all, the round's row alone, under the same locks;
//   the void             NO coin moves: the round's row moves to voided (VoidAsync);
//   T4 the cash-out      stack → main, the WHOLE stack under the lock, under the sitting's key — in the transaction that
//                        ends the sitting (EndSeatAsync), or later for a stack a round still held then (the sweeps).
// What keeps it right is where the hold model's is: the keys, the rows' conditional moves, the locks — and B2 of the design:
// while a round playing or quarantined holds a player's chips, T1 and T4 are refused UNDER THE LOCK of that player's stack,
// so nothing but the round's own T3 ever moves those chips; B3: T3 finds every stack EXACTLY at its chips of the deal.
public sealed partial class CardTableStore
{
    /// <summary>The idempotency key of buy-in <paramref name="number"/> of the sitting <paramref name="seatRowId"/>.</summary>
    public static IdempotencyKey BuyInKey(long seatRowId, int number) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-buyin:{seatRowId}:{number}"));

    /// <summary>The idempotency key of the cash-out of the sitting <paramref name="seatRowId"/>: one a sitting, ever.</summary>
    public static IdempotencyKey CashOutKey(long seatRowId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-cashout:{seatRowId}"));

    /// <summary>How many stacks one pass of a cash-out sweep takes at most: the next pass takes the rest.</summary>
    private const int StackSweepPage = 200;

    private static LedgerReference StackRoundReferenceOf(long roundId) => new(LedgerReferenceKind.TableStackRound, roundId);

    private static LedgerReference SittingReferenceOf(long seatRowId) => new(LedgerReferenceKind.CardSeat, seatRowId);

    // ---------------------------------------------------------------------------------------------------------------------
    // T2 — the deal: no posting
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The deal of a table-stack round (<see cref="ITableMoney.HoldAsync"/>, <see cref="CardMoneyModel.TableStack"/>): a
    /// refusal is remembered for its round id exactly as a hold's is — the transaction that examined it rolls back, and
    /// the refusal is committed under the id's answer on its own.
    /// </summary>
    private async Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldStackWithinAsync(HoldRequest request, CancellationToken cancellationToken)
    {
        var accounts = await HoldAccountsAsync([.. request.Seats.Select(seat => seat.PlayerId)], cancellationToken).ConfigureAwait(false);
        var intent = SHA256.HashData(Encoding.UTF8.GetBytes(HoldIntent(request)));

        // The application's clock, as every path of the live-login predicate (LoginStateSql): read once, the same at every lap.
        var now = time.GetUtcNow();
        for (var lap = 0; ; lap++)
        {
            try
            {
                return await DealStacksAsync(request, accounts, intent, now, cancellationToken).ConfigureAwait(false);
            }
            catch (HoldRefusedException refused)
            {
                if (refused.Remembered)
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(refused.Why);
                }

                if (BeforeARefusalIsRemembered is { } injected)
                {
                    await injected(request.RoundId, cancellationToken).ConfigureAwait(false);
                }

                switch (await RememberRefusalAsync(request.RoundId, refused.Why, intent, cancellationToken).ConfigureAwait(false))
                {
                    case { Conflicting: true }:
                        return new MoneyOutcome<HeldRound, HoldRefusal>.Conflict(AppliedTransactionId: 0);
                    case { Refusal: { } answered }:
                        return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(answered);
                    default:
                        break;
                }

                // Another attempt of the id applied the deal between this one's rollback and its refusal: the id is
                // asked again, and answers what it holds.
                if (lap > 0)
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Unknown(UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
                }
            }
        }
    }

    /// <summary>
    /// ONE attempt of a table-stack deal, in ONE transaction: the round id's answer is claimed FIRST, with the deal's
    /// intent (the key: no ledger transaction keeps one); every seat's table stack is locked (ascending, the ledger's own
    /// lock) and read; the table is latched and everything checked in the contract's order; the round and its seats are
    /// written, each seat holding its chips; and the COMMIT is never cancelled.
    /// </summary>
    private async Task<MoneyOutcome<HeldRound, HoldRefusal>> DealStacksAsync(
        HoldRequest request, Dictionary<long, SeatAccounts> accounts, byte[] intent, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        NpgsqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = Seconds(MoneyStatement) };

        ImmutableArray<SeatFunds> funds;
        try
        {
            // 1. THE KEY FIRST. Given up while it waited — on its budget, on a lock or statement timeout — it waited for
            //    ANOTHER attempt that holds the id's answer and may still commit: unknown, as the ledger's own claim of a key.
            bool claimed;
            try
            {
                claimed = await ClaimDealAsync(Command, request.RoundId, intent, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException
                                       || ex is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.QueryCanceled })
            {
                return new MoneyOutcome<HeldRound, HoldRefusal>.Unknown(UnknownOutcomeCause.KeyHeldByAnotherAttempt);
            }

            if (!claimed)
            {
                // Answered by an attempt that has committed: its refusal is repeated; a deal of this intent is a replay, of
                // another a conflict. A read of it that failed is "the key is answered, which way is not known".
                try
                {
                    return await AnsweredDealAsync(Command, request.RoundId, intent, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or TimeoutException || ex is NpgsqlException lost && DatabaseErrors.IsTransient(lost))
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Unknown(UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
                }
            }

            // 2. What each seat brings to the round: its table stack, LOCKED — a buy-in or a cash-out of it waits for this
            //    transaction, and then finds the round (B2; CLAUDE.md rule 11). The main balances only to show.
            var chips = await LockAsync(Command, request.Seats.Select(seat => accounts[seat.PlayerId].Stack), cancellationToken).ConfigureAwait(false);
            var mains = await ReadBalancesAsync(Command, request.Seats.Select(seat => accounts[seat.PlayerId].Main), cancellationToken).ConfigureAwait(false);
            funds = [.. request.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, mains[accounts[seat.PlayerId].Main], chips[accounts[seat.PlayerId].Stack]))];

            // 3. The table latched, then the contract's order: the switch, the table, every seat.
            var (gameOpen, tableOpen, found) = await CheckDealAsync(Command, request, now, cancellationToken).ConfigureAwait(false);
            if (!gameOpen)
            {
                throw new HoldRefusedException(new HoldRefusal.GameClosed(), remembered: false);
            }

            if (!tableOpen)
            {
                throw new HoldRefusedException(new HoldRefusal.TableNotOpen(), remembered: false);
            }

            var refused = ImmutableArray.CreateBuilder<SeatHoldRefusal>();
            foreach (var seat in request.Seats)
            {
                // B2 as T1 and T4 keep it: chips another round playing or quarantined holds are dealt into no round —
                // its settlement would find the stack moved under it (review rs-vb1, L5).
                var (seated, loginLive, held, mayPlay) = found[seat.Seat];
                SeatHoldFault? fault = !seated ? SeatHoldFault.NoOpenSeat
                    : !loginLive ? SeatHoldFault.LoginNotLive
                    : held ? SeatHoldFault.StrandedStack
                    : !mayPlay ? SeatHoldFault.GameBanned
                    : chips[accounts[seat.PlayerId].Stack] < request.Hold ? SeatHoldFault.CannotCover
                    : null;
                if (fault is { } why)
                {
                    refused.Add(new SeatHoldRefusal(seat.Seat, why));
                }
            }

            if (refused.Count > 0)
            {
                throw new HoldRefusedException(new HoldRefusal.Seats(refused.ToImmutable(), funds), remembered: false);
            }

            // 4. The round and its seats: each holds its chips, the round's hold is the largest of them (V050).
            await using (var insert = Command(StackDealInsertSql))
            {
                insert.Parameters.Add(Bigint(request.RoundId));
                insert.Parameters.Add(Bigint(request.TableId));
                insert.Parameters.Add(Smallint(request.GameId));
                insert.Parameters.Add(Smallint(request.Host.Slot));
                insert.Parameters.Add(Bigint(request.Host.Epoch));
                insert.Parameters.Add(Bigint(request.Stake));
                insert.Parameters.Add(Bigint(funds.Max(seat => seat.Chips)));
                insert.Parameters.Add(Smallint(request.Seats.Length));
                insert.Parameters.Add(Integer(request.RakeBasisPoints));
                insert.Parameters.Add(Integer(request.RulesVersion));
                insert.Parameters.Add(Json(request.Parameters));
                insert.Parameters.Add(Smallints(request.Seats.Select(seat => seat.Seat)));
                insert.Parameters.Add(Bigints(request.Seats.Select(seat => seat.PlayerId)));
                insert.Parameters.Add(Bigints(request.Seats.Select(seat => seat.LoginId)));
                insert.Parameters.Add(Bigints(funds.Select(seat => seat.Chips)));
                var written = await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                if (written != request.Seats.Length)
                {
                    throw new InvalidOperationException($"Round {request.RoundId}: {written} seat rows written for {request.Seats.Length} seats.");
                }
            }
        }
        catch (PostgresException refused) when (!DatabaseErrors.IsTransient(refused))
        {
            return InvalidOf<HeldRound, HoldRefusal>(refused);
        }

        return await CommitAsync<HeldRound, HoldRefusal>(transaction).ConfigureAwait(false)
            ?? new MoneyOutcome<HeldRound, HoldRefusal>.Applied(new HeldRound(funds), Replayed: false, TransactionId: 0);
    }

    private static async Task<bool> ClaimDealAsync(Func<string, NpgsqlCommand> command, long roundId, byte[] intent, CancellationToken cancellationToken)
    {
        await using var claim = command(
            """
            INSERT INTO game.card_hold_answer (round_id, applied, intent) VALUES ($1, true, $2)
            ON CONFLICT (round_id) DO NOTHING
            RETURNING round_id
            """);
        claim.Parameters.Add(Bigint(roundId));
        claim.Parameters.Add(Bytes(intent));
        return await claim.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long;
    }

    /// <summary>
    /// The round id was answered before — by a transaction that has committed (ON CONFLICT waited for it): a refusal of THIS
    /// intent is repeated, and a deal of this intent is a replay, read back from the rows it wrote; anything else under the
    /// id — another deal, refused or applied, or a hold of the other model, whose answer keeps no intent — is a conflict.
    /// </summary>
    private static async Task<MoneyOutcome<HeldRound, HoldRefusal>> AnsweredDealAsync(
        Func<string, NpgsqlCommand> command, long roundId, byte[] intent, CancellationToken cancellationToken)
    {
        bool applied;
        string? refusal;
        byte[]? stored;
        await using (var read = command("SELECT a.applied, a.refusal::text, a.intent FROM game.card_hold_answer AS a WHERE a.round_id = $1"))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round id {roundId} conflicted with an answer that is not there.");
            }

            applied = reader.GetBoolean(0);
            refusal = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(1);
            stored = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : (byte[])reader.GetValue(2);
        }

        if (stored is null || !stored.AsSpan().SequenceEqual(intent))
        {
            return new MoneyOutcome<HeldRound, HoldRefusal>.Conflict(AppliedTransactionId: 0);
        }

        if (!applied)
        {
            throw new HoldRefusedException(
                DecodeRefusal(refusal ?? throw new InvalidOperationException($"Round id {roundId} is answered refused with no reason.")),
                remembered: true);
        }

        // A replay: each seat's chips as the deal wrote them, and its main balance as it is now (to show only).
        var seats = ImmutableArray.CreateBuilder<SeatFunds>();
        await using (var dealt = command(
            $"""
            SELECT s.seat, s.player_id, main.balance, s.hold
              FROM game.card_round_seat AS s
              JOIN ledger.account AS main ON main.kind = {(short)AccountKind.PlayerMain} AND main.owner_id = s.player_id AND main.asset = 1
             WHERE s.round_id = $1
             ORDER BY s.seat
            """))
        {
            dealt.Parameters.Add(Bigint(roundId));
            await using var reader = await dealt.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seats.Add(new SeatFunds(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        return seats.Count > 0
            ? new MoneyOutcome<HeldRound, HoldRefusal>.Applied(new HeldRound(seats.ToImmutable()), Replayed: true, TransactionId: 0)
            : throw new InvalidOperationException($"Round id {roundId} is answered applied with this deal's intent and has no seat.");
    }

    /// <summary>
    /// The table latched <c>FOR SHARE</c> — whoever closes it waits for this deal, and every deal after the close finds it
    /// closed — and, in ONE statement as a hold's (<c>HoldCheckSql</c>): the game's switch, the table under the host's
    /// epoch, each seat's open row, each seat's own live login — and whether a round playing or quarantined holds the
    /// seat's player (read after the stacks' locks, as T1 and T4 read it).
    /// </summary>
    private static async Task<(bool GameOpen, bool TableOpen, Dictionary<int, (bool Seated, bool LoginLive, bool Held, bool MayPlay)> Found)> CheckDealAsync(
        Func<string, NpgsqlCommand> command, HoldRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var gameOpen = false;
        var tableOpen = false;
        var found = new Dictionary<int, (bool Seated, bool LoginLive, bool Held, bool MayPlay)>(request.Seats.Length);
        await using (var check = command(StackDealCheckSql))
        {
            check.Parameters.Add(Smallint(request.GameId));
            check.Parameters.Add(Bigint(request.TableId));
            AddClaim(check.Parameters, request.Host);
            check.Parameters.Add(Smallints(request.Seats.Select(seat => seat.Seat)));
            check.Parameters.Add(Bigints(request.Seats.Select(seat => seat.PlayerId)));
            check.Parameters.Add(Bigints(request.Seats.Select(seat => seat.LoginId)));
            check.Parameters.Add(Timestamp(now));
            check.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            await using var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                gameOpen = reader.GetBoolean(0);
                tableOpen = reader.GetBoolean(1);
                found[reader.GetInt16(2)] = (reader.GetBoolean(3), reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6));
            }
        }

        return found.Count == request.Seats.Length
            ? (gameOpen, tableOpen, found)
            : throw new InvalidOperationException($"Round {request.RoundId}: the deal's check answered for {found.Count} seats of {request.Seats.Length}.");
    }

    // $1 game · $2 table · $3 slot · $4 epoch · $5 incarnation · $6 seats · $7 players · $8 logins · $9 now · $10 idle since.
    private static readonly string StackDealCheckSql = $"""
        WITH latched AS MATERIALIZED (
            SELECT t.status, t.host_slot, t.host_epoch
              FROM game.card_table AS t
             WHERE t.id = $2
               FOR SHARE
        )
        SELECT {GameSwitchStore.IsOpen("$1")},
               EXISTS (SELECT 1 FROM latched AS t WHERE t.status = 1 AND t.host_slot = $3 AND t.host_epoch = $4) AND {Fence("$3", "$4", "$5")},
               v.seat,
               EXISTS (SELECT 1 FROM game.card_seat AS s
                        WHERE s.table_id = $2 AND s.seat = v.seat AND s.player_id = v.player_id AND s.left_at IS NULL),
               live.id IS NOT NULL,
               {HeldByARound("v.player_id")},
               {PlayerRestrictionSql.MayPlay("v.player_id", "$1")}
          FROM unnest($6::smallint[], $7::bigint[], $8::bigint[]) AS v(seat, player_id, login_id)
          LEFT JOIN LATERAL (SELECT l.id
                               FROM identity.login AS l
                               JOIN identity.player AS p ON p.id = l.player_id
                              WHERE l.id = v.login_id AND l.player_id = v.player_id
                                AND {LoginStateSql.IsLive("$9", "$10")}) AS live ON true
        """;

    // $1 round · $2 table · $3 game · $4 slot · $5 epoch · $6 stake · $7 the largest chips · $8 seats dealt · $9 rate ·
    // $10 rules · $11 parameters · $12 seats · $13 players · $14 logins · $15 each seat's chips. The round of money model 2
    // and its seats in one statement; each seat's address and device copied from its login now.
    private const string StackDealInsertSql = """
        WITH round AS (
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters, money_model)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, 2)
            RETURNING id
        )
        INSERT INTO game.card_round_seat (round_id, seat, player_id, login_id, login_ip, device_id, hold)
        SELECT round.id, v.seat, v.player_id, v.login_id, l.ip, l.device_id, v.chips
          FROM round
         CROSS JOIN unnest($12::smallint[], $13::bigint[], $14::bigint[], $15::bigint[]) AS v(seat, player_id, login_id, chips)
          LEFT JOIN identity.login AS l ON l.id = v.login_id
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // T3 — the settlement: between the stacks
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The settlement of a table-stack round (<see cref="ITableMoney.SettleAsync"/>): ONE ledger transaction, the
    /// settlement's key, reference kind 9 — its stacks ±net, the rake to its pending account — written with the round's
    /// results, read back after its COMMIT on one path for a first application and a replay. A settlement that moves no
    /// chip at all has nothing to post: <see cref="SettleStillAsync"/>.
    /// </summary>
    private async Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleStackAsync(SettleRequest request, RoundFacts round, CancellationToken cancellationToken)
    {
        if (!request.Seats.IsDefault && request.Rake == 0 && request.Seats.All(seat => seat.Net == 0))
        {
            return await SettleStillAsync(request, round, cancellationToken).ConfigureAwait(false);
        }

        // The mains are locked too: the balance the settlement tells each seat (Liêng's rM) is read under the lock.
        var toLock = round.Seats.SelectMany(seat => new[] { seat.Main, seat.Stack }).ToList();
        if (request.Rake > 0)
        {
            toLock.Add(round.RakePending);
        }

        PostingResult? posted;
        MoneyOutcome<SettledRound, SettleRefusal>? outcome;
        try
        {
            (posted, outcome) = await PostAsync<SettledRound, SettleRefusal>(() => ledger.PostWithinLockedAsync(
                    SettleKey(request.RoundId),
                    TransactionKind.Settle,
                    StackRoundReferenceOf(request.RoundId),
                    SettleIntent(request),
                    toLock,
                    (context, balances, token) => SettleStackWorkAsync(context, balances, round, request, token),
                    cancellationToken))
                .ConfigureAwait(false);
        }
        catch (SettledApartException)
        {
            // Settled already — by a settlement that moved no chip, so no ledger key says so — and not by this request.
            return new MoneyOutcome<SettledRound, SettleRefusal>.Conflict(AppliedTransactionId: 0);
        }

        if (posted is null)
        {
            return outcome!;
        }

        var seats = await ReadSettledAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        return new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(seats), posted.Status == PostingStatus.AlreadyApplied, posted.TransactionId);
    }

    private static async Task<IEnumerable<Posting>> SettleStackWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        RoundFacts round,
        SettleRequest request,
        CancellationToken cancellationToken)
    {
        if (StackSettlementBrake(round, request, balances) is { } failed)
        {
            // As the hold model's: a round that is not this host's to settle is REFUSED, whatever its numbers — and one
            // settled already (its ledger key free: by a settlement that moved no chip) is another request's.
            var (status, ours) = await ReadRoundStandingAsync(context, request.RoundId, request.Host, locking: true, cancellationToken).ConfigureAwait(false);
            throw status == CardRoundStatus.Settled ? new SettledApartException()
                : StackSettleRefusalOf(status, ours) is { } why ? new RefusedException<SettleRefusal>(why)
                : new BrakedException(failed);
        }

        await MoveToSettledAsync(context.CreateCommand, round, request, balances, cancellationToken).ConfigureAwait(false);

        var postings = new List<Posting>(round.Seats.Length + 1);
        foreach (var seat in round.Seats)
        {
            var net = request.Seats.Single(row => row.Seat == seat.Seat).Net;
            if (net != 0)
            {
                postings.Add(new Posting(seat.Stack, net));
            }
        }

        if (request.Rake > 0)
        {
            postings.Add(new Posting(round.RakePending, request.Rake));
        }

        return postings;
    }

    /// <summary>
    /// THE SETTLEMENT THAT MOVES NO CHIP (every net 0, no rake — a pot that went back to whoever put it in): the ledger
    /// takes no transaction without entries, so ONE transaction of its own, as a deal's — the round's accounts LOCKED as a
    /// settlement locks them, the same brake, the round moved to settled under the host's fence with its results, the
    /// COMMIT never cancelled. Its key is the round's row: found settled, the request is a replay when the row holds
    /// exactly what it states (transaction id 0), a conflict otherwise.
    /// </summary>
    private async Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleStillAsync(SettleRequest request, RoundFacts round, CancellationToken cancellationToken)
    {
        var replayed = false;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false))
        {
            NpgsqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = Seconds(MoneyStatement) };
            try
            {
                var balances = await LockAsync(Command, round.Seats.SelectMany(seat => new[] { seat.Main, seat.Stack }), cancellationToken).ConfigureAwait(false);
                var failed = StackSettlementBrake(round, request, balances);
                if (failed is null)
                {
                    try
                    {
                        await MoveToSettledAsync(Command, round, request, balances, cancellationToken).ConfigureAwait(false);
                    }
                    catch (SettledApartException)
                    {
                        replayed = true;
                    }
                }
                else
                {
                    var (status, ours) = await ReadRoundStandingAsync(Command, request.RoundId, request.Host, locking: true, cancellationToken).ConfigureAwait(false);
                    if (status != CardRoundStatus.Settled)
                    {
                        return StackSettleRefusalOf(status, ours) is { } why
                            ? new MoneyOutcome<SettledRound, SettleRefusal>.Refused(why)
                            : new MoneyOutcome<SettledRound, SettleRefusal>.Invalid(failed);
                    }

                    replayed = true;
                }

                if (replayed && !await SettledAsAskedAsync(Command, request, cancellationToken).ConfigureAwait(false))
                {
                    return new MoneyOutcome<SettledRound, SettleRefusal>.Conflict(AppliedTransactionId: 0);
                }
            }
            catch (RefusedException<SettleRefusal> refused)
            {
                return new MoneyOutcome<SettledRound, SettleRefusal>.Refused(refused.Why);
            }
            catch (PostgresException refused) when (!DatabaseErrors.IsTransient(refused))
            {
                return InvalidOf<SettledRound, SettleRefusal>(refused);
            }

            if (!replayed && await CommitAsync<SettledRound, SettleRefusal>(transaction).ConfigureAwait(false) is { } unanswered)
            {
                return unanswered;
            }
        }

        // Applied — by this call or before it: ONE path for both, the rows read back after the COMMIT.
        var seats = await ReadSettledAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        return new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(seats), replayed, TransactionId: 0);
    }

    /// <summary>
    /// ONE statement, on the settlement's transaction: the round moves from playing to settled under the host's fence and
    /// takes its results; each seat its net, rake, main balance as the lock found it, chips after it and turns. Not there
    /// to be moved: refused for what it is now — or <see cref="SettledApartException"/>, when it is settled already.
    /// </summary>
    private static async Task MoveToSettledAsync(
        Func<string, NpgsqlCommand> command, RoundFacts round, SettleRequest request, IReadOnlyDictionary<AccountId, long> balances, CancellationToken cancellationToken)
    {
        var bySeat = request.Seats.ToDictionary(seat => seat.Seat);
        var written = new List<(int Seat, long PlayerId, long Hold)>(round.Seats.Length);
        (long Hold, int Dealt, int RakeBasisPoints)? moved = null;
        await using (var settle = command(StackSettleSql))
        {
            settle.CommandTimeout = Seconds(MoneyStatement);
            settle.Parameters.Add(Bigint(request.RoundId));
            AddClaim(settle.Parameters, request.Host);
            settle.Parameters.Add(Bigint(request.Collected));
            settle.Parameters.Add(Bigint(request.Rake));
            settle.Parameters.Add(Smallint(request.RecordFormat));
            settle.Parameters.Add(Bytes(request.Record));
            settle.Parameters.Add(Smallints(round.Seats.Select(seat => seat.Seat)));
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => bySeat[seat.Seat].Net)));
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => bySeat[seat.Seat].Rake)));

            // What 702 tells: the main balance the lock found (the settlement does not post on it) and the chips after it.
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => balances[seat.Main])));
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => checked(balances[seat.Stack] + bySeat[seat.Seat].Net))));
            settle.Parameters.Add(Integers(round.Seats.Select(seat => bySeat[seat.Seat].Turns)));
            settle.Parameters.Add(Integers(round.Seats.Select(seat => bySeat[seat.Seat].MachineTurns)));
            await using var reader = await settle.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                moved = (reader.GetInt64(0), reader.GetInt16(1), reader.GetInt32(2));
                if (!await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false))
                {
                    written.Add((reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5)));
                }
            }
        }

        if (moved is not { } facts)
        {
            // Not there to be moved: voided or quarantined meanwhile, the claim no longer holds the round's slot — or
            // settled, which only a settlement that moved no chip leaves without a ledger key.
            var (status, ours) = await ReadRoundStandingAsync(command, request.RoundId, request.Host, locking: false, cancellationToken).ConfigureAwait(false);
            throw status == CardRoundStatus.Settled
                ? new SettledApartException()
                : new RefusedException<SettleRefusal>(
                    StackSettleRefusalOf(status, ours)
                    ?? throw new InvalidOperationException($"Round {request.RoundId} is playing under this host's claim, and its settlement moved no row."));
        }

        // What was paid by is what the transaction itself read: the facts read before it are only compared with that.
        if (facts != (round.Hold, round.Dealt, round.RakeBasisPoints)
            || !written.Order().SequenceEqual(round.Seats.Select(seat => (seat.Seat, seat.PlayerId, seat.Hold)).Order()))
        {
            throw new InvalidOperationException($"Round {request.RoundId} is not what was read before its settlement: a round's facts never change.");
        }
    }

    /// <summary>A table-stack round found not playing, or not this host's — as <c>SettleRefusalOf</c>, without its "settled": a settlement that moved no chip leaves none in the ledger.</summary>
    private static SettleRefusal? StackSettleRefusalOf(CardRoundStatus status, bool ours) => status switch
    {
        CardRoundStatus.Playing => ours ? null : SettleRefusal.Fenced,
        CardRoundStatus.Voided => SettleRefusal.RoundVoided,
        CardRoundStatus.Quarantined => SettleRefusal.RoundQuarantined,
        _ => null,
    };

    /// <summary>The round, found settled, holds exactly what <paramref name="request"/> states — its host, its results, its record: a replay.</summary>
    private static async Task<bool> SettledAsAskedAsync(Func<string, NpgsqlCommand> command, SettleRequest request, CancellationToken cancellationToken)
    {
        var stored = new List<(int Seat, long Net, long Rake, int Turns, int MachineTurns)>();
        var same = true;
        await using (var read = command(
            $"""
            SELECT r.host_slot = $2 AND r.host_epoch = $3 AND r.collected = $4 AND r.rake = $5 AND r.record_format = $6 AND r.record = $7,
                   s.seat, s.net, s.rake, s.turns, s.machine_turns
              FROM game.card_round AS r
              JOIN game.card_round_seat AS s ON s.round_id = r.id
             WHERE r.id = $1 AND r.status = {(short)CardRoundStatus.Settled}
            """))
        {
            read.Parameters.Add(Bigint(request.RoundId));
            read.Parameters.Add(Smallint(request.Host.Slot));
            read.Parameters.Add(Bigint(request.Host.Epoch));
            read.Parameters.Add(Bigint(request.Collected));
            read.Parameters.Add(Bigint(request.Rake));
            read.Parameters.Add(Smallint(request.RecordFormat));
            read.Parameters.Add(Bytes(request.Record));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                same &= reader.GetBoolean(0);
                stored.Add((reader.GetInt16(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt32(5)));
            }
        }

        // A round of the table stack is never paid by the house (ck_card_round_house_paid): a request that has it pay one states
        // what no settled round of the stack holds — never its replay.
        return request.HousePaid == 0
            && same
            && stored.Count > 0
            && stored.Order().SequenceEqual(request.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake, seat.Turns, seat.MachineTurns)).Order());
    }

    // $1 round · $2 slot · $3 epoch · $4 incarnation · $5 collected · $6 rake · $7 record format · $8 record · $9 seats ·
    // $10 nets · $11 rakes · $12 main balances · $13 chips after · $14 turns · $15 machine turns. As SettleSql, for a round of
    // money model 2: each seat's chips after it beside the main balance its lock found.
    private static readonly string StackSettleSql = $"""
        WITH moved AS (
            UPDATE game.card_round AS r
               SET status = {(short)CardRoundStatus.Settled}, ended_at = clock_timestamp(),
                   collected = $5, rake = $6, record_format = $7, record = $8
             WHERE r.id = $1 AND r.status = {(short)CardRoundStatus.Playing} AND r.money_model = {(short)CardMoneyModel.TableStack}
               AND r.host_slot = $2 AND r.host_epoch = $3 AND {Fence("$2", "$3", "$4")}
            RETURNING r.id, r.hold, r.dealt, r.rake_bp
        ), written AS (
            UPDATE game.card_round_seat AS s
               SET net = v.net, rake = v.rake, balance_after = v.balance_after, chips_after = v.chips_after,
                   turns = v.turns, machine_turns = v.machine_turns
              FROM moved,
                   unnest($9::smallint[], $10::bigint[], $11::bigint[], $12::bigint[], $13::bigint[], $14::integer[], $15::integer[])
                       AS v(seat, net, rake, balance_after, chips_after, turns, machine_turns)
             WHERE s.round_id = moved.id AND s.seat = v.seat
            RETURNING s.seat, s.player_id, s.hold
        )
        SELECT m.hold, m.dealt, m.rake_bp, w.seat, w.player_id, w.hold
          FROM moved AS m
          LEFT JOIN written AS w ON true
        """;

    /// <summary>
    /// THE BRAKE of a table-stack settlement: the hold model's (<c>SettlementBrake</c>), a seat's hold being ITS chips at the
    /// deal — with every locked stack EXACTLY its chips at the deal (B3: no coin of it moved under the round; "at least"
    /// would let a buy-in slipped under the round be paid out by it), and the rake's base within Σ chips − the least of
    /// them. Pure: the round's facts, the request, the balances the lock found.
    /// </summary>
    private static string? StackSettlementBrake(RoundFacts round, SettleRequest request, IReadOnlyDictionary<AccountId, long> balances)
    {
        if (request.Seats.IsDefault
            || request.Seats.Length != round.Seats.Length
            || !request.Seats.Select(seat => seat.Seat).Order().SequenceEqual(round.Seats.Select(seat => seat.Seat).Order()))
        {
            return "the request does not name every seat of the deal once";
        }

        // A round of the table stack is between its seats alone: the house pays nothing into it (docs/cong/go88/HOP-DONG-CAO-RUA.md
        // §18.1, I3), and its postings have no leg for the house's capital.
        if (request.HousePaid != 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the house would pay {request.HousePaid} into a round of the table stack");
        }

        Int128 nets = 0;
        Int128 rakes = 0;
        foreach (var seat in round.Seats)
        {
            var result = request.Seats.Single(row => row.Seat == seat.Seat);
            if (balances[seat.Stack] != seat.Hold)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the table stack of seat {seat.Seat} holds {balances[seat.Stack]}, not its chips at the deal, {seat.Hold}");
            }

            if (result.Net < -seat.Hold)
            {
                return string.Create(CultureInfo.InvariantCulture, $"seat {seat.Seat} would lose {-(Int128)result.Net}, more than its chips at the deal, {seat.Hold}");
            }

            if (result.Rake < 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"seat {seat.Seat} pays a rake below zero");
            }

            nets += result.Net;
            rakes += result.Rake;
        }

        if (rakes != request.Rake)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the rake {request.Rake} is not the sum of the seats' rake, {rakes}");
        }

        if (nets + request.Rake != 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the nets and the rake sum to {nets + request.Rake}, not to zero");
        }

        // The rake's base is what the request SAYS, within what the OTHER seats brought: Σ chips − the least of them.
        var others = round.Seats.Aggregate(Int128.Zero, (sum, seat) => sum + seat.Hold) - round.Seats.Min(seat => seat.Hold);
        if (request.Collected < 0 || request.Collected > others)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the rake's base {request.Collected} is not within what the other seats brought, {others}");
        }

        return request.Rake < 0 || request.Rake > (Int128)request.Collected * round.RakeBasisPoints / 10_000
            ? string.Create(CultureInfo.InvariantCulture, $"the rake {request.Rake} is above {round.RakeBasisPoints} basis points of its base {request.Collected}")
            : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The void: no coin moves
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The void of a table-stack round (<see cref="ITableMoney.VoidAsync"/>): ONE transaction that posts nothing — the
    /// round moves from playing (or, by an operator's hand, quarantined) to voided on its row, the move that excludes its
    /// settlement; its seats are read inside it and each is left the words of a round whose chips are kept. A round found
    /// voided already is a replay; settled or quarantined, refused.
    /// </summary>
    private async Task<MoneyOutcome<VoidedRound, VoidRefusal>> VoidStackAsync(
        RoundFacts round, VoidReason reason, (string By, string Note)? byHand, CancellationToken cancellationToken)
    {
        var quarantinedToo = byHand is not null;
        ImmutableArray<SeatFunds> kept;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false))
        {
            NpgsqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = Seconds(MoneyStatement) };
            var seats = new List<(int Seat, long PlayerId, long Hold)>(round.Seats.Length);
            try
            {
                await using (var move = Command(VoidSql))
                {
                    move.Parameters.Add(Bigint(round.Id));
                    move.Parameters.Add(Smallint((short)reason));
                    move.Parameters.Add(Text(TableNotices.RoundVoidedChipsKept));
                    move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = quarantinedToo });
                    move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = byHand is { } who ? who.By : DBNull.Value });
                    move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = byHand is { } why ? why.Note : DBNull.Value });
                    await using var reader = await move.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        seats.Add((reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2)));
                    }
                }

                if (seats.Count == 0)
                {
                    // Not there to be moved. Voided: a void is a void, whoever did it (the hold model's void has one intent
                    // for every voider) — a replay. Settled or quarantined: refused, as the hold model's.
                    var (status, _) = await ReadRoundStandingAsync(Command, round.Id, host: null, locking: false, cancellationToken).ConfigureAwait(false);
                    if (status != CardRoundStatus.Voided)
                    {
                        return VoidRefusalOf(round.Id, status, quarantinedToo) is { } refused
                            ? new MoneyOutcome<VoidedRound, VoidRefusal>.Refused(refused)
                            : throw new InvalidOperationException($"Round {round.Id} is playing, and its void moved no row.");
                    }

                    return new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(
                        new VoidedRound(await KeptAsync(Command, round, cancellationToken).ConfigureAwait(false)), Replayed: true, TransactionId: 0);
                }

                if (!seats.Order().SequenceEqual(round.Seats.Select(seat => (seat.Seat, seat.PlayerId, seat.Hold)).Order()))
                {
                    throw new InvalidOperationException($"Round {round.Id} is not what was read before its void: a round's seats never change.");
                }

                kept = await KeptAsync(Command, round, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException refused) when (!DatabaseErrors.IsTransient(refused))
            {
                return InvalidOf<VoidedRound, VoidRefusal>(refused);
            }

            if (await CommitAsync<VoidedRound, VoidRefusal>(transaction).ConfigureAwait(false) is { } unanswered)
            {
                return unanswered;
            }
        }

        return new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(new VoidedRound(kept), Replayed: false, TransactionId: 0);
    }

    /// <summary>Each seat's main balance and table stack as this transaction reads them: no coin moved — to show only.</summary>
    private static async Task<ImmutableArray<SeatFunds>> KeptAsync(Func<string, NpgsqlCommand> command, RoundFacts round, CancellationToken cancellationToken)
    {
        var balances = await ReadBalancesAsync(command, round.Seats.SelectMany(seat => new[] { seat.Main, seat.Stack }), cancellationToken).ConfigureAwait(false);
        return [.. round.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, balances[seat.Main], balances[seat.Stack]))];
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // T1 — the buy-in
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<MoneyOutcome<BoughtIn, BuyInRefusal>> BuyInAsync(BuyInRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Host);
        if (request.Amount <= 0 || request.Amount > MoneyLimits.MaxAbsoluteAmount || request.Number < 0 || request.Least <= 0
            || request.Most < request.Least || request.Most > MoneyLimits.MaxAbsoluteAmount || request.Seat is < 0 or >= MostSeats
            || request.SeatRowId <= 0 || request.PlayerId <= 0)
        {
            throw new ArgumentException("A buy-in of nothing, of more than a frame carries, of a negative number, with limits that cannot be, or at a place no table has.", nameof(request));
        }

        return await WithinBudgetAsync<BoughtIn, BuyInRefusal>(budget => BuyInWithinAsync(request, budget), cancellationToken).ConfigureAwait(false);
    }

    private async Task<MoneyOutcome<BoughtIn, BuyInRefusal>> BuyInWithinAsync(BuyInRequest request, CancellationToken cancellationToken)
    {
        var pair = (await HoldAccountsAsync([request.PlayerId], cancellationToken).ConfigureAwait(false))[request.PlayerId];
        var key = BuyInKey(request.SeatRowId, request.Number);
        var intent = BuyInIntent(request);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(intent));
        for (var lap = 0; ; lap++)
        {
            try
            {
                var (posted, outcome) = await PostAsync<BoughtIn, BuyInRefusal>(() => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.TableBuyIn,
                        SittingReferenceOf(request.SeatRowId),
                        intent,
                        [pair.Main, pair.Stack],
                        (context, balances, token) => BuyInWorkAsync(context, balances, request, hash, pair, token),
                        cancellationToken))
                    .ConfigureAwait(false);
                if (posted is null)
                {
                    return outcome!;
                }

                // Applied by this call or by an earlier attempt: the chips and the balance its entries left, on both paths.
                var after = posted.Entries.ToDictionary(entry => entry.Account, entry => entry.BalanceAfter);
                return new MoneyOutcome<BoughtIn, BuyInRefusal>.Applied(
                    new BoughtIn(after[pair.Stack], after[pair.Main]), posted.Status == PostingStatus.AlreadyApplied, posted.TransactionId);
            }
            catch (BuyInConflictException)
            {
                // (sitting, n) is answered — refused — for ANOTHER buy-in: never that answer for this one (CLAUDE.md rule 3).
                return new MoneyOutcome<BoughtIn, BuyInRefusal>.Conflict(AppliedTransactionId: 0);
            }
            catch (BuyInRefusedException refused)
            {
                if (refused.Remembered)
                {
                    return new MoneyOutcome<BoughtIn, BuyInRefusal>.Refused(refused.Why);
                }

                // A REFUSAL IS REMEMBERED FOR ITS KEY, as a hold's: committed under the buy-in's answer, on its own.
                switch (await RememberBuyInRefusalAsync(request.SeatRowId, request.Number, refused.Why, hash, cancellationToken).ConfigureAwait(false))
                {
                    case { Conflicting: true }:
                        return new MoneyOutcome<BoughtIn, BuyInRefusal>.Conflict(AppliedTransactionId: 0);
                    case { Refusal: { } answered }:
                        return new MoneyOutcome<BoughtIn, BuyInRefusal>.Refused(answered);
                    default:
                        break;
                }

                if (lap > 0)
                {
                    return new MoneyOutcome<BoughtIn, BuyInRefusal>.Unknown(UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
                }
            }
        }
    }

    /// <summary>
    /// The buy-in's statements, on the ledger's open transaction, AFTER its key was claimed and the player's main account
    /// and table stack were locked: the buy-in's answer is claimed, the table latched, everything checked in the
    /// contract's order — and only then are its postings returned. A refusal throws: everything rolls back.
    /// </summary>
    private static async Task<IEnumerable<Posting>> BuyInWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        BuyInRequest request,
        byte[] intent,
        SeatAccounts pair,
        CancellationToken cancellationToken)
    {
        bool claimed;
        short? remembered;
        byte[]? stored;
        bool gameOpen;
        bool tableOpen;
        bool stackModel;
        bool sitting;
        bool inRound;
        await using (var check = context.CreateCommand(BuyInCheckSql))
        {
            check.CommandTimeout = Seconds(MoneyStatement);
            check.Parameters.Add(Bigint(request.SeatRowId));
            check.Parameters.Add(Integer(request.Number));
            check.Parameters.Add(Bigint(request.TableId));
            check.Parameters.Add(Smallint(request.GameId));
            AddClaim(check.Parameters, request.Host);
            check.Parameters.Add(Smallint(request.Seat));
            check.Parameters.Add(Bigint(request.PlayerId));
            check.Parameters.Add(Bytes(intent));
            await using var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Sitting {request.SeatRowId}: the buy-in's check returned no row.");
            }

            claimed = reader.GetBoolean(0);
            remembered = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(1);
            stored = await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : (byte[])reader.GetValue(7);
            gameOpen = reader.GetBoolean(2);
            tableOpen = reader.GetBoolean(3);
            stackModel = reader.GetBoolean(4);
            sitting = reader.GetBoolean(5);
            inRound = reader.GetBoolean(6);
        }

        if (!claimed)
        {
            // The buy-in's answer is there already — and is not "applied": an applied buy-in holds the ledger's key, and
            // this transaction has just claimed that key. A refusal, then: whatever this attempt would find, n is spent —
            // for THIS buy-in; one that states anything else is another under the same number.
            if (remembered is null)
            {
                (remembered, stored) = await ReadRememberedBuyInAsync(context, request.SeatRowId, request.Number, cancellationToken).ConfigureAwait(false);
            }

            if (stored is null || !stored.AsSpan().SequenceEqual(intent))
            {
                throw new BuyInConflictException();
            }

            throw new BuyInRefusedException(
                (BuyInRefusal)(remembered ?? throw new InvalidOperationException(
                    $"Buy-in {request.Number} of sitting {request.SeatRowId} is answered 'applied' and the ledger does not hold its key: the two were written apart.")),
                remembered: true);
        }

        if (!stackModel)
        {
            throw new InvalidOperationException($"Game {request.GameId} is not of the table-stack model: nothing is bought in at its tables.");
        }

        // The contract's order: the switch, the table, the sitting, the round — then the numbers, as the lock found them.
        var chips = balances[pair.Stack];
        BuyInRefusal? refused = !gameOpen ? BuyInRefusal.GameClosed
            : !tableOpen ? BuyInRefusal.TableNotOpen
            : !sitting ? BuyInRefusal.SittingNotOpen
            : inRound ? BuyInRefusal.InRound
            : chips == 0 && request.Amount < request.Least ? BuyInRefusal.BelowLeast
            : (Int128)chips + request.Amount > request.Most ? BuyInRefusal.AboveMost
            : balances[pair.Main] < request.Amount ? BuyInRefusal.CannotCover
            : null;
        if (refused is { } why)
        {
            throw new BuyInRefusedException(why, remembered: false);
        }

        return [new Posting(pair.Main, -request.Amount), new Posting(pair.Stack, request.Amount)];
    }

    // $1 sitting · $2 n · $3 table · $4 game · $5 slot · $6 epoch · $7 incarnation · $8 place · $9 player · $10 intent. ONE
    // statement:
    //   * the buy-in's ANSWER is claimed (game.card_buy_in) with its intent: nothing is claimed when (sitting, n) is answered
    //     already — and then what answered it, and for which intent;
    //   * the table's row is read FOR SHARE — whoever closes it waits for this buy-in, and every buy-in after finds it closed;
    //   * the switch, the table under the host's epoch, its game's model, the sitting, and whether a round playing or
    //     quarantined holds the player — read under the lock of the player's stack, which every deal and settlement takes.
    private static readonly string BuyInCheckSql = $"""
        WITH claimed AS (
            INSERT INTO game.card_buy_in (seat_row_id, n, applied, intent) VALUES ($1, $2, true, $10)
            ON CONFLICT (seat_row_id, n) DO NOTHING
            RETURNING n
        ), latched AS MATERIALIZED (
            SELECT t.status, t.host_slot, t.host_epoch, t.game_id
              FROM game.card_table AS t
             WHERE t.id = $3
               FOR SHARE
        )
        SELECT EXISTS (SELECT 1 FROM claimed),
               (SELECT b.refusal FROM game.card_buy_in AS b WHERE b.seat_row_id = $1 AND b.n = $2),
               {GameSwitchStore.IsOpen("$4")},
               EXISTS (SELECT 1 FROM latched AS t WHERE t.status = 1 AND t.host_slot = $5 AND t.host_epoch = $6 AND t.game_id = $4)
                   AND {Fence("$5", "$6", "$7")},
               EXISTS (SELECT 1 FROM game.card_game AS g WHERE g.game_id = $4 AND g.money_model = {(short)CardMoneyModel.TableStack}),
               EXISTS (SELECT 1 FROM game.card_seat AS s
                        WHERE s.id = $1 AND s.table_id = $3 AND s.seat = $8 AND s.player_id = $9 AND s.left_at IS NULL),
               {HeldByARound("$9")},
               (SELECT b.intent FROM game.card_buy_in AS b WHERE b.seat_row_id = $1 AND b.n = $2)
        """;

    /// <summary>A round playing or quarantined holds <paramref name="player"/>'s chips — or holds: B2's condition, one text everywhere.</summary>
    private static string HeldByARound(string player) => $"""
        EXISTS (SELECT 1 FROM game.card_round AS r
                  JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                 WHERE dealt.player_id = {player} AND r.status IN ({(short)CardRoundStatus.Playing}, {(short)CardRoundStatus.Quarantined}))
        """;

    private static async Task<(short? Refusal, byte[]? Intent)> ReadRememberedBuyInAsync(LedgerTransactionContext context, long seatRowId, int number, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand("SELECT b.refusal, b.intent FROM game.card_buy_in AS b WHERE b.seat_row_id = $1 AND b.n = $2");
        command.CommandTimeout = Seconds(MoneyStatement);
        command.Parameters.Add(Bigint(seatRowId));
        command.Parameters.Add(Integer(number));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(0), (byte[])reader.GetValue(1))
            : (null, null);
    }

    /// <summary>
    /// Commits a buy-in's refusal under (sitting, n) with its intent — a transaction of its own, one statement. Answers the
    /// refusal it is answered with (this one, or the one an earlier attempt of THIS buy-in wrote first); conflicting when
    /// (sitting, n) is answered for another intent; neither when it is answered "applied": a buy-in of the key committed
    /// meanwhile, and nothing is refused.
    /// </summary>
    private async Task<(BuyInRefusal? Refusal, bool Conflicting)> RememberBuyInRefusalAsync(
        long seatRowId, int number, BuyInRefusal why, byte[] intent, CancellationToken cancellationToken)
    {
        await using (var write = dataSource.CreateCommand(
            """
            INSERT INTO game.card_buy_in (seat_row_id, n, applied, refusal, intent) VALUES ($1, $2, false, $3, $4)
            ON CONFLICT (seat_row_id, n) DO NOTHING
            """,
            Quick))
        {
            write.Parameters.Add(Bigint(seatRowId));
            write.Parameters.Add(Integer(number));
            write.Parameters.Add(Smallint((short)why));
            write.Parameters.Add(Bytes(intent));
            if (await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
            {
                return (why, false);
            }
        }

        await using var read = dataSource.CreateCommand("SELECT b.applied, b.refusal, b.intent FROM game.card_buy_in AS b WHERE b.seat_row_id = $1 AND b.n = $2", Quick);
        read.Parameters.Add(Bigint(seatRowId));
        read.Parameters.Add(Integer(number));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Buy-in {number} of sitting {seatRowId} conflicted with an answer that is not there.");
        }

        if (!((byte[])reader.GetValue(2)).AsSpan().SequenceEqual(intent))
        {
            return (null, true);
        }

        return reader.GetBoolean(0) ? (null, false) : ((BuyInRefusal)reader.GetInt16(1), false);
    }

    /// <summary>Everything a buy-in states — all of it its intent: the same (sitting, n) with one value different is a conflict.</summary>
    private static string BuyInIntent(BuyInRequest request) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"card buyin {request.SeatRowId}:{request.Number}|host {request.Host.Slot}:{request.Host.Epoch}:{request.Host.Incarnation:N}|table {request.TableId}|game {request.GameId}|seat {request.Seat}:{request.PlayerId}|amount {request.Amount}|least {request.Least}|most {request.Most}");

    // ---------------------------------------------------------------------------------------------------------------------
    // T4 — the cash-out
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The end of an OPEN sitting at a table of the table-stack model (<see cref="ISeatRegistry.EndSeatAsync"/>): ONE
    /// ledger transaction under the sitting's key ends the row and moves the whole stack home. Nothing to move — a stack of
    /// 0, or a round that still holds the chips — rolls it back, and the row is ended alone: the cash-out of stacks nobody
    /// uses takes the chips once their round has ended.
    /// </summary>
    private async Task<StoreAnswer<bool>> EndStackSittingAsync(long seatRowId, long playerId, CancellationToken cancellationToken)
    {
        switch (await WithinBudgetAsync<long, CashOutRefusal>(budget => CashOutWithinAsync(seatRowId, playerId, ending: true, budget), cancellationToken).ConfigureAwait(false))
        {
            case MoneyOutcome<long, CashOutRefusal>.Applied applied:
                return new StoreAnswer<bool>.Done(!applied.Replayed);
            case MoneyOutcome<long, CashOutRefusal>.Refused { Why: CashOutRefusal.NotThere }:
                // Ended meanwhile by somebody else — a sweep, a quarantine: their cash-out takes the stack.
                return new StoreAnswer<bool>.Done(false);
            case MoneyOutcome<long, CashOutRefusal>.Refused { Why: CashOutRefusal.Empty or CashOutRefusal.InRound }:
                return await EndRowAsync(seatRowId, cancellationToken).ConfigureAwait(false);
            case MoneyOutcome<long, CashOutRefusal>.Unknown or MoneyOutcome<long, CashOutRefusal>.Unavailable:
                // Its caller sends it again until answered — the same sitting, the same key: an applied cash-out is a replay.
                return new StoreAnswer<bool>.Unavailable();
            case var other:
                // Invalid or its key another intent's: nothing it can do moves the stack. The row is ended alone — the seat is
                // gone from memory, and a writer stopped here would stop every table's writes behind it (review rs-vb1, M2) —
                // and the stack is a person's, said as an Error and by reconciliation (R1).
                Log.StackNotCashedOut(logger, seatRowId, other.ToString());
                return await EndRowAsync(seatRowId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// THE CASH-OUT of a sitting (T4): ONE ledger transaction, key <c>tx:card-cashout:{seatRowId}</c>, kind
    /// <c>table_cash_out</c>, the sitting as its reference, the player's main account and table stack locked — then the
    /// WHOLE stack as the lock found it, to the main account. <paramref name="ending"/>: the sitting is open and this
    /// transaction ends it; else it is ended already, and must be the player's last (a sweep's).
    /// </summary>
    /// <returns>Applied: the amount moved. Refused: <see cref="CashOutRefusal"/> — nothing written.</returns>
    private async Task<MoneyOutcome<long, CashOutRefusal>> CashOutWithinAsync(long seatRowId, long playerId, bool ending, CancellationToken cancellationToken)
    {
        var pair = (await HoldAccountsAsync([playerId], cancellationToken).ConfigureAwait(false))[playerId];
        var (posted, outcome) = await PostAsync<long, CashOutRefusal>(() => ledger.PostWithinLockedAsync(
                CashOutKey(seatRowId),
                TransactionKind.TableCashOut,
                SittingReferenceOf(seatRowId),
                string.Create(CultureInfo.InvariantCulture, $"card cashout {seatRowId}|player {playerId}"),
                [pair.Main, pair.Stack],
                (context, balances, token) => CashOutWorkAsync(context, balances, seatRowId, playerId, ending, pair, token),
                cancellationToken))
            .ConfigureAwait(false);
        return posted is null
            ? outcome!
            : new MoneyOutcome<long, CashOutRefusal>.Applied(
                posted.Entries.Single(entry => entry.Account == pair.Main).Amount, posted.Status == PostingStatus.AlreadyApplied, posted.TransactionId);
    }

    /// <summary>
    /// The cash-out's statements, on the ledger's open transaction, AFTER its key was claimed and the player's two accounts
    /// were locked: the sitting ended (by this statement, or before it), no other open seat of the player, no round
    /// playing or quarantined holding the player — then the WHOLE stack. A refusal throws: everything rolls back.
    /// </summary>
    private static async Task<IEnumerable<Posting>> CashOutWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        long seatRowId,
        long playerId,
        bool ending,
        SeatAccounts pair,
        CancellationToken cancellationToken)
    {
        await using (var check = context.CreateCommand(ending ? EndSittingSql : EndedSittingSql))
        {
            check.CommandTimeout = Seconds(MoneyStatement);
            check.Parameters.Add(Bigint(seatRowId));
            check.Parameters.Add(Bigint(playerId));
            await using var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Sitting {seatRowId}: the cash-out's check returned no row.");
            }

            CashOutRefusal? refused = !reader.GetBoolean(0) ? CashOutRefusal.NotThere
                : reader.GetBoolean(1) ? CashOutRefusal.SeatedElsewhere
                : reader.GetBoolean(2) ? CashOutRefusal.InRound
                : null;
            if (refused is { } why)
            {
                throw new RefusedException<CashOutRefusal>(why);
            }
        }

        var amount = balances[pair.Stack];
        return amount > 0
            ? [new Posting(pair.Stack, -amount), new Posting(pair.Main, amount)]
            : throw new RefusedException<CashOutRefusal>(CashOutRefusal.Empty);
    }

    // $1 sitting · $2 player. The sitting ENDED by this statement — open, the player's, at a table of the table-stack model —
    // and, as the transaction's own snapshot reads them: another open seat of the player (none can be: one a player), and
    // B2's round.
    private static readonly string EndSittingSql = $"""
        WITH ended AS (
            UPDATE game.card_seat AS s
               SET left_at = clock_timestamp()
              FROM game.card_table AS t
              JOIN game.card_game AS g ON g.game_id = t.game_id
             WHERE s.id = $1 AND s.player_id = $2 AND s.left_at IS NULL
               AND t.id = s.table_id AND g.money_model = {(short)CardMoneyModel.TableStack}
            RETURNING s.id
        )
        SELECT EXISTS (SELECT 1 FROM ended),
               EXISTS (SELECT 1 FROM game.card_seat AS o WHERE o.player_id = $2 AND o.left_at IS NULL AND o.id <> $1),
               {HeldByARound("$2")}
        """;

    // $1 sitting · $2 player. The sitting ENDED before — the player's LAST, at a table of the table-stack model — and: an
    // open seat of the player, and B2's round. (Internal: the card tables' compaction tests run it in a cash-out held open.)
    internal static readonly string EndedSittingSql = $"""
        SELECT EXISTS (SELECT 1
                         FROM game.card_seat AS s
                         JOIN game.card_table AS t ON t.id = s.table_id
                         JOIN game.card_game AS g ON g.game_id = t.game_id AND g.money_model = {(short)CardMoneyModel.TableStack}
                        WHERE s.id = $1 AND s.player_id = $2 AND s.left_at IS NOT NULL
                          AND NOT EXISTS (SELECT 1 FROM game.card_seat AS later WHERE later.player_id = $2 AND later.id > $1)),
               EXISTS (SELECT 1 FROM game.card_seat AS o WHERE o.player_id = $2 AND o.left_at IS NULL),
               {HeldByARound("$2")}
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // The cash-out of stacks nobody uses
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken)
    {
        if (await CashOutStrandedPagesAsync(slot: null, epoch: null, cancellationToken).ConfigureAwait(false) is not var (cashedOut, forAPerson))
        {
            return new StoreAnswer<StackSweep>.Unavailable();
        }

        return await CountStrandedAsync(slot: null, epoch: null, forAPerson, cancellationToken).ConfigureAwait(false) is StoreAnswer<long>.Done { Value: var left }
            ? new StoreAnswer<StackSweep>.Done(new StackSweep(cashedOut, checked((int)left)))
            : new StoreAnswer<StackSweep>.Unavailable();
    }

    /// <summary>
    /// The cash-out of EVERY stranded stack the predicate names — a page at a time, by sitting: each asked once a pass,
    /// however many of them can never apply (a pass that took the same first page again would starve the rest behind
    /// it for good: review round 2, L1). How many moved coins, and the sittings handed to a person — a cash-out that can
    /// never apply: invalid, or its key another intent's. Those are an operator's, said as an Error; the count of what is
    /// left leaves exactly them out — counted as left they would keep a slot's door shut for good, as a void that cannot
    /// apply would without its quarantine (review rs-vb1, M2). Null: a page could not be read; what the pass did stands
    /// (each cash-out has its key), and the pass is sent again.
    /// </summary>
    private async Task<(int CashedOut, ImmutableArray<long> ForAPerson)?> CashOutStrandedPagesAsync(int? slot, long? epoch, CancellationToken cancellationToken)
    {
        var cashedOut = 0;
        var forAPerson = ImmutableArray.CreateBuilder<long>();
        var after = 0L;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (await StrandedSittingsAsync(slot, epoch, after, cancellationToken).ConfigureAwait(false) is not StoreAnswer<ImmutableArray<(long Sitting, long Player)>>.Done { Value: var page })
            {
                return null;
            }

            var (moved, handed) = await CashOutEachAsync(page, cancellationToken).ConfigureAwait(false);
            cashedOut += moved;
            forAPerson.AddRange(handed);
            if (page.Length < StackSweepPage)
            {
                break;
            }

            after = page[^1].Sitting;
        }

        return (cashedOut, forAPerson.ToImmutable());
    }

    /// <summary>
    /// The sittings whose stacks nobody uses, a page after <paramref name="after"/> — one a player: its LAST sitting, at a
    /// table of the table-stack model; its stack above 0; no open seat of the player; no round playing or quarantined
    /// holding the player. With a slot and an epoch, only the sittings at that slot's tables of the epochs before it (a
    /// slot's sweep).
    /// </summary>
    private Task<StoreAnswer<ImmutableArray<(long Sitting, long Player)>>> StrandedSittingsAsync(int? slot, long? epoch, long after, CancellationToken cancellationToken) =>
        AskAsync(
            StrandedPageSql,
            Read,
            parameters =>
            {
                AddStrandedScope(parameters, slot, epoch);
                parameters.Add(Bigint(after));
            },
            async (reader, token) =>
            {
                var sittings = ImmutableArray.CreateBuilder<(long Sitting, long Player)>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    sittings.Add((reader.GetInt64(0), reader.GetInt64(1)));
                }

                return sittings.ToImmutable();
            },
            cancellationToken);

    /// <summary>The stranded stacks the predicate still names, but those handed to a person (<paramref name="handed"/>).</summary>
    private Task<StoreAnswer<long>> CountStrandedAsync(int? slot, long? epoch, ImmutableArray<long> handed, CancellationToken cancellationToken) =>
        AskAsync(
            StrandedCountSql,
            Read,
            parameters =>
            {
                AddStrandedScope(parameters, slot, epoch);
                parameters.Add(Bigints(handed));
            },
            ReadLongAsync,
            cancellationToken);

    /// <summary>
    /// Each sitting's cash-out, one transaction each: how many moved coins, and which can never move — handed to a person.
    /// One that got no answer is the next pass's.
    /// </summary>
    private async Task<(int CashedOut, ImmutableArray<long> ForAPerson)> CashOutEachAsync(ImmutableArray<(long Sitting, long Player)> sittings, CancellationToken cancellationToken)
    {
        var cashedOut = 0;
        var forAPerson = ImmutableArray.CreateBuilder<long>();
        foreach (var (sitting, player) in sittings)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            switch (await WithinBudgetAsync<long, CashOutRefusal>(budget => CashOutWithinAsync(sitting, player, ending: false, budget), cancellationToken).ConfigureAwait(false))
            {
                case MoneyOutcome<long, CashOutRefusal>.Applied { Replayed: false } applied:
                    cashedOut++;
                    Log.StackCashedOut(logger, sitting, applied.Value, applied.TransactionId);
                    break;
                case MoneyOutcome<long, CashOutRefusal>.Applied:
                    // Applied before — by another pass, or an old host's end of the sitting, between this pass's read and its
                    // cash-out: nothing more to do (a stack that holds chips AFTER its cash-out is not named: R1 says it).
                    break;
                case MoneyOutcome<long, CashOutRefusal>.Refused:
                    // It moved on since it was named — a seat, a round, a cash-out of its own: not this pass's.
                    break;
                case MoneyOutcome<long, CashOutRefusal>.Invalid invalid:
                    forAPerson.Add(sitting);
                    Log.StackNotCashedOut(logger, sitting, invalid.Detail);
                    break;
                case MoneyOutcome<long, CashOutRefusal>.Conflict conflict:
                    forAPerson.Add(sitting);
                    Log.StackNotCashedOut(logger, sitting, string.Create(CultureInfo.InvariantCulture, $"its key is applied by another intent (ledger transaction {conflict.AppliedTransactionId})"));
                    break;
                case var unanswered:
                    Log.StackLeft(logger, sitting, unanswered is MoneyOutcome<long, CashOutRefusal>.Unknown unknown ? unknown.Cause.ToString() : "unavailable");
                    break;
            }
        }

        return (cashedOut, forAPerson.ToImmutable());
    }

    /// <summary>
    /// The page of the stranded sittings a pass asks for: $1 slot · $2 epoch (both NULL: every slot) · $3 the last sitting of
    /// the page before (0: the first page). The very text the store sends, for the tests that plan and compare it.
    /// </summary>
    internal static readonly string StrandedPageSql =
        $"SELECT stranded.sitting, stranded.player FROM ({StrandedSql("$1", "$2")}) AS stranded WHERE stranded.sitting > $3 ORDER BY stranded.sitting LIMIT {StackSweepPage}";

    /// <summary>
    /// How many stranded sittings are left: $1 slot · $2 epoch (both NULL: every slot) · $3 the sittings a pass handed to a
    /// person. The count a pass of the cash-out answers with, and the one a slot's sweep opens its door on (step 5).
    /// </summary>
    internal static readonly string StrandedCountSql =
        $"SELECT count(*) FROM ({StrandedSql("$1", "$2")}) AS stranded WHERE stranded.sitting <> ALL($3)";

    private static void AddStrandedScope(NpgsqlParameterCollection parameters, int? slot, long? epoch)
    {
        parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint, Value = slot is { } s ? checked((short)s) : DBNull.Value });
        parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = epoch is { } e ? e : DBNull.Value });
    }

    /// <summary>
    /// Each player's stranded table stack, as a SELECT of (sitting, player): its LAST sitting at a table of the table-stack
    /// model, its stack above 0, no open seat of the player, no round of B2 — and that sitting's cash-out NOT applied: a
    /// stack that holds chips after its sitting's cash-out was credited by something else than a round, and is a
    /// person's (R1), never this sweep's to move or to wait for (review rs-vb1, M2). <paramref name="slot"/> and
    /// <paramref name="epoch"/> (both NULL: every slot): only sittings at that slot's tables of the epochs before it.
    /// </summary>
    /// <remarks>
    /// B2's round is asked LAST, only of the stacks every other condition leaves — none, as a rule: its walk goes over every
    /// seat the player was ever dealt, and the planner, which expects almost no stack above 0 (95 % of the accounts are
    /// settled escrows at 0), asked it first, of every bot sitting with chips: 153,492 buffers for one count on production
    /// (2026-11-25), for not one stranded stack. <c>OFFSET 0</c> keeps the cheap conditions in a subquery of their own: the
    /// planner may neither pull it up into the outer query nor push B2's round down into it. The conditions are the very
    /// ones they were (<c>StrandedStacksBeforeOffsetZero</c> in the tests holds the statements before, word for word); the
    /// planner still orders the cheap ones, and only B2's place is fixed. Never a LIMIT in that subquery: it would cut the
    /// candidates before B2 is asked, and stacks behind a page of held ones would never be named (review round 2, L1).
    /// </remarks>
    private static string StrandedSql(string slot, string epoch) => $"""
        SELECT candidate.sitting, candidate.player
          FROM (SELECT last.id AS sitting, stack.owner_id AS player
                  FROM ledger.account AS stack
                 CROSS JOIN LATERAL (SELECT s.id, s.table_id
                                       FROM game.card_seat AS s
                                      WHERE s.player_id = stack.owner_id
                                      ORDER BY s.id DESC
                                      LIMIT 1) AS last
                  JOIN game.card_table AS t ON t.id = last.table_id
                  JOIN game.card_game AS g ON g.game_id = t.game_id AND g.money_model = {(short)CardMoneyModel.TableStack}
                 WHERE stack.kind = {(short)AccountKind.PlayerTableStack} AND stack.asset = 1 AND stack.balance > 0
                   AND ({slot}::smallint IS NULL OR (t.host_slot = {slot} AND t.host_epoch < {EarlierThan(slot, epoch)}))
                   AND NOT EXISTS (SELECT 1 FROM game.card_seat AS seated WHERE seated.player_id = stack.owner_id AND seated.left_at IS NULL)
                   AND NOT EXISTS (SELECT 1 FROM ledger.transaction AS cashed WHERE cashed.idempotency_key = 'tx:card-cashout:' || last.id)
                OFFSET 0) AS candidate
         WHERE NOT {HeldByARound("candidate.player")}
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared by the transactions of this model that post nothing
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Locks accounts (ascending, the ledger's own lock: <c>ledger.lock_accounts</c>) and reads their balances.</summary>
    private static async Task<Dictionary<AccountId, long>> LockAsync(Func<string, NpgsqlCommand> command, IEnumerable<AccountId> accounts, CancellationToken cancellationToken)
    {
        var ids = accounts.Select(account => account.Value).Distinct().Order().ToArray();
        var balances = new Dictionary<AccountId, long>(ids.Length);
        await using var locking = command("SELECT l.id, l.balance FROM ledger.lock_accounts($1) AS l");
        locking.Parameters.Add(Bigints(ids));
        await using var reader = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            balances.Add(new AccountId(reader.GetInt64(0)), reader.GetInt64(1));
        }

        return balances.Count == ids.Length
            ? balances
            : throw new InvalidOperationException($"Ledger accounts locked: {balances.Count} of {ids.Length}.");
    }

    /// <summary>Balances as this transaction reads them, without a lock: to SHOW, never to decide on.</summary>
    private static async Task<Dictionary<AccountId, long>> ReadBalancesAsync(Func<string, NpgsqlCommand> command, IEnumerable<AccountId> accounts, CancellationToken cancellationToken)
    {
        var ids = accounts.Select(account => account.Value).Distinct().ToArray();
        var balances = new Dictionary<AccountId, long>(ids.Length);
        await using var read = command("SELECT a.id, a.balance FROM ledger.account AS a WHERE a.id = ANY ($1)");
        read.Parameters.Add(Bigints(ids));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            balances.Add(new AccountId(reader.GetInt64(0)), reader.GetInt64(1));
        }

        return balances.Count == ids.Length
            ? balances
            : throw new InvalidOperationException($"Ledger accounts read: {balances.Count} of {ids.Length}.");
    }

    /// <summary>
    /// The COMMIT of a transaction that posts nothing, as the ledger's own (<c>PostgresLedger.PostOnceAsync</c>): never
    /// cancelled half-way. Refused by a deferred check of the schema (its GAMnn triggers, an integrity constraint), which
    /// runs before the commit record: rolled back — <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/>. Anything else may
    /// hide a commit that happened: unknown. Null: committed.
    /// </summary>
    private static async Task<MoneyOutcome<TDone, TRefusal>?> CommitAsync<TDone, TRefusal>(NpgsqlTransaction transaction)
    {
        try
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        catch (PostgresException refused) when (refused.SqlState.StartsWith("GAM", StringComparison.Ordinal) || refused.SqlState.StartsWith("23", StringComparison.Ordinal))
        {
            return InvalidOf<TDone, TRefusal>(refused);
        }
        catch (Exception)
        {
            return new MoneyOutcome<TDone, TRefusal>.Unknown(UnknownOutcomeCause.CommitUnanswered);
        }
    }

    /// <summary>A statement of this model's own that the database refused for good: nothing was written. The constraint's name, never its DETAIL.</summary>
    private static MoneyOutcome<TDone, TRefusal>.Invalid InvalidOf<TDone, TRefusal>(PostgresException refused) =>
        new(refused.ConstraintName == "uq_card_round_live"
            ? "a second live round at the table"
            : $"{refused.SqlState} {refused.ConstraintName ?? "trigger"}: {refused.MessageText}");

    /// <summary>Why a cash-out moved nothing. Nothing was written.</summary>
    private enum CashOutRefusal
    {
        /// <summary>The sitting is not as asked: not open to be ended (ended meanwhile), or not ended, not the player's last, not at a table of the table stack.</summary>
        NotThere = 1,

        /// <summary>The player has an open seat: the stack belongs to that sitting now.</summary>
        SeatedElsewhere = 2,

        /// <summary>A round playing or quarantined holds the player's chips (B2): its settlement may still post on them.</summary>
        InRound = 3,

        /// <summary>The stack holds nothing: nothing to post.</summary>
        Empty = 4,
    }

    /// <summary>A buy-in examined and refused, or found refused before: the ledger's transaction rolls back.</summary>
    /// <param name="remembered">The refusal was read from the buy-in's answer: it is committed already.</param>
    private sealed class BuyInRefusedException(BuyInRefusal why, bool remembered) : Exception("The buy-in was refused.")
    {
        public BuyInRefusal Why { get; } = why;

        public bool Remembered { get; } = remembered;
    }

    /// <summary>(sitting, n) is answered — refused — for another buy-in than this one: the ledger's transaction rolls back.</summary>
    private sealed class BuyInConflictException() : Exception("The buy-in's number is answered for another buy-in.");

    /// <summary>A table-stack round found settled: by a settlement that moved no chip, the one kind no ledger key records.</summary>
    private sealed class SettledApartException() : Exception("The round is settled already.");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Table stack of sitting {SeatRowId}: {Amount} cashed out by a sweep (ledger transaction {TransactionId})")]
        public static partial void StackCashedOut(ILogger logger, long seatRowId, long amount, long transactionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Table stack of sitting {SeatRowId} could not be cashed out: {Why}. It stays where it is; a person must look")]
        public static partial void StackNotCashedOut(ILogger logger, long seatRowId, string why);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Table stack of sitting {SeatRowId} was left by a sweep: its cash-out got no answer ({Outcome}); the next pass takes it")]
        public static partial void StackLeft(ILogger logger, long seatRowId, string outcome);
    }
}
