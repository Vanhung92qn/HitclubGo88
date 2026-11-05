using System.Security.Cryptography;

namespace Games.Keno;

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The balls: 40, numbered 1 to 40; a round draws 10 of them (the rules image "chọn ngẫu nhiên 10 bi trong tổng số 40 bi. Các bi
/// được đánh số từ 1 tới 40"; Config3995.ts BALL.TOTAL_BALL 40, MAX_BALL 10). A ball is a number on the wire, never an index: the
/// client takes its picture as <c>mainBallSprites[ball − 1]</c> (ResultLayer3995.ts:136-145).
/// </summary>
public static class Balls
{
    public const int Count = 40;

    /// <summary>How many balls a round draws.</summary>
    public const int Drawn = 10;

    /// <summary>The highest ball of the low half: "Dưới" counts balls of 1..20, "Trên" balls of 21..40.</summary>
    public const int HighestLow = 20;

    public static bool IsBall(int ball) => ball is >= 1 and <= Count;

    public static bool IsLow(int ball) => ball <= HighestLow;
}

/// <summary>
/// A round's result: ten different balls in the order they fell — the order the client drops them in (ResultLayer3995.ts:195-226)
/// and the order the sure-win marks follow (<see cref="SureWins"/>). Everything the twenty gates look at is the total and how many
/// balls are low (<see cref="Gates.Wins"/>).
/// </summary>
public sealed class Draw
{
    private readonly int[] _order;

    private Draw(int[] order)
    {
        _order = order;
        Total = order.Sum();
        LowCount = order.Count(Balls.IsLow);
    }

    /// <summary>The balls as they fell.</summary>
    public IReadOnlyList<int> Order => _order;

    /// <summary>The sum of the ten balls: 55..355.</summary>
    public int Total { get; }

    /// <summary>How many of the ten are 1..20.</summary>
    public int LowCount { get; }

    /// <summary>The balls in rising order: how the table shows a past result (the rules image's "5 6 7 8 9 16 35 38 39 40").</summary>
    public IReadOnlyList<int> Rising => [.. _order.Order()];

    public bool Contains(int ball) => Array.IndexOf(_order, ball) >= 0;

    /// <summary>Ten different balls, in the order given; anything else is refused.</summary>
    public static Draw Of(IEnumerable<int> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        int[] balls = [.. order];
        if (balls.Length != Balls.Drawn || balls.Any(ball => !Balls.IsBall(ball)) || balls.Distinct().Count() != Balls.Drawn)
        {
            throw new ArgumentException($"A draw is {Balls.Drawn} different balls of 1..{Balls.Count}: {string.Join(',', balls)}.", nameof(order));
        }

        return new Draw(balls);
    }

    /// <summary>
    /// A fair draw: the first ten steps of a Fisher–Yates shuffle of the forty balls, so every ordered ten is exactly equally
    /// likely.
    /// </summary>
    public static Draw Random(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var urn = Enumerable.Range(1, Balls.Count).ToArray();
        for (var i = 0; i < Balls.Drawn; i++)
        {
            var j = i + random.NextBelow(Balls.Count - i);
            (urn[i], urn[j]) = (urn[j], urn[i]);
        }

        return new Draw(urn[..Balls.Drawn]);
    }

    /// <summary>Ten balls chosen beforehand (an operator's), falling in an order drawn from <paramref name="random"/>.</summary>
    public static Draw Shuffled(IEnumerable<int> balls, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var chosen = Of(balls)._order.ToArray();
        for (var i = chosen.Length - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (chosen[i], chosen[j]) = (chosen[j], chosen[i]);
        }

        return new Draw(chosen);
    }

    public override string ToString() => string.Join(',', _order);
}
