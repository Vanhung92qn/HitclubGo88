using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// What Number Game 609 gives back over many rounds. The rates are worked out, not written down
/// (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.5), so the thing to hold them to is the return itself: never above 97 %, and never so far
/// below it that a gate is quietly worse than the client's own running line says ("Tỉ lệ hoàn trả thắng cược lên đến 97%.", NGC:231).
/// </summary>
public sealed class NumberGameReturnTests
{
    /// <summary>A whole thousand on each gate, as the client bets (PDN:943 sends <c>1e3 × amount</c>).</summary>
    private const long Stake = NumberGameRules.CoinsPerUnit;

    /// <summary>What a Mini table has: 35 × 34 × 33 ordered rounds, all of which the exhaustive test below plays.</summary>
    private const int MiniRounds = 35 * 34 * 33;

    /// <summary>The band a return has to stay inside, with a hair of slack for the last bit of a double (the arithmetic itself is exact).</summary>
    private const double LeastReturn = 0.96 - 1e-12;

    private const double MostReturn = 0.97 + 1e-12;

    [Fact]
    public void NoChanceWhateverPaysMoreThanNinetySevenPerCentOrLessThanNinetySix()
    {
        // Rounding down can cost a gate at most one hundredth of the stake per unit of its chance, and a gate of Number Game never wins
        // on more balls than it loses on, so the band holds for every pool a round can be in — proved here over every pair there is.
        var pairs = 0;
        for (var outcomes = 2; outcomes <= 75; outcomes++)
        {
            for (var winning = 1; winning <= outcomes; winning++)
            {
                var rate = NumberGameOdds.RateHundredths(new NumberGameChance(winning, outcomes));
                pairs++;
                if (rate == 0)
                {
                    // Shut, because 97 % of so sure a thing would not even give the stake back.
                    Assert.True(winning / (double)outcomes > 0.96, $"{winning} of {outcomes} pays nothing");
                    continue;
                }

                var returned = (double)rate * winning / (NumberGameOdds.RateScale * (double)outcomes);
                Assert.InRange(returned, LeastReturn, MostReturn);
            }
        }

        Assert.Equal(2_849, pairs);
    }

    [Fact]
    public void EveryRoundAMiniTableCanPlayReturnsBetweenNinetySixAndNinetySevenPerCent()
    {
        var board = NumberGameBoard.Of(NumberGameVariant.Mini);
        var staked = new Dictionary<string, long>(StringComparer.Ordinal);
        var paid = new Dictionary<string, long>(StringComparer.Ordinal);
        var rounds = 0;

        var opening = NumberGamePool.Opening(board);
        var firstOffer = Offer(opening);
        foreach (var first in board.AllBalls)
        {
            var afterFirst = opening.Draw(first);
            var secondOffer = Offer(afterFirst);
            foreach (var second in afterFirst.RemainingBalls)
            {
                var afterSecond = afterFirst.Draw(second);
                var thirdOffer = Offer(afterSecond);
                foreach (var third in afterSecond.RemainingBalls)
                {
                    var settled = afterSecond.Draw(third);
                    rounds++;
                    Score(settled, 1, firstOffer, staked, paid);
                    Score(settled, 2, secondOffer, staked, paid);
                    Score(settled, 3, thirdOffer, staked, paid);
                }
            }
        }

        // Every ordered round of the board was played: the counting looked at real data, not at an empty set (CLAUDE.md §4).
        Assert.Equal(MiniRounds, rounds);

        // single_default · col1..col5 · row1..row7 · group3_1..2 · group5_1..2 · over · under · odd · even · next_h · next_l (Warrior).
        Assert.Equal(23, staked.Count);
        foreach (var (key, amount) in staked)
        {
            Assert.True(amount > 0, key);
            Assert.InRange(paid.GetValueOrDefault(key) / (double)amount, LeastReturn, MostReturn);
        }

        Assert.InRange(paid.Values.Sum() / (double)staked.Values.Sum(), LeastReturn, MostReturn);
    }

    /// <summary>
    /// The everyday run: enough rounds for the five-sigma band to bite on every cell, and short enough that ten lanes can run their own
    /// alongside it. The long run below is the same measurement with twenty times the rounds.
    /// </summary>
    [Theory]
    [InlineData(NumberGameVariant.Normal, 5_000)]
    [InlineData(NumberGameVariant.Supper, 5_000)]
    public void ManyRoundsOfASeventyFiveBallTableFallAsOftenAsTheRatesSay(NumberGameVariant variant, int rounds) =>
        MeasureRounds(variant, rounds);

    /// <summary>A hundred thousand rounds a table, run by name when the rates or the draw change (<c>--filter</c> on this test).</summary>
    [Theory(Explicit = true)]
    [InlineData(NumberGameVariant.Normal, 100_000)]
    [InlineData(NumberGameVariant.Supper, 100_000)]
    [InlineData(NumberGameVariant.Mini, 100_000)]
    public void AVeryLongRunOfATableFallsAsOftenAsTheRatesSay(NumberGameVariant variant, int rounds) =>
        MeasureRounds(variant, rounds);

