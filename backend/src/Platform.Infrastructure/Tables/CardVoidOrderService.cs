using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// THE ADMIN'S VOID ORDERS in the worker (docs/THIET-KE-ADMIN-GAME-BAI.md §7, V211): every <see cref="Period"/>, the orders
/// waiting in game.card_void_order, oldest first, each carried out with the operator's void the worker already has — the
/// one <c>tables-void</c> runs (<see cref="CardTableStore.OperatorVoidAsync"/>: the round's own key, the same intent for
/// every voider, its brake) — and its answer written on the order, by a conditional update of a waiting order:
/// <list type="bullet">
/// <item>voided (or voided already) — the void has COMMITTED: the order says so (status 1);</item>
/// <item>refused, by the store or by its brake — nothing was changed: the order says why (status 2), and may be ordered again;</item>
/// <item>an outcome it cannot tell — the order waits, and the next pass sends the same void again under the same key
///   (CLAUDE.md rule 10): never "failed", never a new key.</item>
/// </list>
/// </summary>
public sealed partial class CardVoidOrderService(NpgsqlDataSource dataSource, CardTableStore store, ILogger<CardVoidOrderService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    /// <summary>Orders a pass takes at the most: an operator's orders are few; more wait for the next pass.</summary>
    public const int MostPerPass = 10;

    /// <summary>One pass: how many orders it answered for good (voided or refused).</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var orders = new List<(long Round, string By, string Note)>();
        await using (var read = dataSource.CreateCommand(
            "SELECT o.round_id, o.asked_by, o.note FROM game.card_void_order AS o WHERE o.status = 0 ORDER BY o.asked_at, o.round_id LIMIT $1"))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MostPerPass });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                orders.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        var answered = 0;
        foreach (var (round, by, note) in orders)
        {
            if (await CarryOutAsync(round, by, note, cancellationToken).ConfigureAwait(false))
            {
                answered++;
            }
        }

        return answered;
    }

    // One order: true when it was answered for good, false when it waits for the next pass.
    private async Task<bool> CarryOutAsync(long round, string by, string note, CancellationToken cancellationToken)
    {
        MoneyOutcome<VoidedRound, OperatorVoidRefusal> outcome;
        try
        {
            outcome = await store.OperatorVoidAsync(round, SlotCommands.OperatorVoidNotice, by, note, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Not known to be voided, nor known not to be: the same void again at the next pass.
            Log.NotKnown(logger, ex, round);
            await WaitAsync(round, $"Chưa rõ kết quả ({ex.GetType().Name}); thử lại ở lượt sau.", cancellationToken).ConfigureAwait(false);
            return false;
        }

        switch (outcome)
        {
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied applied:
                // COMMITTED before this line: only now does the order say "voided" (rule 19).
                Log.Voided(logger, round, by, applied.Replayed);
                return await AnswerAsync(round, 1, string.Create(
                    CultureInfo.InvariantCulture,
                    $"{(applied.Replayed ? "Đã huỷ từ trước" : "Đã huỷ và hoàn tiền")} (giao dịch sổ cái #{applied.TransactionId}, {applied.Value.Seats.Length} ghế)."), cancellationToken).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused refused:
                return await AnswerAsync(round, 2, refused.Why switch
                {
                    OperatorVoidRefusal.NoSuchRound => "Không có ván này.",
                    OperatorVoidRefusal.RoundSettled => "Ván đã quyết toán: kết quả giữ nguyên.",
                    _ => string.Create(
                        CultureInfo.InvariantCulture,
                        $"Ván đang chơi ở một bàn mở của máy chủ bàn còn sống: máy chủ đó tự chơi ván. Hãy đóng bàn (bàn sẽ huỷ-hoàn ván), hoặc chờ máy chủ im lặng {CardTableStore.OperatorVoidHolderSilentFor.TotalSeconds:0} giây rồi ra lệnh lại."),
                }, cancellationToken).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Invalid invalid:
                return await AnswerAsync(round, 2, $"Phanh của lệnh huỷ từ chối: {invalid.Detail}. Tiền của ván phải được xử lý trước.", cancellationToken).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Conflict conflict:
                return await AnswerAsync(round, 2, string.Create(
                    CultureInfo.InvariantCulture,
                    $"Khoá huỷ của ván đã được một ý định khác dùng (giao dịch sổ cái #{conflict.AppliedTransactionId}): xem trong sổ cái."), cancellationToken).ConfigureAwait(false);
            case MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Unknown unknown:
                Log.Unknown(logger, round, unknown.Cause);
                await WaitAsync(round, $"Chưa rõ kết quả ({unknown.Cause}); thử lại ở lượt sau.", cancellationToken).ConfigureAwait(false);
                return false;
            default:
                await WaitAsync(round, "Cơ sở dữ liệu chưa trả lời; thử lại ở lượt sau.", cancellationToken).ConfigureAwait(false);
                return false;
        }
    }

    // The order's answer, on a WAITING order only (rule 18): false when it was answered already (by an earlier pass).
    private async Task<bool> AnswerAsync(long round, short status, string answer, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            UPDATE game.card_void_order AS o
               SET status = $2, answer = $3, answered_at = clock_timestamp(), tries = o.tries + 1
             WHERE o.round_id = $1 AND o.status = 0
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = status });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = answer });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // The order waits: one try more, and what is known so far.
    private async Task WaitAsync(long round, string answer, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE game.card_void_order AS o SET answer = $2, tries = o.tries + 1 WHERE o.round_id = $1 AND o.status = 0");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = answer });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        try
        {
            do
            {
                try
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // The orders wait for the next pass: said every time.
                    Log.Failed(logger, ex, Period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "The admin's void order of round {RoundId} by {By}: voided (a replay: {Replayed})")]
        public static partial void Voided(ILogger logger, long roundId, string by, bool replayed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The admin's void order of round {RoundId}: no known outcome ({Cause}); the same void again at the next pass")]
        public static partial void Unknown(ILogger logger, long roundId, Platform.Core.Ledger.UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The admin's void order of round {RoundId}: the void could not run; the same void again at the next pass")]
        public static partial void NotKnown(ILogger logger, Exception exception, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "The admin's void orders: the pass failed; the next in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);
    }
}
