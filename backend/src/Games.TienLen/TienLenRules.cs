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

/// <summary>When a round that is played ends, and so how its money is worked out.</summary>
public enum RoundEnding
{
    /// <summary>
    /// "Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài trên tay": the first seat to play its last card wins,
    /// and every other seat pays for what it still holds (<see cref="CardCountPrices"/>).
    /// </summary>
    FirstOut = 1,

    /// <summary>
    /// Played on until every place is taken (owner decision 2026-12-12, "Đánh tiếp đến khi đủ hạng";
    /// docs/cong/SO-LUAT-NHOM-A.md §11): a seat that plays its last card takes the next place and leaves the round; when
    /// the first does, every seat that has not played a card is knocked out ("cóng"); the round ends when one seat at
    /// most still plays. The places are paid (<see cref="PlacePrices"/>).
    /// </summary>
    AllPlaced = 2,
}

/// <summary>
/// The rules a round is played under, where the variants of Tiến Lên differ: which hands win at the deal, what the
/// settlement charges, when the round ends, whether four pair-straights may lead, and who is paid for a chain of chops. A round is started with them (<see cref="Round.Start"/>),
/// carries them to its end, and its outcome is settled by them (<see cref="RoundOutcome.Rules"/>) — so a round cannot be
/// priced by another variant's list. The variants are in their folders (LightBombs/LightBombsRules.cs,
/// HeavyBombs/HeavyBombsRules.cs); this level names none.
/// </summary>
public sealed record TienLenRules
{
    /// <param name="instantWins">The instant wins in force for the round, in priority order (<see cref="Games.TienLen.InstantWins.Winner"/>); empty for none.</param>
    /// <param name="chainedChops">Who is paid for a chop that is chopped in turn.</param>
    /// <param name="prices">What the round charges, and how it is settled: by counting cards or by places.</param>
    public TienLenRules(ImmutableArray<InstantWinKind> instantWins, TienLenPrices prices, ChainedChopPayee chainedChops)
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

    public TienLenPrices Prices { get; }

    public ChainedChopPayee ChainedChops { get; }

    /// <summary>When a round that is played ends: set by the prices, which are worked out for one ending only.</summary>
    public RoundEnding RoundEnding => Prices.RoundEnding;

    /// <summary>
    /// Whether four pair-straights may be led, on a free trick. False where the rule sheet says "4 Đôi Thông không vô vòng
    /// tự do": they are then refused as a lead (<see cref="MoveRefusal.FourPairStraightLead"/>) and still chop.
    /// </summary>
    public bool FourPairStraightMayLead { get; init; } = true;

    /// <summary>
    /// Whether <paramref name="play"/> may lead a free trick: every play may, but four pair-straights where
    /// <see cref="FourPairStraightMayLead"/> is false. The one place the rule is read — the round refuses by it
    /// (<see cref="Round.Check"/>) and a hand offers by it (<see cref="HandAnalysis.Legal"/>).
    /// </summary>
    public bool MayLead(Combination play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.Kind != CombinationKind.FourPairStraight || FourPairStraightMayLead;
    }

    /// <summary>
    /// The money of <paramref name="units"/> at this stake (<see cref="TienLenPrices.AmountOf"/>): what a chop, a line of a
    /// settlement or a hold is worth. The one place where the round's units become money.
    /// </summary>
    public long AmountOf(int units, long stake) => Prices.AmountOf(units, stake);

    /// <summary>What the server holds of each seat at the deal (<see cref="TienLenPrices.MaximumLoss"/>).</summary>
    public long MaximumLoss(long stake, int players) => Prices.MaximumLoss(stake, players);
}
