using System.Numerics;
using Games.BanCa.HaiThan;

namespace Games.BanCa.Tests;

/// <summary>
/// Trấn Hải Thần (33; docs/THIET-KE-BAN-CA.md §2.8): the rule pages' numbers; every hit on it worth exactly the room's return — the
/// real hit's outcomes enumerated, their chances exact fractions — at every stage, with any guards alive, at any return; the
/// approved weights pinned one chance at a time (the only check a moved weight fails: the return is exact for any weights); and
/// simulations of single hits and of whole marches.
/// </summary>
public sealed class MiniBossTests
{
    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

    /// <summary>
    /// The table the portal lead approved on 2026-12-15, written here by hand so that no constant of the rules moves it: by the
    /// pieces broken, the weights in a hundred of a fin, the gem and the next piece, and that piece's multiplier.
    /// </summary>
    private static readonly (int Fin, int Gem, int Piece, MiniBossItem Next, int NextMultiplier)[] Approved =
    [
        (6, 4, 90, MiniBossItem.Shield, 120),
        (6, 8, 86, MiniBossItem.Trident, 90),
        (6, 15, 79, MiniBossItem.Shoulder, 60),
        (6, 30, 64, MiniBossItem.Hat, 30),
        (6, 94, 0, MiniBossItem.Gem, 0),
    ];

    /// <summary>The gem's worth with every guard alive (150 + 80 + 20 + 5 + 40) and with none.</summary>
    private static readonly int[] Worths = [295, 150];

