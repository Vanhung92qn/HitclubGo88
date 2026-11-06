using System.Security.Cryptography;

namespace Games.CoUp;

/// <summary>Where every random choice comes from: injected, so the rules hold no randomness of their own and tests can script it.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>The source for anything money depends on (CLAUDE.md rule 15): the operating system's cryptographic generator.</summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The secret of a round: what each face-down piece really is. Each side's 15 face-down pieces (2 advisors, 2 elephants, 2 horses,
/// 2 cannons, 2 chariots, 5 pawns) are shuffled over its 15 starting squares when the round starts. Nobody — the owner of the piece
/// included — learns one until it moves (it turns over) or, under the capture rule, until it is taken (docs/THIET-KE-CO-UP.md §9).
/// It never reaches a frame, a log or the history; only the store reads it, to turn over a moved piece and to name a taken one.
/// </summary>
public sealed class Arrangement
{
    /// <summary>Length of the stored form: 15 digits for Red, then 15 for Black, in starting-square order.</summary>
    public const int Length = 2 * Pieces.HiddenPerSide;

    private static readonly PieceKind[] Set =
    [
        PieceKind.Advisor, PieceKind.Advisor, PieceKind.Elephant, PieceKind.Elephant, PieceKind.Horse, PieceKind.Horse,
        PieceKind.Cannon, PieceKind.Cannon, PieceKind.Chariot, PieceKind.Chariot,
        PieceKind.Pawn, PieceKind.Pawn, PieceKind.Pawn, PieceKind.Pawn, PieceKind.Pawn,
    ];

    // The kind of the piece that starts face down on a square; 0 where nothing starts face down.
    private readonly byte[] _kinds = new byte[Squares.Count];

    private Arrangement()
    {
    }

    /// <summary>A uniformly random arrangement: a Fisher–Yates shuffle of each side's set, one draw per step.</summary>
    public static Arrangement Shuffle(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var arrangement = new Arrangement();
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            var pool = (PieceKind[])Set.Clone();
            for (var i = pool.Length - 1; i > 0; i--)
            {
                var j = random.NextBelow(i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            var origins = Squares.HiddenOrigins(side);
            for (var i = 0; i < origins.Count; i++)
            {
                arrangement._kinds[origins[i]] = (byte)pool[i];
            }
        }

        return arrangement;
    }

    /// <summary>An arrangement where every piece is what its square says — ordinary xiangqi; for tests.</summary>
    public static Arrangement Standard()
    {
        var arrangement = new Arrangement();
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            foreach (var square in Squares.HiddenOrigins(side))
            {
                arrangement._kinds[square] = (byte)Squares.OriginKind(square)!.Value;
            }
        }

        return arrangement;
    }

    /// <summary>Reads the stored form back, refusing anything that is not each side's exact set.</summary>
    public static Arrangement Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length != Length)
        {
            throw new FormatException($"An arrangement has {Length} digits, not {text.Length}.");
        }

        var arrangement = new Arrangement();
        var position = 0;
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            var counts = new int[8];
            foreach (var square in Squares.HiddenOrigins(side))
            {
                var digit = text[position++] - '0';
                if (digit is < 1 or > 6)
                {
                    throw new FormatException($"'{text[position - 1]}' is not a face-down piece kind.");
                }

                counts[digit]++;
                arrangement._kinds[square] = (byte)digit;
            }

            foreach (var kind in Set.Distinct())
            {
                if (counts[(int)kind] != Pieces.PerSide(kind))
                {
                    throw new FormatException($"{side} has {counts[(int)kind]} × {kind}, not {Pieces.PerSide(kind)}.");
                }
            }
        }

        return arrangement;
    }

    /// <summary>What the face-down piece that started on <paramref name="square"/> really is.</summary>
    public PieceKind KindAt(int square)
    {
        var kind = _kinds[square];
        return kind == 0
            ? throw new ArgumentOutOfRangeException(nameof(square), square, "No face-down piece starts on this square.")
            : (PieceKind)kind;
    }

    /// <summary>The stored form (15 digits for Red, then Black, in starting-square order). Secret: never a frame, a log or a reply.</summary>
    public string Encode()
    {
        var digits = new char[Length];
        var position = 0;
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            foreach (var square in Squares.HiddenOrigins(side))
            {
                digits[position++] = (char)('0' + _kinds[square]);
            }
        }

        return new string(digits);
    }

    /// <summary>Never prints the secret — a stray interpolation into a log line must not leak it (§9).</summary>
    public override string ToString() => "Arrangement(hidden)";
}
