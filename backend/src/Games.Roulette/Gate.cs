namespace Games.Roulette;

/// <summary>A group of gates: one rate and one limit for all of them, the client's <c>gr</c> and the rows of <c>gg</c>.</summary>
public enum GateGroup
{
    /// <summary>"Cược đơn": one number.</summary>
    Straight = 1,

    /// <summary>"Cược đôi": two numbers, zero's three splits included.</summary>
    Split = 2,

    /// <summary>"Cược hàng": three numbers, and the two trios 0-1-2, 0-2-3.</summary>
    Street = 3,

    /// <summary>"Cược góc": four numbers, and the basket 0-1-2-3.</summary>
    Corner = 4,

    /// <summary>"Cược 2 hàng": six numbers.</summary>
    Line = 5,

    /// <summary>"Cược cột": twelve numbers, the client's LINE1..3.</summary>
    Column = 6,

    /// <summary>"Cược tá": twelve numbers, the client's GROUP1..3.</summary>
    Dozen = 7,

    /// <summary>"Đỏ / đen".</summary>
    RedBlack = 8,

    /// <summary>"Chẵn / lẻ".</summary>
    OddEven = 9,

    /// <summary>"Nửa bàn": 1-18, 19-36.</summary>
    LowHigh = 10,
}

/// <summary>One gate: the id the client sends in <c>bettingDetails[].type</c>, and the numbers it wins on, ascending.</summary>
public sealed record GateInfo(int Id, GateGroup Group, IReadOnlyList<int> Numbers);

/// <summary>
/// The 157 gates, exactly the client's <c>MapGateInfo</c> (GameDefine3959.ts:65-1045): written from it, and held against it by
/// tools/roulette-diff (ids 38, 101 and 114 do not exist). A client gate id is a number + 1 for the straight bets; its
/// <c>gate</c> list also names an outside bet's own id, to light it — that is not a number it wins on. Zero loses every
/// outside bet.
/// </summary>
public static class Gates
{
    public const int Count = 157;