    [Fact]
    public void The_rule_pages_numbers_and_the_clients_item_ids()
    {
        // Info_TranHaiThan_2.png; the ItemIDs of gfMiniBoss33.js:304-351.
        Assert.Equal(
            [(1, "Fin"), (2, "Shoulder"), (3, "Hat"), (4, "Trident"), (5, "Shield"), (6, "Gem")],
            Enum.GetValues<MiniBossItem>().Where(item => item != MiniBossItem.None).Select(item => ((int)item, item.ToString())));
        Assert.Equal([120, 90, 60, 30, 150], new[] { MiniBossItem.Shield, MiniBossItem.Trident, MiniBossItem.Shoulder, MiniBossItem.Hat, MiniBossItem.Gem }.Select(MiniBoss.MultiplierOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => MiniBoss.MultiplierOf(MiniBossItem.Fin));
        Assert.Equal((2, 10), (MiniBoss.FinLeast, MiniBoss.FinMost));

        // Info_TranHaiThan_1.png: the order the pieces break in, then the gem.
        Assert.Equal([MiniBossItem.Shield, MiniBossItem.Trident, MiniBossItem.Shoulder, MiniBossItem.Hat, MiniBossItem.Gem], Enumerable.Range(0, 5).Select(MiniBoss.NextOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => MiniBoss.NextOf(5));

        // The guards: ×80, ×20, ×5, ×40 (the auto-fire popup), plain fish of the catalogue.
        Assert.Equal([34, 35, 36, 37], MiniBoss.GuardKinds);
        Assert.Equal([80, 20, 5, 40], MiniBoss.GuardKinds.Select(kind => HaiThan.KindOf(kind).MultiplierValues.Single()));
        Assert.All(MiniBoss.GuardKinds, kind => Assert.True(SpecialFish.Blastable(HaiThan, kind)));
        Assert.False(SpecialFish.Blastable(HaiThan, FishKinds.MiniBoss));
    }

    /// <summary>The items still on the boss as the pieces break in their order (the shield 5, the trident 4, the shoulder 2, the hat 3): the gem stays.</summary>
    [Fact]
    public void The_items_left_lose_each_piece_in_its_order_and_keep_the_gem()
    {
        Assert.Equal(
            [[2, 3, 4, 5, 6], [2, 3, 4, 6], [2, 3, 6], [3, 6], [6]],
            Enumerable.Range(0, 5).Select(MiniBoss.ItemsLeft));
        Assert.Throws<ArgumentOutOfRangeException>(() => MiniBoss.ItemsLeft(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MiniBoss.ItemsLeft(5));
    }

    [Fact]
    public void The_gems_worth_is_its_own_and_each_guard_still_alive()
    {
        Assert.Equal(295, MiniBoss.GemWorth(HaiThan, MiniBoss.GuardKinds));
        Assert.Equal(150, MiniBoss.GemWorth(HaiThan, []));
        Assert.Equal(150 + 5 + 40, MiniBoss.GemWorth(HaiThan, [37, 36]));
        Assert.Throws<ArgumentException>(() => MiniBoss.GemWorth(HaiThan, [34, 34]));
        Assert.Throws<ArgumentException>(() => MiniBoss.GemWorth(HaiThan, [11]));
        Assert.Throws<ArgumentException>(() => MiniBoss.GemWorth(HaiThan, [FishKinds.MiniBoss]));
    }

    /// <summary>The first draw picks the outcome by its weight: with none broken a fin 0–5, the gem 6–9, the shield 10–99; with four, the gem 6–99.</summary>
    [Fact]
    public void The_first_draw_picks_a_fin_the_gem_or_the_next_piece_by_their_weights()
    {
        const int rtp = 9_600;
        Assert.Equal(new MiniBossHit(MiniBossItem.Fin, 2), MiniBoss.Hit(0, 295, rtp, new Probe(0, (9 * rtp) - 1, 0)));
        Assert.Equal(new MiniBossHit(MiniBossItem.Fin, 10), MiniBoss.Hit(0, 295, rtp, new Probe(5, 0, 8)));
        Assert.Equal(MiniBossHit.Nothing, MiniBoss.Hit(0, 295, rtp, new Probe(5, 9 * rtp)));
        Assert.Equal(new MiniBossHit(MiniBossItem.Gem, 150), MiniBoss.Hit(0, 295, rtp, new Probe(6, rtp - 1)));
        Assert.Equal(new MiniBossHit(MiniBossItem.Gem, 150), MiniBoss.Hit(0, 295, rtp, new Probe(9, 0)));
        Assert.Equal(MiniBossHit.Nothing, MiniBoss.Hit(0, 295, rtp, new Probe(9, rtp)));
        Assert.Equal(new MiniBossHit(MiniBossItem.Shield, 120), MiniBoss.Hit(0, 295, rtp, new Probe(10, rtp - 1)));
        Assert.Equal(new MiniBossHit(MiniBossItem.Shield, 120), MiniBoss.Hit(0, 295, rtp, new Probe(99, 0)));
        Assert.True(MiniBoss.Hit(4, 150, rtp, new Probe(99, rtp - 1)).Dies);
        Assert.Equal(new MiniBossHit(MiniBossItem.Hat, 30), MiniBoss.Hit(3, 150, rtp, new Probe(36, 0)));
        Assert.True(MiniBoss.Hit(3, 150, rtp, new Probe(35, 0)).Dies);
    }

    /// <summary>
    /// The real hit, enumerated: every first draw, the catch's threshold of the second found and checked on both sides of its edge,
    /// every value of a fin — what each hit returns, a gem paying what its catch pays (its ×150 and each guard alive, at the
    /// catalogue's multiplier), is exactly the return, at every stage, with each of the sixteen sets of guards alive, at returns
    /// 0, 95, 96 and 100%.
    /// </summary>
    [Fact]
    public void Every_hit_returns_exactly_the_rtp_at_every_stage_with_any_guards_alive()
    {
        var checkedStates = 0;
        foreach (var rtp in new[] { 0, 9_500, 9_600, 10_000 })
        {
            for (var broken = 0; broken <= 4; broken++)
            {
                for (var mask = 0; mask < 16; mask++)
                {
                    var alive = MiniBoss.GuardKinds.Where((_, bit) => (mask & (1 << bit)) != 0).ToList();
                    var killPays = 150 + alive.Sum(kind => HaiThan.KindOf(kind).Multiplier);
                    var returned = Fraction.Zero;
                    foreach (var (hit, chance) in Outcomes(broken, MiniBoss.GemWorth(HaiThan, alive), rtp))
                    {
                        returned += chance * (hit.Dies ? killPays : hit.Multiplier);
                    }

                    Assert.Equal(new Fraction(rtp, CatchOdds.RtpScale), returned);
                    checkedStates++;
                }
            }
        }

        Assert.Equal(4 * 5 * 16, checkedStates);
    }

    /// <summary>
    /// Each chance of the approved table (r = 96%; the gem with every guard alive and with none), against the real hit's: a fin's
    /// each value 6/100 × 9r/540 000 ÷ 9, the gem g/100 × r/(10 000·W), the next piece p/100 × r/(10 000·m). The return is exact
    /// whatever the weights — this is the check a moved weight fails.
    /// </summary>
    [Fact]
    public void Every_chance_is_the_approved_tables()
    {
        const int rtp = 9_600;
        for (var broken = 0; broken <= 4; broken++)
        {
            var (fin, gem, piece, next, nextMultiplier) = Approved[broken];
            Assert.Equal(100, fin + gem + piece);
            foreach (var worth in Worths)
            {
                var expected = new Dictionary<MiniBossHit, Fraction>();
                for (var value = 2; value <= 10; value++)
                {
                    expected[new MiniBossHit(MiniBossItem.Fin, value)] = new Fraction(fin, 100) * new Fraction(rtp, 540_000);
                }

                expected[new MiniBossHit(MiniBossItem.Gem, 150)] = new Fraction(gem, 100) * new Fraction(rtp, 10_000L * worth);
                if (piece > 0)
                {
                    expected[new MiniBossHit(next, nextMultiplier)] = new Fraction(piece, 100) * new Fraction(rtp, 10_000L * nextMultiplier);
                }

                var actual = Outcomes(broken, worth, rtp);
                Assert.Equal(expected.OrderBy(pair => pair.Key.ToString()), actual.OrderBy(pair => pair.Key.ToString()));
            }
        }
    }

    [Fact]
    public void A_million_hits_at_each_stage_land_on_the_approved_chances_and_the_rtp()
    {
        Simulate(1_000_000, 0x1999_0033);
    }

    [Fact(Explicit = true)]
    public void Ten_million_hits_at_each_stage_land_on_the_approved_chances_and_the_rtp()
    {
        Simulate(10_000_000, 0x1999_3300);
    }

    /// <summary>
    /// Whole marches (step B3b, the plan's MC c): a hundred thousand bosses, each shot so many times or until it dies, its guards
    /// all alive or all gone — how often it dies matches the exact chain of the approved table within 4σ, and the return of every
    /// hit within 4 standard errors of the room's.
    /// </summary>
    [Fact(Explicit = true)]
    public void A_hundred_thousand_marches_die_as_the_approved_chain_says_and_return_the_rtp()
    {
        const int marches = 100_000;
        const int rtp = Rooms.DefaultRtpBasisPoints;
        var random = new SplitMix(0x2400_0033);
        foreach (var shots in new[] { 100, 300, 700, 1_500 })
        {
            foreach (var worth in Worths)
            {
                long hits = 0;
                long paid = 0;
                double squares = 0;
                var died = 0;
                for (var march = 0; march < marches; march++)
                {
                    var broken = 0;
                    for (var shot = 0; shot < shots; shot++)
                    {
                        var hit = MiniBoss.Hit(broken, worth, rtp, random);
                        var pay = hit.Dies ? worth : hit.Multiplier;
                        hits++;
                        paid += pay;
                        squares += (double)pay * pay;
                        if (hit.Dies)
                        {
                            died++;
                            break;
                        }

                        if (hit.Item is not (MiniBossItem.None or MiniBossItem.Fin))
                        {
                            broken++;
                        }
                    }
                }

                var mean = (double)paid / hits;
                var error = Math.Sqrt(((squares / hits) - (mean * mean)) / hits);
                var chance = DiesWithin(shots, worth, rtp);
                var measured = (double)died / marches;
                var sigma = Math.Sqrt(chance * (1 - chance) / marches);
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"{shots} shots, W {worth}: died {measured:P3} (chain {chance:P3} ± {4 * sigma:P3}); return {mean:P4} ± {error:P4} over {hits} hits");
                Assert.True(Math.Abs(measured - chance) <= 4 * sigma, $"{shots} shots, W {worth}: died {measured:P3}, the chain says {chance:P3}");
                Assert.True(Math.Abs(mean - (rtp / 10_000.0)) <= 4 * error, $"{shots} shots, W {worth}: return {mean:P4}");
            }
        }
    }

    /// <summary>
    /// <paramref name="hits"/> hits at each stage, the gem worth each of <see cref="Worths"/>: the share of each outcome within 4σ
    /// of the approved table's chance, the return within 4 standard errors of the room's.
    /// </summary>
    private static void Simulate(int hits, ulong seed)
    {
        const int rtp = Rooms.DefaultRtpBasisPoints;
        var random = new SplitMix(seed);
        for (var broken = 0; broken <= 4; broken++)
        {
            var (fin, gem, piece, _, nextMultiplier) = Approved[broken];
            foreach (var worth in Worths)
            {
                long paid = 0;
                double squares = 0;
                var counts = new Dictionary<string, int> { ["fin"] = 0, ["gem"] = 0, ["piece"] = 0 };
                for (var i = 0; i < hits; i++)
                {
                    var hit = MiniBoss.Hit(broken, worth, rtp, random);
                    var pay = hit.Dies ? worth : hit.Multiplier;
                    paid += pay;
                    squares += (double)pay * pay;
                    switch (hit.Item)
                    {
                        case MiniBossItem.None:
                            break;
                        case MiniBossItem.Fin:
                            counts["fin"]++;
                            break;
                        case MiniBossItem.Gem:
                            counts["gem"]++;
                            break;
                        default:
                            counts["piece"]++;
                            break;
                    }
                }

                var chances = new Dictionary<string, double>
                {
                    ["fin"] = fin / 100.0 * 9 * rtp / 540_000,
                    ["gem"] = gem / 100.0 * rtp / (10_000.0 * worth),
                    ["piece"] = piece == 0 ? 0 : piece / 100.0 * rtp / (10_000.0 * nextMultiplier),
                };
                var mean = (double)paid / hits;
                var error = Math.Sqrt(((squares / hits) - (mean * mean)) / hits);
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"{broken} broken, W {worth}: return {mean:P4} ± {error:P4}; "
                    + string.Join(", ", counts.Select(pair => $"{pair.Key} {(double)pair.Value / hits:E3} (table {chances[pair.Key]:E3})")));
                foreach (var (outcome, count) in counts)
                {
                    var chance = chances[outcome];
                    var sigma = Math.Sqrt(chance * (1 - chance) / hits);
                    Assert.True(Math.Abs(((double)count / hits) - chance) <= 4 * sigma, $"{broken} broken, W {worth}: {outcome} {(double)count / hits:E3}, table {chance:E3}");
                }

                Assert.True(Math.Abs(mean - (rtp / 10_000.0)) <= 4 * error, $"{broken} broken, W {worth}: return {mean:P4} ± {error:P4}");
            }
        }
    }

    /// <summary>The chance the boss dies within <paramref name="shots"/> hits, by the exact chain of the approved table.</summary>
    private static double DiesWithin(int shots, int worth, int rtp)
    {
        var state = new double[6];
        state[0] = 1;
        for (var shot = 0; shot < shots; shot++)
        {
            var next = new double[6];
            next[5] = state[5];
            for (var broken = 0; broken <= 4; broken++)
            {
                var (_, gem, piece, _, nextMultiplier) = Approved[broken];
                var dies = gem / 100.0 * rtp / (10_000.0 * worth);
                var breaks = piece == 0 ? 0 : piece / 100.0 * rtp / (10_000.0 * nextMultiplier);
                next[5] += state[broken] * dies;
                if (broken < 4)
                {
                    next[broken + 1] += state[broken] * breaks;
                }

                next[broken] += state[broken] * (1 - dies - breaks);
            }

            state = next;
        }

        return state[5];
    }

    /// <summary>
    /// The real hit's outcomes and their exact chances: each first draw (1 in 100); the second draw's threshold — the least draw
    /// that misses, found by halving and checked on both sides of its edge; a fin's every value.
    /// </summary>
    private static Dictionary<MiniBossHit, Fraction> Outcomes(int broken, int worth, int rtp)
    {
        var outcomes = new Dictionary<MiniBossHit, Fraction>();
        for (var first = 0; first < MiniBoss.WeightScale; first++)
        {
            var probe = new Probe(first);
            MiniBoss.Hit(broken, worth, rtp, probe);
            Assert.Equal(MiniBoss.WeightScale, probe.Bounds[0]);
            var bound = probe.Bounds[1];
            int low = 0, high = bound;
            while (low < high)
            {
                var middle = low + ((high - low) / 2);
                if (Caught(first, middle))
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            var threshold = low;
            if (threshold > 0)
            {
                Assert.True(Caught(first, 0) && Caught(first, threshold - 1));
            }

            if (threshold < bound)
            {
                Assert.False(Caught(first, threshold) || Caught(first, bound - 1));
            }

            if (threshold == 0)
            {
                continue;
            }

            var catching = new Probe(first, 0);
            var caught = MiniBoss.Hit(broken, worth, rtp, catching);
            var chance = new Fraction(1, MiniBoss.WeightScale) * new Fraction(threshold, bound);
            if (catching.Bounds.Count == 2)
            {
                Add(caught, chance);
                continue;
            }

            var values = catching.Bounds[2];
            for (var value = 0; value < values; value++)
            {
                Add(MiniBoss.Hit(broken, worth, rtp, new Probe(first, 0, value)), chance * new Fraction(1, values));
            }
        }

        return outcomes;

        bool Caught(int first, int second) => MiniBoss.Hit(broken, worth, rtp, new Probe(first, second)) != MiniBossHit.Nothing;

        void Add(MiniBossHit hit, Fraction chance) => outcomes[hit] = outcomes.GetValueOrDefault(hit, Fraction.Zero) + chance;
    }

    /// <summary>Draws given in order (0 past them), each checked against its bound, the bounds asked kept.</summary>
    private sealed class Probe(params int[] draws) : IRandomSource
    {
        public List<int> Bounds { get; } = [];

        public int NextBelow(int exclusiveMax)
        {
            Bounds.Add(exclusiveMax);
            var draw = Bounds.Count <= draws.Length ? draws[Bounds.Count - 1] : 0;
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }

    /// <summary>A reproducible source for simulations: SplitMix64, its tiny modulo bias harmless to a test of means.</summary>
    private sealed class SplitMix(ulong seed) : IRandomSource
    {
        private ulong _state = seed;

        public int NextBelow(int exclusiveMax)
        {
            unchecked
            {
                var z = _state += 0x9E37_79B9_7F4A_7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
                return (int)((z ^ (z >> 31)) % (ulong)exclusiveMax);
            }
        }
    }

    /// <summary>An exact fraction, kept in lowest terms.</summary>
    private readonly record struct Fraction
    {
        public Fraction(BigInteger numerator, BigInteger denominator)
        {
            var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            (Numerator, Denominator) = divisor.IsZero ? (BigInteger.Zero, BigInteger.One) : (numerator / divisor, denominator / divisor);
        }

        public static Fraction Zero => new(0, 1);

        public BigInteger Numerator { get; }

        public BigInteger Denominator { get; }

        public static Fraction operator +(Fraction left, Fraction right) =>
            new((left.Numerator * right.Denominator) + (right.Numerator * left.Denominator), left.Denominator * right.Denominator);

        public static Fraction operator *(Fraction left, Fraction right) => new(left.Numerator * right.Numerator, left.Denominator * right.Denominator);

        public static Fraction operator *(Fraction left, int right) => new(left.Numerator * right, left.Denominator);

        public override string ToString() => $"{Numerator}/{Denominator}";
    }
}
