namespace Games.CoUp.Tests;

/// <summary>Builds positions from short tokens: side (<c>r</c>/<c>b</c>), letter (B S T M P X G) and point, e.g. <c>"rGe0"</c>;
/// <c>"r*h2"</c> is a face-down red piece on h2 (its kind is the square's).</summary>
internal static class Positions
{
    public static Board Of(params string[] tokens)
    {
        var board = Board.Empty;
        foreach (var token in tokens)
        {
            var side = token[0] == 'r' ? Side.Red : Side.Black;
            var square = Notation.Square(token[2..]);
            board = token[1] == '*'
                ? board.With(square, new Piece(side, Squares.OriginKind(square)!.Value, true))
                : board.With(square, new Piece(side, KindOf(token[1]), false));
        }

        return board;
    }

    public static int Sq(string point) => Notation.Square(point);

    public static Move M(string from, string to) => new(Sq(from), Sq(to));

    /// <summary>The standard arrangement with the face-down pieces on two starting squares swapped.</summary>
    public static Arrangement Swapped(string a, string b)
    {
        var digits = Arrangement.Standard().Encode().ToCharArray();
        var first = IndexOf(Sq(a));
        var second = IndexOf(Sq(b));
        (digits[first], digits[second]) = (digits[second], digits[first]);
        return Arrangement.Parse(new string(digits));
    }

    private static int IndexOf(int square)
    {
        var side = Squares.OriginSide(square);
        var index = Squares.HiddenOrigins(side).ToList().IndexOf(square);
        return index < 0 ? throw new ArgumentException($"{square} is not a face-down starting square.") : (side == Side.Red ? 0 : 15) + index;
    }

    private static PieceKind KindOf(char letter) => letter switch
    {
        'B' => PieceKind.Pawn,
        'S' => PieceKind.Advisor,
        'T' => PieceKind.Elephant,
        'M' => PieceKind.Horse,
        'P' => PieceKind.Cannon,
        'X' => PieceKind.Chariot,
        'G' => PieceKind.General,
        _ => throw new ArgumentOutOfRangeException(nameof(letter), letter, "Not a piece letter."),
    };
}

/// <summary>A scripted or seeded source for tests (tests may use System.Random; the rules may not).</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}
