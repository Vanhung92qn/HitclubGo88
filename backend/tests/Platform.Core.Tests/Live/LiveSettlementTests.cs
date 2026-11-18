using Platform.Core.Live;

namespace Platform.Core.Tests.Live;

/// <summary>
/// A live round's settlement on the Dealer's result (docs/THIET-KE-LIVE.md §5.5), purely: each line pays ⌊amount × return / 10 000⌋,
/// the rake is on the win part only, the rest stays with the house to the coin, an unreadable result settles nothing. Expected amounts
/// are worked out by hand here, never by the code under test.
/// </summary>
public sealed class LiveSettlementTests
{
    [Fact]
    public void Each_line_pays_its_return_rounded_down_and_the_house_keeps_the_rest()
    {
        // Player 7: 1 001 on A at 1 : 0.95 → 1 001 × 1.95 = 1 951.95 → 1 951 (rounded DOWN, not to 1 952). Player 8: 1 500 on B, lost.
        var result = LiveSettlement.Settle(new FakeLiveRules(), "A", [new(7, FakeLiveRules.A, 1_001), new(8, FakeLiveRules.B, 1_500)])!;

        Assert.Equal([new LivePlayerResult(7, 1_001, 1_951, 0), new LivePlayerResult(8, 1_500, 0, 0)], result.Players);
        Assert.Equal(2_501L, result.TotalStake);
        Assert.Equal(1_951L, result.TotalReturned);
        Assert.Equal(550L, result.HouseNet);
    }

    [Fact]
    public void The_rake_is_taken_on_the_win_part_of_a_winning_line_only()
    {
        // 5 % rake. 1 000 on A wins 950 → rake ⌊47.5⌋ = 47, credited 1 950 − 47 = 1 903. On a tie A is pushed (stake back, no win, no
        // rake) and the tie line of 1 000 pays 9 000: win 8 000, rake 400, credited 8 600.
        var rules = new FakeLiveRules { RakeBp = 500 };

        var won = LiveSettlement.Settle(rules, "A", [new(7, FakeLiveRules.A, 1_000)])!;
        var tie = LiveSettlement.Settle(rules, "T", [new(7, FakeLiveRules.A, 1_000), new(7, FakeLiveRules.Tie, 1_000)])!;

        Assert.Equal(new LivePlayerResult(7, 1_000, 1_903, 47), Assert.Single(won.Players));
        Assert.Equal(new LivePlayerResult(7, 2_000, 9_600, 400), Assert.Single(tie.Players));
        Assert.Equal(-8_000L, tie.HouseNet);
    }

    [Fact]
    public void The_stakes_are_always_what_was_returned_the_rake_and_the_house_together()
    {
        var rules = new FakeLiveRules { RakeBp = 250 };
        foreach (var result in new[] { "A", "B", "T" })
        {
            for (var seed = 1; seed <= 50; seed++)
            {
                var stakes = Enumerable.Range(0, seed % 7 + 1)
                    .Select(i => new LiveStake(100 + (i % 3), FakeLiveRules.Gates3[(seed + i) % 3], 1_000L * (seed + i) + (seed * 37 % 999)))
                    .ToList();
                var settled = LiveSettlement.Settle(rules, result, stakes)!;

                Assert.Equal(stakes.Sum(s => s.Amount), settled.TotalStake);
                Assert.Equal(settled.TotalStake, settled.TotalReturned + settled.TotalRake + settled.HouseNet);
                Assert.All(settled.Players, p => Assert.True(p.Returned >= 0 && p.Rake >= 0));
            }
        }
    }

    [Fact]
    public void A_result_the_rules_cannot_read_settles_nothing()
    {
        Assert.Null(LiveSettlement.Settle(new FakeLiveRules(), "not-a-result", [new(7, FakeLiveRules.A, 1_000)]));
    }

    [Fact]
    public void A_line_on_a_gate_the_result_does_not_price_is_a_fault_not_a_loss()
    {
        Assert.Throws<ArgumentException>(() => LiveSettlement.Settle(new FakeLiveRules(), "A", [new(7, 42, 1_000)]));
    }

