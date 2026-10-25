using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The one door for the database work sockets cause (docs/THIET-KE-P4.md §4.3): 24 queries at once, the rest waiting on
/// their own budget, and every permit coming back whatever the query did.
/// </summary>
public sealed class DatabaseGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Twenty_four_queries_run_at_once_and_the_others_start_as_permits_come_back()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var queries = Enumerable.Range(0, 30)
            .Select(_ => gate.RunAsync(
                async _ =>
                {
                    Interlocked.Increment(ref started);
                    await release.Task;
                    return 1;
                },
                Ct))
            .ToList();
        await Task.Delay(200, Ct);

        // Pinned by hand: below the host's pool of 40 connections.
        Assert.Equal(24, Volatile.Read(ref started));
        Assert.Equal(24, gate.InUse);

        release.SetResult();
        Assert.Equal(30, (await Task.WhenAll(queries).WaitAsync(TimeSpan.FromSeconds(10), Ct)).Sum());
        Assert.Equal(0, gate.InUse);
    }

    [Fact]
    public async Task Two_background_queries_run_at_once_while_players_hold_every_permit_and_the_others_wait_their_turn()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var players = Enumerable.Range(0, 24).Select(_ => gate.RunAsync(async _ => { await release.Task; return 0; }, Ct)).ToList();
        var started = 0;

        var background = Enumerable.Range(0, 5)
            .Select(_ => gate.RunBackgroundAsync(
                async _ =>
                {
                    Interlocked.Increment(ref started);
                    await release.Task;
                    return 1;
                },
                Ct))
            .ToList();
        await Task.Delay(200, Ct);

        // Pinned by hand (docs/THIET-KE-P4.md §4.3): 2 of their own beside the players' 24 — 26, below the pool's 40.
        Assert.Equal(2, Volatile.Read(ref started));
        Assert.Equal(24, gate.InUse);

        release.SetResult();
        Assert.Equal(5, (await Task.WhenAll(background).WaitAsync(TimeSpan.FromSeconds(10), Ct)).Sum());
        await Task.WhenAll(players).WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_query_waiting_for_a_permit_ends_with_the_callers_token_and_never_runs()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holders = Enumerable.Range(0, 24).Select(_ => gate.RunAsync(async _ => { await release.Task; return 0; }, Ct)).ToList();
        var ran = false;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        budget.CancelAfter(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gate.RunAsync(_ => { ran = true; return Task.FromResult(0); }, budget.Token).WaitAsync(TimeSpan.FromSeconds(10), Ct));

        Assert.False(ran);
        release.SetResult();
        await Task.WhenAll(holders).WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_query_that_fails_gives_its_permit_back()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);

        // More failures than permits: one kept by each would leave the gate shut, and the next wait would end with the
        // token instead of the query's own exception.
        for (var i = 0; i < 30; i++)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => gate.RunAsync<int>(_ => throw new InvalidOperationException("the database refused"), patience.Token));
        }

        Assert.Equal(0, gate.InUse);
    }
}
