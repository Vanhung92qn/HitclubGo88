namespace Games.Qilin;

/// <summary>
/// Throws chosen for a wanted result — the admin's levers (docs/THIET-KE-QILIN.md §10, §11; allowed: docs/TINH-NANG-CHO-PHEP.md).
/// Each draws ONE throw uniformly among every throw of the three dice that gives the wanted result from the round's start, so a
/// steered round looks like a fair one that happened to land there. Pure.
/// </summary>
public static class Steering
{
    /// <summary>
    /// Whether a throw from <paramref name="start"/> can stop on <paramref name="tile"/>, with three alike or not: the 16 tiles
    /// 3..18 steps ahead; 3 and 18 steps only as a triple, 4..17 only without one except 6, 9, 12, 15 which allow both.
    /// </summary>
    public static bool CanStopOn(int start, int tile, bool triple) => ThrowsTo(start, tile, triple).Count > 0;

    /// <summary>
    /// The admin's set result (owner Q7, 2026-11-06): the qilin stops on <paramref name="tile"/>, with three alike or not.
    /// </summary>
    /// <exception cref="ArgumentException">No throw stops there so: the caller checked <see cref="CanStopOn"/>.</exception>
    public static Dice To(int start, int tile, bool triple, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var throws = ThrowsTo(start, tile, triple);
        return throws.Count > 0
            ? throws[source.NextBelow(throws.Count)]
            : throw new ArgumentException($"No throw from tile {start} stops on tile {tile} {(triple ? "with" : "without")} a triple.", nameof(tile));
    }

    /// <summary>
    /// A popping round (the jackpot, model A version 2): any throw whose stop wins <paramref name="gate"/>. Always possible:
    /// within the 16 reachable tiles there are both parities and every colour (the widest gap between two tiles of one colour is
    /// 11 &lt; 16).
    /// </summary>
    public static Dice Winning(int start, Gate gate, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "An undefined gate.");
        }

        var throws = Dice.All.Where(dice => new Walk(start, dice).Wins(gate)).ToList();
        return throws[source.NextBelow(throws.Count)];
    }

    private static List<Dice> ThrowsTo(int start, int tile, bool triple)
    {
        if (!Board.IsTile(start) || !Board.IsTile(tile))
        {
            throw new ArgumentOutOfRangeException(nameof(tile), tile, "A tile is 1 to 32.");
        }

        return [.. Dice.All.Where(dice => dice.IsTriple == triple && new Walk(start, dice).End == tile)];
    }
}
