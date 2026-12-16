using System.Security.Cryptography;

namespace Games.Keno.TwentyOfEighty;

/// <summary>
/// Where every random choice of a round of Keno 2415 comes from: injected, so the rules hold no randomness of their own. The version's
/// own, as every type of it: nothing of the version reads a type of Keno 415 (docs/cong/go88/HOP-DONG-KENO.md; CLAUDE.md §9).
/// </summary>
public interface ITwentyOfEightyRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class TwentyOfEightyCryptoRandomSource : ITwentyOfEightyRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The balls: 80, numbered 1 to 80; a round draws 20 of them (the client's rules image <c>Sprites/luatCHoiKeno.png</c>: "20 bi rút ngẫu
/// nhiên trong 80"). "Trên" counts the balls of 1..40, "Dưới" those of 41..80 (T126/TableKenoUI.ts:593-602).
/// </summary>
public static class TwentyOfEightyBalls
{
    public const int Count = 80;

    /// <summary>How many balls a round draws.</summary>
    public const int Drawn = 20;

    /// <summary>The highest ball of the low half (1..40).</summary>
    public const int HighestLow = 40;

    /// <summary>The smallest total twenty balls can make: 1 + … + 20.</summary>
    public const int LeastTotal = 210;

    /// <summary>The largest: 61 + … + 80.</summary>
    public const int MostTotal = 1_410;

    public static bool IsBall(int ball) => ball is >= 1 and <= Count;

    public static bool IsLow(int ball) => ball is >= 1 and <= HighestLow;
}

/// <summary>
/// A round's result: twenty different balls in the order they fell — the order the client shows them, <c>no1</c> … <c>no20</c>
/// (T126/KenoController.ts:923-950). Every gate looks only at the total and how many balls are low (<see cref="TwentyOfEightyOutcome"/>).
/// </summary>
public sealed class TwentyOfEightyDraw
{
    private readonly int[] _order;

    private TwentyOfEightyDraw(int[] order)
    {
        _order = order;
        Total = order.Sum();
        LowCount = order.Count(TwentyOfEightyBalls.IsLow);
    }

    /// <summary>The balls as they fell.</summary>
    public IReadOnlyList<int> Order => _order;

    /// <summary>The sum of the twenty balls: 210..1,410.</summary>
    public int Total { get; }

    /// <summary>How many of the balls are of 1..40.</summary>
    public int LowCount { get; }

    /// <summary>A fair draw: twenty different balls, each set and each order equally likely (a partial Fisher–Yates over 1..80).</summary>
    public static TwentyOfEightyDraw Random(ITwentyOfEightyRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var balls = new int[TwentyOfEightyBalls.Count];
        for (var i = 0; i < balls.Length; i++)
        {
            balls[i] = i + 1;
        }

        for (var i = 0; i < TwentyOfEightyBalls.Drawn; i++)
        {
            var j = i + source.NextBelow(balls.Length - i);
            (balls[i], balls[j]) = (balls[j], balls[i]);
        }

        return new TwentyOfEightyDraw(balls[..TwentyOfEightyBalls.Drawn]);
    }

    /// <summary>
    /// The draw of exactly these twenty balls, their fall order shuffled by <paramref name="source"/> (the admin sets which balls, never their
    /// order: docs/THIET-KE-KENO.md §4.7 step 1).
    /// </summary>
    public static TwentyOfEightyDraw Shuffled(IEnumerable<int> balls, ITwentyOfEightyRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var order = FromOrder(balls)._order.ToArray();
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = source.NextBelow(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        return new TwentyOfEightyDraw(order);
    }

    /// <summary>The draw stored or set: exactly twenty different balls of 1..80, in this order; anything else throws.</summary>
    public static TwentyOfEightyDraw FromOrder(IEnumerable<int> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return TryFromOrder(order, out var draw)
            ? draw
            : throw new ArgumentException($"A draw is {TwentyOfEightyBalls.Drawn} different balls of 1..{TwentyOfEightyBalls.Count}.", nameof(order));
    }

    /// <summary>Whether <paramref name="order"/> is a draw: exactly twenty different balls of 1..80.</summary>
    public static bool TryFromOrder(IEnumerable<int> order, out TwentyOfEightyDraw draw)
    {
        ArgumentNullException.ThrowIfNull(order);
        var balls = order.ToArray();
        draw = null!;
        if (balls.Length != TwentyOfEightyBalls.Drawn || !balls.All(TwentyOfEightyBalls.IsBall) || balls.Distinct().Count() != balls.Length)
        {
            return false;
        }

        draw = new TwentyOfEightyDraw(balls);
        return true;
    }
}