    [Fact]
    public void A_large_stake_is_computed_exactly_and_a_payout_beyond_the_javascript_range_is_refused()
    {
        // 4 000 000 000 000 001 × 1.95 = 7 800 000 000 000 001.95 → 7 800 000 000 000 001 (beyond a double's 53 bits of precision? no:
        // 7.8e15 < 2^53 ≈ 9.007e15, exact in a long and safe on the wire).
        var big = LiveSettlement.Settle(new FakeLiveRules(), "A", [new(7, FakeLiveRules.A, 4_000_000_000_000_001)])!;
        Assert.Equal(7_800_000_000_000_001L, Assert.Single(big.Players).Returned);

        // 5e15 × 1.95 = 9.75e15 > 2^53 − 1: the round is not paid at all rather than paid an amount the client cannot show.
        Assert.Throws<ArgumentOutOfRangeException>(() => LiveSettlement.Settle(new FakeLiveRules(), "A", [new(7, FakeLiveRules.A, 5_000_000_000_000_000)]));
    }

    /// <summary>
    /// TrySettle never throws for what the rules or the stakes are (review of C2.6): a round its rules cannot price on a result cannot be
    /// settled on it — it is refunded, never left closed for ever. What it can price, it prices exactly as Settle does.
    /// </summary>
    [Fact]
    public void A_round_the_rules_cannot_price_cannot_be_settled_and_what_they_can_price_is_priced_as_the_settlement_does()
    {
        var rules = new FakeLiveRules { RakeBp = 500 };
        Assert.Null(LiveSettlement.TrySettle(rules, "not-a-result", [new(7, FakeLiveRules.A, 1_000)]));
        Assert.Null(LiveSettlement.TrySettle(rules, "A", [new(7, 42, 1_000)]));
        Assert.Null(LiveSettlement.TrySettle(rules, "A", [new(7, FakeLiveRules.A, 5_000_000_000_000_000)]));
        Assert.Null(LiveSettlement.TrySettle(new ThrowingRules(), "A", [new(7, FakeLiveRules.A, 1_000)]));
        Assert.Null(LiveSettlement.TrySettle(new AnyResultRules(), new string('A', LiveSettlement.MostResultLength + 1), [new(7, FakeLiveRules.A, 1_000)]));
        Assert.NotNull(LiveSettlement.TrySettle(new AnyResultRules(), new string('A', LiveSettlement.MostResultLength), [new(7, FakeLiveRules.A, 1_000)]));

        LiveStake[] stakes = [new(7, FakeLiveRules.A, 10_000), new(8, FakeLiveRules.B, 3_000), new(7, FakeLiveRules.Tie, 1_000)];
        var settled = LiveSettlement.Settle(rules, "A", stakes)!;
        var tried = LiveSettlement.TrySettle(rules, "A", stakes)!;
        Assert.Equal(settled.Players, tried.Players);
        Assert.Equal((settled.TotalStake, settled.TotalReturned, settled.TotalRake), (tried.TotalStake, tried.TotalReturned, tried.TotalRake));

        // The rake a round was settled with, not the rules' of today: 10,000 on A wins 9,500, 5 % of it raked.
        Assert.Equal(475, LiveSettlement.TrySettle(new FakeLiveRules(), "A", stakes, rakeBp: 500)!.TotalRake);
        Assert.Equal(0, LiveSettlement.Settle(rules, "A", stakes, rakeBp: 0)!.TotalRake);
    }

    /// <summary>Rules gone wrong: they throw on every result.</summary>
    private sealed class ThrowingRules : ILiveRules
    {
        private readonly FakeLiveRules _rules = new();

        public short GameId => _rules.GameId;

        public IReadOnlyList<short> Gates => _rules.Gates;

        public LiveStakeLimits Limits => _rules.Limits;

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => _rules.ExclusiveGates;

        public int RakeBp => 0;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => throw new InvalidOperationException("a lane's bug");

        public string GateWords(short gate) => _rules.GateWords(gate);

        public string ResultWords(string resultRaw) => resultRaw;
    }

    /// <summary>Rules that read any string as A's win: what is left to refuse a result is its length.</summary>
    private sealed class AnyResultRules : ILiveRules
    {
        private readonly FakeLiveRules _rules = new();

        public short GameId => _rules.GameId;

        public IReadOnlyList<short> Gates => _rules.Gates;

        public LiveStakeLimits Limits => _rules.Limits;

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => _rules.ExclusiveGates;

        public int RakeBp => 0;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => _rules.Returns("A");

        public string GateWords(short gate) => _rules.GateWords(gate);

        public string ResultWords(string resultRaw) => resultRaw;
    }
}
