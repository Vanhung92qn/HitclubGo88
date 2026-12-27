namespace Games.Slots.MeoTaiLoc;

/// <summary>
/// A spin laid out as every screen of the client draws it — the scene's 1302 and 1307, the bet history's detail and the jackpot
/// history's detail all step through the same two lists (ColumnCandy.ts:95-166; LSCView_SlotCandy.ts:47-75). Shaped in one place so no
/// two of them disagree.
/// </summary>
/// <param name="Grids">
/// <c>rssbs</c>: the first grid whole, then one refill a tier — the cells that fell into each column packed from its index 0, the rest
/// <see cref="MeoTaiLocGrid.Empty"/>. Always one more than <paramref name="Tiers"/>.
/// </param>
/// <param name="Tiers">
/// <c>rwls</c>: what each tier paid. None of them totals zero, and the Scatters and the pool ride the last of them.
/// </param>
public sealed record MeoTaiLocShown(IReadOnlyList<IReadOnlyList<short>> Grids, IReadOnlyList<IReadOnlyList<MeoTaiLocWin>> Tiers);

/// <summary>How a spin of the family is laid out for the client to step through.</summary>
public static class MeoTaiLocScreen
{
    /// <summary>
    /// The spin's row as the client reads it. The grids are the row itself cut into thirties, the multiplier at its end left off — the
    /// refills are already laid the way each column reads them. The Scatters' pay and the pool are not tiers of the tumble, for neither
    /// symbol is ever cleared (ItemCandy.ts:20-23): they ride the LAST tier, which lights their cells and keeps the money bubbles in
    /// step with the tiers (RollerCandy.ts:53-66). A spin that collected them and paid nothing else carries one tier of its own and a
    /// refill of nothing, so the client is never shown a win as a loss.
    /// </summary>
    /// <param name="symbols">The spin's row, as the store keeps it.</param>
    /// <param name="read">What <paramref name="symbols"/> read as, at the stake they were paid at.</param>
    /// <param name="jackpotWon">What the pool paid this spin; 0 for one that did not pop.</param>
    public static MeoTaiLocShown Of(IReadOnlyList<short> symbols, MeoTaiLocRead read, long jackpotWon)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfNegative(jackpotWon);
        var cells = MeoTaiLocGrid.Cells;
        var grids = new List<IReadOnlyList<short>>(read.Grids.Count + 1);
        for (var at = 0; at + cells <= symbols.Count - 1; at += cells)
        {
            var grid = new short[cells];
            for (var on = 0; on < cells; on++)
            {
                grid[on] = symbols[at + on];
            }

            grids.Add(grid);
        }

        var tiers = new List<IReadOnlyList<MeoTaiLocWin>>(read.Tiers.Count + 1);
        tiers.AddRange(read.Tiers);

        var collected = new List<MeoTaiLocWin>(2);
        if (read.ScatterPay > 0)
        {
            collected.Add(new MeoTaiLocWin(MeoTaiLocGrid.Scatter, read.ScatterCount, read.ScatterPay));
        }

        if (jackpotWon > 0)
        {
            collected.Add(new MeoTaiLocWin(MeoTaiLocGrid.Jackpot, read.JackpotCount, jackpotWon));
        }

        if (collected.Count > 0)
        {
            if (tiers.Count > 0)
            {
                tiers[^1] = [.. tiers[^1], .. collected];
            }
            else
            {
                tiers.Add(collected);
                var nothing = new short[cells];
                Array.Fill(nothing, MeoTaiLocGrid.Empty);
                grids.Add(nothing);
            }
        }

        return new MeoTaiLocShown(grids, tiers);
    }
}
