using System.Reflection;
using Microsoft.Extensions.Time.Testing;

namespace Platform.GameHost.Tests;

/// <summary>
/// The step of a staged clock (<see cref="StagedClock.AdvanceAsync"/>) and the private gate of FakeTimeProvider it waits on: a callback
/// of a fake clock fires inline on whichever thread moves the clock or sets a timer, one waker at a time, and an Advance that meets the
/// gate held fires nothing itself (<see cref="StagedClock.WakeGate"/>).
/// </summary>
public sealed class StagedClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_fake_clock_still_has_the_gate_a_step_waits_on()
    {
        Assert.True(
            StagedClock.WakeGate is { } gate && gate.FieldType == typeof(int) && !gate.IsStatic,
            "FakeTimeProvider no longer has the instance field int _wakeWaitersGate that StagedClock.AdvanceAsync waits on. Microsoft.Extensions.TimeProvider.Testing "
            + $"is pinned at 10.10.0 (this run: {typeof(FakeTimeProvider).Assembly.GetName().Version}); whoever moves it on reads FakeTimeProvider.WakeWaiters again "
            + "and says how a step now knows that its Advance fires what it made due.");
    }

    [Fact]
    public async Task A_step_waits_while_a_callback_holds_the_gate_then_fires_what_it_made_due()
    {
        var clock = new StagedClock(Start);
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var fired = 0;
        using var first = clock.CreateTimer(_ => Hold(holding, release), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        using var second = clock.CreateTimer(_ => Interlocked.Increment(ref fired), null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);

        // Another thread moves the clock first: the callback it fires holds the gate until released.
        var holder = Task.Run(() => clock.Advance(TimeSpan.FromSeconds(1)), Ct);
        Assert.True(holding.Wait(TimeSpan.FromSeconds(15), Ct), "The first callback never ran.");
        Assert.True(clock.Waking, "A callback is running, yet the gate reads open: the step would not know to wait.");

        var step = clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);
        Assert.False(step.IsCompleted, "The step moved the clock while a callback held the gate: its Advance fired nothing itself.");
        Assert.Equal(0, Volatile.Read(ref fired));

        release.Set();
        await step;
        Assert.Equal(1, Volatile.Read(ref fired));
        Assert.Equal(Start.AddSeconds(2), clock.GetUtcNow());
        await holder;
    }

    [Fact]
    public async Task A_gate_held_past_the_patience_fails_the_step_and_names_the_callback_that_holds_it()
    {
        var clock = new StagedClock(Start);
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var timer = clock.CreateTimer(_ => Hold(holding, release), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        var holder = Task.Run(() => clock.Advance(TimeSpan.FromSeconds(1)), Ct);
        Assert.True(holding.Wait(TimeSpan.FromSeconds(15), Ct), "The callback never ran.");

        try
        {
            var failed = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => clock.AdvanceAsync(TimeSpan.FromSeconds(1)));
            Assert.Contains("gate stayed shut", failed.Message, StringComparison.Ordinal);
            // The callback is this test's lambda: its method is named after the test, its type after this class.
            Assert.Contains(nameof(StagedClockTests), failed.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(A_gate_held_past_the_patience_fails_the_step_and_names_the_callback_that_holds_it), failed.Message, StringComparison.Ordinal);
            Assert.Equal(Start.AddSeconds(1), clock.GetUtcNow());
        }
        finally
        {
            release.Set();
        }

        await holder;
    }

    [Fact]
    public async Task A_gate_left_shut_with_no_callback_running_fails_the_step_and_says_so()
    {
        var clock = new StagedClock(Start);
        StagedClock.WakeGate!.SetValue(clock, 1);

        var failed = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => clock.AdvanceAsync(TimeSpan.FromSeconds(1)));
        Assert.Contains("No callback of this clock is running", failed.Message, StringComparison.Ordinal);
        Assert.Equal(Start, clock.GetUtcNow());
    }

    private static void Hold(ManualResetEventSlim holding, ManualResetEventSlim release)
    {
        holding.Set();
        release.Wait();
    }
}
