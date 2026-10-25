using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>Lines a storm repeats: one per window, the next one written counting those held back.</summary>
public sealed class LogThrottleTests
{
    [Fact]
    public void The_first_line_is_written_then_none_until_the_window_has_passed_and_that_one_counts_the_others()
    {
        var clock = new FakeTimeProvider();
        var throttle = new LogThrottle(clock, TimeSpan.FromSeconds(10));

        Assert.True(throttle.TryWrite(out var first));
        Assert.Equal(0, first);
        for (var i = 0; i < 4; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.False(throttle.TryWrite(out _));
        }

        // 9.9 s after the line: still within its window.
        clock.Advance(TimeSpan.FromMilliseconds(1900));
        Assert.False(throttle.TryWrite(out _));

        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(throttle.TryWrite(out var heldBack));
        Assert.Equal(5, heldBack);

        // The count starts again from the line written.
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryWrite(out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void The_admission_lines_have_a_window_of_10_s_each_and_one_kind_does_not_hold_back_the_other()
    {
        var clock = new FakeTimeProvider();
        var log = new AdmissionLog(clock);

        // Pinned by hand: the window P4 entry condition 6 states.
        Assert.Equal(TimeSpan.FromSeconds(10), AdmissionLog.Window);
        Assert.True(log.Unavailable.TryWrite(out _));
        Assert.True(log.Failed.TryWrite(out _));
        Assert.False(log.Unavailable.TryWrite(out _));
        Assert.False(log.Failed.TryWrite(out _));
    }
}
