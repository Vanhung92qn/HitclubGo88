namespace Games.Keno.Tests;

/// <summary>The admin's lever, the jackpots' part in a draw, the schedule, the statistics and the "soi số" board.</summary>
public sealed class LeverScheduleAndBoardTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void The_lever_strikes_its_share_of_the_rounds(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void The_lever_lays_the_candidate_the_house_keeps_most_on()
    {
        PlacedBet[] bets = [new(1, 7, (int)GateKind.Tai, 100_000), new(2, 7, (int)GateKind.Down, 50_000)];
        PlacedTicket[] tickets = [new(1, 7, 1, [1, 2, 3, 4, 5], 50_000)];
        var worst = AutoLose.Worst(bets, tickets, 200, new SeededSource(5));
        // The same 200 candidates, scored apart.
        var again = new SeededSource(5);
        var best = Enumerable.Range(0, 200).Select(_ => Draw.Random(again)).Max(draw => RoundRules.Settle(draw, bets, tickets).HouseNet);
        Assert.NotNull(worst);
        Assert.Equal(best, RoundRules.Settle(worst, bets, tickets).HouseNet);
        Assert.Equal(150_000 + 50_000, best); // Xỉu, Trên or Giữa, and the ticket blank: the house keeps it all
    }

    [Fact]
    public void Neither_the_lever_nor_a_plain_draw_ever_hits_a_jackpot_in_full()
    {
        // Six tickets of six numbers covering 1..36: a random draw often hits one of them in full? Not often — but the ones that would are skipped.
        var tickets = Enumerable.Range(0, 6).Select(i => new PlacedTicket(i + 1, 7, i + 1, [.. Enumerable.Range((6 * i) + 1, 6)], 10_000)).ToList();
        var source = new SeededSource(11);
        for (var round = 0; round < 2_000; round++)
        {
            var draw = Jackpots.Avoiding(tickets, source);
            Assert.NotNull(draw);
            Assert.False(Jackpots.HitsAny(draw, tickets));
        }

        var worst = AutoLose.Worst([], tickets, 500, new SeededSource(12));
        Assert.NotNull(worst);
        Assert.False(Jackpots.HitsAny(worst, tickets));
        Assert.True(Jackpots.HitsAny(Draw.Of([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]), tickets));
    }

    [Fact]
    public void The_approved_schedule_is_five_phases_and_seventy_three_seconds()
    {
        var opens = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
        var times = RoundSchedule.Approved.TimesFrom(opens);
        Assert.Equal(opens.AddSeconds(5), times.Betting);
        Assert.Equal(opens.AddSeconds(40), times.Closes);
        Assert.Equal(opens.AddSeconds(43), times.Reveals);
        Assert.Equal(opens.AddSeconds(65), times.Settles);
        Assert.Equal(opens.AddSeconds(73), times.Ends);
        Assert.Equal(KenoPhase.Start, times.PhaseAt(opens).Phase);
        Assert.Equal(new PhaseWindow(KenoPhase.Betting, times.Betting, times.Closes), times.PhaseAt(opens.AddSeconds(39.9)));
        Assert.Equal(KenoPhase.EndBetting, times.PhaseAt(times.Closes).Phase);
        Assert.Equal(new PhaseWindow(KenoPhase.ShowResult, times.Reveals, times.Settles), times.PhaseAt(times.Reveals));
        Assert.Equal(KenoPhase.Finish, times.PhaseAt(times.Settles).Phase);
        Assert.True(RoundSchedule.Approved.Showing >= TimeSpan.FromSeconds(21)); // the client's whole fall of the balls
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Hot_and_cold_follow_counts_then_recency_then_the_ball()
    {
        // Newest first: 1..10 three times, 11..20 twice, 21..30 once; 31..40 never.
        var newestFirst = new List<Draw>();
        newestFirst.AddRange(Enumerable.Repeat(Draw.Of(Enumerable.Range(1, 10)), 1));
        newestFirst.Add(Draw.Of(Enumerable.Range(11, 10)));
        newestFirst.Add(Draw.Of(Enumerable.Range(1, 10)));
        newestFirst.Add(Draw.Of(Enumerable.Range(11, 10)));
        newestFirst.Add(Draw.Of(Enumerable.Range(1, 10)));
        newestFirst.Add(Draw.Of(Enumerable.Range(21, 10)));
        var block = RoundStatistics.Of(newestFirst, 50);
        Assert.Equal(6, block.Rounds);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], block.Hot);
        Assert.Equal([31, 32, 33, 34, 35, 36, 37, 38], block.Cold);
        Assert.Equal(1, block.Ranks[0]); // ball 1
        Assert.Equal(2, block.Ranks[8]); // ball 9: ninth hottest
        Assert.Equal(5, block.Ranks[39]); // ball 40: never seen
        Assert.Same(newestFirst[0], block.Latest);
        var (hot, cold) = RoundStatistics.TableMarksOf(newestFirst);
        Assert.Equal([1, 2, 3, 4, 5], hot);
        Assert.Equal([31, 32, 33, 34, 35], cold);
    }

    [Fact]
    public void A_gates_share_is_its_wins_in_whole_per_cent_half_up()
    {
        // 55 (Xỉu) once in three rounds: 33.33 % ⇒ 33; 355 (Tài) twice: 66.67 % ⇒ 67.
        var low = Draw.Of(Enumerable.Range(1, 10));
        var high = Draw.Of(Enumerable.Range(31, 10));
        var block = RoundStatistics.Of([high, low, high], 50);
        Assert.Equal(new GateShare(1, 33), block.Gates[GateKind.Xiu]);
        Assert.Equal(new GateShare(2, 67), block.Gates[GateKind.Tai]);
        Assert.Equal(new GateShare(0, 0), RoundStatistics.Of([], 50).Gates[GateKind.Tai]);
        Assert.Null(RoundStatistics.Of([], 50).Latest);
    }

    [Fact]
    public void The_board_counts_the_tickets_of_its_size_and_bands_their_favourite_numbers()
    {
        IReadOnlyList<int>[] tickets =
        [
            [1, 2, 3, 4, 5, 6], [1, 2, 3, 4, 5, 7], [1, 2, 9, 10, 11, 12], [1, 2], [1, 2, 3, 4, 5, 6, 7, 8],
        ];
        var six = TicketBoard.Of(JackpotTier.Six, tickets);
        Assert.Equal(3, six.Tickets);
        Assert.Equal([[1, 2], [3, 4], [5, 6]], six.Bands);
        var eight = TicketBoard.Of(JackpotTier.Eight, tickets);
        Assert.Equal(1, eight.Tickets);
        Assert.Equal([[1, 2, 3], [4, 5, 6], [7, 8]], eight.Bands);
        var none = TicketBoard.Of(JackpotTier.Six, []);
        Assert.Equal(0, none.Tickets);
        Assert.All(none.Bands, band => Assert.Empty(band));
    }
}
