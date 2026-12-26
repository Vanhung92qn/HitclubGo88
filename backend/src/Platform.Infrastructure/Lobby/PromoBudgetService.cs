using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// THE PROMOTION BUDGET'S MOVES in the worker (V775's lobby.promo_budget_move, V842's admin page): every <see cref="Period"/>, the moves
/// still waiting, oldest first, each carried out by <see cref="PromoBudgetStore.CarryOutAsync"/> — which writes the coin issue and answers
/// the move in ONE ledger transaction, under the move's own key (<see cref="PromoBudgetStore.KeyOf"/>). This pass writes nothing itself: no
/// SQL of its own, no status of its own. It is the same shape as the house fund's pass (HouseFundMoveService, V581).
/// <list type="bullet">
/// <item>Done, refused: the store answered the move.</item>
/// <item>Unknown: the move waits, and the next pass sends it again under the SAME key (CLAUDE.md rule 10); the moves after it go on.</item>
/// <item>Anything else stops the pass there: the move and those after it wait for the next pass, under the same keys. Nothing is swallowed
/// to carry on. Its line is gathered (<see cref="FailureLines"/>): a move that fails every pass writes one line a minute, not one a second.</item>
/// </list>
/// The admin's page writes the order only (it holds no right to the ledger) and asks the move until this pass has answered it, so a pass is
/// short: one second, a few moves. A database with no move waiting reads an empty index each second and does nothing.
/// </summary>
public sealed partial class PromoBudgetService(PromoBudgetStore store, ILogger<PromoBudgetService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>Moves a pass takes at the most: an admin's clicks are few; more wait for the next pass.</summary>
    public const int MostPerPass = 20;

    private readonly FailureLines _failures = new(time, logger);

    /// <summary>One pass: how many moves it answered for good (done, refused).</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken) =>
        await CarryOutAsync(await store.ReadWaitingAsync(MostPerPass, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// The moves a pass read, in that order. A pass that read them before another answered them (a slow pass, or two workers) carries them
    /// out again under the same keys: the store finds each applied or answered, and nothing moves twice.
    /// </summary>
    internal async Task<int> CarryOutAsync(IReadOnlyList<PromoBudgetMove> moves, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var answered = 0;
        foreach (var move in moves)
        {
            // Not caught: an exception the store's outcomes do not name stops the pass (ExecuteAsync says so).
            var outcome = await store.CarryOutAsync(move, cancellationToken).ConfigureAwait(false);
            if (outcome is PromoBudgetOutcome.Done or PromoBudgetOutcome.Refused)
            {
                answered++;
            }
        }

        return answered;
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
                    // The pass stopped: its move and those after it wait, the same keys at the next pass.
                    _failures.Write(ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    /// <summary>
    /// The stopped pass's line, gathered as the house fund's pass gathers its own: a move that fails the same way at every pass would write
    /// a line a second. The first is written at once, then at most one each <see cref="Window"/>, saying how many were held back since the
    /// line before. Only the pass loop writes (one at a time).
    /// </summary>
    internal sealed class FailureLines(TimeProvider time, ILogger logger)
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private bool _started;
        private long _nextAt;
        private long _heldBack;

        public void Write(Exception exception)
        {
            var now = time.GetTimestamp();
            if (_started && now < _nextAt)
            {
                _heldBack++;
                return;
            }

            _started = true;
            _nextAt = now + (long)(Window.TotalSeconds * time.TimestampFrequency);
            Log.Failed(logger, exception, Period, _heldBack);
            _heldBack = 0;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Promo budget moves: the pass stopped; its move and those after it wait, the next pass in {Period}; {HeldBack} more since the last line")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period, long heldBack);
    }
}

public static class PromoBudgetServiceCollectionExtensions
{
    /// <summary>
    /// The worker's carrying out of the promotion budget's moves (<see cref="PromoBudgetService"/>, V775 and V842): the admin's page and the
    /// <c>promo-budget-fund</c> command both write the move, and this pass moves the coins. Requires <c>AddPlatformDatabase</c> and
    /// <c>AddPlatformLedger</c>.
    /// </summary>
    public static IServiceCollection AddPromoBudgetMoves(this IServiceCollection services)
    {
        services.TryAddSingleton<PromoBudgetStore>();
        services.AddHostedService<PromoBudgetService>();
        return services;
    }
}
