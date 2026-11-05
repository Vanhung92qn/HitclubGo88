using System.Numerics;

namespace Games.Xeng.Tests;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class ScriptedSource(params int[] values) : IRandomSource
{
    private readonly Queue<int> values = new(values);

    public int NextBelow(int exclusiveMax)
    {
        var value = values.Dequeue();
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>A seeded, reproducible source for many rounds — tests only: the rules never see <see cref="Random"/>.</summary>
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}

/// <summary>An exact fraction, for probabilities summed over every LUCKY sequence without rounding.</summary>
internal readonly record struct Fraction
{
    public Fraction(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
        {
            throw new DivideByZeroException();
        }

        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        if (denominator.Sign < 0)
        {
            gcd = -gcd;
        }

        Numerator = numerator / gcd;
        Denominator = denominator / gcd;
    }

    public BigInteger Numerator { get; }

    public BigInteger Denominator { get; }

    public static Fraction Zero => new(0, 1);

    public static Fraction operator +(Fraction a, Fraction b) =>
        new((a.Numerator * b.Denominator) + (b.Numerator * a.Denominator), a.Denominator * b.Denominator);

    public static Fraction operator *(Fraction a, Fraction b) => new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

    public static Fraction operator *(Fraction a, long b) => new(a.Numerator * b, a.Denominator);

    public double ToDouble() => (double)(Numerator * BigInteger.Pow(10, 15) / Denominator) / 1e15;
}
