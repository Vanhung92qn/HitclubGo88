using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Lobby;

/// <summary>Why a move of the promotion budget moved nothing.</summary>
public enum PromoBudgetRefusal
{
    /// <summary>The budget holds less than the coins asked back.</summary>
    ShortOfFunds,

    /// <summary>The budget would hold more than 9.007.199.254.740.991 (2^53 − 1: what the client can read).</summary>
    AboveTheCeiling,
}

/// <summary>What a move of the promotion budget came to.</summary>
public abstract record PromoBudgetOutcome
{
    private PromoBudgetOutcome()
    {
    }

    /// <summary>Done (now, or before under the same key): the budget held <see cref="BudgetAfter"/> after it; its ledger transaction.</summary>
    public sealed record Done(long BudgetAfter, long TransactionId) : PromoBudgetOutcome;

    /// <summary>Refused: nothing moved, now or before under the same key.</summary>
    public sealed record Refused(PromoBudgetRefusal Why) : PromoBudgetOutcome;

    /// <summary>The key names a move of another content (amount, note or who asked): nothing done for this one.</summary>
    public sealed record Conflict : PromoBudgetOutcome;

    /// <summary>The move may or may not be done: run it again with the SAME key — never another.</summary>
    public sealed record Unknown : PromoBudgetOutcome;
}

/// <summary>A move of the budget still waiting, as a pass of the worker reads it (V842): what it is to move, and its id — its key.</summary>
public sealed record PromoBudgetMove(long Id, long Amount);

/// <summary>
/// The promotion budget's moves (V775's lobby.promo_budget_move; the lead, C3b Q1): coins out of coin_issuance into
/// <see cref="AccountKind.PromoBudget"/>, out of which the quests' rewards are paid — or back. The operator's command <c>promo-budget-fund</c>
/// (an admin page later). Two steps, each its own transaction:
/// <list type="number">
/// <item>The request, written once by the operator's key (UNIQUE): the same key with the same content is the same move — a run whose outcome
///   was not known is run again with it —, with another content a <see cref="PromoBudgetOutcome.Conflict"/>.</item>
/// <item>ONE ledger transaction — a <see cref="TransactionKind.CoinIssue"/> between coin_issuance and the budget, keyed
///   <c>promo-budget-move:&lt;id&gt;</c>, referenced (<see cref="LedgerReferenceKind.PromoBudgetMove"/>, id) — which answers the move by a
///   conditional update of the move still waiting (CLAUDE.md rule 18), decided on the budget's balance read under its lock. A move refused is
///   answered so in a transaction of its own, nothing moved.</item>
/// </list>
/// Errors (CLAUDE.md §3.3): a refusal is "nothing moved"; <see cref="LedgerOutcomeUnknownException"/>, an unavailable database or an error the
/// ledger's contract does not name is <see cref="PromoBudgetOutcome.Unknown"/> — the same key tells, never another.
/// </summary>
public sealed partial class PromoBudgetStore(NpgsqlDataSource dataSource, PostgresLedger ledger, ILogger<PromoBudgetStore> logger)
{
    // The move's state: 0 waiting · 1 done · 2 refused.
    private const short WaitingStatus = 0;
    private const short DoneStatus = 1;
    private const short RefusedStatus = 2;

