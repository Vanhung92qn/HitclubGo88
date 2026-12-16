namespace Games.BauCua;

/// <summary>
/// A bonus cell of a round (Bầu Cua Bonus, docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §1, §8.1; owner A16): a bet on
/// <see cref="Gate"/> returns stake × (1 + <see cref="Payout"/>), the stake included, when EXACTLY <see cref="Dice"/> of the
/// three dice show its animal — "x<c>pm</c>" is the profit, and it replaces the family's multiple for that count. Any other count
/// pays the family's paytable. A family concept: a round's row keeps its cells, decided at its close; a version without bonus
/// cells carries none, and pays exactly as before.
/// </summary>
public readonly record struct BonusCell
{
    /// <summary>The most dice a cell can name: three dice.</summary>
    public const int MostDice = 3;

    /// <summary>The lowest profit a cell may carry (<c>pm</c> ≥ 2, contract §1): a profit of 1 is no more than one die pays.</summary>
    public const int LeastPayout = 2;

    /// <summary>The highest profit a cell may carry: its return (1 + payout) and every multiple of an amount stays exact.</summary>
    public const int MostPayout = 1_000_000;

    public BonusCell(Animal gate, int dice, int payout)
    {
        Gate = Enum.IsDefined(gate) ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A cell is on one of the six animals.");
        Dice = dice is >= 1 and <= MostDice
            ? dice
            : throw new ArgumentOutOfRangeException(nameof(dice), dice, "A cell names 1 to 3 dice.");
        // 2 at least (contract §1, pm): a profit of 1 returns 2, what one die pays without a cell — a cell that pays nothing more.
        Payout = payout is >= LeastPayout and <= MostPayout
            ? payout
            : throw new ArgumentOutOfRangeException(nameof(payout), payout, $"A cell's profit is {LeastPayout} to {MostPayout} times the stake.");
    }

    /// <summary>The gate (animal) the cell is on (<c>eid</c> on the wire, through the version's map).</summary>
    public Animal Gate { get; }

    /// <summary>How many dice must show the animal for the cell to pay (<c>mc</c>): 1 to 3.</summary>
    public int Dice { get; }

    /// <summary>The profit per coin staked when the cell pays (<c>pm</c>).</summary>
    public int Payout { get; }

    /// <summary>What a coin staked on the gate gets back when the cell pays, the stake included.</summary>
    public int ReturnMultiple => Payout + 1;

    /// <summary>
    /// <paramref name="cells"/> as a round may hold them: none, or up to one a gate — two cells on one animal would leave the
    /// payout of a count undecided. Throws otherwise.
    /// </summary>
    public static IReadOnlyList<BonusCell> Valid(IReadOnlyList<BonusCell> cells, string name)
    {
        ArgumentNullException.ThrowIfNull(cells, name);
        if (cells.Count > Gates.Count || cells.Select(cell => cell.Gate).Distinct().Count() != cells.Count)
        {
            throw new ArgumentException("A round holds at most one bonus cell a gate.", name);
        }

        foreach (var cell in cells)
        {
            // default(BonusCell) skips the constructor: 0 dice and 0 profit would pay a bet back its stake on no animal.
            if (cell.Dice == 0)
            {
                throw new ArgumentException("A bonus cell was never built (default).", name);
            }
        }

        return cells;
    }
}
