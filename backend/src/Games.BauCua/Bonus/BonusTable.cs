namespace Games.BauCua.Bonus;

/// <summary>One line of a <see cref="BonusTable"/>: a cell naming <paramref name="Dice"/> dice and paying <paramref name="Payout"/> times the
/// stake in profit, drawn with <paramref name="Weight"/> out of the table's whole weight.</summary>
public readonly record struct BonusRow(int Dice, int Payout, int Weight);

/// <summary>
/// What Bầu Cua Bonus draws its cells from (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2; owner A16): <see cref="CellsPerRound"/> cells a
/// round, each on its own animal — the animals equally likely —, each line drawn by weight, every draw independent of the dice. The
/// owner approves the table (A16): the version opens no round without one.
/// </summary>
public sealed record BonusTable
{
    private readonly BonusRow[] _rows;

    public BonusTable(int cellsPerRound, IReadOnlyList<BonusRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        CellsPerRound = cellsPerRound is >= 1 and <= Gates.Count
            ? cellsPerRound
            : throw new ArgumentOutOfRangeException(nameof(cellsPerRound), cellsPerRound, "A round has 1 to 6 bonus cells.");
        if (rows.Count == 0)
        {
            throw new ArgumentException("A table has at least one line.", nameof(rows));
        }

        long total = 0;
        foreach (var row in rows)
        {
            // Each line must make a cell: the cell's own checks, with the gate any animal.
            _ = new BonusCell(Animal.Deer, row.Dice, row.Payout);
            if (row.Weight < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), row.Weight, "A line's weight is at least 1.");
            }

            total += row.Weight;
        }

        if (rows.Select(row => (row.Dice, row.Payout)).Distinct().Count() != rows.Count)
        {
            throw new ArgumentException("Each line of a table is its own (dice, payout).", nameof(rows));
        }

        TotalWeight = total <= int.MaxValue
            ? (int)total
            : throw new ArgumentOutOfRangeException(nameof(rows), total, "A table's whole weight fits a draw.");
        _rows = [.. rows];
        HighestReturn = Math.Max(Paytable.HighestReturn, rows.Max(row => row.Payout) + 1);
    }

    /// <summary>How many cells each round has, on as many different animals.</summary>
    public int CellsPerRound { get; }

    /// <summary>The lines, in the order a draw walks them.</summary>
    public IReadOnlyList<BonusRow> Rows => _rows;

    /// <summary>The sum of the lines' weights: a line is drawn with its weight out of this.</summary>
    public int TotalWeight { get; }

    /// <summary>The most a coin staked can get back under this table: the classic 4, or a line's 1 + profit when higher.</summary>
    public int HighestReturn { get; }

    public bool Equals(BonusTable? other) =>
        other is not null && CellsPerRound == other.CellsPerRound && _rows.SequenceEqual(other._rows);

    public override int GetHashCode() => HashCode.Combine(CellsPerRound, _rows.Length, TotalWeight);
}
