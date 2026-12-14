using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.HouseFund;

/// <summary>A move's state in <c>game.house_fund_move</c> (V581).</summary>
public enum HouseFundMoveStatus : short
{
    Waiting = 0,
    Done = 1,
    Refused = 2,
    Stuck = 3,
}

/// <summary>Why a move was refused: nothing moved.</summary>
public enum HouseFundRefusal
{
    /// <summary>Emptying the fund by more than it holds. What its open rounds hold is in their escrows, never in the fund.</summary>
    ShortOfFunds = 1,

    /// <summary>Filling the fund above the JavaScript-safe most.</summary>
    AboveTheCeiling = 2,
}

/// <summary>One move to carry out, as the worker read it.</summary>
public sealed record HouseFundMove(long Id, short GameId, long Amount);

/// <summary>What carrying out a move came to: as <c>MoneyAdjustmentOutcome</c>'s, the ledger's contract decides (CLAUDE.md §3.3).</summary>
public abstract record HouseFundMoveOutcome
{
    /// <summary>The coins moved — by this call, or by an earlier attempt under the same key (<paramref name="Replayed"/>).</summary>
    public sealed record Done(long FundAfter, long TransactionId, bool Replayed) : HouseFundMoveOutcome;

    /// <summary>Refused, and the move says so now: nothing moved.</summary>
    public sealed record Refused(HouseFundRefusal Why) : HouseFundMoveOutcome;

    /// <summary>The move was not waiting any more (another pass answered it first): nothing done here.</summary>
    public sealed record Gone : HouseFundMoveOutcome;

    /// <summary>Marked stuck, nothing compensated: its key is applied by another intent (CLAUDE.md rule 3).</summary>
    public sealed record Stuck(long AppliedTransactionId) : HouseFundMoveOutcome;

    /// <summary>An attempt may have committed and the ledger could not tell: the move waits, sent again under the SAME key (CLAUDE.md rule 10).</summary>
    public sealed record Unknown(UnknownOutcomeCause Cause) : HouseFundMoveOutcome;

    /// <summary>The database could not be used, and nothing of this attempt was applied: the move waits for the next pass.</summary>
    public sealed record Unavailable : HouseFundMoveOutcome;
}

