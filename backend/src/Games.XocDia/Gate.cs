namespace Games.XocDia;

/// <summary>
/// The seven betting gates of Xóc Đĩa, numbered by the <c>eid</c> the client sends on a bet and glows on a win
/// (XocDiaTuLinhGameView.ts:909-926 <c>showHistory</c>, :2469-2488 <c>showResult</c>; xocdia's
/// XocDiaFullScreenGameView.ts:723, 1466-1485). Every condition is read off the number of white coins,
/// <see cref="Coins.WhiteCount"/> (<c>rt</c>, 0 to 4).
/// The seven-gate layout includes <see cref="DoublePair"/>; the six-gate layout omits it (the client picks the layout by the
/// length of the rate array the server sends). The owner chose the seven-gate layout on 2026-10-15.
/// </summary>
public enum Gate
{
    /// <summary>"4 Đỏ": every coin red — no white (<c>rt</c> = 0).</summary>
    FourRed = 0,

    /// <summary>"3 Đỏ": one white, three red (<c>rt</c> = 1).</summary>
    ThreeRed = 1,

    /// <summary>"Chẵn": an even number of white coins (<c>rt</c> ∈ {0, 2, 4}).</summary>
    Even = 2,

    /// <summary>"3 Trắng": three white, one red (<c>rt</c> = 3).</summary>
    ThreeWhite = 3,

    /// <summary>"4 Trắng": every coin white (<c>rt</c> = 4).</summary>
    FourWhite = 4,

    /// <summary>"Lẻ": an odd number of white coins (<c>rt</c> ∈ {1, 3}).</summary>
    Odd = 5,

    /// <summary>"Sấp Đôi": two white and two red (<c>rt</c> = 2); the seven-gate layout only.</summary>
    DoublePair = 6,
}

/// <summary>The gates and who wins. A gate wins or loses on the white-coin count alone; the payout is in <see cref="Paytable"/>.</summary>
public static class Gates
{
    /// <summary>The number of gates in the seven-gate layout (the owner's choice).</summary>
    public const int Count = 7;

    /// <summary>The highest white-coin count: all four coins white.</summary>
    public const int MaxWhiteCount = 4;

    /// <summary>The seven-gate layout, by ascending <c>eid</c>.</summary>
    public static IReadOnlyList<Gate> All { get; } =
        [Gate.FourRed, Gate.ThreeRed, Gate.Even, Gate.ThreeWhite, Gate.FourWhite, Gate.Odd, Gate.DoublePair];

    /// <summary>The six-gate layout: every gate but <see cref="Gate.DoublePair"/>.</summary>
    public static IReadOnlyList<Gate> SixGateLayout { get; } =
        [Gate.FourRed, Gate.ThreeRed, Gate.Even, Gate.ThreeWhite, Gate.FourWhite, Gate.Odd];

    public static bool IsValid(int eid) => eid is >= 0 and <= 6;

    public static Gate Of(int eid) =>
        IsValid(eid) ? (Gate)eid : throw new ArgumentOutOfRangeException(nameof(eid), eid, "A gate eid is 0 to 6.");

    /// <summary>Whether <paramref name="gate"/> wins on <paramref name="whiteCount"/> white coins (0 to 4).</summary>
    public static bool Wins(Gate gate, int whiteCount)
    {
        if (whiteCount is < 0 or > MaxWhiteCount)
        {
            throw new ArgumentOutOfRangeException(nameof(whiteCount), whiteCount, "A white-coin count is 0 to 4.");
        }

        return gate switch
        {
            Gate.FourRed => whiteCount == 0,
            Gate.ThreeRed => whiteCount == 1,
            Gate.Even => whiteCount % 2 == 0,
            Gate.ThreeWhite => whiteCount == 3,
            Gate.FourWhite => whiteCount == 4,
            Gate.Odd => whiteCount % 2 == 1,
            Gate.DoublePair => whiteCount == 2,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
        };
    }

    /// <summary>The eids of every gate <paramref name="coins"/> win, ascending. Never empty: either Chẵn or Lẻ always wins.</summary>
    public static IReadOnlyList<int> Winning(Coins coins) =>
        [.. All.Where(gate => Wins(gate, coins.WhiteCount)).Select(gate => (int)gate)];
}
