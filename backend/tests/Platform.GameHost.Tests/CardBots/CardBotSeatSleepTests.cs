using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.CardBots;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A seat's sleep on the host's clock. A delay on a <see cref="TimeProvider"/> counts whole milliseconds: a move due in less
/// than one was no sleep at all, and the seat went round its loop, asking its bot again and again, until the clock moved on —
/// under a millisecond on a host, forever on a test's clock that stands still until the tables are at rest.
/// </summary>
public sealed class CardBotSeatSleepTests
{
    private static readonly TimeSpan Half = TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond / 2);

    [Fact]
    public void A_move_due_in_under_a_millisecond_is_slept_for_until_a_millisecond_has_passed()
    {
        var clock = new FakeTimeProvider();

        var sleep = CardBotSeat.SleepAsync(Half, clock, CancellationToken.None);
        Assert.False(sleep.IsCompleted, "Half a millisecond was no sleep: the seat goes round its loop while the clock stands still.");

        clock.Advance(Half);
        Assert.False(sleep.IsCompleted, "The seat woke before the least it sleeps had passed.");

        clock.Advance(Half);
        Assert.Equal(TaskStatus.RanToCompletion, sleep.Status);
    }
}
