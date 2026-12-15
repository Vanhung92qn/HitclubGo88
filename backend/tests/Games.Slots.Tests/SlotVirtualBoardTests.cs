using Games.Slots.HaiTac;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;

namespace Games.Slots.Tests;

/// <summary>
/// The virtual board of a slot (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, approved 2026-11-08): the same lines for the same day on
/// every host; pools popping about every 1.5, 4 and 10 days; each pop the seed and what it grew since the last at 3% a day, with a
/// little of the players'; big wins of 100 line stakes at the least, by the version's own rules; nothing without names.
/// </summary>
public sealed class SlotVirtualBoardTests(ITestOutputHelper output)
{
    private static readonly string[] Names = ["Minh Tuấn", "Thu Hà", "Quốc Bảo", "Lan Anh", "Đức Huy"];

    /// <summary>Mini Poker's hands that pay 100 stakes at the least.</summary>
    private static readonly string[] MiniPokerBigHands = ["Tứ Quý", "Thùng Phá Sảnh"];

    public static TheoryData<short> Games => [MiniPokerMachine.Gid, 202, 219, ThanTaiClassicMachine.Gid, 205, 218, HaiTacMachine.Gid];

    private static DateTimeOffset DayStart(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));

    [Theory]
    [MemberData(nameof(Games))]
    public void A_pool_pops_at_its_pace_for_its_seed_and_three_percent_a_day_since_its_last_pop(short game)
    {
        var machine = SlotMachines.Of(game)!;
        var through = SlotVirtualBoard.Epoch.AddDays(599);
        for (var place = 0; place < 3; place++)
        {
            var stake = machine.Stakes[place];
            var pool = new VirtualPool(stake, 5_000 * stake, place);
            var pops = SlotVirtualBoard.Pops(machine, pool, Names, through, DayStart);

            // The same lines again: a pure function of the game, the stake and the day.
            Assert.Equal(pops, SlotVirtualBoard.Pops(machine, pool, Names, through, DayStart));
            var expected = 600 * SlotVirtualBoard.PopsPerDay[place];
            Assert.InRange(pops.Count, expected * 0.7, expected * 1.3);

            var since = DayStart(SlotVirtualBoard.Epoch);
            foreach (var pop in pops)
            {
                Assert.True(pop is { Jackpot: true, Description: "Nổ Hũ" });
                Assert.Equal(stake, pop.Stake);
                Assert.Contains(pop.Name, Names);
                Assert.True(pop.At > since, "in time order");
                var grown = pool.Seed + (pool.Seed * SlotVirtualBoard.GrowthBpPerDay * (long)(pop.At - since).TotalMinutes / (10_000L * 24 * 60));
                Assert.InRange(pop.Paid, grown, grown + (pool.Seed * 2 / 100));
                since = pop.At;
            }

            output.WriteLine($"{game} at {stake}: {pops.Count} pops in 600 days (expected ~{expected:F0})");
        }
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void A_game_has_a_few_big_wins_a_day_each_a_grid_of_its_own_rules(short game)
    {
        var machine = SlotMachines.Of(game)!;
        VirtualPool[] pools = [.. machine.Stakes.Select((stake, place) => new VirtualPool(stake, 5_000 * stake, place))];
        var from = SlotVirtualBoard.Epoch;
        var through = from.AddDays(SlotVirtualBoard.BigWinDays - 1);

        var wins = SlotVirtualBoard.BigWins(machine, pools, Names, from, through, DayStart);

        Assert.Equal(wins, SlotVirtualBoard.BigWins(machine, pools, Names, from, through, DayStart));
        var expected = SlotVirtualBoard.BigWinDays * SlotVirtualBoard.BigWinsPerDay;
        Assert.InRange(wins.Count, expected * 0.6, expected * 1.3);
        Assert.All(wins, win =>
        {
            Assert.False(win.Jackpot);
            Assert.Contains(win.Stake, machine.Stakes);
            Assert.True(win.Paid >= SlotVirtualBoard.BigWinStakes * win.Stake, $"{win.Paid} at {win.Stake}");
            Assert.InRange(win.At, DayStart(from), DayStart(through.AddDays(1)));
        });
        Assert.Equal(wins.OrderBy(win => win.At), wins);
        output.WriteLine($"{game}: {wins.Count} big wins in {SlotVirtualBoard.BigWinDays} days, {string.Join(", ", wins.Select(win => win.Description).Distinct())}");
    }

    [Fact]
    public void No_names_no_board_and_two_games_are_two_boards()
    {
        var thanTai = SlotMachines.Of(ThanTaiClassicMachine.Gid)!;
        var pool = new VirtualPool(100, 500_000, 0);
        var through = SlotVirtualBoard.Epoch.AddDays(60);

        Assert.Empty(SlotVirtualBoard.Pops(thanTai, pool, [], through, DayStart));
        Assert.Empty(SlotVirtualBoard.BigWins(thanTai, [pool], [], SlotVirtualBoard.Epoch, through, DayStart));
        Assert.NotEqual(
            SlotVirtualBoard.Pops(thanTai, pool, Names, through, DayStart).Select(pop => pop.At),
            SlotVirtualBoard.Pops(SlotMachines.Of(205)!, pool, Names, through, DayStart).Select(pop => pop.At));
        // Mini Poker's words are its hands'.
        Assert.All(
            SlotVirtualBoard.BigWins(SlotMachines.Of(MiniPokerMachine.Gid)!, [pool], Names, SlotVirtualBoard.Epoch, through, DayStart),
            win => Assert.Contains(win.Description, MiniPokerBigHands));
    }
}
