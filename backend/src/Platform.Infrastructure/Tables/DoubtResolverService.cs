using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// THE RESOLVER OF ROUNDS IN DOUBT in the worker (docs/THIET-KE-P6.md §5.16, the reaper's half that fences nothing): one
/// pass of <see cref="ITableSlots.SweepRoundsInDoubtAsync"/> every <see cref="Period"/>, over every slot — so that a round
/// left playing under its closed table is ended even when the host that would end it is gone, hangs, or never runs its
/// own pass. It runs BESIDE each host's own pass, and both may take the same round at once: each round is voided under
/// its own key (<c>tx:card-void:{id}</c>, the same intent for every voider) and its status moves on its row once — the
/// second voider is answered as a replay, or waits for the first and is told the round has moved; the words of a void are
/// written only by the void that applies, and a quarantine moves only a round still playing. Nothing is fenced here:
/// fencing a slot by its heartbeat's age is the reaper's other half, not built (M2). On the same period, right after it,
/// THE CASH-OUT OF TABLE STACKS NOBODY USES (<see cref="ITableSlots.CashOutStrandedAsync"/>, docs/THIET-KE-VI-BAN.md §5):
/// a round this pass ended may have been the last thing holding a sitting's chips.
/// </summary>
public sealed partial class DoubtResolverService(ITableSlots slots, TimeProvider time, ILogger<DoubtResolverService> logger) : BackgroundService
{
    /// <summary>A pass every fifteen seconds (§5.16, the reaper's period).</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(15);

    /// <summary>One pass: the rounds in doubt for at least the store's grace are voided — or quarantined — and the pass says what it did.</summary>
    public async Task<StoreAnswer<DoubtSweep>> PassAsync(CancellationToken cancellationToken)
    {
        var answer = await slots.SweepRoundsInDoubtAsync(CardTableStore.DoubtGrace, TableNotices.RoundRefunded, TableNotices.RoundUnderReview, cancellationToken)
            .ConfigureAwait(false);
        switch (answer)
        {
            case StoreAnswer<DoubtSweep>.Done { Value: var pass } when pass.RoundsQuarantined + pass.RoundsLeft > 0:
                Log.PassedWithTrouble(logger, pass.RoundsVoided, pass.RoundsQuarantined, pass.RoundsLeft);
                break;
            case StoreAnswer<DoubtSweep>.Done { Value: var pass } when pass.RoundsVoided > 0:
                Log.Passed(logger, pass.RoundsVoided);
                break;
            case StoreAnswer<DoubtSweep>.Done:
                break;
            default:
                Log.NotAnswered(logger, Period);
                break;
        }

        return answer;
    }

    /// <summary>One pass of the cash-out of table stacks nobody uses: each under its sitting's key, and the pass says what it did.</summary>
    public async Task<StoreAnswer<StackSweep>> CashOutPassAsync(CancellationToken cancellationToken)
    {
        var answer = await slots.CashOutStrandedAsync(cancellationToken).ConfigureAwait(false);
        switch (answer)
        {
            case StoreAnswer<StackSweep>.Done { Value: var pass } when pass.Left > 0:
                Log.StacksLeft(logger, pass.CashedOut, pass.Left);
                break;
            case StoreAnswer<StackSweep>.Done { Value: var pass } when pass.CashedOut > 0:
                Log.StacksCashedOut(logger, pass.CashedOut);
                break;
            case StoreAnswer<StackSweep>.Done:
                break;
            default:
                Log.StacksNotAnswered(logger, Period);
                break;
        }

        return answer;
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
                    // A pass that could not run leaves the rounds in doubt for the next: said every time.
                    Log.Failed(logger, ex, Period);
                }

                try
                {
                    await CashOutPassAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.StacksFailed(logger, ex, Period);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Rounds in doubt: {Voided} voided by the worker's resolver")]
        public static partial void Passed(ILogger logger, int voided);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Rounds in doubt: {Voided} voided, {Quarantined} quarantined (look at them: tables-void), {Left} left for the next pass")]
        public static partial void PassedWithTrouble(ILogger logger, int voided, int quarantined, int left);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Rounds in doubt: the database did not answer the resolver's pass; the next in {Period}")]
        public static partial void NotAnswered(ILogger logger, TimeSpan period);

        [LoggerMessage(Level = LogLevel.Error, Message = "Rounds in doubt: the resolver's pass failed; the next in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);

        [LoggerMessage(Level = LogLevel.Information, Message = "Table stacks nobody uses: {CashedOut} cashed out by the worker")]
        public static partial void StacksCashedOut(ILogger logger, int cashedOut);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Table stacks nobody uses: {CashedOut} cashed out, {Left} left for the next pass")]
        public static partial void StacksLeft(ILogger logger, int cashedOut, int left);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Table stacks nobody uses: the database did not answer the pass; the next in {Period}")]
        public static partial void StacksNotAnswered(ILogger logger, TimeSpan period);

        [LoggerMessage(Level = LogLevel.Error, Message = "Table stacks nobody uses: the pass failed; the next in {Period}")]
        public static partial void StacksFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}