/// <summary>
/// The house funds (V581; <see cref="AccountKind.HouseFund"/>): a house-banked game's money, never below zero — the game's loss limit by
/// constraint (CLAUDE.md rule 5). Its own rounds hold from it what their winners could take above the stakes, and give the rest back when
/// they end; the only other way in or out is a MOVE from or to the house's capital (<see cref="AccountKind.HouseCapital"/>), carried out
/// here: ONE ledger transfer referenced <see cref="LedgerReferenceKind.HouseFundMove"/> (the move's id) and keyed
/// <c>tx:house-fund-move:&lt;id&gt;</c>, with the move's row answered IN that transaction by a conditional update of a move still waiting
/// (CLAUDE.md rule 18): the move says done if and only if the coins moved.
/// </summary>
/// <remarks>
/// <para>Decided under the locks of both accounts (<see cref="PostgresLedger.PostWithinLockedAsync"/>): the fund's balance as the lock found
/// it says whether a move out may take its amount. The money an open round holds is in that round's escrow, not in the fund, so a move
/// out cannot touch it and needs to know nothing of the rounds. A refusal moves nothing and leaves the key unused; the move then says
/// "refused" by a conditional update of its own.</para>
/// <para>The ledger's contract decides the rest: an unknown outcome leaves the move waiting, sent again under the SAME key at the next
/// pass; an idempotency conflict is a bug, marked stuck and never compensated; anything else says only that this call stopped.</para>
/// </remarks>
public sealed partial class HouseFundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, ILogger<HouseFundStore> logger)
{
    /// <summary>The key of a move's transfer.</summary>
    public static IdempotencyKey KeyOf(long moveId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"tx:house-fund-move:{moveId}"));

    /// <summary>
    /// The fund of <paramref name="gameId"/> (game.house_fund). A game without one is not house-banked: whoever asks stops there, it never
    /// plays without a fund (CLAUDE.md rule 16).
    /// </summary>
    public static async Task<AccountId> FundOfAsync(NpgsqlDataSource dataSource, short gameId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT f.account_id
              FROM game.house_fund AS f
              JOIN ledger.account AS a ON a.id = f.account_id AND a.kind = {(short)AccountKind.HouseFund} AND a.owner_id = f.game_id
             WHERE f.game_id = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id
            ? new AccountId(id)
            : throw new InvalidOperationException($"Game {gameId} has no house fund (game.house_fund, an account of kind 75 it owns): it is not house-banked.");
    }

    /// <summary>The moves still waiting, oldest first, <paramref name="limit"/> at the most.</summary>
    public async Task<IReadOnlyList<HouseFundMove>> ReadWaitingAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT m.id, m.game_id, m.amount FROM game.house_fund_move AS m WHERE m.status = {(short)HouseFundMoveStatus.Waiting} ORDER BY m.id LIMIT $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var moves = new List<HouseFundMove>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            moves.Add(new HouseFundMove(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
        }

        return moves;
    }

    /// <summary>Carries out one move: see the class.</summary>
    /// <remarks>
    /// The caller's cancellation and any exception the ledger's contract does not name are not caught: they say only that this call
    /// stopped, and the move waits for the next pass.
    /// </remarks>
    public async Task<HouseFundMoveOutcome> MoveAsync(HouseFundMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        var fund = await FundOfAsync(dataSource, move.GameId, cancellationToken).ConfigureAwait(false);
        var capital = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var key = KeyOf(move.Id);
        try
        {
            var posted = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Transfer,
                    new LedgerReference(LedgerReferenceKind.HouseFundMove, move.Id),
                    string.Create(CultureInfo.InvariantCulture, $"house-fund-move|{move.Id}|{move.GameId}|{move.Amount}"),
                    [capital, fund],
                    async (context, balances, inner) =>
                    {
                        var after = checked(balances[fund] + move.Amount);
                        if (after < 0)
                        {
                            throw new RefusedException(HouseFundRefusal.ShortOfFunds);
                        }

                        if (after > MoneyLimits.MaxAbsoluteAmount)
                        {
                            throw new RefusedException(HouseFundRefusal.AboveTheCeiling);
                        }

                        await using (var update = context.CreateCommand(
                            $"""
                            UPDATE game.house_fund_move
                               SET status = {(short)HouseFundMoveStatus.Done}, fund_after = $2, done_at = clock_timestamp()
                             WHERE id = $1 AND status = {(short)HouseFundMoveStatus.Waiting} AND game_id = $3 AND amount = $4
                            """))
                        {
                            update.Parameters.Add(Bigint(move.Id));
                            update.Parameters.Add(Bigint(after));
                            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = move.GameId });
                            update.Parameters.Add(Bigint(move.Amount));
                            if (await update.ExecuteNonQueryAsync(inner).ConfigureAwait(false) != 1)
                            {
                                // Answered by another pass, or not the move this pass read: no coins move.
                                throw new GoneException();
                            }
                        }

                        return (IEnumerable<Posting>)[new Posting(capital, -move.Amount), new Posting(fund, move.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var replayed = posted.Status == PostingStatus.AlreadyApplied;
            var fundAfter = replayed
                ? await FundAfterOfAsync(move.Id, cancellationToken).ConfigureAwait(false)
                : posted.Entries.Single(entry => entry.Account == fund).BalanceAfter;
            Log.Done(logger, move.Id, move.GameId, move.Amount, fundAfter, posted.TransactionId, replayed);
            return new HouseFundMoveOutcome.Done(fundAfter, posted.TransactionId, replayed);
        }
        catch (RefusedException refused)
        {
            if (!await AnswerAsync(move.Id, HouseFundMoveStatus.Refused, NoteOf(refused.Why), cancellationToken).ConfigureAwait(false))
            {
                return new HouseFundMoveOutcome.Gone();
            }

            Log.Refused(logger, move.Id, move.GameId, move.Amount, refused.Why);
            return new HouseFundMoveOutcome.Refused(refused.Why);
        }
        catch (GoneException)
        {
            return new HouseFundMoveOutcome.Gone();
        }
        catch (IdempotencyConflictException conflict)
        {
            Log.Conflict(logger, move.Id, key.Value, conflict.AppliedTransactionId);
            var note = string.Create(
                CultureInfo.InvariantCulture,
                $"Khoá {key.Value} đã được một ý định khác dùng (giao dịch sổ cái #{conflict.AppliedTransactionId}): cần người vận hành xem sổ cái.");
            return await AnswerAsync(move.Id, HouseFundMoveStatus.Stuck, note, cancellationToken).ConfigureAwait(false)
                ? new HouseFundMoveOutcome.Stuck(conflict.AppliedTransactionId)
                : new HouseFundMoveOutcome.Gone();
        }
        catch (LedgerOutcomeUnknownException unknown)
        {
            Log.Unknown(logger, move.Id, key.Value, unknown.Cause);
            return new HouseFundMoveOutcome.Unknown(unknown.Cause);
        }
        catch (LedgerUnavailableException unavailable)
        {
            Log.Unavailable(logger, unavailable, move.Id);
            return new HouseFundMoveOutcome.Unavailable();
        }
    }

    /// <summary>The words a move's refusal shows on the admin page.</summary>
    public static string NoteOf(HouseFundRefusal why) => why switch
    {
        HouseFundRefusal.ShortOfFunds => "Từ chối: quỹ không đủ để rút số này (tiền các ván đang mở đang giữ nằm ở ký quỹ của ván, không ở quỹ). Không có gì thay đổi.",
        HouseFundRefusal.AboveTheCeiling => "Từ chối: số dư quỹ sau khi nạp vượt 9.007.199.254.740.991. Không có gì thay đổi.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };

    // A move's end without coins (refused, stuck), on a move still waiting only (rule 18): false when it was not.
    private async Task<bool> AnswerAsync(long moveId, HouseFundMoveStatus status, string answer, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.house_fund_move
               SET status = $2, answer = $3, done_at = clock_timestamp()
             WHERE id = $1 AND status = {(short)HouseFundMoveStatus.Waiting}
            """);
        command.Parameters.Add(Bigint(moveId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)status });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = answer });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // A replayed move's balance after, as the transaction that applied it wrote it on the move. Never 0 for a read that found nothing:
    // a move found applied says done (CLAUDE.md rule 20).
    private async Task<long> FundAfterOfAsync(long moveId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT m.fund_after FROM game.house_fund_move AS m WHERE m.id = $1 AND m.status = {(short)HouseFundMoveStatus.Done}");
        command.Parameters.Add(Bigint(moveId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long after
            ? after
            : throw new InvalidOperationException($"House fund move {moveId}: its transfer is applied and the move does not say done.");
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    /// <summary>Thrown by the work to refuse under the lock: rolls the transaction back, the key unused.</summary>
    private sealed class RefusedException(HouseFundRefusal why) : Exception($"Refused: {why}.")
    {
        public HouseFundRefusal Why { get; } = why;
    }

    /// <summary>Thrown by the work when the move is not waiting any more: rolls the transaction back, no coins move.</summary>
    private sealed class GoneException() : Exception("The move is not waiting any more.");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "House fund move {MoveId} of game {GameId}: {Amount} moved, the fund holds {FundAfter} (ledger transaction {TransactionId}, replayed {Replayed})")]
        public static partial void Done(ILogger logger, long moveId, short gameId, long amount, long fundAfter, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "House fund move {MoveId} of game {GameId}: {Amount} refused ({Why}); nothing moved")]
        public static partial void Refused(ILogger logger, long moveId, short gameId, long amount, HouseFundRefusal why);

        [LoggerMessage(Level = LogLevel.Critical, Message = "House fund move {MoveId}: its key {Key} is applied by another intent (ledger transaction {AppliedTransactionId}); marked stuck, nothing compensated")]
        public static partial void Conflict(ILogger logger, long moveId, string key, long appliedTransactionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "House fund move {MoveId}: the outcome under key {Key} is not known ({Cause}); it waits and goes again under the same key")]
        public static partial void Unknown(ILogger logger, long moveId, string key, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "House fund move {MoveId}: the database could not be used, nothing applied; it waits")]
        public static partial void Unavailable(ILogger logger, Exception exception, long moveId);
    }
}
