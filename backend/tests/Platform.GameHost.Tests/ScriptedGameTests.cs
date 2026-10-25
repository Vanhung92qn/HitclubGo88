using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The stage's own double (<see cref="ScriptedGame"/>), where it could mislead the tests that stand on it: what
/// <see cref="DriverStage"/> reads to know that a driver's loops are at rest.
/// </summary>
public sealed class ScriptedGameTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A call that hangs counts as waiting until its token ends it — and is counted out ONCE, by the time the
    /// cancellation returns, whichever gets there first: the token's callback, or the end of the call itself. The end of
    /// the call is a continuation on the thread pool, and it disposes the callback's registration; when another thread
    /// ran it before the cancelling thread had reached the callback, the callback was unregistered unrun and the call
    /// stayed counted for ever. The stage then waited for "every loop asleep or inside a call" that could not be true
    /// again — "Never got to where the driver waits for the clock (2 asleep, 1 in a call)", fifteen seconds later: once
    /// in a few hundred hangs on an idle machine (measured: 54 of 20,000), more on a busy one. Here twenty thousand
    /// hangs are ended from four threads at once.
    /// </summary>
    [Fact]
    public async Task A_call_that_hangs_is_counted_out_once_by_the_time_its_cancellation_returns()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(
            async () =>
            {
                var game = new ScriptedGame(TimeProvider.System) { Hangs = call => call == StoreCall.ReadLatestRound };
                for (var hang = 0; hang < 5_000; hang++)
                {
                    using var budget = new CancellationTokenSource();
                    var call = game.ReadLatestRoundAsync(budget.Token);
                    Assert.Equal(1, game.Waiting);

                    await budget.CancelAsync();

                    Assert.Equal(0, game.Waiting);
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
                    Assert.Equal(0, game.Waiting);
                }
            },
            Ct)));
    }
}
