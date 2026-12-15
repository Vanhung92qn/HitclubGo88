using Games.Slots;
using Games.Slots.Avenger;
using Games.Slots.DragonBall;
using Games.Slots.HaiTac;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;
using Games.Slots.ThuyCung;
using Platform.Core.Time;
using Platform.GameHost.Games.Slots.Bots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The owner's numbers for the slots' bots (docs/THIET-KE-MINI-SLOT.md §12, approved 2026-11-05; the big slots since docs/THIET-KE-SLOT-LON.md
/// §19, approved 2026-11-08): every jackpot grows 3% of
/// its seed a day, by a share each bot's spin can pay out of its bet; spins every 40 s, 90 s and 4 min at the peak; a pop by a
/// bot once in 3, 7 and 14 days; and a plan the ledger would refuse is refused before any bot spins.
/// </summary>
public sealed class SlotBotPlanTests
{
    private static readonly TimeZoneInfo Zone = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).TimeZone;

    [Fact]
    public void A_day_of_the_bots_curve_is_some_fifteen_hours_at_the_peak()
    {
        // The curve's 24 hourly points average 0.64 (BotAudience.Day): 15.36 hours, 55,296 seconds.
        Assert.InRange(SlotBotPlan.PeakSecondsADay(Zone), 55_200, 55_400);
    }

    [Fact]
    public void Every_pool_grows_three_percent_of_its_seed_a_day_by_a_share_its_bet_can_pay()
    {
        var peak = SlotBotPlan.PeakSecondsADay(Zone);
        var checkedPools = 0;
        foreach (var machine in SlotMachines.All.Where(machine => machine.JackpotBots))
        {
            foreach (var stake in machine.Stakes)
            {
                var seed = 5_000 * stake;
                var pool = SlotBotPlan.For(machine, stake, seed, peak);
                var spinsADay = peak / pool.PeakEvery.TotalSeconds;

                Assert.InRange(pool.Contribution, 1, pool.TotalBet);
                Assert.InRange(pool.Contribution * spinsADay / seed, 0.0295, 0.0305);
                Assert.Equal(machine.Lines.Count, pool.Lines.Count);
                checkedPools++;
            }
        }

        // Nine versions, three stakes each: the mini slots, since their second batch the big slots, Kim Cương AnyTwo (2202) and Thần Tài
        // WildPops (2204).
        Assert.Equal(27, checkedPools);
    }

    [Fact]
    public void The_cheapest_stake_is_spun_most_often()
    {
        var peak = SlotBotPlan.PeakSecondsADay(Zone);
        var machine = SlotMachines.Of(MiniPokerMachine.Gid)!;
        TimeSpan[] every = [TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(4)];
        for (var place = 0; place < 3; place++)
        {
            var pool = SlotBotPlan.For(machine, machine.Stakes[place], 5_000 * machine.Stakes[place], peak);
            Assert.Equal(every[place], pool.PeakEvery);
        }
    }

    [Fact]
    public void The_bets_are_a_player_s_default_spin()
    {
        var peak = SlotBotPlan.PeakSecondsADay(Zone);

        Assert.Equal(100, SlotBotPlan.For(SlotMachines.Of(MiniPokerMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(2_000, SlotBotPlan.For(SlotMachines.Of(KimCuongClassicMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(100, SlotBotPlan.For(SlotMachines.Of(DragonBallMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(2_500, SlotBotPlan.For(SlotMachines.Of(ThanTaiClassicMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(2_000, SlotBotPlan.For(SlotMachines.Of(ThuyCungMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(2_000, SlotBotPlan.For(SlotMachines.Of(AvengerMachine.Gid)!, 100, 500_000, peak).TotalBet);
        Assert.Equal(25_000, SlotBotPlan.For(SlotMachines.Of(HaiTacMachine.Gid)!, 1_000, 5_000_000, peak).TotalBet);
    }

    [Fact]
    public void A_growth_a_bot_s_bet_cannot_pay_is_refused_before_any_spin()
    {
        // A day of a thousand peak seconds: a 10,000 spin would need 360,000 for the jackpot.
        Assert.Throws<InvalidOperationException>(() => SlotBotPlan.For(SlotMachines.Of(MiniPokerMachine.Gid)!, 10_000, 50_000_000, 1_000));
        Assert.Throws<ArgumentException>(() => SlotBotPlan.For(SlotMachines.Of(MiniPokerMachine.Gid)!, 500, 2_500_000, 55_296));
    }
}
