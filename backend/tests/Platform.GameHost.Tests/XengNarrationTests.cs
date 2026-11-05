using Games.Xeng;
using Platform.GameHost.Games.Xeng;
using Platform.Infrastructure.Games.Xeng;

namespace Platform.GameHost.Tests;

/// <summary>
/// What the table is told of a round when, by its status and the database's clock (docs/THIET-KE-XENG.md §4.7): 🔴 the light's phase only for a round whose
/// close wrote its result and whose reveal has come; a refunded round never past the lock; phase 4 only once settled; and phases 3 and 4 told to end a
/// second later than the round's own time (<see cref="XengNarration.Tail"/>), the client's grace being one second.
/// </summary>
public sealed class XengNarrationTests
{
    private static readonly DateTimeOffset Opens = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);

    /// <summary>3 s start, 25 s betting, 2 s lock, 8 s light, 7 s payouts: the approved plain round.</summary>
    private static readonly RoundTimes Times = new(
        Opens, Opens.AddSeconds(3), Opens.AddSeconds(28), Opens.AddSeconds(30), Opens.AddSeconds(38), Opens.AddSeconds(45));

    private static readonly RoundResult Bell = RoundResult.Of(9, [3]);

    [Fact]
    public void An_open_round_is_told_by_the_clock_until_its_close()
    {
        Assert.Equal((XengPhase.Start, Times.Opens, Times.Betting), XengNarration.Shown(Round(XengRoundStatus.Open), Opens.AddSeconds(1)));
        Assert.Equal((XengPhase.Betting, Times.Betting, Times.Closes), XengNarration.Shown(Round(XengRoundStatus.Open), Opens.AddSeconds(10)));
    }

    [Fact]
    public void An_open_round_past_its_close_is_locked_never_lit_and_held_while_its_close_does_not_come()
    {
        var round = Round(XengRoundStatus.Open);

        // Its close has not come: whatever its window says, it is told to end no sooner than a hold from now — the close, then the light, may come late.
        var locked = Opens.AddSeconds(28.5);
        Assert.Equal((XengPhase.EndBetting, Times.Closes, locked + XengNarration.Hold), XengNarration.Shown(round, locked));
        // Past its reveal and its settlement time, still no result: locked, told to end a hold later, again and again.
        var late = Opens.AddSeconds(40);
        Assert.Equal((XengPhase.EndBetting, Times.Closes, late + XengNarration.Hold), XengNarration.Shown(round, late));
    }

    [Fact]
    public void A_closed_round_is_locked_until_its_reveal_on_time_then_lit_with_its_tail()
    {
        var round = Round(XengRoundStatus.Closed, Bell);

        // Its light starts at its reveal whatever the driver does: phase 2 is never held for it, even in its last seconds.
        Assert.Equal((XengPhase.EndBetting, Times.Closes, Times.Reveals), XengNarration.Shown(round, Opens.AddSeconds(29.5)));
        Assert.Equal((XengPhase.ShowResult, Times.Reveals, Times.Settles + XengNarration.Tail), XengNarration.Shown(round, Opens.AddSeconds(30)));
        Assert.Equal((XengPhase.ShowResult, Times.Reveals, Times.Settles + XengNarration.Tail), XengNarration.Shown(round, Opens.AddSeconds(34)));
    }

    [Fact]
    public void A_closed_round_past_its_settlement_time_is_held_lit_never_told_its_payouts()
    {
        var late = Opens.AddSeconds(39.5);

        Assert.Equal((XengPhase.ShowResult, Times.Reveals, late + XengNarration.Hold), XengNarration.Shown(Round(XengRoundStatus.Closed, Bell), late));
    }

    [Fact]
    public void A_settled_round_is_told_its_payouts_with_the_tail_and_held_while_no_next_round_comes()
    {
        var round = Round(XengRoundStatus.Settled, Bell);

        Assert.Equal((XengPhase.Finish, Times.Settles, Times.Ends + XengNarration.Tail), XengNarration.Shown(round, Opens.AddSeconds(38.2)));
        var late = Opens.AddSeconds(46);
        Assert.Equal((XengPhase.Finish, Times.Settles, late + XengNarration.Hold), XengNarration.Shown(round, late));
    }

    [Theory]
    [InlineData(XengRoundStatus.Voiding, 20)]
    [InlineData(XengRoundStatus.Voiding, 35)]
    [InlineData(XengRoundStatus.Voided, 35)]
    [InlineData(XengRoundStatus.Voided, 60)]
    public void A_refunded_round_is_locked_and_never_lit_nor_paid(XengRoundStatus status, double atSeconds)
    {
        var (phase, _, _) = XengNarration.Shown(Round(status), Opens.AddSeconds(atSeconds));

        Assert.Equal(XengPhase.EndBetting, phase);
    }

    [Fact]
    public void Only_a_round_with_its_result_has_one_to_tell()
    {
        Assert.Throws<InvalidOperationException>(() => XengNarration.Result(Round(XengRoundStatus.Open), 1));

        var shown = XengNarration.Result(Round(XengRoundStatus.Closed, RoundResult.Of(8, [Ring.JackpotCell])), 17);
        Assert.Equal((8, true, 17, 10), (shown.Score, shown.IsJackpot, shown.RestCell, shown.WinningGates.Count));
    }

    [Fact]
    public void The_light_rests_where_the_last_settled_round_left_it()
    {
        Assert.Equal(1, XengNarration.RestCell([]));
        Assert.Equal(5, XengNarration.RestCell([RoundResult.Of(4, [Ring.LuckyCell, 6, 5]), Bell]));
    }

    private static XengRoundRecord Round(XengRoundStatus status, RoundResult? result = null) =>
        new(
            7,
            1234,
            status,
            1_000,
            Times,
            status == XengRoundStatus.Open ? null : Times.Closes,
            status == XengRoundStatus.Settled ? Times.Settles : null,
            status == XengRoundStatus.Voided ? Times.Closes : null,
            result,
            false);
}
