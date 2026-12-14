using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.HouseFund;

/// <summary>
/// THE HOUSE FUND MOVES in the worker (V581; the Tài Xỉu MD5 lane, M3d): every <see cref="Period"/>, the moves still waiting, oldest
/// first, each carried out by <see cref="HouseFundStore.MoveAsync"/> — which writes the transfer and answers the move in ONE ledger
/// transaction, under the move's own key (<see cref="HouseFundStore.KeyOf"/>). This pass writes nothing itself: no SQL of its own, no
/// status of its own.
/// <list type="bullet">
/// <item>Done, refused, stuck: the store answered the move (stuck is the store's critical log line, nothing compensated).</item>
/// <item>Gone: another pass answered it first.</item>
/// <item>Unknown, unavailable: the move waits, and the next pass sends it again under the SAME key (CLAUDE.md rule 10); the moves after
/// it go on.</item>
/// <item>Anything else stops the pass there (the lead, 14/12): the move and those after it wait for the next pass, under the same keys.
/// Nothing is swallowed to carry on.</item>
/// </list>
/// Every database runs it: one with no move waiting (Sunwin's, whose games have no fund) reads an empty index each second and does
/// nothing.
/// </summary>
public sealed partial class HouseFundMoveService(HouseFundStore store, ILogger<HouseFundMoveService> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    /// <summary>Moves a pass takes at the most: an admin's clicks are few; more wait for the next pass.</summary>
    public const int MostPerPass = 20;

    /// <summary>One pass: how many moves it answered for good (done, refused, stuck).</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken) =>
        await CarryOutAsync(await store.ReadWaitingAsync(MostPerPass, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// The moves a pass read, in that order. A pass that read them before another answered them (a slow pass, or two workers) carries
    /// them out again under the same keys: the store finds each applied or answered, and nothing moves twice.
    /// </summary>
    internal async Task<int> CarryOutAsync(IReadOnlyList<HouseFundMove> moves, CancellationToken cancellationToken)
    {
        var answered = 0;
        foreach (var move in moves)
        {
            // Not caught: an exception the store's outcomes do not name stops the pass (ExecuteAsync says so).
            var outcome = await store.MoveAsync(move, cancellationToken).ConfigureAwait(false);
            if (outcome is HouseFundMoveOutcome.Done or HouseFundMoveOutcome.Refused or HouseFundMoveOutcome.Stuck)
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
                    // The pass stopped: its move and those after it wait, the same keys at the next pass. Said every time.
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
        [LoggerMessage(Level = LogLevel.Error, Message = "House fund moves: the pass stopped; its move and those after it wait, the next pass in {Period}")]
        public static partial void Failed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class HouseFundMoveServiceCollectionExtensions
{
    /// <summary>
    /// The worker's carrying out of the house fund moves (<see cref="HouseFundMoveService"/>, V581). Requires <c>AddPlatformDatabase</c>
    /// and <see cref="LedgerServiceCollectionExtensions.AddPlatformLedger"/>.
    /// </summary>
    public static IServiceCollection AddHouseFundMoves(this IServiceCollection services)
    {
        services.TryAddSingleton<HouseFundStore>();
        services.AddHostedService<HouseFundMoveService>();
        return services;
    }
}
