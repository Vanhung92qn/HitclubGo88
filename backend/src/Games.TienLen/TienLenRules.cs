using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// Who is paid for a chop that is chopped in turn ("chặt chồng"): A plays a two, B chops it with a bomb, C chops B's bomb.
/// Either way each seat owes the price of ITS OWN cards that were chopped, and nothing else — A its two, B its bomb — so
/// what a seat can owe does not depend on the choice; only who receives it does.
/// </summary>
public enum ChainedChopPayee
{
    /// <summary>
    /// Every chop is its own bill, paid to the seat that made it: A pays B, B pays C ("chặt nào tính chặt đó", owner
    /// decision 2026-10-10; docs/soat/p6/tien-chat.md §4.1).
    /// </summary>
    EachChopper = 1,

    /// <summary>
    /// The chain is paid to its last chopper: A pays C for its two and B pays C for its bomb; B is not paid back for the
    /// two ("A không hoàn", owner decision 2026-12-12; docs/cong/SO-LUAT-NHOM-A.md).
    /// </summary>
    LastChopper = 2,
}

/// <summary>
/// The rules a round is played under, where the variants of Tiến Lên differ: which hands win at the deal, what the
/// settlement charges, and who is paid for a chain of chops. A round is started with them (<see cref="Round.Start"/>),
/// carries them to its end, and its outcome is settled by them (<see cref="RoundOutcome.Rules"/>) — so a round cannot be
/// priced by another variant's list. The variants are in their folders (LightBombs/LightBombsRules.cs,
/// HeavyBombs/HeavyBombsRules.cs); this level names none.
/// </summary>
public sealed record TienLenRules
{
    /// <param name="instantWins">The instant wins in force for the round, in priority order (<see cref="Games.TienLen.InstantWins.Winner"/>); empty for none.</param>
    /// <param name="chainedChops">Who is paid for a chop that is chopped in turn.</param>
    public TienLenRules(ImmutableArray<InstantWinKind> instantWins, CardCountPrices prices, ChainedChopPayee chainedChops)
    {
        if (instantWins.IsDefault)
        {
            throw new ArgumentException("A list of instant wins, empty when there is none.", nameof(instantWins));
        }

        ArgumentNullException.ThrowIfNull(prices);
        if (!Enum.IsDefined(chainedChops))
        {
            throw new ArgumentOutOfRangeException(nameof(chainedChops), chainedChops, "Unknown payee of a chain of chops.");
        }

        InstantWins = instantWins;
        Prices = prices;
        ChainedChops = chainedChops;
    }

    public ImmutableArray<InstantWinKind> InstantWins { get; }

    public CardCountPrices Prices { get; }

    public ChainedChopPayee ChainedChops { get; }
}
