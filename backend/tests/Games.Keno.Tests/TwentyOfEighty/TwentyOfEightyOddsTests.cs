using System.Numerics;
using Games.Keno.TwentyOfEighty;

namespace Games.Keno.Tests.TwentyOfEighty;

/// <summary>
/// The gates' odds over every draw of Keno 2415, counted exactly (<see cref="TwentyOfEightyAllDraws"/>) and pinned to the table the owner
/// approved (docs/cong/SO-LUAT-NHOM-A.md §25; docs/cong/go88/HOP-DONG-KENO.md §1): the number of winning draws of each gate out of
/// C(80, 20), and what each gate gives back with its rate.
/// </summary>
public sealed class TwentyOfEightyOddsTests
{
    /// <summary>The winning draws of each gate, out of <see cref="TwentyOfEightyAllDraws.Total"/> (an independent count, Python, 2026-12-16).</summary>
    public static TheoryData<TwentyOfEightyBetType, long> Winning => new()
    {
        { TwentyOfEightyBetType.Big, 1_759_886_689_338_606_861 },
        { TwentyOfEightyBetType.Small, 1_775_429_452_873_567_459 },
        { TwentyOfEightyBetType.Odd, 1_767_658_070_682_256_896 },
        { TwentyOfEightyBetType.Even, 1_767_658_071_529_917_424 },
        { TwentyOfEightyBetType.Dragon, 1_590_892_263_095_056_422 },
        { TwentyOfEightyBetType.DragonTigerTie, 353_531_614_294_635_062 },
        { TwentyOfEightyBetType.Tiger, 1_590_892_264_822_482_836 },
        { TwentyOfEightyBetType.Up, 1_408_393_885_741_467_768 },
        { TwentyOfEightyBetType.UpDownTie, 718_528_370_729_238_784 },
        { TwentyOfEightyBetType.Down, 1_408_393_885_741_467_768 },
        { TwentyOfEightyBetType.BigOdd, 883_829_035_341_128_448 },
        { TwentyOfEightyBetType.SmallOdd, 883_829_035_341_128_448 },
        { TwentyOfEightyBetType.BigEven, 876_057_653_997_478_413 },
        { TwentyOfEightyBetType.SmallEven, 891_600_417_532_439_011 },
        { TwentyOfEightyBetType.Gold, 362_424_019_495_171_770 },
        { TwentyOfEightyBetType.Wood, 712_463_910_471_784_803 },
        { TwentyOfEightyBetType.Water, 1_371_845_418_169_315_204 },
        { TwentyOfEightyBetType.Fire, 719_054_759_525_309_151 },
        { TwentyOfEightyBetType.Earth, 369_528_034_550_593_392 },
    };

    [Fact]
    public void The_count_sees_every_draw_once()
    {
        BigInteger sum = 0;
        var seen = 0;
        foreach (var (low, total, count) in Reachable())
        {
            sum += count;
            seen++;
            Assert.InRange(total, TwentyOfEightyBalls.LeastTotal, TwentyOfEightyBalls.MostTotal);
            Assert.InRange(low, 0, TwentyOfEightyBalls.Drawn);
        }

        Assert.Equal(new BigInteger(TwentyOfEightyAllDraws.Total), sum);
        // The extremes are reachable, and only by the twenty smallest and the twenty largest balls.
        Assert.Equal(1, TwentyOfEightyAllDraws.Counts[20, 210]);
        Assert.Equal(1, TwentyOfEightyAllDraws.Counts[0, 1_410]);
        Assert.True(seen > 10_000, $"Only {seen} (low, total) pairs were seen.");
    }

    [Theory]
    [MemberData(nameof(Winning))]
    public void A_gate_wins_exactly_the_draws_counted(TwentyOfEightyBetType type, long expected)
    {
        BigInteger wins = 0;
        foreach (var (low, total, count) in Reachable())
        {
            if (TwentyOfEightyOutcome.Of(total, low).Wins(type))
            {
                wins += count;
            }
        }

        Assert.Equal(new BigInteger(expected), wins);
    }

    [Theory]
    [MemberData(nameof(Winning))]
    public void Every_gate_gives_back_about_ninety_six_percent(TwentyOfEightyBetType type, long winning)
    {
        // RTP = P(win) × rate, in hundredths of a percent, rounded down: 95.5 % ≤ RTP < 96.5 % on every gate (the approved table).
        var rtp = new BigInteger(winning) * TwentyOfEightyPaytable.RateHundredths(type) * 100 / TwentyOfEightyAllDraws.Total;
        Assert.InRange((long)rtp, 9_550, 9_649);
    }

    [Fact]
    public void Every_draw_wins_exactly_one_gate_of_each_group()
    {
        foreach (var (low, total, _) in Reachable())
        {
            var outcome = TwentyOfEightyOutcome.Of(total, low);
            foreach (var group in Enum.GetValues<TwentyOfEightyGroup>())
            {
                var winners = TwentyOfEightyBetTypes.All.Where(t => TwentyOfEightyBetTypes.GroupOf(t) == group && outcome.Wins(t)).ToArray();
                Assert.Single(winners);
                Assert.Equal(outcome.WinnerOf(group), winners[0]);
            }

            Assert.Equal(6, outcome.Winners.Count);
        }
    }

    private static IEnumerable<(int Low, int Total, long Count)> Reachable()
    {
        var counts = TwentyOfEightyAllDraws.Counts;
        for (var low = 0; low <= counts.GetUpperBound(0); low++)
        {
            for (var total = 0; total <= counts.GetUpperBound(1); total++)
            {
                if (counts[low, total] != 0)
                {
                    yield return (low, total, counts[low, total]);
                }
            }
        }
    }
}
