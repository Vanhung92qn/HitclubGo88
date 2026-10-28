using System.Numerics;

namespace Games.LoDe.Tests;

/// <summary>
/// The approved prices (docs/THIET-KE-LO-DE.md §4.3) keep the house ahead on every kind. Each return is computed EXACTLY —
/// as a fraction, from the sheet's shape — then pinned to the table the owner approved. A wrong coverage (a prize counted
/// that the kind does not look at) or a wrong rate moves a pinned value.
/// </summary>
public sealed class PaytableTests
{
    public static TheoryData<BetKind, double, double> Returns => new()
    {
        // kind, North return, Central/South return (NaN: not offered) — §4.3 of the design, to four decimals
        { BetKind.AnyPrize2, 0.9800, 0.9800 },
        { BetKind.AnyPrize3, 0.9500, 0.9500 },
        { BetKind.AllOf2, 0.9330, 0.9399 },
        { BetKind.AllOf3, 0.9223, 0.9392 },
        { BetKind.AllOf4, 0.9345, 0.9439 },
        { BetKind.NoneOf4, 0.9632, 0.9592 },
        { BetKind.NoneOf8, 0.9474, 0.9586 },
        { BetKind.NoneOf10, 0.9304, 0.9606 },
        { BetKind.SpecialTens, 0.9800, 0.9800 },
        { BetKind.SpecialUnits, 0.9800, 0.9800 },
        { BetKind.Special2, 0.9800, 0.9800 },
        { BetKind.Head2, 0.9800, 0.9800 },
        { BetKind.HeadAndSpecial2, 0.9800, 0.9800 },
        { BetKind.Special3, 0.9500, 0.9500 },
        { BetKind.Head3, double.NaN, 0.9500 },
        { BetKind.HeadAndSpecial3, double.NaN, 0.9500 },
    };

    [Theory]
    [MemberData(nameof(Returns))]
    public void Every_approved_price_returns_less_than_it_takes(BetKind kind, double north, double centralAndSouth)
    {
        foreach (var (layout, pinned) in new[] { (SheetLayout.North, north), (SheetLayout.CentralAndSouth, centralAndSouth) })
        {
            if (double.IsNaN(pinned))
            {
                Assert.False(BetKinds.IsOffered(kind, layout));
                Assert.Throws<ArgumentException>(() => Paytable.Approved(kind, layout));
                continue;
            }

            var exact = ReturnOf(kind, layout, Paytable.Approved(kind, layout));

            Assert.True(exact < Fraction.One, $"{kind} on {layout} returns {exact.ToDouble():F6} of what it takes.");
            Assert.Equal(pinned, Math.Round(exact.ToDouble(), 4));
        }
    }

    [Fact]
    public void The_lo_de_and_ba_cang_kinds_charge_one_unit_per_number_of_the_sheet_they_look_at()
    {
        foreach (var layout in new[] { SheetLayout.North, SheetLayout.CentralAndSouth })
        {
            foreach (var kind in BetKinds.All.Where(kind => BetKinds.IsOffered(kind, layout) && BetKinds.CostsPerNumber(kind)))
            {
                Assert.Equal(BetKinds.Coverage(kind, layout), Paytable.Approved(kind, layout).PayCount);
            }
        }
    }

    [Fact]
    public void The_southern_de_children_share_one_rate()
    {
        // lode client bug L4 (docs/HOP-DONG-LO-DE.md §4): the Nam đề labels read another child's rate than the one bet.
        var layout = SheetLayout.CentralAndSouth;

        Assert.Equal(Paytable.Approved(BetKind.Special2, layout).RateBp, Paytable.Approved(BetKind.Head2, layout).RateBp);
        Assert.Equal(Paytable.Approved(BetKind.Special2, layout).RateBp, Paytable.Approved(BetKind.HeadAndSpecial2, layout).RateBp);
    }

    /// <summary>
    /// What a ticket of one number (or of its fixed count) gets back on average, per coin it costs. Every number of a sheet
    /// is uniform over its digits and independent of the others (the state's machines draw a digit per sphere), so:
    /// per-match kinds expect coverage ÷ 10^digits matches a number; "all of k" among n lô is inclusion–exclusion over the
    /// numbers that did not come out; "none of k" is ((100 − k) / 100)^n.
    /// </summary>
    private static Fraction ReturnOf(BetKind kind, SheetLayout layout, Price price)
    {
        var rate = new Fraction(price.RateBp, Price.RateScale);
        var lo = BetKinds.Coverage(BetKind.AnyPrize2, layout);
        switch (BetKinds.MatchOf(kind))
        {
            case TicketMatch.PerMatch:
                var space = BigInteger.Pow(10, BetKinds.DigitsOf(kind));
                return rate * new Fraction(BetKinds.Coverage(kind, layout), space) / new Fraction(price.PayCount, 1);
            case TicketMatch.AllAppear:
                var k = BetKinds.NumbersOf(kind).Least;
                var all = Fraction.Zero;
                for (var j = 0; j <= k; j++)
                {
                    var term = new Fraction(Choose(k, j), 1) * Fraction.Pow(new Fraction(100 - j, 100), lo);
                    all = j % 2 == 0 ? all + term : all - term;
                }

                return rate * all / new Fraction(price.PayCount, 1);
            case TicketMatch.NoneAppear:
                var none = Fraction.Pow(new Fraction(100 - BetKinds.NumbersOf(kind).Least, 100), lo);
                return rate * none / new Fraction(price.PayCount, 1);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static BigInteger Choose(int n, int k)
    {
        BigInteger result = 1;
        for (var i = 1; i <= k; i++)
        {
            result = result * (n - k + i) / i;
        }

        return result;
    }
}

/// <summary>An exact fraction: no rounding until a test asks for a double.</summary>
internal readonly record struct Fraction
{
    public Fraction(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
        {
            throw new DivideByZeroException();
        }

        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        var sign = denominator.Sign;
        Numerator = numerator / gcd * sign;
        Denominator = denominator / gcd * sign;
    }

    public static Fraction Zero => new(0, 1);

    public static Fraction One => new(1, 1);

    public BigInteger Numerator { get; }

    public BigInteger Denominator { get; }

    public static Fraction operator +(Fraction a, Fraction b) =>
        new((a.Numerator * b.Denominator) + (b.Numerator * a.Denominator), a.Denominator * b.Denominator);

    public static Fraction operator -(Fraction a, Fraction b) =>
        new((a.Numerator * b.Denominator) - (b.Numerator * a.Denominator), a.Denominator * b.Denominator);

    public static Fraction operator *(Fraction a, Fraction b) => new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

    public static Fraction operator /(Fraction a, Fraction b) => new(a.Numerator * b.Denominator, a.Denominator * b.Numerator);

    public static bool operator <(Fraction a, Fraction b) => a.Numerator * b.Denominator < b.Numerator * a.Denominator;

    public static bool operator >(Fraction a, Fraction b) => b < a;

    public static bool operator <=(Fraction a, Fraction b) => !(b < a);

    public static bool operator >=(Fraction a, Fraction b) => !(a < b);

    public static Fraction Pow(Fraction value, int exponent) =>
        new(BigInteger.Pow(value.Numerator, exponent), BigInteger.Pow(value.Denominator, exponent));

    public double ToDouble() => (double)Numerator / (double)Denominator;
}
