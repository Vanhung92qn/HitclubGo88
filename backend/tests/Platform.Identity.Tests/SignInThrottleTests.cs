using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// Password guessing per account (docs/HOP-DONG-DANG-NHAP.md): an attempt is counted when it begins, so attempts sent
/// together are counted together; forgotten on the right password; and refused, never let through uncounted, when no room
/// is left to count it (review P4.6 round 4).
/// </summary>
public sealed class SignInThrottleTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 8, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Attempts_sent_together_are_counted_together()
    {
        var throttle = new SignInThrottle(new ManualClock(Start));

        var begun = await Task.WhenAll(Enumerable.Range(0, 120).Select(_ => Task.Run(() => throttle.TryBegin(42))));

        Assert.Equal(LoginPolicy.FailedSignInsAllowed, begun.Count(b => b));
    }

    [Fact]
    public void An_account_that_had_its_attempts_is_refused_until_its_window_ends_and_no_other_account_is()
    {
        var clock = new ManualClock(Start);
        var throttle = new SignInThrottle(clock);
        for (var i = 0; i < LoginPolicy.FailedSignInsAllowed; i++)
        {
            Assert.True(throttle.TryBegin(42));
        }

        Assert.False(throttle.TryBegin(42));
        Assert.True(throttle.TryBegin(43));
        clock.Advance(LoginPolicy.ThrottleWindow - TimeSpan.FromSeconds(1));
        Assert.False(throttle.TryBegin(42));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(throttle.TryBegin(42));
    }

    [Fact]
    public void The_right_password_forgets_the_attempts_before_it()
    {
        var throttle = new SignInThrottle(new ManualClock(Start));
        for (var i = 0; i < LoginPolicy.FailedSignInsAllowed; i++)
        {
            Assert.True(throttle.TryBegin(42));
        }

        throttle.Succeeded(42);

        for (var i = 0; i < LoginPolicy.FailedSignInsAllowed; i++)
        {
            Assert.True(throttle.TryBegin(42));
        }

        Assert.False(throttle.TryBegin(42));
    }

    [Fact]
    public void With_no_room_left_an_account_not_counted_yet_is_refused_until_windows_end()
    {
        // A brake that cannot count closes (CLAUDE.md rule 16): a full cache once dropped the new window and counted nothing,
        // so no account outside it could be refused.
        var clock = new ManualClock(Start);
        var throttle = new SignInThrottle(clock);
        var counted = 0;
        for (long playerId = 1; playerId <= SignInThrottle.Capacity; playerId++)
        {
            counted += throttle.TryBegin(playerId) ? 1 : 0;
        }

        Assert.Equal(SignInThrottle.Capacity, counted);
        Assert.False(throttle.TryBegin(SignInThrottle.Capacity + 1));
        // An account already counted still is.
        Assert.True(throttle.TryBegin(1));
        clock.Advance(LoginPolicy.ThrottleWindow);
        Assert.True(throttle.TryBegin(SignInThrottle.Capacity + 1));
    }
}
