namespace Games.Qilin;

/// <summary>
/// The seven betting gates. The value is the client's bet id (<c>eid</c>, 0..6, QilinGameTypes.ts:56-62) and also the
/// minislot gem of that gate (QilinSlotMachineController.ts:21: Chẵn black, Lẻ green, then the five colours).
/// </summary>
public enum Gate
{
    /// <summary>Chẵn: the qilin stops on an even-numbered tile.</summary>
    Even = 0,

    /// <summary>Lẻ: the qilin stops on an odd-numbered tile.</summary>
    Odd = 1,

    /// <summary>Vàng: a yellow tile.</summary>
    Yellow = 2,

    /// <summary>Hồng: a pink tile.</summary>
    Pink = 3,

    /// <summary>Đỏ: a red tile.</summary>
    Red = 4,

    /// <summary>Tím: a purple tile.</summary>
    Purple = 5,

    /// <summary>Lam: a blue tile.</summary>
    Blue = 6,
}

/// <summary>The seven gates, by id (<c>eid</c> 0..6).</summary>
public static class Gates
{
    public const int Count = 7;

    /// <summary>Every gate, by ascending id.</summary>
    public static IReadOnlyList<Gate> All { get; } =
        [Gate.Even, Gate.Odd, Gate.Yellow, Gate.Pink, Gate.Red, Gate.Purple, Gate.Blue];

    /// <summary>The five colour gates, by ascending id.</summary>
    public static IReadOnlyList<Gate> Colours { get; } = [Gate.Yellow, Gate.Pink, Gate.Red, Gate.Purple, Gate.Blue];

    public static bool IsValid(int id) => id is >= 0 and < Count;

    public static Gate Of(int id) =>
        IsValid(id) ? (Gate)id : throw new ArgumentOutOfRangeException(nameof(id), id, "A gate id is 0 to 6.");

    public static bool IsColour(Gate gate) => gate is >= Gate.Yellow and <= Gate.Blue;
}
