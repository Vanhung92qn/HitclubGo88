using Games.Slots.MiniPoker;

namespace Games.Slots.Tests;

/// <summary>
/// The virtual board of a slot (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, approved 2026-11-08): the same lines for the same day on
/// every host; pools popping about every 1.5, 4 and 10 days; each pop the seed and what it grew since the last at 3% a day, with a
/// little of the players'; big wins of 100 line stakes at the least, by the version's own rules; nothing without names.
/// </summary>
public sealed class SlotVirtualBoardTests(ITestOutputHelper output)
{
    private static readonly string[] Shown = ["Minh Tuấn", "Thu Hà", "Quốc Bảo", "Lan Anh", "Đức Huy"];

    // The crowd as it was founded, months after the board's first day: it stands for the days before it too.
    private static readonly VirtualName[] Names =
        [.. Shown.Select((name, i) => new VirtualName(7_001 + i, name, DayStart(SlotVirtualBoard.Epoch.AddDays(60)).AddMinutes(i)))];

    /// <summary>Mini Poker's hands that pay 100 stakes at the least.</summary>
    private static readonly string[] MiniPokerBigHands = ["Tứ Quý", "Thùng Phá Sảnh"];

    public static TheoryData<short> Games => [MiniPokerMachine.Gid, SlotMachines.KimCuongAnyTwoGid, SlotMachines.ThanTaiWildPopsGid, SlotMachines.TayDuKyGid, SlotMachines.MeoTaiLocGid];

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
            Assert.Equal(pops.Select(Line), SlotVirtualBoard.Pops(machine, pool, Names, through, DayStart).Select(Line));
            var expected = 600 * SlotVirtualBoard.PopsPerDay[place];
            Assert.InRange(pops.Count, expected * 0.7, expected * 1.3);

            var since = DayStart(SlotVirtualBoard.Epoch);
            foreach (var pop in pops)
            {
                Assert.True(pop is { Jackpot: true, Description: "Nổ Hũ" });
                Assert.Equal(stake, pop.Stake);
                Assert.Contains(Names, name => name.Id == pop.NameId && name.Name == pop.Name);
                Assert.True(pop.At > since, "in time order");
                Assert.Equal((long)(pop.At - DayStart(SlotVirtualBoard.Epoch)).TotalSeconds + 1, pop.SessionId);

                // The grid kept is one that pops, and one its client draws.
                Assert.True(machine.Evaluate(pop.Symbols, stake, [.. Enumerable.Range(0, machine.Lines.Count)]).Jackpot);
                Assert.NotEmpty(machine.HistorySymbols(pop.Symbols));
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

        Assert.Equal(wins.Select(Line), SlotVirtualBoard.BigWins(machine, pools, Names, from, through, DayStart).Select(Line));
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
        var thanTai = SlotMachines.Of(SlotMachines.ThanTaiWildPopsGid)!;
        var pool = new VirtualPool(100, 500_000, 0);
        var through = SlotVirtualBoard.Epoch.AddDays(60);

        Assert.Empty(SlotVirtualBoard.Pops(thanTai, pool, [], through, DayStart));
        Assert.Empty(SlotVirtualBoard.BigWins(thanTai, [pool], [], SlotVirtualBoard.Epoch, through, DayStart));
        Assert.NotEqual(
            SlotVirtualBoard.Pops(thanTai, pool, Names, through, DayStart).Select(pop => pop.At),
            SlotVirtualBoard.Pops(SlotMachines.Of(SlotMachines.KimCuongAnyTwoGid)!, pool, Names, through, DayStart).Select(pop => pop.At));
        // Mini Poker's words are its hands'.
        Assert.All(
            SlotVirtualBoard.BigWins(SlotMachines.Of(MiniPokerMachine.Gid)!, [pool], Names, SlotVirtualBoard.Epoch, through, DayStart),
            win => Assert.Contains(win.Description, MiniPokerBigHands));
    }

    [Fact]
    public void A_name_that_goes_or_comes_changes_its_own_pops_alone()
    {
        var machine = SlotMachines.Of(MiniPokerMachine.Gid)!;
        var pool = new VirtualPool(100, 500_000, 0);
        var through = SlotVirtualBoard.Epoch.AddDays(199);
        var pops = SlotVirtualBoard.Pops(machine, pool, Names, through, DayStart);

        // One of them retired: what it had taken goes to others; every other pop is as it was.
        var retired = pops[^1].NameId;
        var without = SlotVirtualBoard.Pops(machine, pool, [.. Names.Where(name => name.Id != retired)], through, DayStart);
        Assert.Equal(pops.Count, without.Count);
        Assert.All(pops.Zip(without), pair => Assert.Equal(pair.First.NameId == retired, Line(pair.First) != Line(pair.Second)));
        Assert.All(pops.Zip(without), pair => Assert.Equal((pair.First.At, pair.First.Paid), (pair.Second.At, pair.Second.Paid)));

        // A name made on day 150 takes nothing before that instant, and leaves the pops it does not take as they were.
        var made = DayStart(SlotVirtualBoard.Epoch.AddDays(150));
        var joined = SlotVirtualBoard.Pops(machine, pool, [.. Names, new VirtualName(9_999, "Bảo Ngọc", made)], through, DayStart);
        Assert.Contains(joined, pop => pop.NameId == 9_999);
        Assert.All(joined.Where(pop => pop.NameId == 9_999), pop => Assert.True(pop.At >= made));
        Assert.All(pops.Zip(joined).Where(pair => pair.Second.NameId != 9_999), pair => Assert.Equal(Line(pair.First), Line(pair.Second)));
    }

    [Fact]
    public void A_game_that_is_no_slot_pops_at_its_own_pace_without_symbols()
    {
        double[] popsPerDay = [1 / 1.5, 1 / 3.0, 1 / 5.0, 1 / 8.0, 1 / 15.0];
        for (var place = 0; place < popsPerDay.Length; place++)
        {
            var pops = SlotVirtualBoard.Pops(206, popsPerDay, new VirtualPool(1_000 * (place + 1), 20_000, place), Names, SlotVirtualBoard.Epoch.AddDays(599), DayStart);
            Assert.InRange(pops.Count, 600 * popsPerDay[place] * 0.6, 600 * popsPerDay[place] * 1.4);
            Assert.All(pops, pop => Assert.True(pop.Symbols.Count == 0 && pop.Paid >= 20_000 && pop.SessionId > 0));
        }
    }

    // What two lines are compared by: every value, the symbols as text (a record's list compares by reference).
    private static string Line(VirtualWin win) => $"{win with { Symbols = [] }}|{string.Join(',', win.Symbols)}";
}
