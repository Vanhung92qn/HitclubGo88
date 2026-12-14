using System.Numerics;
using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// A hit is worth exactly the room's return to player on average, whatever the fish (docs/THIET-KE-BAN-CA.md §2.2): checked
/// exactly, in integers, for every kind; on scripted draws; and by simulating ten million hits on the core's fish.
/// </summary>
public sealed class CatchOddsTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    public static TheoryData<int> PayingKinds => [.. ThiemThu.Kinds.Where(kind => kind.Role is FishRole.Fixed or FishRole.Ranged).Select(kind => kind.Kind)];

    [Theory]
    [MemberData(nameof(PayingKinds))]
    public void Every_kind_returns_exactly_the_rtp_per_hit(int kindId)
    {
        var kind = ThiemThu.KindOf(kindId);
        foreach (var rtp in new[] { 0, 1, 9_600, 9_999, 10_000 })
        {
            var (wins, draws) = CatchOdds.Odds(kind, rtp);
            var values = kind.MultiplierValues;

            // Return per hit = P(catch) × E[multiplier] = (wins / draws) × (Σ values / count), against rtp / 10000.
            var returned = new BigInteger(wins) * values.Sum(value => (long)value) * CatchOdds.RtpScale;
            var expected = new BigInteger(rtp) * draws * values.Count;
            Assert.Equal(expected, returned);
            Assert.InRange(wins, 0, draws);
        }
    }

    [Fact]
    public void A_fixed_fish_is_caught_below_the_rtp_and_missed_from_it()
    {
        var fish = ThiemThu.KindOf(12); // x20: draws in [0, 200000)

        Assert.Equal((9_600, 200_000), CatchOdds.Odds(fish, 9_600));
        Assert.Equal(new CatchOutcome(true, 20), CatchOdds.Decide(fish, 9_600, new Scripted(9_599)));
        Assert.Equal(CatchOutcome.Missed, CatchOdds.Decide(fish, 9_600, new Scripted(9_600)));
        Assert.Equal(CatchOutcome.Missed, CatchOdds.Decide(fish, 9_600, new Scripted(199_999)));
    }

    [Fact]
    public void A_ranged_fish_draws_its_multiplier_after_the_catch_among_its_steps()
    {
        var fish = ThiemThu.KindOf(15); // x20~x60: 20, 30, 40, 50, 60

        Assert.Equal([20, 30, 40, 50, 60], fish.MultiplierValues);
        var (wins, draws) = CatchOdds.Odds(fish, 9_600);
        Assert.Equal((9_600 * 5, 10_000 * 200), (wins, draws));
        Assert.Equal(new CatchOutcome(true, 50), CatchOdds.Decide(fish, 9_600, new Scripted(wins - 1, 3)));
        Assert.Equal(CatchOutcome.Missed, CatchOdds.Decide(fish, 9_600, new Scripted(wins)));
    }

    [Fact]
    public void The_info_pages_ranges_have_their_steps()
    {
        Assert.Equal(5, ThiemThu.KindOf(15).MultiplierValues.Count);
        Assert.Equal(8, ThiemThu.KindOf(17).MultiplierValues.Count);
        Assert.Equal(15, ThiemThu.KindOf(20).MultiplierValues.Count);
        Assert.Equal(41, ThiemThu.KindOf(24).MultiplierValues.Count);
        Assert.Equal(41, ThiemThu.KindOf(30).MultiplierValues.Count);
        Assert.Equal(41, ThiemThu.KindOf(31).MultiplierValues.Count);
        Assert.Equal(100, ThiemThu.KindOf(24).MultiplierValues[0]);
        Assert.Equal(500, ThiemThu.KindOf(24).MultiplierValues[^1]);
    }

    [Theory]
    [InlineData(FishKinds.LaserSquid)]
    [InlineData(FishKinds.BombFish)]
    [InlineData(FishKinds.KingFish)]
    [InlineData(90)]
    [InlineData(FishKinds.Dragon)]
    [InlineData(FishKinds.GoldenFrog)]
    public void Features_of_later_batches_are_not_caught_by_the_core(int kind)
    {
        Assert.Throws<NotSupportedException>(() => CatchOdds.Decide(ThiemThu.KindOf(kind), 9_600, new Scripted(0)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public void The_rtp_is_between_none_and_all(int rtp)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CatchOdds.Odds(ThiemThu.KindOf(0), rtp));
    }

    [Fact]
    public void A_catch_pays_bet_times_multiplier_and_never_beyond_the_clients_exact_range()
    {
        Assert.Equal(500_000_000, new CatchOutcome(true, 500).PayFor(1_000_000));
        Assert.Equal(0, CatchOutcome.Missed.PayFor(1_000_000));
        Assert.Throws<OverflowException>(() => new CatchOutcome(true, 500).PayFor(Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CatchOutcome(true, 2).PayFor(0));
    }

    /// <summary>
    /// Ten million hits on the core's mix of plain fish, each kind as often as it swims: the return lands within three standard
    /// deviations of 96%, the deviation computed exactly from the kinds' odds. (The special fish: the next test.)
    /// </summary>
    [Fact]
    public void Ten_million_hits_on_the_cores_fish_return_the_rtp()
    {
        const int hits = 10_000_000;
        const int rtp = Rooms.DefaultRtpBasisPoints;
        var plain = ThiemThu.PlanOf(RoomKind.Normal).Kinds.Where(weight => ThiemThu.KindOf(weight.Kind).Role is FishRole.Fixed or FishRole.Ranged).ToList();
        var total = plain.Sum(weight => weight.Weight);
        var random = new Seeded(0x1993);
        long returned = 0;
        double secondMoment = 0;

        foreach (var weight in plain)
        {
            var kind = ThiemThu.KindOf(weight.Kind);
            var values = kind.MultiplierValues;
            var (wins, draws) = CatchOdds.Odds(kind, rtp);
            secondMoment += (double)weight.Weight / total * ((double)wins / draws) * values.Average(value => (double)value * value);
        }

        var kinds = plain.Select(weight => ThiemThu.KindOf(weight.Kind)).ToArray();
        var weights = plain.Select(weight => weight.Weight).ToArray();
        for (var i = 0; i < hits; i++)
        {
            var roll = random.NextBelow(total);
            var pick = 0;
            while (roll >= weights[pick])
            {
                roll -= weights[pick++];
            }

            returned += CatchOdds.Decide(kinds[pick], rtp, random).PayFor(1);
        }

        var mean = rtp / 10_000.0;
        var deviation = Math.Sqrt((secondMoment - (mean * mean)) / hits);
        var measured = (double)returned / hits;
        TestContext.Current.TestOutputHelper?.WriteLine($"{hits} hits: return {measured:P4}, expected {mean:P2}, σ {deviation:P4}");
        Assert.True(Math.Abs(measured - mean) <= 3 * deviation, $"{hits} hits returned {measured:P4}, expected {mean:P2} ± {3 * deviation:P4}");
    }

    /// <summary>
    /// Ten million hits on the core's whole mix, the special fish as often as they swim (docs/THIET-KE-BAN-CA.md §9.1): the king
    /// with its payout growing hit by hit and its soldiers, the squid with its laser fired across a dozen fish, the bomb blasting a
    /// screen of thirty — fish drawn as they swim. The king pays exactly the return; the squid's and the bomb's budgets may be left
    /// unspent, so the whole returns at most 96% — measured, its standard error, and how much the features left unspent, reported.
    /// </summary>
    [Fact]
    public void Ten_million_hits_on_the_cores_fish_and_its_special_fish_return_at_most_the_rtp()
    {
        const int hits = 10_000_000;
        const int rtp = Rooms.DefaultRtpBasisPoints;
        var plan = ThiemThu.PlanOf(RoomKind.Normal);
        var total = plan.Kinds.Sum(weight => weight.Weight);
        var plainWeights = plan.Kinds.Where(weight => ThiemThu.KindOf(weight.Kind).Role is FishRole.Fixed or FishRole.Ranged).ToList();
        var plainTotal = plainWeights.Sum(weight => weight.Weight);
        var random = new Seeded(0x0400_1993);
        long returned = 0;
        double squares = 0;
        long unspent = 0;
        var kingPayout = SpecialFish.KingFirstPayout;
        var catches = new Dictionary<int, int>();

        for (var i = 0; i < hits; i++)
        {
            var kind = ThiemThu.KindOf(Pick(plan.Kinds, total, random));
            long pay;
            switch (kind.Role)
            {
                case FishRole.LaserSquid:
                    pay = CatchOdds.CatchesWorth(SpecialFish.SquidWorth(holdsLaser: false), rtp, random)
                        ? SpecialFish.SquidMultiplier + Spent(SpecialFish.LaserBudget, 12)
                        : 0;
                    break;
                case FishRole.BombFish:
                    pay = CatchOdds.CatchesWorth(SpecialFish.BombWorth, rtp, random)
                        ? SpecialFish.BombMultiplier + Spent(SpecialFish.DrawBombBudget(random), 30)
                        : 0;
                    break;
                case FishRole.KingFish:
                    var worth = SpecialFish.KingWorth(ThiemThu, kingPayout, SpecialFish.KingSoldiers);
                    if (CatchOdds.CatchesWorth(worth, rtp, random))
                    {
                        pay = worth;
                        kingPayout = SpecialFish.KingFirstPayout;
                    }
                    else
                    {
                        pay = 0;
                        kingPayout = SpecialFish.KingPayoutAfter(kingPayout, 1);
                    }

                    break;
                default:
                    pay = CatchOdds.Decide(kind, rtp, random).PayFor(1);
                    break;
            }

            if (pay > 0 && kind.Role is not (FishRole.Fixed or FishRole.Ranged))
            {
                catches[kind.Kind] = catches.GetValueOrDefault(kind.Kind) + 1;
            }

            returned += pay;
            squares += (double)pay * pay;
        }

        var measured = (double)returned / hits;
        var error = Math.Sqrt(((squares / hits) - (measured * measured)) / hits);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{hits} hits with the special fish: return {measured:P4} ± {error:P4} (1σ); unspent budgets {(double)unspent / hits:P4} of the bets; "
            + string.Join(", ", catches.OrderBy(pair => pair.Key).Select(pair => $"kind {pair.Key} caught {pair.Value}×")));
        Assert.True(catches.Count == 3, "every special fish of the plan was caught");
        Assert.True(measured <= (rtp / 10_000.0) + (3 * error), $"{measured:P4} returned, above 96% + 3σ ({3 * error:P4})");
        Assert.True(measured + ((double)unspent / hits) >= (rtp / 10_000.0) - (3 * error), $"{measured:P4} returned with {(double)unspent / hits:P4} unspent, below 96% − 3σ");

        // A budget spent on fish drawn as they swim: what it did not spend is counted apart.
        long Spent(int budget, int fish)
        {
            var candidates = Enumerable.Range(0, fish).Select(rank => ((long)rank, Pick(plainWeights, plainTotal, random))).ToList();
            var spent = SpecialFish.Spend(ThiemThu, budget, candidates, random).Sum(victim => (long)victim.Multiplier);
            unspent += budget - spent;
            return spent;
        }
    }

    private static int Pick(IReadOnlyList<KindWeight> weights, int total, IRandomSource random)
    {
        var roll = random.NextBelow(total);
        var pick = 0;
        while (roll >= weights[pick].Weight)
        {
            roll -= weights[pick++].Weight;
        }

        return weights[pick].Kind;
    }

    /// <summary>Draws given in order, for scripted outcomes.</summary>
    private sealed class Scripted(params int[] draws) : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveMax)
        {
            var draw = draws[_next++];
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }

    /// <summary>A reproducible source for simulations (xorshift, rejection-free modulo is fine for a test of means).</summary>
    private sealed class Seeded(ulong seed) : IRandomSource
    {
        private ulong _state = seed;

        public int NextBelow(int exclusiveMax)
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return (int)(_state % (ulong)exclusiveMax);
        }
    }
}
