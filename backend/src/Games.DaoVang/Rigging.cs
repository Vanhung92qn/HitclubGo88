namespace Games.DaoVang;

/// <summary>Where a session's result came from — what the admin page's round detail shows (the lead, 2026-12-27, condition 5).</summary>
public enum ResultSource : short
{
    /// <summary>Nobody set it: the board was drawn and never touched again.</summary>
    Natural = 1,

    /// <summary>An admin's order (game.daovang_force) was waiting for this player and fitted this session.</summary>
    Order = 2,

    /// <summary>The auto-lose dial struck (game.result_control.auto_lose_percent): the first rock is a bomb.</summary>
    AutoLose = 3,
}

/// <summary>
/// The admin's lever over one session (docs/cong/go88/HOP-DONG-DAO-VANG.md §11; the lead, 2026-12-27), pure: whether the
/// auto-lose dial strikes, and the board a rigged session must show at the rock about to be broken.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 A session NOBODY set keeps the platform's promise: its board is drawn once, with a cryptographic generator, and never
/// changes. A rigged session carries <c>rig_gold</c> = how many rocks of gold it gives before the bomb, and its UNBROKEN rocks
/// are dealt again at each break so the order comes true whichever rock the player picks — manual play included, where the
/// server cannot know the next rock at the time the board is drawn. Every rock ALREADY broken keeps what it was (the database
/// asserts it, V882), the board keeps its bomb count, and no rock that is not broken ever reaches the wire (CLAUDE.md rule 17),
/// so what the player sees is exactly what a drawn board would look like.
/// </para>
/// <para>
/// "Let them clear the whole board" is <c>rig_gold</c> = <see cref="Board.GoldOf"/>: the bomb is never reached, because the
/// session ends the moment the last rock of gold is broken.
/// </para>
/// </remarks>
public static class Rigging
{
    /// <summary>
    /// Whether the auto-lose dial at <paramref name="percent"/> (game.result_control.auto_lose_percent, 0–100) strikes, for a
    /// roll in [0, 100): never at 0 or below, always at 100, else for <paramref name="percent"/> rolls in a hundred — the
    /// platform's meaning, as Bát Môn's and Keno's.
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// The board the session must show for <paramref name="cell"/>, the rock about to be broken, to come out as
    /// <paramref name="rigGold"/> orders: gold while fewer than that many rocks of gold are broken, a bomb at exactly that many.
    /// The rock swapped with is drawn from <paramref name="source"/> — the cryptographic one on the money path (rule 15).
    /// Returns <paramref name="layout"/> itself when the drawn board already says the right thing.
    /// </summary>
    /// <param name="broken">The rocks already broken, a bit set. An open session has broken no bomb, so they are all gold.</param>
    /// <exception cref="ArgumentOutOfRangeException">Not a board, not a rock of it, a rock already broken, or a rig the board cannot hold.</exception>
    /// <exception cref="InvalidOperationException">More gold is broken than the rig gives: the session should have ended at the bomb.</exception>
    public static int Rig(int layout, int mines, int broken, int cell, int rigGold, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Board.IsLayout(layout, mines))
        {
            throw new ArgumentOutOfRangeException(nameof(layout), layout, $"A board of {mines} bombs is not this layout.");
        }

        if (!Board.IsCell(cell) || Board.Holds(broken, cell))
        {
            throw new ArgumentOutOfRangeException(nameof(cell), cell, "Not a rock of the board this session may still break.");
        }

        if (rigGold < 0 || rigGold > Board.GoldOf(mines))
        {
            throw new ArgumentOutOfRangeException(nameof(rigGold), rigGold, $"A board of {mines} bombs holds {Board.GoldOf(mines)} rocks of gold.");
        }

        var gold = Board.Count(broken);
        if (gold > rigGold)
        {
            throw new InvalidOperationException($"A session rigged to {rigGold} rocks of gold has {gold} broken: its bomb was never laid.");
        }

        var isBomb = Board.Holds(layout, cell);
        if (gold < rigGold)
        {
            // Still owed gold. A bomb here moves to a rock of gold nobody has broken — there is always one, because fewer rocks
            // of gold are broken than the board holds.
            return isBomb ? Swap(layout, cell, Pick(Board.FullMask & ~layout & ~broken & ~(1 << cell), source)) : layout;
        }

        // The gold is paid: this rock is the bomb. A bomb nobody has broken moves here — a board holds at least one.
        return isBomb ? layout : Swap(layout, Pick(layout & ~broken & ~(1 << cell), source), cell);
    }

    /// <summary>
    /// <see cref="Rig"/> folded over the rocks of one turn, in the order they are broken — the ordinary mode's single rock, or
    /// the whole list of an automatic turn. It stops at the rock the rig makes a bomb: the rest are never broken, so the board
    /// says nothing about them.
    /// </summary>
    public static int RigTo(int layout, int mines, int broken, IReadOnlyList<int> cells, int rigGold, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(cells);
        foreach (var cell in cells)
        {
            layout = Rig(layout, mines, broken, cell, rigGold, source);
            if (Board.Holds(layout, cell))
            {
                return layout;
            }

            broken |= 1 << cell;
        }

        return layout;
    }

    /// <summary>The bomb at <paramref name="from"/> moved to <paramref name="to"/>: the board keeps its bomb count.</summary>
    private static int Swap(int layout, int from, int to) => (layout & ~(1 << from)) | (1 << to);

    /// <summary>One of <paramref name="candidates"/> (a bit set, never empty), each equally likely.</summary>
    private static int Pick(int candidates, IRandomSource source)
    {
        var cells = Board.CellsOf(candidates);
        return cells.Count > 0
            ? cells[source.NextBelow(cells.Count)]
            : throw new InvalidOperationException("A rigged board has no rock left to swap: the session should have ended.");
    }
}
