namespace Games.Slots.KimCuong;

/// <summary>
/// The twenty lines of every Kim Cương version, as <see cref="LineGrid.Cell"/> reads a grid: each line's row on each reel, by
/// line id. The Sunwin client lists them so (KimCuong_SlotMachineCmp.ts:162). The Hitclub and Go88 clients list the same
/// lines in the same order with the rows counted from the top (LineBgControllerKimCuong.ts:8): they lay a reel's first
/// symbol at the bottom and number that row 2 (ColumnController.ts:93-100), so their row r is row 2 − r here.
/// </summary>
internal static class KimCuongLines
{
    public static readonly int[][] Rows =
    [
        [2, 2, 2], [1, 1, 1], [0, 0, 0], [2, 0, 2], [0, 2, 0], [2, 1, 2], [2, 1, 0], [0, 1, 2], [1, 0, 1], [1, 2, 1],
        [0, 1, 0], [2, 2, 1], [1, 1, 0], [1, 1, 2], [0, 0, 1], [1, 2, 2], [0, 1, 1], [2, 1, 1], [1, 0, 0], [2, 0, 1],
    ];
}
