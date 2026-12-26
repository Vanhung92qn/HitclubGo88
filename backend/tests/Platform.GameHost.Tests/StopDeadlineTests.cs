namespace Platform.GameHost.Tests;

/// <summary>The gamehost's process ends within a limit of its stop, whatever still waits (<see cref="StopDeadline"/>).</summary>
public sealed class StopDeadlineTests
{
    private static readonly TimeSpan Never = TimeSpan.FromMinutes(5);

    [Fact]
    public void A_host_still_running_past_its_limit_is_ended()
    {
        using var ended = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        using var deadline = new StopDeadline(TimeSpan.FromMilliseconds(50), ended.Set, stop.Token);

        stop.Cancel();

        Assert.True(ended.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "the process of a host that never ended was left running");
    }

    [Fact]
    public void A_host_that_was_not_told_to_stop_is_never_ended()
    {
        using var ended = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        using (new StopDeadline(TimeSpan.Zero, ended.Set, stop.Token))
        {
            Assert.False(ended.Wait(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken), "a host that serves was ended");
        }

        Assert.False(ended.IsSet);
    }

    [Fact]
    public void A_host_that_ends_in_time_is_not_ended_a_second_time()
    {
        using var ended = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        using (new StopDeadline(Never, ended.Set, stop.Token))
        {
            stop.Cancel();
        }

        // Disposed: its thread is joined, so nothing can end the process any more.
        Assert.False(ended.IsSet);
    }

    [Fact]
    public void The_limit_lies_between_the_hosts_own_and_dockers()
    {
        Assert.True(StopDeadline.Limit > Realtime.SocketDrain.ShutdownTimeout, "the host's own stop would be cut short");
        Assert.True(StopDeadline.Limit < TimeSpan.FromSeconds(90), "Docker's stop_grace_period (deploy/compose.yml) comes first");
    }
}
