using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The loops of a background service run together (the cluster bus's, the login sweep's): one that ends while the service
/// runs ends the service at once, never at shutdown (review P4.6 rounds 1 and 2).
/// </summary>
public sealed class BackgroundLoopsTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_loop_that_fails_while_the_service_runs_fails_it_at_once_with_that_fault()
    {
        using var stopping = new CancellationTokenSource();
        var running = new TaskCompletionSource();
        var failing = new TaskCompletionSource();
        var supervised = BackgroundLoops.SuperviseAsync("the test service", stopping.Token, running.Task, failing.Task);

        var fault = new InvalidDataException("the loop's fault");
        failing.SetException(fault);

        Assert.Same(fault, await Assert.ThrowsAsync<InvalidDataException>(() => supervised.WaitAsync(Patience, Ct)));
    }

    [Fact]
    public async Task A_loop_that_returns_while_the_service_runs_fails_it_naming_the_service()
    {
        using var stopping = new CancellationTokenSource();
        var running = new TaskCompletionSource();
        var supervised = BackgroundLoops.SuperviseAsync("the test service", stopping.Token, running.Task, Task.CompletedTask);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => supervised.WaitAsync(Patience, Ct));
        Assert.Equal("A loop of the test service ended while it was running.", error.Message);
    }

    [Fact]
    public async Task Once_the_service_stops_every_loop_is_awaited_to_its_end_and_a_fault_met_there_is_the_services()
    {
        using var stopping = new CancellationTokenSource();
        var first = new TaskCompletionSource();
        var last = new TaskCompletionSource();
        var supervised = BackgroundLoops.SuperviseAsync("the test service", stopping.Token, first.Task, last.Task);

        // The stop asked, a loop that ends is no error; the service still waits for the other.
        await stopping.CancelAsync();
        first.SetResult();
        await Task.Delay(100, Ct);
        Assert.False(supervised.IsCompleted, $"the supervision is {supervised.Status} before its last loop ended");

        var fault = new InvalidDataException("a fault while stopping");
        last.SetException(fault);
        Assert.Same(fault, await Assert.ThrowsAsync<InvalidDataException>(() => supervised.WaitAsync(Patience, Ct)));
    }
}
