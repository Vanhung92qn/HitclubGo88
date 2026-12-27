namespace Games.BauCua.Bonus;

/// <summary>
/// The draw of a round's bonus cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2, §7): made in the transaction that closes the bets,
/// so no cell exists while bets are taken. Each cell takes an animal not yet taken, every one left equally likely, then a line of the
/// table by weight. Every number comes from <see cref="IRandomSource"/> — the cryptographic source in production (CLAUDE.md rule 15),
/// a script in tests. Pure.
/// </summary>
public static class BonusDraw
{
    /// <summary>The round's cells, in the order drawn: <see cref="BonusTable.CellsPerRound"/> of them, on different animals.</summary>
    public static IReadOnlyList<BonusCell> Draw(BonusTable table, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(random);
        var left = new List<Animal>(Gates.All);
        var cells = new List<BonusCell>(table.CellsPerRound);
        for (var drawn = 0; drawn < table.CellsPerRound; drawn++)
        {
            var at = random.NextBelow(left.Count);
            var animal = left[at];
            left.RemoveAt(at);
            var row = LineAt(table, random.NextBelow(table.TotalWeight));
            cells.Add(new BonusCell(animal, row.Dice, row.Payout));
        }

        return cells;
    }

    /// <summary>
    /// A payout for a cell that names <paramref name="dice"/> dice, drawn by weight from the table's lines of that many: what an
    /// admin's cell takes when it names no payout of its own (chỉnh cầu, V956). The table must hold such a line.
    /// </summary>
    public static int PayoutFor(BonusTable table, int dice, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(random);
        var lines = table.Rows.Where(row => row.Dice == dice).ToList();
        if (lines.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dice), dice, "The table has no line naming that many dice.");
        }

        var roll = random.NextBelow(lines.Sum(line => line.Weight));
        foreach (var line in lines)
        {
            if (roll < line.Weight)
            {
                return line.Payout;
            }

            roll -= line.Weight;
        }

        throw new InvalidOperationException("A roll below the lines' whole weight falls on one of them.");
    }

    /// <summary>The line a roll in [0, total weight) falls on, walking the lines in order.</summary>
    private static BonusRow LineAt(BonusTable table, int roll)
    {
        if (roll < 0 || roll >= table.TotalWeight)
        {
            throw new ArgumentOutOfRangeException(nameof(roll), roll, "A source returned a number outside the range asked.");
        }

        foreach (var row in table.Rows)
        {
            if (roll < row.Weight)
            {
                return row;
            }

            roll -= row.Weight;
        }

        throw new InvalidOperationException("A roll below the table's whole weight falls on one of its lines.");
    }
}
