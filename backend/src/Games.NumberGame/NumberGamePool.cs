namespace Games.NumberGame;

/// <summary>How a gate stands: how many of <see cref="Outcomes"/> equally likely outcomes win it. Pure arithmetic, no money in it.</summary>
public readonly record struct NumberGameChance(int Winning, int Outcomes)
{
    /// <summary>Whether the gate can still be won at all. A gate that cannot is paid nothing and offered at a rate of zero.</summary>
    public bool Possible => Winning > 0;
}

/// <summary>
/// What is left of a table's board part-way through a round: the balls already drawn, and so the pool the next one comes out of
/// (75 → 74 → 73; Mini 35 → 34 → 33). Every rate of a segment is worked out from this (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.5),
/// and so is each gate's chance. Pure and immutable: drawing gives back a new pool.
/// </summary>
public sealed class NumberGamePool
{
    private readonly int[] _drawn;

    private NumberGamePool(NumberGameBoard board, int[] drawn)
    {
        Board = board;
        _drawn = drawn;
    }

    /// <summary>A round's opening pool: nothing drawn yet.</summary>
    public static NumberGamePool Opening(NumberGameBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new NumberGamePool(board, []);
    }

    /// <summary>The pool after these balls have been drawn, in this order; anything but balls of the board, all different, throws.</summary>
    public static NumberGamePool After(NumberGameBoard board, IEnumerable<int> drawn)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(drawn);
        var balls = drawn.ToArray();
        if (balls.Length > NumberGameGame.Segments || !balls.All(board.IsBall) || balls.Distinct().Count() != balls.Length)
        {
            throw new ArgumentException($"A round draws up to {NumberGameGame.Segments} different balls of the board.", nameof(drawn));
        }

        return new NumberGamePool(board, balls);
    }

    public NumberGameBoard Board { get; }

    /// <summary>The balls already out, in the order they fell.</summary>
    public IReadOnlyList<int> Drawn => _drawn;

    /// <summary>The segment now taking bets: 1 before any ball, 3 once two are out, <see cref="NumberGameGame.Segments"/> + 1 when the round is done.</summary>
    public int Segment => _drawn.Length + 1;

    /// <summary>Whether the round still has a ball to draw.</summary>
    public bool HasSegment => Segment <= NumberGameGame.Segments;

    /// <summary>The ball the segment before, which Next High / Low is measured against; 0 at segment 1 (the wire's <c>prev_number</c>).</summary>
    public int PreviousBall => _drawn.Length == 0 ? 0 : _drawn[^1];

    /// <summary>How many balls are still in the pool.</summary>
    public int Remaining => Board.Balls - _drawn.Length;

    /// <summary>The balls still in the pool, in order.</summary>
    public IEnumerable<int> RemainingBalls => Board.AllBalls.Where(ball => !Holds(ball));

    /// <summary>Whether the ball is already out — the client will not let it be bet on again (TNU:484, 615, 628).</summary>
    public bool Holds(int ball) => Array.IndexOf(_drawn, ball) >= 0;

    /// <summary>The pool once <paramref name="ball"/> has been drawn out of it.</summary>
    public NumberGamePool Draw(int ball)
    {
        if (!HasSegment)
        {
            throw new InvalidOperationException($"A round draws {NumberGameGame.Segments} balls; this one has them all.");
        }

        if (!Board.IsBall(ball) || Holds(ball))
        {
            throw new ArgumentOutOfRangeException(nameof(ball), ball, "Not a ball still in the pool.");
        }

        return new NumberGamePool(Board, [.. _drawn, ball]);
    }

    /// <summary>
    /// Whether the gate of a bet placed at <paramref name="segment"/> wins, on the balls out so far. Every gate but Warrior looks at that
    /// segment's own ball (§1.2); Warrior asks which of the second and third balls is larger (the rules image), so it waits for the third.
    /// The balls of a round are all different, so Warrior never ties. Throws while a ball it needs is still in the pool — a result is never
    /// read before it is drawn (§3.4).
    /// </summary>
    public bool Wins(NumberGameBet bet, int segment)
    {
        if (!NumberGameBetTypes.OfferedAt(Board.Variant, segment, bet))
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet, $"Not a gate of a {Board.Variant} table at segment {segment}.");
        }

        var needed = NumberGameBetTypes.SettlesAt(bet, segment);
        if (_drawn.Length < needed)
        {
            throw new InvalidOperationException($"A bet of segment {segment} settles once ball {needed} is out; {_drawn.Length} are.");
        }

        return bet.Kind switch
        {
            NumberGameBetKind.Warrior2 => _drawn[1] > _drawn[2],
            NumberGameBetKind.Warrior3 => _drawn[2] > _drawn[1],
            _ => Board.Wins(bet, _drawn[segment - 1], segment == 1 ? 0 : _drawn[segment - 2]),
        };
    }

    /// <summary>
    /// The gate's chance at this segment: of the balls still in the pool, how many win it. Warrior does not ask about one ball — which of
    /// the second and third balls is larger is one of two outcomes, each as likely as the other, whatever is in the pool.
    /// </summary>
    public NumberGameChance ChanceOf(NumberGameBet bet)
    {
        if (NumberGameBetTypes.IsWarrior(bet.Kind))
        {
            return Board.Offers(bet)
                ? new NumberGameChance(1, 2)
                : throw new ArgumentOutOfRangeException(nameof(bet), bet, $"Not a gate of a {Board.Variant} table of Number Game 609.");
        }

        var previous = PreviousBall;
        var winning = RemainingBalls.Count(ball => Board.Wins(bet, ball, previous));
        return new NumberGameChance(winning, Remaining);
    }
}
