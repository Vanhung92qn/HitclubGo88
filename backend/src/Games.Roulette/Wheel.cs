namespace Games.Roulette;

/// <summary>A pocket's colour, numbered as the client numbers it (GameDefine3959.ts COLOR_TYPE).</summary>
public enum PocketColor
{
    Green = 0,
    Red = 1,
    Black = 2,
}

/// <summary>
/// The wheel: 37 pockets, one zero (GameDefine3959.ts WHEEL_NUMBER, NUMBER_LIST; TableManager3959.ts R = 360 / 37; the rules
/// image "37 SỐ").
/// </summary>
public static class Wheel
{
    public const int Pockets = 37;

    private static readonly int[] Reds = [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36];

    /// <summary>The pockets in their order on the wheel (GameDefine3959.ts:26).</summary>
    public static IReadOnlyList<int> Order { get; } =
        [5, 24, 16, 33, 1, 20, 14, 31, 9, 22, 18, 29, 7, 28, 12, 35, 3, 26, 0, 32, 15, 19, 4, 21, 2, 25, 17, 34, 6, 27, 13, 36, 11, 30, 8, 23, 10];

    public static bool IsNumber(int number) => number is >= 0 and < Pockets;

    public static PocketColor ColorOf(int number)
    {
        if (!IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
        }

        return number == 0 ? PocketColor.Green : Array.IndexOf(Reds, number) >= 0 ? PocketColor.Red : PocketColor.Black;
    }
}
