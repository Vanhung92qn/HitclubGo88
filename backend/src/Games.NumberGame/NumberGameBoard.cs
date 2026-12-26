namespace Games.NumberGame;

/// <summary>
/// A version's board: how many balls it has, and which of them each gate holds. The client lays the balls out fifteen across and five
/// down (TNU:196-227), so a gate the wire calls a "column" is a row on the screen and the other way round; the sets below are the
/// client's own, read off its bet popup (PDN:521-688 for 75 balls, PDM:287-402 for 35), and are written here as plain ranges and
/// residues, not tabulated. Pure, and the three boards are built once (<see cref="Of"/>).
/// </summary>
public sealed class NumberGameBoard
{
    /// <summary>A <c>rowK</c> gate is five balls on every board.</summary>
    private const int RowBlock = 5;

    /// <summary>A <c>colK</c> gate is the balls of one residue mod five, on every board.</summary>
    public const int Columns = 5;

    /// <summary>
    /// The balls the client paints blue on a Supper table — thirty-five of the seventy-five, read off <c>TSU:21</c>; the other forty are
    /// red. Only a Supper table has them.
    /// </summary>
    private static readonly int[] SupperBlue =
    [
        2, 4, 6, 8, 10, 12, 14,
        17, 19, 21, 23, 25, 27, 29,
        32, 34, 36, 38, 40, 42, 44,
        47, 49, 51, 53, 55, 57, 59,
        62, 64, 66, 68, 70, 72, 74,
    ];

    private static readonly HashSet<int> BlueSet = [.. SupperBlue];

    /// <summary>The last ball of each <c>group3_K</c> gate of a 75-ball board: five blocks of fifteen (PDN:641-665).</summary>
    private static readonly int[] WideGroup3 = [15, 30, 45, 60, 75];

    /// <summary>And of each <c>group5_K</c>: three blocks of twenty-five (PDN:666-688).</summary>
    private static readonly int[] WideGroup5 = [25, 50, 75];

    /// <summary>A Mini board has two of each, the second running to the end of the board — 16~35 and 26~35 (PDM:359-378).</summary>
    private static readonly int[] MiniGroup3 = [15, 35];

    private static readonly int[] MiniGroup5 = [25, 35];

    private static readonly NumberGameBoard NormalBoard = new(NumberGameVariant.Normal, 75, WideGroup3, WideGroup5);
    private static readonly NumberGameBoard SupperBoard = new(NumberGameVariant.Supper, 75, WideGroup3, WideGroup5);
    private static readonly NumberGameBoard MiniBoard = new(NumberGameVariant.Mini, 35, MiniGroup3, MiniGroup5);

    private readonly int[] _group3;
    private readonly int[] _group5;

    private NumberGameBoard(NumberGameVariant variant, int balls, int[] group3, int[] group5)
    {
        Variant = variant;
        Balls = balls;
        Rows = balls / RowBlock;
        _group3 = group3;
        _group5 = group5;
    }

