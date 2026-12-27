using Games.Slots.SonTinhThuyTinh;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Games.Slots.Tests;

/// <summary>Grids of Sơn Tinh Thuỷ Tinh written the way the recordings write them, and the way the rules hold them.</summary>
internal static class SonTinhThuyTinhCells
{
    /// <summary>
    /// 🔴 A grid as the WIRE carries it: fifteen names by ROW, row 0 first — the client's <c>matrix</c>, whose flat index is
    /// <c>row × 5 + reel</c> (scripts/T249/utils.js:533-541 convertSlotMatrixBatch1ToBase). The rules hold a grid by REEL, so
    /// this turns it round; nothing else in the lane may.
    /// </summary>
    public static short[] Wire(params string[] byRow)
    {
        ArgumentNullException.ThrowIfNull(byRow);
        Assert.Equal(Cells, byRow.Length);
        var cells = new short[Cells];
        for (var row = 0; row < Rows; row++)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                cells[(reel * Rows) + row] = SonTinhThuyTinhSymbols.Of(byRow[(row * Reels) + reel]);
            }
        }

        return cells;
    }

    /// <summary>A grid as the RULES hold it: fifteen names by reel, row 0 at the top of each.</summary>
    public static short[] ByReel(params string[] byReel)
    {
        ArgumentNullException.ThrowIfNull(byReel);
        Assert.Equal(Cells, byReel.Length);
        return [.. byReel.Select(SonTinhThuyTinhSymbols.Of)];
    }

    /// <summary>The fifteen chests in the order the mini game drew them, as a test lays them.</summary>
    public static int[] Chests(params int[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        Assert.Equal(SonTinhThuyTinhMiniGame.Boxes, values.Length);
        return values;
    }

    /// <summary>The fifteen chests as the game draws them before a shuffle: 100 in the first eight, then 200, then 400.</summary>
    public static int[] UnshuffledChests() => [.. SonTinhThuyTinhMiniGame.Values];
}