    /// <summary>The ledger key of a move.</summary>
    public static IdempotencyKey KeyOf(long moveId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"promo-budget-move:{moveId}"));

    /// <summary>The ledger intent of a move: every value it writes that is known before it.</summary>
    public static string IntentOf(long moveId, long amount) =>
        string.Create(CultureInfo.InvariantCulture, $"promo-budget-move|{moveId}|{amount}");

    /// <summary>The words a move's refusal is answered with.</summary>
    public static string AnswerOf(PromoBudgetRefusal why) => why switch
    {
        PromoBudgetRefusal.ShortOfFunds => "Từ chối: quỹ nhiệm vụ không đủ để rút số này. Không có gì thay đổi.",
        PromoBudgetRefusal.AboveTheCeiling => "Từ chối: quỹ nhiệm vụ sau khi nạp vượt 9.007.199.254.740.991. Không có gì thay đổi.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };

    /// <summary>
    /// Moves <paramref name="amount"/> (+ into the budget, − out of it) as the operator's <paramref name="requestKey"/> asks: see the class.
    /// </summary>
    /// <param name="requestedBy">Who asked: <c>worker:&lt;name&gt;</c> from the command, <c>admin:&lt;username&gt;</c> from a page.</param>
    /// <exception cref="ArgumentException">A key, amount, name or note the move's table refuses: nothing written.</exception>
    public async Task<PromoBudgetOutcome> MoveAsync(string requestKey, long amount, string requestedBy, string note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requestKey);
        ArgumentNullException.ThrowIfNull(requestedBy);
        ArgumentNullException.ThrowIfNull(note);
        if (!KeyRule().IsMatch(requestKey))
        {
            throw new ArgumentException("The key is 4 to 64 letters, digits or . _ : -.", nameof(requestKey));
        }

        if (amount == 0 || Math.Abs(amount) > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The amount is not 0, and at most 9.007.199.254.740.991 either way.", nameof(amount));
        }

        if (!RequestedByRule().IsMatch(requestedBy))
        {
            throw new ArgumentException("Who asked is admin:<name> or worker:<name>, the name 3 to 32 of a-z 0-9 _.", nameof(requestedBy));
        }

        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500)
        {
            throw new ArgumentException("The note is 1 to 500 characters.", nameof(note));
        }

        var move = await RequestAsync(requestKey, amount, requestedBy, note, cancellationToken).ConfigureAwait(false);
        if (move is null)
        {
            return new PromoBudgetOutcome.Conflict();
        }

        if (move.Status == RefusedStatus)
        {
            return new PromoBudgetOutcome.Refused(move.Why!.Value);
        }

        return await CarryOutAsync(new PromoBudgetMove(move.Id, amount), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The moves still waiting, oldest first, for a pass of <see cref="PromoBudgetService"/>: at most <paramref name="limit"/> of them.
    /// </summary>
    public async Task<IReadOnlyList<PromoBudgetMove>> ReadWaitingAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"SELECT m.id, m.amount FROM lobby.promo_budget_move AS m WHERE m.status = {WaitingStatus} ORDER BY m.id LIMIT $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var waiting = new List<PromoBudgetMove>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            waiting.Add(new PromoBudgetMove(reader.GetInt64(0), reader.GetInt64(1)));
        }

        return waiting;
    }

    /// <summary>
    /// Carries <paramref name="move"/> out: ONE ledger transaction under the move's own key, which answers the move in the same transaction
    /// (see the class). A move another run answered meanwhile is told what it came to, and nothing moves twice.
    /// </summary>
    public async Task<PromoBudgetOutcome> CarryOutAsync(PromoBudgetMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        var amount = move.Amount;
        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var budget = await ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, cancellationToken).ConfigureAwait(false);
        var key = KeyOf(move.Id);
        try
        {
            var posted = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.CoinIssue,
                    new LedgerReference(LedgerReferenceKind.PromoBudgetMove, move.Id),
                    IntentOf(move.Id, amount),
                    [issuance, budget],
                    async (context, balances, inner) =>
                    {
                        var after = checked(balances[budget] + amount);
                        if (after < 0)
                        {
                            throw new RefusedException(PromoBudgetRefusal.ShortOfFunds);
                        }

                        if (after > MoneyLimits.MaxAbsoluteAmount)
                        {
                            throw new RefusedException(PromoBudgetRefusal.AboveTheCeiling);
                        }

                        await using (var done = context.CreateCommand(
                            $"""
                            UPDATE lobby.promo_budget_move SET status = {DoneStatus}, budget_after = $2, done_at = clock_timestamp()
                             WHERE id = $1 AND status = {WaitingStatus} AND amount = $3
                            """))
                        {
                            done.Parameters.Add(Bigint(move.Id));
                            done.Parameters.Add(Bigint(after));
                            done.Parameters.Add(Bigint(amount));
                            if (await done.ExecuteNonQueryAsync(inner).ConfigureAwait(false) != 1)
                            {
                                // Answered by another run meanwhile: no coins move here.
                                throw new GoneException();
                            }
                        }

                        return (IEnumerable<Posting>)[new Posting(issuance, -amount), new Posting(budget, amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var replayed = posted.Status == PostingStatus.AlreadyApplied;
            var budgetAfter = replayed
                ? await BudgetAfterOfAsync(move.Id, cancellationToken).ConfigureAwait(false)
                : posted.Entries.Single(entry => entry.Account == budget).BalanceAfter;
            Log.Done(logger, move.Id, amount, budgetAfter, posted.TransactionId, replayed);
            return new PromoBudgetOutcome.Done(budgetAfter, posted.TransactionId);
        }
        catch (RefusedException refused)
        {
            // Answered refused, from waiting only; a run that answered it meanwhile has said what it is.
            return await AnswerAsync(move.Id, AnswerOf(refused.Why), cancellationToken).ConfigureAwait(false)
                ? new PromoBudgetOutcome.Refused(refused.Why)
                : await OutcomeOfAsync(move, cancellationToken).ConfigureAwait(false);
        }
        catch (GoneException)
        {
            return await OutcomeOfAsync(move, cancellationToken).ConfigureAwait(false);
        }
        catch (IdempotencyConflictException conflict)
        {
            Log.Conflict(logger, move.Id, key.Value, conflict.AppliedTransactionId);
            return new PromoBudgetOutcome.Unknown();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            // An unknown outcome, the database out of reach, or no name in the ledger's contract: the same key tells (CLAUDE.md §3.3).
            Log.Failed(logger, failure, move.Id, key.Value);
            return new PromoBudgetOutcome.Unknown();
        }
    }

    /// <summary>
    /// The move of the key: written now, or the one written before with the same content; null when the key names another content. A
    /// request with no conflict target: whatever unique rule the table holds, the key's is the one a second request meets.
    /// </summary>
    private async Task<Move?> RequestAsync(string requestKey, long amount, string requestedBy, string note, CancellationToken cancellationToken)
    {
        await using (var insert = dataSource.CreateCommand(
            """
            INSERT INTO lobby.promo_budget_move (request_key, amount, requested_by, note) VALUES ($1, $2, $3, $4)
            ON CONFLICT DO NOTHING
            RETURNING id
            """))
        {
            insert.Parameters.Add(Text(requestKey));
            insert.Parameters.Add(Bigint(amount));
            insert.Parameters.Add(Text(requestedBy));
            insert.Parameters.Add(Text(note));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id)
            {
                return new Move(id, WaitingStatus, null);
            }
        }

        await using var read = dataSource.CreateCommand(
            "SELECT m.id, m.status, m.answer, m.amount = $2 AND m.requested_by = $3 AND m.note = $4 FROM lobby.promo_budget_move AS m WHERE m.request_key = $1");
        read.Parameters.Add(Text(requestKey));
        read.Parameters.Add(Bigint(amount));
        read.Parameters.Add(Text(requestedBy));
        read.Parameters.Add(Text(note));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"The promo budget move of key {requestKey} was not written, and is not there.");
        }

        if (!reader.GetBoolean(3))
        {
            return null;
        }

        var status = reader.GetInt16(1);
        return new Move(
            reader.GetInt64(0),
            status,
            status == RefusedStatus ? RefusalOf(reader.GetString(2)) : null);
    }

    // What a move answered meanwhile by another run says: done — carried out again, which finds its transaction applied and moves nothing —
    // or refused. Still waiting: this run does not know (its own answer lost a race it cannot see), and the same move tells at the next pass.
    private async Task<PromoBudgetOutcome> OutcomeOfAsync(PromoBudgetMove move, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            "SELECT m.status, m.answer FROM lobby.promo_budget_move AS m WHERE m.id = $1");
        read.Parameters.Add(Bigint(move.Id));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Promo budget move {move.Id} was carried out and is not there.");
        }

        return reader.GetInt16(0) switch
        {
            RefusedStatus => new PromoBudgetOutcome.Refused(RefusalOf(reader.GetString(1))),
            DoneStatus => await CarryOutAsync(move, cancellationToken).ConfigureAwait(false),
            _ => new PromoBudgetOutcome.Unknown(),
        };
    }

    // A move's end without coins, on a move still waiting only (rule 18): false when it was not.
    private async Task<bool> AnswerAsync(long moveId, string answer, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"UPDATE lobby.promo_budget_move SET status = {RefusedStatus}, answer = $2, done_at = clock_timestamp() WHERE id = $1 AND status = {WaitingStatus}");
        command.Parameters.Add(Bigint(moveId));
        command.Parameters.Add(Text(answer));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // A replayed move's balance after, as the transaction that applied it wrote it on the move. Never 0 for a read that found nothing:
    // a move found applied says done (CLAUDE.md rule 20).
    private async Task<long> BudgetAfterOfAsync(long moveId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT m.budget_after FROM lobby.promo_budget_move AS m WHERE m.id = $1 AND m.status = {DoneStatus}");
        command.Parameters.Add(Bigint(moveId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long after
            ? after
            : throw new InvalidOperationException($"Promo budget move {moveId}: its coin issue is applied and the move does not say done.");
    }

    // V775's ck_promo_budget_move_request and ck_promo_budget_move_requested_by: refused here first, with words.
    [GeneratedRegex("^[A-Za-z0-9._:-]{4,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyRule();

    [GeneratedRegex("^(admin|worker):[a-z0-9_]{3,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex RequestedByRule();

    private static PromoBudgetRefusal RefusalOf(string answer) =>
        Enum.GetValues<PromoBudgetRefusal>().Single(why => AnswerOf(why) == answer);

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private sealed record Move(long Id, short Status, PromoBudgetRefusal? Why);

    /// <summary>Thrown by the work to refuse under the lock: rolls the transaction back, the key unused.</summary>
    private sealed class RefusedException(PromoBudgetRefusal why) : Exception($"Refused: {why}.")
    {
        public PromoBudgetRefusal Why { get; } = why;
    }

    /// <summary>Thrown by the work when the move is not waiting any more: rolls the transaction back, no coins move.</summary>
    private sealed class GoneException() : Exception("The move is not waiting any more.");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Promo budget move {MoveId}: {Amount} moved, the budget holds {BudgetAfter} (ledger transaction {TransactionId}, replayed {Replayed})")]
        public static partial void Done(ILogger logger, long moveId, long amount, long budgetAfter, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Error, Message = "Promo budget move {MoveId}: the key {Key} is applied by another intent (ledger transaction {TransactionId}); never compensated")]
        public static partial void Conflict(ILogger logger, long moveId, string key, long transactionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Promo budget move {MoveId} ({Key}) stopped: its outcome is unknown, run it again with the same key")]
        public static partial void Failed(ILogger logger, Exception exception, long moveId, string key);
    }
}

/// <summary>
/// The operator's <c>promo-budget-fund</c> (docs/VAN-HANH.md "Quỹ nhiệm vụ"), for a command line: ONE line of JSON on the output when the move is
/// done — the budget's balance after it and its ledger transaction, nothing else (the lead, C3b) —, what went wrong on the error stream, and an
/// exit code a script branches on (1 and 2 are Docker's and the worker's own).
/// </summary>
public static class PromoBudgetCommands
{
    public const string Name = "promo-budget-fund";

    /// <summary>Done: the coins moved, now or before under the same key.</summary>
    public const int Done = 0;

    /// <summary>Refused: nothing moved (the budget short of the coins asked back, or above the ceiling).</summary>
    public const int Refused = 3;

    /// <summary>Could not run: the arguments are not a command, or the database is out of reach before anything was asked.</summary>
    public const int CouldNotRun = 4;

    /// <summary>The key names a move of another content: nothing done for this one.</summary>
    public const int Conflict = 5;

    /// <summary>The move may or may not be done: run it again with the SAME key.</summary>
    public const int Unknown = 6;

    public const string Usage = $"usage: {Name} <amount> --key <key> --by <name> --note <text>   (amount: + fills the budget, - takes coins back)";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary><c>promo-budget-fund &lt;amount&gt; --key … --by … --note …</c> ⇒ <c>{"budget_after":…,"transaction":…}</c>.</summary>
    /// <param name="arguments">What follows the command's name.</param>
    public static async Task<int> FundAsync(PromoBudgetStore store, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments is not [var amountText, .. var rest]
            || !long.TryParse(amountText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)
            || !TryOptions(rest, out var options))
        {
            await errors.WriteLineAsync(Usage).ConfigureAwait(false);
            return CouldNotRun;
        }

        PromoBudgetOutcome outcome;
        try
        {
            outcome = await store.MoveAsync(options["--key"], amount, "worker:" + options["--by"], options["--note"], cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            await errors.WriteLineAsync($"{Name}: {ex.Message} Nothing was moved.").ConfigureAwait(false);
            return CouldNotRun;
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync($"{Name} could not run, so the move is NOT known to be done: run it again with the same key ({DatabaseErrors.Describe(ex)})")
                .ConfigureAwait(false);
            return Unknown;
        }

        switch (outcome)
        {
            case PromoBudgetOutcome.Done done:
                await output.WriteLineAsync(new JsonObject { ["budget_after"] = done.BudgetAfter, ["transaction"] = done.TransactionId }.ToJsonString(Compact))
                    .ConfigureAwait(false);
                return Done;
            case PromoBudgetOutcome.Refused refused:
                await errors.WriteLineAsync($"{Name}: {PromoBudgetStore.AnswerOf(refused.Why)}").ConfigureAwait(false);
                return Refused;
            case PromoBudgetOutcome.Conflict:
                await errors.WriteLineAsync($"{Name}: the key {options["--key"]} names a move of another amount, name or note; nothing was moved for this one")
                    .ConfigureAwait(false);
                return Conflict;
            default:
                await errors.WriteLineAsync($"{Name}: the move is NOT known to be done: run it again with the same key").ConfigureAwait(false);
                return Unknown;
        }
    }

    // --key, --by and --note, each once, nothing else.
    private static bool TryOptions(string[] arguments, out Dictionary<string, string> options)
    {
        options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arguments.Length != 6)
        {
            return false;
        }

        for (var i = 0; i < arguments.Length; i += 2)
        {
            if (arguments[i] is not ("--key" or "--by" or "--note") || !options.TryAdd(arguments[i], arguments[i + 1]))
            {
                return false;
            }
        }

        return true;
    }
}