    private static void MeasureRounds(NumberGameVariant variant, int rounds)
    {
        var board = NumberGameBoard.Of(variant);
        var random = new NumberGameSeededRandomSource(0x6099_2026_1227UL + (ulong)variant);
        var offers = new Dictionary<long, List<Offered>>();
        var measured = new Dictionary<string, Tally>(StringComparer.Ordinal);

        for (var round = 0; round < rounds; round++)
        {
            var pool = NumberGamePool.Opening(board);
            var table = new List<(int Segment, List<Offered> Offer)>();
            for (var segment = 1; segment <= NumberGameGame.Segments; segment++)
            {
                table.Add((segment, Cached(offers, pool)));
                pool = pool.Draw(NumberGameDraw.NextBall(pool, random));
            }

            foreach (var (segment, offer) in table)
            {
                foreach (var gate in offer)
                {
                    var key = NumberGameBetTypes.OddsKey(gate.Bet);
                    var tally = measured.GetValueOrDefault(key);
                    var won = pool.Wins(gate.Bet, segment);
                    measured[key] = tally.With(gate, won);
                }
            }
        }

        Assert.NotEmpty(measured);
        foreach (var (key, tally) in measured)
        {
            // The rates themselves are honest: what they would give back, over the pools this run actually met, is inside the band.
            Assert.InRange(tally.Expected / tally.Staked, LeastReturn, MostReturn);

            // And the draws fell the way those rates priced them. Five standard deviations of the count, so a true table will not
            // redden by chance; a draw biased by as little as a per cent on a common gate would still be caught.
            var slack = (5 * Math.Sqrt(tally.Variance)) + 1;
            Assert.True(
                Math.Abs(tally.Wins - tally.ExpectedWins) <= slack,
                $"{variant} {key}: {tally.Wins} wins against {tally.ExpectedWins:F1} expected, {slack:F1} of slack");

            // Something was staked on it and it both won and lost, so an untouched gate cannot pass for a well behaved one.
            Assert.True(tally.Bets > 0 && tally.Wins > 0 && tally.Wins < tally.Bets, $"{variant} {key}: {tally.Wins}/{tally.Bets}");
        }
    }

    /// <summary>A gate on offer at a segment: what it pays and how likely it is, both read off the pool the segment was betting on.</summary>
    private readonly record struct Offered(NumberGameBet Bet, int RateHundredths, double Chance);

    /// <summary>What a run saw of one <c>odds</c> cell.</summary>
    private readonly record struct Tally(long Bets, long Wins, double ExpectedWins, double Variance, double Staked, double Expected)
    {
        public Tally With(Offered gate, bool won) => new(
            Bets + 1,
            Wins + (won ? 1 : 0),
            ExpectedWins + gate.Chance,
            Variance + (gate.Chance * (1 - gate.Chance)),
            Staked + Stake,
            Expected + (Stake * gate.RateHundredths / (double)NumberGameOdds.RateScale * gate.Chance));
    }

    /// <summary>
    /// The gates a segment can be bet on, with the rate and the chance of each. A single whose ball is already out is left off, as the
    /// client leaves it off (TNU:484, 615, 628), and so is any cell the row darkened.
    /// </summary>
    private static List<Offered> Offer(NumberGamePool pool)
    {
        var row = NumberGameOdds.Row(pool);
        var offered = new List<Offered>();
        foreach (var gate in pool.Board.Gates())
        {
            if (!NumberGameBetTypes.OfferedAt(pool.Board.Variant, pool.Segment, gate)
                || (gate.Kind == NumberGameBetKind.OneNumber && pool.Holds(gate.Index)))
            {
                continue;
            }

            var rate = row[NumberGameBetTypes.OddsKey(gate)];
            if (rate == 0)
            {
                continue;
            }

            var chance = pool.ChanceOf(gate);
            offered.Add(new Offered(gate, rate, chance.Winning / (double)chance.Outcomes));
        }

        return offered;
    }

    /// <summary>The offer of a pool, worked out once per state: a run of twenty thousand rounds meets each state many times over.</summary>
    private static List<Offered> Cached(Dictionary<long, List<Offered>> offers, NumberGamePool pool)
    {
        var key = pool.Drawn.Aggregate(0L, (seen, ball) => (seen * 100) + ball);
        if (!offers.TryGetValue(key, out var offer))
        {
            offer = Offer(pool);
            offers[key] = offer;
        }

        return offer;
    }

    private static void Score(
        NumberGamePool settled,
        int segment,
        List<Offered> offer,
        Dictionary<string, long> staked,
        Dictionary<string, long> paid)
    {
        foreach (var gate in offer)
        {
            var key = NumberGameBetTypes.OddsKey(gate.Bet);
            staked[key] = staked.GetValueOrDefault(key) + Stake;
            if (settled.Wins(gate.Bet, segment))
            {
                paid[key] = paid.GetValueOrDefault(key) + (Stake * gate.RateHundredths / NumberGameOdds.RateScale);
            }
        }
    }
}
