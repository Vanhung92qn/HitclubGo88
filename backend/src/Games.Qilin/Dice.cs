namespace Games.Qilin;

/// <summary>
/// One throw of the three dice (<c>resultDice</c> d1..d3 on the wire, QilinGameData.ts:112-118). Each face is 1..6: the client
/// turns 0 into 1 and breaks its dice on anything above 6 (QilinResultUtils.ts:15-21; QilinDiceTest.ts:155-156). The qilin
/// walks their sum; three alike pay a winning gate ×1.5 (the guide: "Khi ra 3 xúc xắc giống nhau thì tỷ lệ ăn sẽ được x1.5 lần").
/// </summary>
public readonly record struct Dice
{
    public const int Faces = 6;

    /// <summary>How many throws three dice have: 6³, each equally likely.</summary>
    public const int ThrowCount = Faces * Faces * Faces;

    public Dice(int d1, int d2, int d3)
    {
        D1 = Face(d1, nameof(d1));
        D2 = Face(d2, nameof(d2));
        D3 = Face(d3, nameof(d3));
    }

    public int D1 { get; }

    public int D2 { get; }

    public int D3 { get; }

    /// <summary>How many tiles the qilin walks: 3..18.</summary>
    public int Steps => D1 + D2 + D3;

    /// <summary>Three alike ("bộ ba"): the round's winning gates pay ×1.5.</summary>
    public bool IsTriple => D1 == D2 && D2 == D3;

    /// <summary>Every throw, d1 slowest: 216 of them, each as likely as a fair throw makes it.</summary>
    public static IReadOnlyList<Dice> All { get; } =
        [.. from d1 in Enumerable.Range(1, Faces) from d2 in Enumerable.Range(1, Faces) from d3 in Enumerable.Range(1, Faces)
            select new Dice(d1, d2, d3)];

    /// <summary>A fair throw: each die drawn alone.</summary>
    public static Dice Throw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Dice(source.NextBelow(Faces) + 1, source.NextBelow(Faces) + 1, source.NextBelow(Faces) + 1);
    }

    public override string ToString() => $"{D1}-{D2}-{D3}";

    private static int Face(int value, string name) =>
        value is >= 1 and <= Faces ? value : throw new ArgumentOutOfRangeException(name, value, "A die shows 1 to 6.");
}

/// <summary>
/// One round's walk: the qilin from <see cref="Start"/> (where the last round left it) by the throw's sum to <see cref="End"/>,
/// the tile that decides the round (the guide: "Ô cuối cùng mà Lân di chuyển đến là kết quả của phiên").
/// </summary>
public readonly record struct Walk(int Start, Dice Dice)
{
    /// <summary>The tile the qilin stops on (<c>qP</c>).</summary>
    public int End => Board.Walk(Start, Dice.Steps);

    /// <summary>The two gates the round wins: the end tile's parity, then its colour.</summary>
    public IReadOnlyList<Gate> Winning => Board.WinningGates(End);

    public bool Wins(Gate gate) => Board.Wins(gate, End);
}
