using System.Security.Cryptography;

namespace Games.NumberGame;

/// <summary>
/// Where every random choice of a round of Number Game 609 comes from: injected, so the rules hold no randomness of their own
/// (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.7).
/// </summary>
public interface INumberGameRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md §3.2 rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class NumberGameCryptoRandomSource : INumberGameRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// A round's result: three different balls in the order they fell, one a segment. Each is drawn at the close of its own segment, out of
/// what the pool has left — the draw is without replacement, which is why the client refuses a number already out (TNU:484, 615, 628).
/// </summary>
public sealed class NumberGameDraw
{
    private readonly int[] _balls;
    private NumberGamePool? _settled;

    private NumberGameDraw(NumberGameBoard board, int[] balls)
    {
        Board = board;
        _balls = balls;
    }

    public NumberGameBoard Board { get; }

    /// <summary>The three balls as they fell.</summary>
    public IReadOnlyList<int> Balls => _balls;

    /// <summary>The ball of segment <paramref name="segment"/>, counted from 1.</summary>
    public int Ball(int segment) => segment is >= 1 and <= NumberGameGame.Segments
        ? _balls[segment - 1]
        : throw new ArgumentOutOfRangeException(nameof(segment), segment, $"A round has {NumberGameGame.Segments} segments.");

    /// <summary>The ball the segment before <paramref name="segment"/>, which its Next High / Low is measured against; 0 at segment 1.</summary>
    public int PreviousBall(int segment) => segment == 1 ? 0 : Ball(segment - 1);

    /// <summary>A fair round: three different balls of the board, every set and every order equally likely.</summary>
    public static NumberGameDraw Random(NumberGameBoard board, INumberGameRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(source);
        var pool = NumberGamePool.Opening(board);
        var balls = new int[NumberGameGame.Segments];
        for (var segment = 0; segment < balls.Length; segment++)
        {
            balls[segment] = NextBall(pool, source);
            pool = pool.Draw(balls[segment]);
        }

        return new NumberGameDraw(board, balls);
    }

    /// <summary>One ball out of what the pool has left, each equally likely: what a segment's close draws.</summary>
    public static int NextBall(NumberGamePool pool, INumberGameRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(source);
        if (!pool.HasSegment)
        {
            throw new InvalidOperationException($"A round draws {NumberGameGame.Segments} balls; this one has them all.");
        }

        var skip = source.NextBelow(pool.Remaining);
        return pool.RemainingBalls.ElementAt(skip);
    }

    /// <summary>The round of exactly these three balls, in this order; anything else throws.</summary>
    public static NumberGameDraw FromOrder(NumberGameBoard board, IEnumerable<int> balls) =>
        TryFromOrder(board, balls, out var draw)
            ? draw
            : throw new ArgumentException($"A round is {NumberGameGame.Segments} different balls of the board.", nameof(balls));

    /// <summary>Whether <paramref name="balls"/> is a round: three different balls of the board, in the order they fell.</summary>
    public static bool TryFromOrder(NumberGameBoard board, IEnumerable<int> balls, out NumberGameDraw draw)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(balls);
        var order = balls.ToArray();
        draw = null!;
        if (order.Length != NumberGameGame.Segments || !order.All(board.IsBall) || order.Distinct().Count() != order.Length)
        {
            return false;
        }

        draw = new NumberGameDraw(board, order);
        return true;
    }

    /// <summary>The pool as it stood when segment <paramref name="segment"/> was taking bets: the balls before it, and no more.</summary>
    public NumberGamePool PoolAt(int segment) => segment is >= 1 and <= NumberGameGame.Segments
        ? NumberGamePool.After(Board, _balls[..(segment - 1)])
        : throw new ArgumentOutOfRangeException(nameof(segment), segment, $"A round has {NumberGameGame.Segments} segments.");

    /// <summary>The pool with every ball of the round out of it: what a settlement reads (<see cref="NumberGamePool.Wins"/>).</summary>
    public NumberGamePool Settled => _settled ??= NumberGamePool.After(Board, _balls);

    /// <summary>Whether the gate of a bet placed at <paramref name="segment"/> wins this round.</summary>
    public bool Wins(NumberGameBet bet, int segment) => Settled.Wins(bet, segment);
}
