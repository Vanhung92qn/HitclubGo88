namespace Games.Xeng;

/// <summary>
/// A round's result: the Tai/Xiu score and where the light stopped — one cell, or the LUCKY cell then 2 or 3 picks. Built only
/// through <see cref="Of"/>, which holds the rules (help_info_Xeng_2.png: the picks are never JACKPOT or LUCKY and never repeat
/// a picture — approved Q3, 2026-11-05, docs/THIET-KE-XENG.md §10): every reading of a stored round rebuilds it, so
/// a round written against the rules cannot be read, let alone paid (CLAUDE.md rule 16). On the wire it is the table's <c>r</c>
/// (<c>"score|side:cell,cell,…"</c>, GameWriter3985.ts:373-388).
/// </summary>
public sealed record RoundResult
{
    private RoundResult(int score, IReadOnlyList<int> cells)
    {
        Score = score;
        Cells = cells;
    }

    /// <summary>1..13.</summary>
    public int Score { get; }

    /// <summary>Where the light stopped, in order: the stop, then LUCKY's picks.</summary>
    public IReadOnlyList<int> Cells { get; }

    public ScoreSide Side => Paytable.SideOf(Score);

    /// <summary>The cell the light stops on first.</summary>
    public int Stop => Cells[0];

    public bool IsLucky => Cells.Count > 1;

    public bool IsJackpot => Stop == Ring.JackpotCell;

    /// <summary>LUCKY's picks; none when the light stopped on any other cell.</summary>
    public IReadOnlyList<int> Picks => IsLucky ? [.. Cells.Skip(1)] : [];

    /// <summary>The cells that pay their gate: LUCKY's picks, or the stop itself (none when it is JACKPOT).</summary>
    public IReadOnlyList<int> LitCells => IsLucky ? Picks : IsJackpot ? [] : [Stop];

    /// <summary>Where the light rests when the round is over: the next round's spin starts there (the table's <c>p</c>).</summary>
    public int Rest => Cells[^1];

    /// <summary>The kinds of <see cref="Cells"/>, in order (the history popup's <c>commonSIds</c>).</summary>
    public IReadOnlyList<SymbolKind> Kinds => [.. Cells.Select(Ring.KindAt)];

    /// <summary>The fewest and most picks LUCKY makes.</summary>
    public const int LeastPicks = 2;

    public const int MostPicks = 3;

    /// <summary>A result, or an exception naming the rule it breaks.</summary>
    public static RoundResult Of(int score, IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (score is < 1 or > Paytable.HighestScore)
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, "A score is 1 to 13.");
        }

        if (cells.Count == 0 || cells.Any(cell => !Ring.IsCell(cell)))
        {
            throw new ArgumentException("A result names 1 to 4 cells of 1 to 24.", nameof(cells));
        }

        if (cells.Count == 1)
        {
            if (cells[0] == Ring.LuckyCell)
            {
                throw new ArgumentException("A stop on LUCKY makes 2 or 3 picks.", nameof(cells));
            }

            return new RoundResult(score, [.. cells]);
        }

        if (cells[0] != Ring.LuckyCell)
        {
            throw new ArgumentException("Only a stop on LUCKY lights more than one cell.", nameof(cells));
        }

        var picks = cells.Skip(1).ToList();
        if (picks.Count is < LeastPicks or > MostPicks)
        {
            throw new ArgumentException("LUCKY makes 2 or 3 picks.", nameof(cells));
        }

        if (picks.Any(cell => !Ring.IsOrdinary(Ring.KindAt(cell))))
        {
            throw new ArgumentException("A LUCKY pick is never JACKPOT or LUCKY.", nameof(cells));
        }

        if (picks.Select(Ring.KindAt).Distinct().Count() != picks.Count)
        {
            throw new ArgumentException("LUCKY's picks never repeat a picture.", nameof(cells));
        }

        return new RoundResult(score, [.. cells]);
    }

    public bool Equals(RoundResult? other) =>
        other is not null && Score == other.Score && Cells.SequenceEqual(other.Cells);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Score);
        foreach (var cell in Cells)
        {
            hash.Add(cell);
        }

        return hash.ToHashCode();
    }
}
