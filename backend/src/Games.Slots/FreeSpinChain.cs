namespace Games.Slots;

/// <summary>
/// Where a chain of free spins stands between two of its spins (docs/THIET-KE-SLOT-LON.md HT8, HT9): the reels its Wilds stuck for the rest of the
/// chain, and what every spin of it multiplies its pay by. A chain starts with no reel stuck, at the multiplier the spin that won it awarded.
/// </summary>
/// <param name="StickyReels">The reels stuck Wild, a bit a reel: bit n is the reel at index n, reel 1 being index 0.</param>
/// <param name="Multiplier">What each free spin of the chain pays, times what its lines read: 1, or 2 for the chain of five Free symbols.</param>
public readonly record struct ChainState(int StickyReels, int Multiplier)
{
    /// <summary>No chain: nothing stuck, nothing multiplied. What a chain starts from, and what a player's row holds when no chain runs.</summary>
    public static readonly ChainState None = new(0, 1);

    /// <summary>A chain that starts: no reel stuck yet, at the multiplier its spin awarded.</summary>
    public static ChainState Opened(int multiplier) => new(0, multiplier);
}

/// <summary>
/// A version whose free spins play a chain of their own (docs/THIET-KE-SLOT-LON.md HT6–HT9, HT15; no version this server runs has one): their own symbols and pay table, Wilds
/// that stick to the end of the chain, a multiplier the winning spin decides. A free spin of it is drawn from the chain's state alone and awards
/// nothing more — no free spin, no bonus round, no pop — so a chain always plays exactly the spins it was awarded. A version without a chain plays
/// its free spins as its paid ones.
/// </summary>
public interface IFreeSpinChain
{
    /// <summary>A free spin drawn from the chain's state: each stuck reel Wild whole, any other reel a Wild shows on covered whole.</summary>
    IReadOnlyList<short> DrawFree(IRandomSource random, ChainState state);

    /// <summary>Whether these are symbols a free spin from this state can show: each cell one its reel holds, Wild reels whole, the stuck ones Wild.</summary>
    bool AcceptsFree(IReadOnlyList<short> symbols, ChainState state);

    /// <summary>What a free spin's symbols pay at this stake on these lines, every line's pay times the chain's multiplier. Pure.</summary>
    SpinOutcome EvaluateFree(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines, int multiplier);

    /// <summary>The chain once this free spin is spun: the reels its Wilds covered stuck too, the multiplier as it was.</summary>
    ChainState After(ChainState state, IReadOnlyList<short> symbols);
}