    /// <summary>The board a version plays on.</summary>
    public static NumberGameBoard Of(NumberGameVariant variant) => variant switch
    {
        NumberGameVariant.Normal => NormalBoard,
        NumberGameVariant.Supper => SupperBoard,
        NumberGameVariant.Mini => MiniBoard,
        _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, "Not a version of Number Game 609."),
    };

    public NumberGameVariant Variant { get; }

    /// <summary>How many balls the board has: 75, or 35 on a Mini table.</summary>
    public int Balls { get; }

    /// <summary>How many <c>rowK</c> gates there are, five balls each: 15, or 7 on a Mini table.</summary>
    public int Rows { get; }

    /// <summary>How many <c>group3_K</c> gates there are: 5, or 2 on a Mini table.</summary>
    public int Group3Count => _group3.Length;

    /// <summary>How many <c>group5_K</c> gates there are: 3, or 2 on a Mini table.</summary>
    public int Group5Count => _group5.Length;

    /// <summary>The Tài / Xỉu line: Xỉu is 1..<see cref="HighestUnder"/>, Tài the rest — 37 against 38 of 75, 17 against 18 of 35.</summary>
    public int HighestUnder => Balls / 2;

    /// <summary>What the wire's <c>ouvalue</c> carries: the line itself, half a ball above <see cref="HighestUnder"/> ("37.5", Mini "17.5").</summary>
    public string OverUnderLine => $"{HighestUnder}.5";

    /// <summary>Whether the version offers Next Combo (a Mini table has none: TMU sets neither <c>ooLb</c>… nor <c>ouTitle</c>).</summary>
    public bool HasCombos => Variant != NumberGameVariant.Mini;

    /// <summary>Whether the version paints its balls blue and red: a Supper table alone.</summary>
    public bool HasColours => Variant == NumberGameVariant.Supper;

    /// <summary>Whether the version offers Warrior (Normal and Mini; a Supper table shows Blue / Red in that place instead).</summary>
    public bool HasWarrior => Variant != NumberGameVariant.Supper;

    /// <summary>Whether the version offers Next High / Low: a Normal table alone.</summary>
    public bool HasNextHighLow => Variant == NumberGameVariant.Normal;

    public bool IsBall(int ball) => ball >= 1 && ball <= Balls;

    /// <summary>Every ball of the board, in order.</summary>
    public IEnumerable<int> AllBalls => Enumerable.Range(1, Balls);

    /// <summary>Whether the client paints the ball blue. Only a Supper table shows the colour, but the set is the same list either way.</summary>
    public static bool IsBlue(int ball) => BlueSet.Contains(ball);

    /// <summary>
    /// Whether <paramref name="ball"/> wins the gate, <paramref name="previousBall"/> being the ball the segment before (0 at segment 1).
    /// Warrior is not decided by one ball and throws here (<see cref="NumberGameOutcome"/> settles it).
    /// </summary>
    public bool Wins(NumberGameBet bet, int ball, int previousBall)
    {
        if (!IsBall(ball))
        {
            throw new ArgumentOutOfRangeException(nameof(ball), ball, $"Not a ball of a {Balls}-ball board.");
        }

        if (previousBall != 0 && !IsBall(previousBall))
        {
            throw new ArgumentOutOfRangeException(nameof(previousBall), previousBall, $"Not a ball of a {Balls}-ball board, nor 0.");
        }

        if (!Offers(bet))
        {
            throw new ArgumentOutOfRangeException(nameof(bet), bet, $"Not a gate of a {Variant} table of Number Game 609.");
        }

        return bet.Kind switch
        {
            NumberGameBetKind.OneNumber => ball == bet.Index,
            NumberGameBetKind.Column => ball % Columns == bet.Index % Columns,
            NumberGameBetKind.Row => ball > (bet.Index - 1) * RowBlock && ball <= bet.Index * RowBlock,
            NumberGameBetKind.Group3 => InBlock(ball, bet.Index, _group3),
            NumberGameBetKind.Group5 => InBlock(ball, bet.Index, _group5),
            NumberGameBetKind.Over => ball > HighestUnder,
            NumberGameBetKind.Under => ball <= HighestUnder,
            NumberGameBetKind.Odd => ball % 2 == 1,
            NumberGameBetKind.Even => ball % 2 == 0,
            NumberGameBetKind.ComboOverEven => ball > HighestUnder && ball % 2 == 0,
            NumberGameBetKind.ComboOverOdd => ball > HighestUnder && ball % 2 == 1,
            NumberGameBetKind.ComboUnderEven => ball <= HighestUnder && ball % 2 == 0,
            NumberGameBetKind.ComboUnderOdd => ball <= HighestUnder && ball % 2 == 1,
            NumberGameBetKind.Blue => IsBlue(ball),
            NumberGameBetKind.Red => !IsBlue(ball),
            NumberGameBetKind.NextHigh => ball > RequirePrevious(previousBall),
            NumberGameBetKind.NextLow => ball < RequirePrevious(previousBall),
            _ => throw new ArgumentOutOfRangeException(nameof(bet), bet, "Warrior is not decided by one ball."),
        };
    }

    /// <summary>Whether the gate exists on this board at all: its kind is offered here and its index is in range.</summary>
    public bool Offers(NumberGameBet bet) => bet.Kind switch
    {
        NumberGameBetKind.OneNumber => InRange(bet.Index, Balls),
        NumberGameBetKind.Column => InRange(bet.Index, Columns),
        NumberGameBetKind.Row => InRange(bet.Index, Rows),
        NumberGameBetKind.Group3 => InRange(bet.Index, Group3Count),
        NumberGameBetKind.Group5 => InRange(bet.Index, Group5Count),
        NumberGameBetKind.Over or NumberGameBetKind.Under or NumberGameBetKind.Odd or NumberGameBetKind.Even => bet.Index == 0,
        NumberGameBetKind.ComboOverEven or NumberGameBetKind.ComboOverOdd or NumberGameBetKind.ComboUnderEven
            or NumberGameBetKind.ComboUnderOdd => bet.Index == 0 && HasCombos,
        NumberGameBetKind.Blue or NumberGameBetKind.Red => bet.Index == 0 && HasColours,
        NumberGameBetKind.NextHigh or NumberGameBetKind.NextLow => bet.Index == 0 && HasNextHighLow,
        NumberGameBetKind.Warrior2 or NumberGameBetKind.Warrior3 => bet.Index == 0 && HasWarrior,
        _ => false,
    };

    /// <summary>Every gate the board offers, singles last: what an <c>odds</c> row is built out of.</summary>
    public IEnumerable<NumberGameBet> Gates()
    {
        yield return new NumberGameBet(NumberGameBetKind.Over);
        yield return new NumberGameBet(NumberGameBetKind.Under);
        yield return new NumberGameBet(NumberGameBetKind.Odd);
        yield return new NumberGameBet(NumberGameBetKind.Even);
        if (HasCombos)
        {
            yield return new NumberGameBet(NumberGameBetKind.ComboOverEven);
            yield return new NumberGameBet(NumberGameBetKind.ComboOverOdd);
            yield return new NumberGameBet(NumberGameBetKind.ComboUnderEven);
            yield return new NumberGameBet(NumberGameBetKind.ComboUnderOdd);
        }

        if (HasColours)
        {
            yield return new NumberGameBet(NumberGameBetKind.Blue);
            yield return new NumberGameBet(NumberGameBetKind.Red);
        }

        if (HasNextHighLow)
        {
            yield return new NumberGameBet(NumberGameBetKind.NextHigh);
            yield return new NumberGameBet(NumberGameBetKind.NextLow);
        }

        if (HasWarrior)
        {
            yield return new NumberGameBet(NumberGameBetKind.Warrior2);
            yield return new NumberGameBet(NumberGameBetKind.Warrior3);
        }

        foreach (var bet in Family(NumberGameBetKind.Column, Columns)
            .Concat(Family(NumberGameBetKind.Row, Rows))
            .Concat(Family(NumberGameBetKind.Group3, Group3Count))
            .Concat(Family(NumberGameBetKind.Group5, Group5Count))
            .Concat(Family(NumberGameBetKind.OneNumber, Balls)))
        {
            yield return bet;
        }
    }

    private static IEnumerable<NumberGameBet> Family(NumberGameBetKind kind, int count) =>
        Enumerable.Range(1, count).Select(index => new NumberGameBet(kind, (short)index));

    private static bool InRange(short index, int count) => index >= 1 && index <= count;

    /// <summary>Whether the ball falls in block <paramref name="index"/>, the blocks being given by the last ball of each.</summary>
    private static bool InBlock(int ball, short index, int[] upper) =>
        ball <= upper[index - 1] && (index == 1 || ball > upper[index - 2]);

    private static int RequirePrevious(int previousBall) => previousBall != 0
        ? previousBall
        : throw new ArgumentOutOfRangeException(nameof(previousBall), previousBall, "Next High / Low needs the ball before it.");
}