    private static readonly GateInfo[] Table =
    [
        new(1, GateGroup.Straight, [0]),
        new(2, GateGroup.Straight, [1]),
        new(3, GateGroup.Straight, [2]),
        new(4, GateGroup.Straight, [3]),
        new(5, GateGroup.Straight, [4]),
        new(6, GateGroup.Straight, [5]),
        new(7, GateGroup.Straight, [6]),
        new(8, GateGroup.Straight, [7]),
        new(9, GateGroup.Straight, [8]),
        new(10, GateGroup.Straight, [9]),
        new(11, GateGroup.Straight, [10]),
        new(12, GateGroup.Straight, [11]),
        new(13, GateGroup.Straight, [12]),
        new(14, GateGroup.Straight, [13]),
        new(15, GateGroup.Straight, [14]),
        new(16, GateGroup.Straight, [15]),
        new(17, GateGroup.Straight, [16]),
        new(18, GateGroup.Straight, [17]),
        new(19, GateGroup.Straight, [18]),
        new(20, GateGroup.Straight, [19]),
        new(21, GateGroup.Straight, [20]),
        new(22, GateGroup.Straight, [21]),
        new(23, GateGroup.Straight, [22]),
        new(24, GateGroup.Straight, [23]),
        new(25, GateGroup.Straight, [24]),
        new(26, GateGroup.Straight, [25]),
        new(27, GateGroup.Straight, [26]),
        new(28, GateGroup.Straight, [27]),
        new(29, GateGroup.Straight, [28]),
        new(30, GateGroup.Straight, [29]),
        new(31, GateGroup.Straight, [30]),
        new(32, GateGroup.Straight, [31]),
        new(33, GateGroup.Straight, [32]),
        new(34, GateGroup.Straight, [33]),
        new(35, GateGroup.Straight, [34]),
        new(36, GateGroup.Straight, [35]),
        new(37, GateGroup.Straight, [36]),
        new(39, GateGroup.Split, [0, 1]),
        new(40, GateGroup.Split, [0, 2]),
        new(41, GateGroup.Split, [0, 3]),
        new(42, GateGroup.Split, [1, 2]),
        new(43, GateGroup.Split, [2, 3]),
        new(44, GateGroup.Split, [4, 5]),
        new(45, GateGroup.Split, [5, 6]),
        new(46, GateGroup.Split, [7, 8]),
        new(47, GateGroup.Split, [8, 9]),
        new(48, GateGroup.Split, [10, 11]),
        new(49, GateGroup.Split, [11, 12]),
        new(50, GateGroup.Split, [13, 14]),
        new(51, GateGroup.Split, [14, 15]),
        new(52, GateGroup.Split, [16, 17]),
        new(53, GateGroup.Split, [17, 18]),
        new(54, GateGroup.Split, [19, 20]),
        new(55, GateGroup.Split, [20, 21]),
        new(56, GateGroup.Split, [22, 23]),
        new(57, GateGroup.Split, [23, 24]),
        new(58, GateGroup.Split, [25, 26]),
        new(59, GateGroup.Split, [26, 27]),
        new(60, GateGroup.Split, [28, 29]),
        new(61, GateGroup.Split, [29, 30]),
        new(62, GateGroup.Split, [31, 32]),
        new(63, GateGroup.Split, [32, 33]),
        new(64, GateGroup.Split, [34, 35]),
        new(65, GateGroup.Split, [35, 36]),
        new(66, GateGroup.Split, [1, 4]),
        new(67, GateGroup.Split, [7, 10]),
        new(68, GateGroup.Split, [13, 16]),
        new(69, GateGroup.Split, [19, 22]),
        new(70, GateGroup.Split, [25, 28]),
        new(71, GateGroup.Split, [31, 34]),
        new(72, GateGroup.Split, [4, 7]),
        new(73, GateGroup.Split, [10, 13]),
        new(74, GateGroup.Split, [16, 19]),
        new(75, GateGroup.Split, [22, 25]),
        new(76, GateGroup.Split, [28, 31]),
        new(77, GateGroup.Split, [2, 5]),
        new(78, GateGroup.Split, [8, 11]),
        new(79, GateGroup.Split, [14, 17]),
        new(80, GateGroup.Split, [20, 23]),
        new(81, GateGroup.Split, [26, 29]),
        new(82, GateGroup.Split, [32, 35]),
        new(83, GateGroup.Split, [5, 8]),
        new(84, GateGroup.Split, [11, 14]),
        new(85, GateGroup.Split, [17, 20]),
        new(86, GateGroup.Split, [23, 26]),
        new(87, GateGroup.Split, [29, 32]),
        new(88, GateGroup.Split, [3, 6]),
        new(89, GateGroup.Split, [9, 12]),
        new(90, GateGroup.Split, [15, 18]),
        new(91, GateGroup.Split, [21, 24]),
        new(92, GateGroup.Split, [27, 30]),
        new(93, GateGroup.Split, [33, 36]),
        new(94, GateGroup.Split, [6, 9]),
        new(95, GateGroup.Split, [12, 15]),
        new(96, GateGroup.Split, [18, 21]),
        new(97, GateGroup.Split, [24, 27]),
        new(98, GateGroup.Split, [30, 33]),
        new(99, GateGroup.Street, [0, 1, 2]),
        new(100, GateGroup.Street, [0, 2, 3]),
        new(102, GateGroup.Street, [1, 2, 3]),
        new(103, GateGroup.Street, [4, 5, 6]),
        new(104, GateGroup.Street, [7, 8, 9]),
        new(105, GateGroup.Street, [10, 11, 12]),
        new(106, GateGroup.Street, [13, 14, 15]),
        new(107, GateGroup.Street, [16, 17, 18]),
        new(108, GateGroup.Street, [19, 20, 21]),
        new(109, GateGroup.Street, [22, 23, 24]),
        new(110, GateGroup.Street, [25, 26, 27]),
        new(111, GateGroup.Street, [28, 29, 30]),
        new(112, GateGroup.Street, [31, 32, 33]),
        new(113, GateGroup.Street, [34, 35, 36]),
        new(115, GateGroup.Corner, [1, 2, 4, 5]),
        new(116, GateGroup.Corner, [7, 8, 10, 11]),
        new(117, GateGroup.Corner, [13, 14, 16, 17]),
        new(118, GateGroup.Corner, [19, 20, 22, 23]),
        new(119, GateGroup.Corner, [25, 26, 28, 29]),
        new(120, GateGroup.Corner, [31, 32, 34, 35]),
        new(121, GateGroup.Corner, [4, 5, 7, 8]),
        new(122, GateGroup.Corner, [10, 11, 13, 14]),
        new(123, GateGroup.Corner, [16, 17, 19, 20]),
        new(124, GateGroup.Corner, [22, 23, 25, 26]),
        new(125, GateGroup.Corner, [28, 29, 31, 32]),
        new(126, GateGroup.Corner, [2, 3, 5, 6]),
        new(127, GateGroup.Corner, [5, 6, 8, 9]),
        new(128, GateGroup.Corner, [8, 9, 11, 12]),
        new(129, GateGroup.Corner, [11, 12, 14, 15]),
        new(130, GateGroup.Corner, [14, 15, 17, 18]),
        new(131, GateGroup.Corner, [17, 18, 20, 21]),
        new(132, GateGroup.Corner, [20, 21, 23, 24]),
        new(133, GateGroup.Corner, [23, 24, 26, 27]),
        new(134, GateGroup.Corner, [26, 27, 29, 30]),
        new(135, GateGroup.Corner, [29, 30, 32, 33]),
        new(136, GateGroup.Corner, [32, 33, 35, 36]),
        new(137, GateGroup.Corner, [0, 1, 2, 3]),
        new(138, GateGroup.Line, [1, 2, 3, 4, 5, 6]),
        new(139, GateGroup.Line, [7, 8, 9, 10, 11, 12]),
        new(140, GateGroup.Line, [13, 14, 15, 16, 17, 18]),
        new(141, GateGroup.Line, [19, 20, 21, 22, 23, 24]),
        new(142, GateGroup.Line, [25, 26, 27, 28, 29, 30]),
        new(143, GateGroup.Line, [31, 32, 33, 34, 35, 36]),
        new(144, GateGroup.Line, [4, 5, 6, 7, 8, 9]),
        new(145, GateGroup.Line, [10, 11, 12, 13, 14, 15]),
        new(146, GateGroup.Line, [16, 17, 18, 19, 20, 21]),
        new(147, GateGroup.Line, [22, 23, 24, 25, 26, 27]),
        new(148, GateGroup.Line, [28, 29, 30, 31, 32, 33]),
        new(149, GateGroup.Column, [1, 4, 7, 10, 13, 16, 19, 22, 25, 28, 31, 34]),
        new(150, GateGroup.Column, [2, 5, 8, 11, 14, 17, 20, 23, 26, 29, 32, 35]),
        new(151, GateGroup.Column, [3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36]),
        new(152, GateGroup.Dozen, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]),
        new(153, GateGroup.Dozen, [13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24]),
        new(154, GateGroup.Dozen, [25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36]),
        new(155, GateGroup.RedBlack, [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36]),
        new(156, GateGroup.RedBlack, [2, 4, 6, 8, 10, 11, 13, 15, 17, 20, 22, 24, 26, 28, 29, 31, 33, 35]),
        new(157, GateGroup.OddEven, [1, 3, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 33, 35]),
        new(158, GateGroup.OddEven, [2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32, 34, 36]),
        new(159, GateGroup.LowHigh, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18]),
        new(160, GateGroup.LowHigh, [19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36]),
    ];

    private static readonly Dictionary<int, GateInfo> ById = Table.ToDictionary(gate => gate.Id);

    private static readonly IReadOnlyList<int>[] WinningByNumber =
        [.. Enumerable.Range(0, Wheel.Pockets).Select(number => (IReadOnlyList<int>)[.. Table.Where(gate => gate.Numbers.Contains(number)).Select(gate => gate.Id)])];

    /// <summary>Every gate, by ascending id.</summary>
    public static IReadOnlyList<GateInfo> All => Table;

    public static bool IsValid(int gateId) => ById.ContainsKey(gateId);

    public static GateInfo Of(int gateId) =>
        ById.TryGetValue(gateId, out var gate)
            ? gate
            : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "Not one of the 157 gates.");

    /// <summary>The straight bet on a number: its own gate, the one the jackpot falls on.</summary>
    public static int StraightOf(int number) =>
        Wheel.IsNumber(number) ? number + 1 : throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");

    /// <summary>Every gate the ball on <paramref name="number"/> wins, ascending: the client's <c>gwr</c>.</summary>
    public static IReadOnlyList<int> Winning(int number) =>
        Wheel.IsNumber(number) ? WinningByNumber[number] : throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
}
