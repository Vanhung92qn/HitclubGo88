using Games.Keno;
using Platform.GameHost.Games.Keno;
using Platform.Infrastructure.Games.Keno;

namespace Platform.GameHost.Tests;

/// <summary>
/// The phase the table is told a round is in (KenoNarration.Shown, docs/THIET-KE-KENO.md §4.8): the clock decides, the round's status bounds it —
/// 🔴 never phase 3 before the reveal time or without balls, a closed round held in phase 3 until it is settled, a refunded one held locked.
/// </summary>
public sealed class KenoNarrationTests
{
    private static readonly DateTimeOffset Opens = new(2026, 11, 6, 3, 0, 0, TimeSpan.Zero);

    private static readonly RoundTimes Times = RoundSchedule.Approved.TimesFrom(Opens);

    private static readonly Draw Balls = Draw.Of([38, 3, 26, 7, 11, 34, 15, 19, 22, 30]);

    [Fact]
    public void An_open_round_is_shown_by_the_clock_and_locked_from_its_close_until_its_reveal()
    {
        var open = Round(KenoRoundStatus.Open);

        Assert.Equal(KenoPhase.Start, KenoNarration.Shown(open, Opens.AddSeconds(1)).Phase);
        Assert.Equal(KenoPhase.Betting, KenoNarration.Shown(open, Times.Betting.AddSeconds(1)).Phase);
        // At its close time; within the hold of its end the end is told later (as Roulette's and Baccarat's), so the client never gives up on it.
        Assert.Equal((KenoPhase.EndBetting, Times.Closes, Times.Reveals), KenoNarration.Shown(open, Times.Closes));
        Assert.Equal(KenoPhase.EndBetting, KenoNarration.Shown(open, Times.Closes.AddSeconds(1)).Phase);

        // Not closed by its reveal time (no driver yet): still locked, never the balls it does not have — and held, so the client waits.
        var late = KenoNarration.Shown(open, Times.Reveals.AddSeconds(5));
        Assert.Equal(KenoPhase.EndBetting, late.Phase);
        Assert.Equal(Times.Reveals.AddSeconds(5) + KenoNarration.Hold, late.End);
    }

    [Fact]
    public void A_closed_round_shows_its_balls_only_from_its_reveal_and_holds_them_until_it_is_settled()
    {
        var closed = Round(KenoRoundStatus.Closed, Balls);

        Assert.Equal(KenoPhase.EndBetting, KenoNarration.Shown(closed, Times.Reveals.AddMilliseconds(-1)).Phase);
        Assert.Equal((KenoPhase.ShowResult, Times.Reveals, Times.Settles), KenoNarration.Shown(closed, Times.Reveals));

        // Past its settlement time and not settled yet: still phase 3 — its pfe needs the settlement.
        var held = KenoNarration.Shown(closed, Times.Settles.AddSeconds(2));
        Assert.Equal(KenoPhase.ShowResult, held.Phase);
        Assert.Equal(Times.Settles.AddSeconds(2) + KenoNarration.Hold, held.End);

        var settled = Round(KenoRoundStatus.Settled, Balls);
        Assert.Equal((KenoPhase.Finish, Times.Settles, Times.Ends), KenoNarration.Shown(settled, Times.Settles.AddSeconds(1)));
    }

    [Fact]
    public void A_refunded_round_is_never_shown_past_its_lock()
    {
        foreach (var status in new[] { KenoRoundStatus.Voiding, KenoRoundStatus.Voided })
        {
            var refunded = Round(status);
            Assert.Equal(KenoPhase.EndBetting, KenoNarration.Shown(refunded, Times.Settles.AddSeconds(1)).Phase);
            Assert.Equal(KenoPhase.EndBetting, KenoNarration.Shown(refunded, Times.Reveals.AddSeconds(1)).Phase);
        }
    }

    /// <summary>What a view tells: the balls from phase 3 of a closed or settled round on, the wins only in phase 4 of a settled one.</summary>
    [Fact]
    public void A_view_tells_the_balls_from_phase_3_and_the_wins_in_phase_4_of_a_settled_round()
    {
        var closed = Round(KenoRoundStatus.Closed, Balls);
        var reveal = KenoNarration.Reveal(closed, null);
        var wins = KenoNarration.Wins(closed, [], [], []);
        var facts = KenoNarration.Facts(KenoOptions.Approved, []);

        var showing = new KenoView(closed, KenoPhase.ShowResult, Times.Reveals, Times.Settles, new Dictionary<int, long>(), facts, KenoNarration.Board([]), reveal, wins);
        Assert.True(showing.ResultShown);
        Assert.False(showing.WinsShown);
        Assert.False((showing with { Phase = KenoPhase.EndBetting }).ResultShown);
        Assert.True((showing with { Round = Round(KenoRoundStatus.Settled, Balls), Phase = KenoPhase.Finish }).WinsShown);
        Assert.Empty(reveal.PreviousBalls);
        Assert.Equal(Balls.Order, reveal.Balls);
        Assert.Equal(205, reveal.Total);
    }

    private static KenoRoundRecord Round(KenoRoundStatus status, Draw? balls = null) =>
        new(1, 121, status, 1_000, Times, status == KenoRoundStatus.Open ? null : Times.Closes, null, null, balls, false);
}
