using System.Globalization;
using Games.Plinko;

namespace Games.Plinko.Tests;

/// <summary>
/// What Plinko gives back, two ways. The board's own share is worked out exactly, bin by bin, from the weight table; the whole
/// game — board, Spin Bonus bar, lucky wheel, mini game and jackpot — is measured by playing many spins through the real
/// <see cref="PlinkoRules.Spin"/>, and must land inside the band <see cref="PlinkoGame"/> declares.
/// <para>
/// The jackpot is the one part not played out: a pop is one mini game round in five hundred and one spin in some hundreds of
/// thousands, far too rare for any run a test may take. The run counts the mini game rounds it drew and takes the pop at its
/// mean instead — the pool's own return is the contribution it is fed (every coin of it is paid out in the end) plus the seed
/// the house puts back after each pop.
/// </para>
/// The simulations are seeded, so they repeat exactly and a test of the odds is never flaky. Set PLINKO_RTP_BALLS for a longer run.
/// </summary>
public sealed class PlinkoReturnTests
{
    private const long DefaultBalls = 20_000_000;

    private static long BallsPerCount =>
        long.TryParse(Environment.GetEnvironmentVariable("PLINKO_RTP_BALLS"), NumberStyles.None, CultureInfo.InvariantCulture, out var balls) ? balls : DefaultBalls;

    [Fact]
    public void The_board_returns_exactly_what_its_weight_table_says()
    {
        // Σ weight × rate over the whole board, in parts of ten thousand of what one ball is bet.
        long paid = 0;
        for (var step = Board.Middle; step < Board.Steps; step++)
        {
            paid += (long)Board.WeightOf(step) * Board.PayBpOf(step);
        }

        // 87.58916 %: the binomial of a 14-row board thinned at the four outermost pairs (Board.BinWeight).
        Assert.Equal(8_758_916_000L, paid);
        Assert.Equal(0.8758916d, paid / (double)Board.WeightTotal / PayRates.Scale, 7);
    }

    [Fact]
    public void A_bin_is_as_likely_as_its_weight_over_many_balls()
    {
        // The draw must use the table it declares: a bin off by a lot would move the return without the band noticing.
        var random = new SeededSource(20261227);
        var counted = new long[Board.Steps];
        const long Balls = 4_000_000;
        for (long ball = 0; ball < Balls; ball++)
        {
            counted[Board.Drop(random)]++;
        }

        for (var step = Board.Middle; step < Board.Steps - 2; step++)
        {
            var expected = Balls * Board.WeightOf(step) / (double)Board.WeightTotal;
            Assert.InRange(counted[step], expected * 0.97, expected * 1.03);
        }

        // The two outermost pairs are too rare for a tight band; they must simply show up near enough.
        Assert.InRange(counted[6], 1_400, 2_600);
        Assert.InRange(counted[7], 40, 130);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(60)]
    public void The_whole_game_returns_what_it_is_tuned_to(int ballsPerSpin)
    {
        var measured = Play(ballsPerSpin, PlinkoGame.BetLevels[0], BallsPerCount / ballsPerSpin);
        var returnBp = (int)Math.Round(measured.Return * PayRates.Scale);
        Assert.InRange(returnBp, PlinkoGame.ReturnFloorBp, PlinkoGame.ReturnCeilingBp);
    }

    [Fact]
    public void Every_bet_level_pays_the_same_share_of_itself()
    {
        // Nothing in the rules reads the bet level but to multiply by it, so the SAME draws must pay each level exactly in
        // proportion. Measured exactly, not by sampling: a rounding leak of one coin would hide under any band.
        var paid = PlinkoGame.BetLevels.Select(stake =>
        {
            var total = 0L;
            var random = new SeededSource(101);
            for (var spin = 0; spin < 2_000; spin++)
            {
                total += PlinkoRules.Spin(random, stake, 30, SpinLevers.None).Paid;
            }

            return total;
        }).ToList();

        for (var level = 1; level < PlinkoGame.BetLevels.Count; level++)
        {
            Assert.Equal(paid[0] * PlinkoGame.BetLevels[level], paid[level] * PlinkoGame.BetLevels[0]);
        }
    }

