namespace Games.Chan.Tests;

/// <summary>The money picture's five examples (IMG-TT, docs/HOP-DONG-CHAN.md §12.5), the penalties of §5, and the money's invariants on 10,000 played rounds.</summary>
public sealed class SettlementTests
{
    private const long K = 1_000;
    private const long Stake = 5 * K;
    private const long Rich = 10_000 * K;

    private static TableTerms Terms(bool coversTable = false, WinRule rule = WinRule.Free) => new(Stake, 20, coversTable, rule, 200);

    /// <summary>An ended round won by <paramref name="winner"/> with a call of <paramref name="points"/> judged <paramref name="outcome"/>.</summary>
    private static Round Won(int seats, int winner, int points, CallOutcome outcome = CallOutcome.Right, int[]? flagged = null, Func<SeatState, SeatState>? winnerSeat = null)
    {
        var called = PatternTally.Of((Pattern.Plain, 1));
        var round = Round.Start(RandomRounds.Setup(new Random(0), seats), 0).Round;
        var seatStates = round.Seats.Select((seat, index) =>
        {
            var state = seat with { Flagged = flagged?.Contains(index) == true };
            return index == winner && winnerSeat is not null ? winnerSeat(state) : state;
        });
        return round with
        {
            Stage = Stage.Ended,
            Seats = [.. seatStates],
            Winner = winner,
            Verdict = new CallVerdict(outcome, called, called, outcome == CallOutcome.Right ? points : 0, [], []),
        };
    }

    private static long[] Holds(int seats, long cap, params long[] wallets) =>
        [.. Enumerable.Range(0, seats).Select(seat => Settlement.Hold(wallets.Length > seat ? wallets[seat] : Rich, seats, cap))];

    private static void AssertBalanced(SettlementResult result) => Assert.Equal(0, result.Net.Sum() + result.TotalRake);

    [Fact]
    public void Example_one_a_plain_win_paid_by_everyone()
    {
        // Bạch Thủ + Thông + Trì = 6 points: B and C pay 30K each, A wins 60K before the rake.
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        var result = Settlement.Settle(Won(3, 0, 6), Terms(), cap, Holds(3, cap));
        Assert.Equal([60 * K - 1_200, -30 * K, -30 * K], result.Net);
        Assert.Equal(1_200, result.TotalRake);
        AssertBalanced(result);
    }

    [Fact]
    public void Example_two_one_flagged_seat_covers_the_table()
    {
        // Đền làng, Suông (2): B flagged pays (2 × 5K) × 2 = 20K; C draws.
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        var result = Settlement.Settle(Won(3, 0, 2, flagged: [1]), Terms(coversTable: true), cap, Holds(3, cap));
        Assert.Equal(-20 * K, result.Net[1]);
        Assert.Equal(0, result.Net[2]);
        Assert.Equal([1], result.Covering);
        AssertBalanced(result);
    }

    [Fact]
    public void Example_three_the_smallest_wallet_caps_the_round()
    {
        // 13 points; wallets A 250K, B 50K, C 200K ⇒ cap 50K ⇒ (10 × 5K) × 2 = 100K.
        long[] wallets = [250 * K, 50 * K, 200 * K];
        var cap = Settlement.Cap(wallets, Stake, 10, 20);
        Assert.Equal(50 * K, cap);
        var result = Settlement.Settle(Won(3, 0, 13), Terms(), cap, Holds(3, cap, wallets));
        Assert.Equal(100 * K, result.Net[0] + result.Rake[0]);
        Assert.Equal(-50 * K, result.Net[1]);
        Assert.Equal(-50 * K, result.Net[2]);
    }

    [Fact]
    public void Example_four_two_flagged_seats_each_cover_the_table()
    {
        // Đền làng, Suông: B and C flagged each pay (2 × 5K) × 3; D draws ⇒ 60K.
        var cap = Settlement.Cap([Rich, Rich, Rich, Rich], Stake, 10, 20);
        var result = Settlement.Settle(Won(4, 0, 2, flagged: [1, 2]), Terms(coversTable: true), cap, Holds(4, cap));
        Assert.Equal([-30 * K, -30 * K, 0], result.Net.Skip(1));
        Assert.Equal(60 * K, result.Net[0] + result.Rake[0]);
    }

