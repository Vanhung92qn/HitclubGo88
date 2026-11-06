namespace Games.CoUp;

/// <summary>
/// The move notation of the history and the replay (the rules image HD4; <c>ReplayGame7993</c>): a point is a letter for the file —
/// <c>a</c> is file 8, <c>i</c> is file 0 — and the rank 0..9 from Red's side (Red's general starts on <c>e0</c>, Black's on <c>e9</c>).
/// A move is <c>&lt;from&gt;&lt;sign&gt;&lt;to&gt;=&lt;letter&gt;</c> when a face-down piece turns over, otherwise
/// <c>&lt;letter&gt;&lt;from&gt;&lt;sign&gt;&lt;to&gt;</c>; the sign is <c>.</c> forward, <c>-</c> sideways, <c>/</c> back, from the
/// mover's side.
/// </summary>
public static class Notation
{
    public static string Point(int square) => $"{(char)('a' + (8 - Squares.File(square)))}{Squares.Rank(square)}";

    public static int Square(string point)
    {
        ArgumentNullException.ThrowIfNull(point);
        if (point.Length != 2 || point[0] is < 'a' or > 'i' || point[1] is < '0' or > '9')
        {
            throw new FormatException($"'{point}' is not a point.");
        }

        return Squares.At(point[1] - '0', 8 - (point[0] - 'a'));
    }

    public static string Of(PlayedMove move)
    {
        ArgumentNullException.ThrowIfNull(move);
        var rankStep = Squares.Rank(move.To) - Squares.Rank(move.From);
        var sign = rankStep == 0 ? '-' : Math.Sign(rankStep) == Squares.Forward(move.Side) ? '.' : '/';
        var path = $"{Point(move.From)}{sign}{Point(move.To)}";
        return move.Flipped ? $"{path}={Pieces.Letter(move.Kind)}" : $"{Pieces.Letter(move.Kind)}{path}";
    }
}