    [Theory]
    [InlineData(10, 18.7, 19.3)]
    [InlineData(30, 8.35, 8.65)]
    [InlineData(60, 3.72, 3.86)]
    public void The_bar_earns_a_wheel_as_often_as_its_mark_says(int ballsPerSpin, double fewest, double most)
    {
        // The wheel is earned, never drawn: its rate is whatever the middle bin and LuckyWheel.BarThreshold make it, and a
        // threshold moved by one would move what the game returns without the band below always noticing.
        var measured = Play(ballsPerSpin, PlinkoGame.BetLevels[0], 400_000);
        Assert.InRange(1 / measured.WheelRate, fewest, most);
    }

    /// <summary>What a run of spins came to, as a share of what was bet.</summary>
    private readonly record struct Measured(double Return, double BoardShare, double WheelShare, double MiniShare, double JackpotShare, double WheelRate);

    /// <summary>
    /// A player who spins <paramref name="spins"/> times at one bet level and one ball count, and presses "Thử Vận May" the
    /// moment the client would let them (PlinkoController.ts:574, one per cent). When a point is spent is worth nothing: the try
    /// wins with the meter's own fraction and wipes it either way, so a point is one chance in <see cref="Meter.Total"/> of a
    /// mini game however long it is held.
    /// </summary>
    private static Measured Play(int ballsPerSpin, long stake, long spins)
    {
        var random = new SeededSource(unchecked((20261227 * 31) + (ballsPerSpin * 7) + (int)stake));
        var totalBet = 0L;
        var board = 0L;
        var wheel = 0L;
        var mini = 0L;
        var wheels = 0L;
        var rounds = 0L;
        var meter = 0;

        for (long spin = 0; spin < spins; spin++)
        {
            var played = PlinkoRules.Spin(random, stake, ballsPerSpin, SpinLevers.None);
            totalBet += played.TotalBet;
            board += played.BallsPaid;
            wheel += played.WheelPay;
            wheels += played.Wheel is null ? 0 : 1;
            if (played.MiniGame is { } opened)
            {
                mini += opened.Paid;
                rounds += opened.Second is null ? 1 : 2;
            }

            meter = Meter.Add(meter, played.MeterPoints);
            if (Meter.CanTry(meter))
            {
                var won = Meter.Try(random, meter);
                meter = 0;
                if (won)
                {
                    var visit = PlinkoRules.TryYourLuck(random, stake);
                    mini += visit.Paid;
                    rounds += visit.Second is null ? 1 : 2;
                }
            }
        }

        // The pool gives back every coin put into it, and the house puts the seed back after each pop.
        var seed = (double)PlinkoGame.JackpotSeedStakes * stake;
        var jackpot = (PlinkoGame.JackpotContributionBp / (double)PayRates.Scale)
            + (rounds * (MiniGameRules.JackpotBp / (double)PayRates.Scale) * seed / totalBet);

        var measured = new Measured(
            ((board + wheel + mini) / (double)totalBet) + jackpot,
            board / (double)totalBet,
            wheel / (double)totalBet,
            mini / (double)totalBet,
            jackpot,
            wheels / (double)spins);

        Report(ballsPerSpin, stake, spins, measured);
        return measured;
    }

    private static void Report(int ballsPerSpin, long stake, long spins, Measured measured) =>
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"plinko {spins} spins of {ballsPerSpin} balls at {stake}: return {measured.Return:P3} = board {measured.BoardShare:P3} + wheel {measured.WheelShare:P3} + mini {measured.MiniShare:P3} + jackpot {measured.JackpotShare:P3}; a wheel every {1 / measured.WheelRate:F1} spins"));
}