    [Fact]
    public void Example_five_points_stop_at_the_tables_most()
    {
        // Hoa Rơi Cửa Phật + Kính Tứ Chi = 29 points, at most 20 per seat ⇒ (20 × 5K) × 3 = 300K.
        var cap = Settlement.Cap([Rich, Rich, Rich, Rich], Stake, 10, 20);
        var result = Settlement.Settle(Won(4, 0, 29), Terms(), cap, Holds(4, cap));
        Assert.Equal(300 * K, result.Net[0] + result.Rake[0]);
        Assert.Equal(29, result.WinPoints);
    }

    [Fact]
    public void Without_covering_a_flagged_seat_pays_only_its_own_part()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        var result = Settlement.Settle(Won(3, 0, 2, flagged: [1]), Terms(), cap, Holds(3, cap));
        Assert.Equal([-10 * K, -10 * K], result.Net.Skip(1));
        Assert.Empty(result.Covering);
    }

    [Fact]
    public void A_wrong_call_pays_each_seat_not_flagged_its_called_points()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich, Rich], Stake, 10, 20);
        var round = Won(4, 0, 0, CallOutcome.Wrong, flagged: [3]);
        round = round with { Verdict = round.Verdict! with { Called = PatternTally.Of((Pattern.LoneWait, 1), (Pattern.Streak, 1)) } };
        var result = Settlement.Settle(round, Terms(), cap, Holds(4, cap));
        Assert.Equal(5, result.PenaltyPoints);
        Assert.Equal([-50 * K, 25 * K - 500, 25 * K - 500, 0], result.Net);
        AssertBalanced(result);
    }

    [Fact]
    public void A_hanging_winner_or_a_silent_call_wins_nothing()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        var hanging = Won(3, 0, 6, winnerSeat: seat => seat with { Hanging = true });
        Assert.All(Settlement.Settle(hanging, Terms(), cap, Holds(3, cap)).Net, net => Assert.Equal(0, net));
        Assert.All(Settlement.Settle(Won(3, 0, 6, CallOutcome.Silent), Terms(), cap, Holds(3, cap)).Net, net => Assert.Equal(0, net));
    }

    [Fact]
    public void Under_four_points_costs_seven_or_eleven()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        Assert.Equal(7, Settlement.Settle(Won(3, 0, 3), Terms(rule: WinRule.FourSeven), cap, Holds(3, cap)).PenaltyPoints);
        Assert.Equal(11, Settlement.Settle(Won(3, 0, 2), Terms(rule: WinRule.FourEleven, coversTable: true), cap, Holds(3, cap)).PenaltyPoints);
        Assert.Equal(0, Settlement.Settle(Won(3, 0, 4), Terms(rule: WinRule.FourSeven), cap, Holds(3, cap)).PenaltyPoints);
        Assert.Equal(0, Settlement.Settle(Won(3, 0, 2), Terms(), cap, Holds(3, cap)).PenaltyPoints);
    }

    [Fact]
    public void A_win_after_letting_one_go_costs_twelve_where_the_rule_says()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        SeatState Skipped(SeatState seat) => seat with { Faults = [Fault.SkippedWinThenWon] };
        Assert.Equal(12, Settlement.Settle(Won(3, 0, 6, winnerSeat: Skipped), Terms(rule: WinRule.FourSeven), cap, Holds(3, cap)).PenaltyPoints);
        Assert.Equal(12, Settlement.Settle(Won(3, 0, 6, winnerSeat: Skipped), Terms(coversTable: true), cap, Holds(3, cap)).PenaltyPoints);
        var free = Settlement.Settle(Won(3, 0, 6, winnerSeat: Skipped), Terms(), cap, Holds(3, cap));
        Assert.Equal(0, free.PenaltyPoints);
        Assert.Equal(6, free.WinPoints);
    }

    [Fact]
    public void A_second_kind_fault_costs_twelve_only_with_covering()
    {
        var cap = Settlement.Cap([Rich, Rich, Rich], Stake, 10, 20);
        SeatState Picked(SeatState seat) => seat with { Faults = [Fault.PickedRankPair] };
        Assert.Equal(12, Settlement.Settle(Won(3, 0, 6, winnerSeat: Picked), Terms(coversTable: true), cap, Holds(3, cap)).PenaltyPoints);
        Assert.Equal(0, Settlement.Settle(Won(3, 0, 6, winnerSeat: Picked), Terms(), cap, Holds(3, cap)).PenaltyPoints);
    }

    [Fact]
    public void A_payer_never_pays_beyond_its_hold_and_the_rounding_stays_with_it()
    {
        // A flagged seat covering three seats at 100K a part holds 250K: it pays 250K, the winner gets it all, nobody else pays.
        var cap = 100 * K;
        var result = Settlement.Settle(Won(4, 0, 20, flagged: [1]), Terms(coversTable: true), cap, [Rich, 250 * K, Rich, Rich]);
        Assert.Equal(-250 * K, result.Net[1]);
        AssertBalanced(result);

        // Three bills of 100K from a hold of 100K: each scaled to 33,333; one coin stays with the payer.
        var penalty = Won(4, 0, 0, CallOutcome.Wrong);
        penalty = penalty with { Verdict = penalty.Verdict! with { Called = PatternTally.Of((Pattern.TenPairs, 1), (Pattern.EightRed, 1), (Pattern.Shrimp, 1)) } };
        var scaled = Settlement.Settle(penalty, Terms(), cap, [100 * K, Rich, Rich, Rich]);
        Assert.Equal(-99_999, scaled.Net[0]);
        Assert.All(scaled.Bills, bill => Assert.Equal(33_333, bill.Amount));
        AssertBalanced(scaled);
    }

    [Fact]
    public void A_draw_moves_no_money()
    {
        var round = Round.Start(RandomRounds.Setup(new Random(1), 4), 0).Round with { Stage = Stage.Ended, DrawnBy = DrawReason.StockOut };
        var result = Settlement.Settle(round, Terms(), 100 * K, Holds(4, 100 * K));
        Assert.All(result.Net, net => Assert.Equal(0, net));
        Assert.Empty(result.Bills);
    }

    [Fact]
    public void The_money_of_ten_thousand_played_rounds_balances_and_stays_within_the_holds()
    {
        var paid = 0;
        var penalties = 0;
        var covered = 0;
        var shrunk = 0;
        foreach (var (seats, rounds) in new[] { (2, 3_000), (3, 3_000), (4, 4_000) })
        {
            for (var i = 0; i < rounds; i++)
            {
                var random = new Random((seats * 7_919) + i);
                var rule = (WinRule)random.Next(1, 5);
                var terms = new TableTerms(random.Next(1, 500) * K, 20, random.Next(2) == 0 && rule != WinRule.Plain, rule, 200);
                var (round, _, _) = RandomRounds.Play(random, RandomRounds.Setup(random, seats, rule));
                var wallets = Enumerable.Range(0, seats).Select(_ => random.Next(10, 60) * terms.Stake).ToArray();
                var cap = Settlement.Cap(wallets, terms.Stake, 10, 20);
                var holds = wallets.Select(wallet => Settlement.Hold(wallet, seats, cap)).ToArray();

                var result = Settlement.Settle(round, terms, cap, holds);
                AssertBalanced(result);
                for (var seat = 0; seat < seats; seat++)
                {
                    Assert.True(-result.Net[seat] <= holds[seat], $"seat {seat} lost {-result.Net[seat]} holding {holds[seat]}");
                    var gross = result.Net[seat] + result.Rake[seat];
                    Assert.Equal(gross > 0 ? gross * 200 / 10_000 : 0, result.Rake[seat]);
                    Assert.All(result.Bills, bill => Assert.True(bill.Amount <= cap * (seats - 1)));
                }

                paid += result.WinPoints > 0 ? 1 : 0;
                penalties += result.PenaltyPoints > 0 ? 1 : 0;
                covered += result.Covering.IsEmpty ? 0 : 1;
                shrunk += result.Bills.GroupBy(bill => bill.Payer).Count(payer => payer.Sum(bill => bill.Amount) == holds[payer.Key]);
            }
        }

        var seen = $"{paid} paid wins, {penalties} penalties, {covered} covered, {shrunk} payers at their hold";
        Assert.True(paid > 500 && penalties > 200 && covered > 50 && shrunk > 20, seen);
    }
}
