using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// The card tables in the database (docs/THIET-KE-P6.md §5.5–§5.8, §5.16; schema V013): the three interfaces of seam 1
/// (<see cref="ITableMoney"/>, <see cref="ISeatRegistry"/>, <see cref="ITableSlots"/>) over PostgreSQL. A round's money
/// is three ledger transactions — the hold, the settlement, the void — each written together with the round's rows in
/// ONE database transaction (<see cref="PostgresLedger.PostWithinLockedAsync"/>); who sits where is single statements
/// that the database's unique indexes decide.
/// </summary>
/// <remarks>
/// <para>WHAT KEEPS MONEY RIGHT is in the database, not here: the key of each transaction (a round id gives exactly one
/// hold, one settlement, one void), the status of the round's row (a settlement and a void both move it FROM "playing",
/// and exactly one finds it there), the table's row read <c>FOR SHARE</c> by a hold (a table that was closed takes no
/// hold), the answer of a round id's hold (a refusal is remembered for its key), and the constraints of V013. This class
/// decides nothing by what it remembers: it keeps no state between two calls.</para>
/// <para>HOW AN ANSWER IS TOLD follows the seam: a database that is slow, down, or says no for a reason the contract
/// names is a VALUE of the result, and so is the caller's token. What still throws is a bug — an argument that cannot be,
/// a state the schema says cannot exist — or the data source disposed under the call.</para>
/// <para>EVERY STATEMENT IS ON A BUDGET (<see cref="BoundedStatements"/>). A statement of one row by its key gives up
/// after <see cref="Quick"/>; a round's money call gives up everything BEFORE its COMMIT after <see cref="MoneyCall"/>,
/// and each statement of this class inside it after <see cref="MoneyStatement"/>. The ledger's own statements keep the
/// pool's command timeout, and a COMMIT once sent is never cancelled (<see cref="ILedger"/>): how long an attempt can
/// still land is <see cref="DoubtGrace"/>.</para>
/// </remarks>
public sealed partial class CardTableStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, ILogger<CardTableStore> logger)
    : ITableMoney, ISeatRegistry, ITableSlots
{
    /// <summary>What a statement of one row by its key is given: a seat's row, a table's, a slot's.</summary>
    public static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    /// <summary>What a read of several rows is given: a player's standing, the pools, a round and its seats, a page of a sweep.</summary>
    public static readonly TimeSpan Read = TimeSpan.FromSeconds(5);

    /// <summary>What each statement of this class INSIDE a round's ledger transaction is given.</summary>
    public static readonly TimeSpan MoneyStatement = TimeSpan.FromSeconds(5);

    /// <summary>
    /// What a hold, a settlement or a void is given for everything BEFORE its COMMIT — the reads that say which accounts
    /// to lock, the key's claim, the locks, this class's statements, the entries. Past it the call answers
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Unavailable"/> (it sent no COMMIT: it applied nothing) or
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Unknown"/> (it was waiting for another attempt that holds the key), and
    /// its caller sends the same request again. A table stands in its turn for one call: ten seconds, not the pool's
    /// thirty a statement.
    /// </summary>
    public static readonly TimeSpan MoneyCall = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The least a caller of <see cref="ITableSlots.SweepRoundsInDoubtAsync"/> gives as its grace: how long after a call
    /// of a round's money has RETURNED — whatever it answered, or threw — that attempt can still land in the database.
    /// </summary>
    /// <remarks>
    /// <para>THE BOUND IS OF AN ATTEMPT, not of a statement. An attempt is many statements on one connection, and it ends
    /// with the call: the connection goes back to the pool rolled back, or broken. The one thing of it that can still
    /// arrive after that is a COMMIT already sent — the ledger never cancels one. The server takes it only while its
    /// session lives, and the runtime role's <c>idle_in_transaction_session_timeout</c> (30 s, V002) ends a session that
    /// has waited that long for its next statement; once taken, the COMMIT runs within the role's
    /// <c>statement_timeout</c> (30 s) — its deferred checks; it waits for no row. Sixty seconds, both on the database's
    /// clock, the one a table's <c>closed_at</c> is stamped by — after the call returned. (The two settings are read
    /// from the role by a test: a timeout changed there and not here is red.)</para>
    /// <para>The grace is FAIRNESS, not safety: a settlement of a round that was fairly played gets its chance to land
    /// before the resolver voids the round. What keeps money right without it: the settlement's and the void's writes of
    /// the round's status MEET on the round's row — the second waits for the first, then finds the status moved and
    /// writes nothing — and a hold reads its table's row <c>FOR SHARE</c>, so a table's row is never closed under a hold
    /// in flight: the close waits for it, and a hold that comes after it finds the table closed.</para>
    /// </remarks>
    public static readonly TimeSpan DoubtGrace = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long after <see cref="Seating.Unknown"/> — or <see cref="TableOpening.Unknown"/> — was answered that attempt
    /// of the INSERT can still commit: only from then is "no open row of that player at that table" an answer for
    /// whoever looks for the row (the registry writer's look, docs/THIET-KE-P6.md §5.8).
    /// </summary>
    /// <remarks>
    /// A seat's row is ONE statement in a transaction of its own. The store gives it up after <see cref="Quick"/> and
    /// answers "unknown"; the statement, if it reached the server, goes on there until it ends — it commits by itself —
    /// or until the runtime role's <c>statement_timeout</c> (30 s, V002) ends it, each of its lock waits within the
    /// role's <c>lock_timeout</c> (5 s). It reached the server before the answer, or within what a connection the store
    /// has already given up still delivers: five seconds of margin. A row that appears later than this all the same is
    /// garbage like any other, found by the garbage rule at its player's next ask.
    /// </remarks>
    public static readonly TimeSpan SeatAttempt = TimeSpan.FromSeconds(35);

    /// <summary>The seats of a table at most (ck_card_table_seats): what a place is checked against before it reaches the database.</summary>
    private const int MostSeats = 9;

    /// <summary>The longest notice a player can be left, in characters (ck_player_notice_body).</summary>
    public const int LongestNotice = 1_000;

    /// <summary>The longest name of whoever voids a round or switches a slot by hand (ck_card_round_voided_by, ck_card_host_switch_by).</summary>
    public const int LongestName = 100;

    /// <summary>The longest note of a void by hand (ck_card_round_voided_by).</summary>
    public const int LongestNote = 500;

    /// <summary>A name or a note the database keeps: trimmed, 1 to <paramref name="longest"/> characters — else the caller's bug.</summary>
    private static string RequireText(string text, int longest, [CallerArgumentExpression(nameof(text))] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(text, name);
        var trimmed = text.Trim();
        return trimmed.Length is >= 1 && trimmed.Length <= longest && !trimmed.Contains('\0', StringComparison.Ordinal)
            ? trimmed
            : throw new ArgumentException($"1 to {longest} characters, without a NUL.", name);
    }

    /// <summary>
    /// A notice the notice table would refuse is its caller's bug, thrown before anything is asked of the database (review
    /// rs1, L2): left to the database it made a void "invalid", and the rung down from an invalid void is the quarantine — a
    /// wrong constant turned a refund into frozen holds. One to <see cref="LongestNotice"/> characters as PostgreSQL counts
    /// them (code points), and no NUL, which no text value can hold.
    /// </summary>
    private static void RequireNotice(string notice, [CallerArgumentExpression(nameof(notice))] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(notice, name);
        var characters = 0;
        foreach (var rune in notice.EnumerateRunes())
        {
            characters++;
            if (rune.Value == 0)
            {
                throw new ArgumentException("A notice cannot hold a NUL character.", name);
            }
        }

        if (characters is < 1 or > LongestNotice)
        {
            throw new ArgumentException($"A notice is 1 to {LongestNotice} characters; this one is {characters}.", name);
        }
    }

    /// <summary>The idempotency key of a round's hold.</summary>
    public static IdempotencyKey HoldKey(long roundId) => IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-hold:{roundId}"));

    /// <summary>The idempotency key of a round's settlement.</summary>
    public static IdempotencyKey SettleKey(long roundId) => IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-settle:{roundId}"));

    /// <summary>The idempotency key of a round's void.</summary>
    public static IdempotencyKey VoidKey(long roundId) => IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:card-void:{roundId}"));

    private static LedgerReference ReferenceOf(long roundId) => new(LedgerReferenceKind.TableRound, roundId);

    /// <summary>
    /// The fence (docs/THIET-KE-P6.md §5.16): the slot is still held by this process start, under this epoch. No time
    /// condition: a process that hung and woke up is valid for as long as nobody took its slot. A plain read — it
    /// refuses early; what makes a hold, a settlement and a void right is the row each of them locks or moves.
    /// </summary>
    private static string Fence(string slot, string epoch, string incarnation) =>
        $"EXISTS (SELECT 1 FROM game.card_host AS held WHERE held.slot = {slot} AND held.incarnation = {incarnation} AND held.epoch = {epoch})";

    /// <summary>
    /// The epochs of slot <paramref name="slot"/> a sweep may touch: those before <paramref name="epoch"/> — and never
    /// the slot's CURRENT epoch, whatever the caller says. Closing a table's row hands its live round to the resolver:
    /// nothing of an epoch that is alive is ever swept.
    /// </summary>
    private static string EarlierThan(string slot, string epoch) =>
        $"least({epoch}, (SELECT now_held.epoch FROM game.card_host AS now_held WHERE now_held.slot = {slot}))";

    // ---------------------------------------------------------------------------------------------------------------------
    // Statements that move no money: one statement, its own budget, "unavailable" when the database does not answer
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs one statement that may be sent again and reads its answer; <see cref="StoreAnswer{T}.Unavailable"/> when the
    /// database could not be used, did not answer within <paramref name="within"/>, or the caller's token was cancelled.
    /// </summary>
    private async Task<StoreAnswer<T>> AskAsync<T>(
        string sql,
        TimeSpan within,
        Action<NpgsqlParameterCollection> bind,
        Func<NpgsqlDataReader, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(sql, within);
            bind(command.Parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return new StoreAnswer<T>.Done(await read(reader, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
        {
            return new StoreAnswer<T>.Unavailable();
        }
    }

    /// <summary>
    /// The database did not answer — a failure that passes — or the caller stopped waiting: what the seam tells as a
    /// value. Anything else (a constraint nobody expected, a permission, a missing table) would fail again: it throws.
    /// </summary>
    private static bool IsNoAnswer(Exception exception, CancellationToken cancellationToken) =>
        DatabaseErrors.IsTransient(exception) || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested);

    /// <summary>The one bigint a statement answers: a count, or the id of the row it wrote.</summary>
    private static async Task<long> ReadLongAsync(NpgsqlDataReader reader, CancellationToken cancellationToken) =>
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? reader.GetInt64(0)
            : throw new InvalidOperationException("A statement that answers one number returned no row.");

    // ---------------------------------------------------------------------------------------------------------------------
    // Parameters
    // ---------------------------------------------------------------------------------------------------------------------

    private static NpgsqlParameter Smallint(int value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = checked((short)value) };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Json(string value) => new() { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Bytes(ReadOnlyMemory<byte> value) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };

    private static NpgsqlParameter Smallints(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.Select(value => checked((short)value)).ToArray() };

    private static NpgsqlParameter Integers(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = values.ToArray() };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    /// <summary>$n slot, $n+1 epoch, $n+2 incarnation: the parameters <see cref="Fence"/> names, in that order.</summary>
    private static void AddClaim(NpgsqlParameterCollection parameters, SlotClaim claim)
    {
        parameters.Add(Smallint(claim.Slot));
        parameters.Add(Bigint(claim.Epoch));
        parameters.Add(Uuid(claim.Incarnation));
    }

    private static int Seconds(TimeSpan within) => checked((int)Math.Ceiling(within.TotalSeconds));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Card round {RoundId} was voided by a sweep ({Reason}): every hold is back, every seat has its notice (ledger transaction {TransactionId})")]
        public static partial void SweptVoided(ILogger logger, long roundId, VoidReason reason, long transactionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Card round {RoundId} could not be voided by a sweep ({Why}) and is QUARANTINED: its holds stay held until an operator resolves it")]
        public static partial void SweptQuarantined(ILogger logger, long roundId, string why);

        [LoggerMessage(Level = LogLevel.Error, Message = "Card round {RoundId}: the key of its void is applied by another intent (ledger transaction {TransactionId}). No void can ever answer for it: the round is quarantined, and this one needs a hand in the ledger")]
        public static partial void VoidKeyConflict(ILogger logger, long roundId, long transactionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Card round {RoundId} was left by a sweep: its void got no answer ({Outcome}); the next pass takes it")]
        public static partial void SweptLeft(ILogger logger, long roundId, string outcome);
    }
}
