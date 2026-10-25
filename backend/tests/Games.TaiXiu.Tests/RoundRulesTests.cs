using Platform.Core.Ledger;

namespace Games.TaiXiu.Tests;

/// <summary>
/// The round's money rules (docs/THIET-KE-P5.md §4.1, V3): worked examples first, then properties over 200,000 random
/// rounds. Expected values are computed by hand or from the rule's statement, never by the code under test.
/// </summary>
public sealed class RoundRulesTests
{
    private const int TwoPercent = 200;

    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly Dice Nine = new(1, 3, 5);

    [Fact]
    public void The_heavier_side_is_refunded_from_its_last_bet_and_the_winner_is_paid_twice_its_match_less_the_rake()
    {
        // Tài 100,000 (A) against Xỉu 60,000 (B) + 50,000 (C): Xỉu is 10,000 heavier, so C — the last Xỉu bet — gets
        // 10,000 back. 13 is Tài: A is paid 2 × 100,000 − 2% of 100,000 = 198,000.
        var outcome = RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 100_000), new PlacedBet(2, PlayerB, Side.Xiu, 60_000), new PlacedBet(3, PlayerC, Side.Xiu, 50_000)],
            Thirteen,
            TwoPercent);

        Assert.Equal(Side.Tai, outcome.Winner);
        Assert.Equal(100_000, outcome.Matched);
        Assert.Equal([new BetRefund(3, 10_000)], outcome.Refunds);
        Assert.Equal(
            [
                new PlayerOutcome(PlayerA, Side.Tai, 100_000, 0, 198_000, 2_000),
                new PlayerOutcome(PlayerB, Side.Xiu, 60_000, 0, 0, 0),
                new PlayerOutcome(PlayerC, Side.Xiu, 50_000, 10_000, 0, 0),
            ],
            outcome.Players);
        Assert.Equal(210_000, outcome.TotalStake);
        Assert.Equal(208_000, outcome.TotalReturned);
        Assert.Equal(2_000, outcome.TotalRake);
    }

    [Fact]
    public void A_refund_runs_back_through_several_bets_and_stops_part_way_through_one()
    {
        // Xỉu 10 + 20 + 30 against Tài 15: 45 too many. The last bet (30) is refunded whole, the one before (20) 15 of it,
        // the first (10) nothing.
        var outcome = RoundRules.Resolve(
            [
                new PlacedBet(1, PlayerA, Side.Xiu, 10),
                new PlacedBet(2, PlayerB, Side.Xiu, 20),
                new PlacedBet(3, PlayerC, Side.Tai, 15),
                new PlacedBet(4, PlayerD, Side.Xiu, 30),
            ],
            Nine,
            0);

        Assert.Equal([new BetRefund(2, 15), new BetRefund(4, 30)], outcome.Refunds);
        Assert.Equal(15, outcome.Matched);
        // 9 is Xỉu: A matched 10 and B matched 5, each paid twice that.
        Assert.Equal(20, outcome.Players.Single(p => p.PlayerId == PlayerA).Payout);
        Assert.Equal(10, outcome.Players.Single(p => p.PlayerId == PlayerB).Payout);
        Assert.Equal(30, outcome.Players.Single(p => p.PlayerId == PlayerD).Returned);
        Assert.Equal(0, outcome.Players.Single(p => p.PlayerId == PlayerC).Returned);
    }

    [Fact]
    public void A_side_nobody_bet_on_refunds_the_other_entirely_and_takes_no_rake()
    {
        var outcome = RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 5_000), new PlacedBet(2, PlayerA, Side.Tai, 7_000)],
            Thirteen,
            TwoPercent);

        Assert.Equal(0, outcome.Matched);
        Assert.Equal([new BetRefund(1, 5_000), new BetRefund(2, 7_000)], outcome.Refunds);
        Assert.Equal([new PlayerOutcome(PlayerA, Side.Tai, 12_000, 12_000, 0, 0)], outcome.Players);
        Assert.Equal(0, outcome.TotalRake);
    }

    [Fact]
    public void Equal_sides_refund_nothing()
    {
        var outcome = RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 1_000), new PlacedBet(2, PlayerB, Side.Xiu, 1_000)],
            Nine,
            TwoPercent);

        Assert.Empty(outcome.Refunds);
        Assert.Equal(1_000, outcome.Matched);
        Assert.Equal(1_980, outcome.Players.Single(p => p.PlayerId == PlayerB).Payout);
    }

    [Fact]
    public void A_round_without_bets_is_empty()
    {
        var outcome = RoundRules.Resolve([], Thirteen, TwoPercent);

        Assert.Equal(0, outcome.Matched);
        Assert.Empty(outcome.Refunds);
        Assert.Empty(outcome.Players);
        Assert.Equal(0, outcome.TotalStake);
    }

    [Theory]
    [InlineData(99, 200, 1)]          // 1.98 rounds down
    [InlineData(100, 200, 2)]
    [InlineData(49, 200, 0)]          // below one coin: no rake
    [InlineData(1, 10_000, 1)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount, 10_000, MoneyLimits.MaxAbsoluteAmount)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount, 9_999, 9_006_298_534_815_516)] // ⌊(2^53 − 1) × 9,999 / 10,000⌋, no overflow
    public void The_rake_is_rounded_down_exactly_for_every_safe_amount(long matched, int basisPoints, long rake) =>
        Assert.Equal(rake, RoundRules.RakeOf(matched, basisPoints));

    [Fact]
    public void A_winner_keeps_what_rounding_leaves_and_nothing_is_lost()
    {
        // 99 matched at 2%: rake ⌊1.98⌋ = 1, payout 2 × 99 − 1 = 197; 197 + 1 = 198 = both stakes.
        var outcome = RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 99), new PlacedBet(2, PlayerB, Side.Xiu, 99)],
            Thirteen,
            TwoPercent);

        Assert.Equal(new PlayerOutcome(PlayerA, Side.Tai, 99, 0, 197, 1), outcome.Players[0]);
        Assert.Equal(198, outcome.TotalReturned + outcome.TotalRake);
    }

    [Theory]
    [InlineData(1, 1, 1, Side.Xiu)]   // a triple is no exception
    [InlineData(6, 6, 6, Side.Tai)]
    [InlineData(1, 4, 5, Side.Xiu)]   // 10: the boundary is Xỉu
    [InlineData(1, 4, 6, Side.Tai)]   // 11: Tài
    [InlineData(4, 3, 3, Side.Xiu)]
    [InlineData(5, 3, 3, Side.Tai)]
    public void Tai_is_a_total_above_ten_with_no_rule_for_triples(int first, int second, int third, Side winner) =>
        Assert.Equal(winner, new Dice(first, second, third).Winner);

    [Fact]
    public void Bets_out_of_placement_order_are_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve(
            [new PlacedBet(2, PlayerA, Side.Tai, 1), new PlacedBet(1, PlayerB, Side.Xiu, 1)], Thirteen, 0));

    [Fact]
    public void The_same_bet_twice_is_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 1), new PlacedBet(1, PlayerA, Side.Tai, 1)], Thirteen, 0));

    [Fact]
    public void A_player_on_both_sides_is_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, 1), new PlacedBet(2, PlayerA, Side.Xiu, 1)], Thirteen, 0));

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount + 1)]
    public void An_amount_out_of_range_is_refused(long amount) =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve([new PlacedBet(1, PlayerA, Side.Tai, amount)], Thirteen, 0));

    [Fact]
    public void Stakes_beyond_what_an_escrow_can_hold_are_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve(
            [new PlacedBet(1, PlayerA, Side.Tai, MoneyLimits.MaxAbsoluteAmount), new PlacedBet(2, PlayerB, Side.Xiu, 1)], Thirteen, 0));

    [Fact]
    public void An_unknown_side_is_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Resolve([new PlacedBet(1, PlayerA, (Side)3, 1)], Thirteen, 0));

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public void A_rake_out_of_range_is_refused(int basisPoints) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Resolve([], Thirteen, basisPoints));

    /// <summary>
    /// Every property of the rules over 200,000 random rounds — sizes, sides, amounts (small, round, and up to 10^12) and
    /// rakes drawn from a fixed seed, so a failure replays. Each property is checked from its statement, not by running the
    /// algorithm again.
    /// </summary>
    [Fact]
    public void Every_round_balances_to_the_coin_with_equal_sides_and_refunds_from_the_last_bet()
    {
        var random = new Random(20261009);
        for (var round = 0; round < 200_000; round++)
        {
            var bets = RandomBets(random);
            var dice = new Dice(random.Next(1, 7), random.Next(1, 7), random.Next(1, 7));
            var rake = random.Next(4) switch { 0 => 0, 1 => TwoPercent, 2 => BasisPoints.Whole, _ => random.Next(0, BasisPoints.Whole + 1) };

            var outcome = RoundRules.Resolve(bets, dice, rake);

            CheckProperties(bets, dice, rake, outcome, round);
        }
    }

    private static void CheckProperties(IReadOnlyList<PlacedBet> bets, Dice dice, int rake, RoundOutcome outcome, int round)
    {
        var context = $"round {round}";
        var tai = bets.Where(b => b.Side == Side.Tai).Sum(b => b.Amount);
        var xiu = bets.Where(b => b.Side == Side.Xiu).Sum(b => b.Amount);
        var heavier = tai > xiu ? Side.Tai : Side.Xiu;
        var refundOf = outcome.Refunds.ToDictionary(r => r.BetId, r => r.Amount);

        // Conservation, to the coin.
        Assert.True(tai + xiu == outcome.TotalStake, context);
        Assert.True(outcome.TotalReturned + outcome.TotalRake == outcome.TotalStake, context);
        Assert.True(outcome.Players.Sum(p => p.Returned) == outcome.TotalReturned, context);
        Assert.True(outcome.Players.Sum(p => p.Rake) == outcome.TotalRake, context);

        // Balancing: only the heavier side, exactly the difference, both sides equal after it.
        Assert.True(outcome.Refunds.Sum(r => r.Amount) == Math.Abs(tai - xiu), context);
        Assert.All(outcome.Refunds, r => Assert.True(bets.Single(b => b.BetId == r.BetId).Side == heavier && r.Amount > 0, context));
        Assert.True(outcome.Matched == Math.Min(tai, xiu), context);
        Assert.True(outcome.Players.Where(p => p.Side == Side.Tai).Sum(p => p.Matched) == outcome.Matched, context);
        Assert.True(outcome.Players.Where(p => p.Side == Side.Xiu).Sum(p => p.Matched) == outcome.Matched, context);

        // From the last bet back: whole refunds, then at most one partial, then none.
        var stage = 0; // 0 whole, 1 after the partial or the first untouched bet
        foreach (var bet in bets.Where(b => b.Side == heavier).OrderByDescending(b => b.BetId))
        {
            var refund = refundOf.GetValueOrDefault(bet.BetId);
            if (stage == 0 && refund == bet.Amount)
            {
                continue;
            }

            Assert.True(stage == 0 || refund == 0, $"{context}: bet {bet.BetId} refunded after the balancing stopped");
            stage = 1;
        }

        // Payout and rake of each player, from the rule's statement.
        foreach (var player in outcome.Players)
        {
            var stake = bets.Where(b => b.PlayerId == player.PlayerId).Sum(b => b.Amount);
            var refund = bets.Where(b => b.PlayerId == player.PlayerId).Sum(b => refundOf.GetValueOrDefault(b.BetId));
            Assert.True(player.Stake == stake && player.Refund == refund, context);
            Assert.True(player.Stake >= 0 && player.Refund >= 0 && player.Payout >= 0 && player.Rake >= 0, context);
            if (player.Side == dice.Winner)
            {
                var matched = stake - refund;
                var expectedRake = (long)Math.Floor((decimal)matched * rake / BasisPoints.Whole);
                Assert.True(player.Rake == expectedRake, context);
                Assert.True(player.Payout == (2 * matched) - expectedRake, context);
            }
            else
            {
                Assert.True(player.Payout == 0 && player.Rake == 0, context);
            }
        }

        Assert.Equal(bets.Select(b => b.PlayerId).Distinct().Order(), outcome.Players.Select(p => p.PlayerId));
    }

    private static List<PlacedBet> RandomBets(Random random)
    {
        var count = random.Next(4) == 0 ? random.Next(0, 3) : random.Next(1, 40);
        var players = random.Next(1, 25);
        var sideOf = new Dictionary<long, Side>();
        var bets = new List<PlacedBet>(count);
        long id = random.Next(1, 1_000);
        for (var i = 0; i < count; i++)
        {
            long player = random.Next(1, players + 1);
            if (!sideOf.TryGetValue(player, out var side))
            {
                side = sideOf[player] = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
            }

            long amount = random.Next(3) switch
            {
                0 => random.Next(1, 100),
                1 => random.Next(1, 100) * 1_000L,
                _ => random.NextInt64(1, 1_000_000_000_000),
            };
            id += random.Next(1, 5);
            bets.Add(new PlacedBet(id, player, side, amount));
        }

        return bets;
    }

    private const long PlayerA = 11;
    private const long PlayerB = 12;
    private const long PlayerC = 13;
    private const long PlayerD = 14;
}
