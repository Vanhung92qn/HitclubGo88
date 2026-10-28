using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// A bot's recovery told by its day's settled rounds (docs/THIET-KE-BOT-GAME-BAI.md §12): in once its net for the day is
/// at minus the cap, out once it is back at the exit, as it was in between — the cap a trigger, not a ceiling.
/// </summary>
public sealed class BotRecoveryTests
{
    private const long Cap = 500_000;

    [Fact]
    public void A_bot_recovers_once_its_net_for_the_day_is_at_minus_the_cap()
    {
        Assert.False(BotRecovery.IsRecovering([-499_999], Cap, exit: 0));
        Assert.True(BotRecovery.IsRecovering([-500_000], Cap, exit: 0));
        Assert.True(BotRecovery.IsRecovering([-200_000, -350_000], Cap, exit: 0));
    }

    [Fact]
    public void Between_the_cap_and_the_exit_a_bot_stays_as_it_was()
    {
        // In at −600K, then back to −100K: still under the exit.
        Assert.True(BotRecovery.IsRecovering([-600_000, 500_000], Cap, exit: 0));

        // Never in: −400K is above the cap.
        Assert.False(BotRecovery.IsRecovering([-100_000, -300_000], Cap, exit: 0));
    }

    [Fact]
    public void A_bot_leaves_recovery_once_back_at_the_exit_and_may_enter_it_again()
    {
        Assert.False(BotRecovery.IsRecovering([-600_000, 600_000], Cap, exit: 0));
        Assert.True(BotRecovery.IsRecovering([-600_000, 600_000, -500_000], Cap, exit: 0));

        // An exit below 0: "recover until the day's loss is back at 100K".
        Assert.False(BotRecovery.IsRecovering([-600_000, 500_000], Cap, exit: -100_000));
        Assert.True(BotRecovery.IsRecovering([-600_000, 499_999], Cap, exit: -100_000));
    }

    [Fact]
    public void The_order_the_rounds_ended_in_tells_where_a_bot_stands()
    {
        // The same two rounds, the same −100K for the day: won first, it never was at −500K; lost first, it was.
        Assert.False(BotRecovery.IsRecovering([500_000, -600_000], Cap, exit: 0));
        Assert.True(BotRecovery.IsRecovering([-600_000, 500_000], Cap, exit: 0));
    }

    [Fact]
    public void A_cap_of_0_never_recovers_and_a_day_without_rounds_is_no_recovery()
    {
        Assert.False(BotRecovery.IsRecovering([-9_000_000], lossCap: 0, exit: 0));
        Assert.False(BotRecovery.IsRecovering([], Cap, exit: 0));
    }
}
