namespace Games.Chan;

/// <summary>
/// The "bắt báo" faults (docs/HOP-DONG-CHAN.md §10, §12.6; help pictures IMG-LC1…6; formal definitions owner-approved in
/// docs/THIET-KE-CHAN.md §4.7, Q4, 2026-11-07). Values are the client's codes (<c>CODE_0101…0132</c>, Config7992.ts:372-391).
/// </summary>
public enum Fault
{
    /// <summary>0101: ate a card, then discarded a card of its face.</summary>
    AteThenDiscardedIt = 101,

    /// <summary>0102: ate a rank pair, then discarded another card of its rank.</summary>
    AteRankPairThenDiscardedRank = 102,

    /// <summary>0104: discarded both cards of a same pair held in hand.</summary>
    DiscardedWholeSamePair = 104,

    /// <summary>0105: let a card go that made a same pair, then discarded its face.</summary>
    SkippedSamePairThenDiscarded = 105,

    /// <summary>0106: waiting to win, ate a rank pair and broke another pair to wait on another card.</summary>
    RankPairChangedWait = 106,

    /// <summary>0107: ate a rank pair with a card of a rank pair or three heads held in hand.</summary>
    PickedRankPair = 107,

    /// <summary>0108: ate a rank pair, then ate or claimed another card of its rank.</summary>
    AteRankPairThenRank = 108,

    /// <summary>0109: holding a same pair and a loose card of its rank, ate the pair's face with the loose card as a rank pair.</summary>
    Hanging = 109,

    /// <summary>0110: let a card go that made a rank pair, then ate a rank pair of its rank.</summary>
    SkippedRankPairThenAteRankPair = 110,

    /// <summary>0111: let a card go that made a same pair, then ate a rank pair with a card of its face.</summary>
    SkippedSamePairThenAteRankPair = 111,

    /// <summary>0112: let a card go that made a same pair, then ate a same pair of its face.</summary>
    SkippedSamePairThenAteIt = 112,

    /// <summary>0113: holding three of a face, ate the fourth as a pair instead of claiming it.</summary>
    AteInsteadOfClaim = 113,

    /// <summary>0114: broke a same pair in hand to eat a rank pair.</summary>
    BrokeSamePairForRankPair = 114,

    /// <summary>0115: discarded a whole rank pair and ate a rank pair (either order).</summary>
    RankPairsBothWays = 115,

    /// <summary>0116: discarded a card, then ate a rank pair of its rank.</summary>
    DiscardedThenAteRankPair = 116,

    /// <summary>0117: discarded a card, then ate a card of its face.</summary>
    DiscardedThenAteIt = 117,

    /// <summary>0131: let a win go, then won (12 points under 4-7, 4-11, and Tự do with đền làng).</summary>
    SkippedWinThenWon = 131,
}

/// <summary>What a fault costs (help pictures IMG-LC1…6).</summary>
public enum FaultWeight
{
    /// <summary>Treo tranh: still calls, but a right call wins nothing; a wrong one pays the seats not flagged.</summary>
    Hanging = 1,

    /// <summary>12 points to each other seat if the seat wins (tables with đền làng), and no Thông next round.</summary>
    PenaltyIfWin = 2,

    /// <summary>Bị báo: the seat plays no more; with đền làng it pays the winner for the whole table.</summary>
    Flags = 3,
}

/// <summary>What a seat was doing when it committed a fault (<c>ACTION_TYPE</c>, Config7992.ts:424-433).</summary>
public enum FaultAction
{
    Draw = 0,
    ReturnCard = 1,
    Discard = 2,
    Eat = 3,
    Claim = 4,
    Pass = 5,
}

public static class Faults
{
    public static FaultWeight WeightOf(Fault fault) => fault switch
    {
        Fault.Hanging or Fault.AteInsteadOfClaim => FaultWeight.Hanging,
        Fault.PickedRankPair or Fault.BrokeSamePairForRankPair or Fault.RankPairChangedWait or Fault.SkippedWinThenWon => FaultWeight.PenaltyIfWin,
        _ => FaultWeight.Flags,
    };

    /// <summary>The faults of eating <paramref name="taken"/> with <paramref name="hand"/> (still in the seat's hand).</summary>
    public static IReadOnlyList<Fault> OnEat(SeatState seat, Face hand, Face taken)
    {
        ArgumentNullException.ThrowIfNull(seat);
        var faults = new List<Fault>();
        var same = hand == taken;
        var heldTaken = seat.Count(taken);
        var heldHand = seat.Count(hand);
        var rank = taken.Rank;

        if (same && heldTaken >= 3)
        {
            faults.Add(Fault.AteInsteadOfClaim);
        }

        if (!same)
        {
            if (heldTaken >= 2 && heldHand == 1)
            {
                faults.Add(Fault.Hanging);
            }
            else if (heldHand >= 2)
            {
                faults.Add(Fault.BrokeSamePairForRankPair);
            }
            else if (seat.Hand.Any(card => card.Face != hand && card.Face.MakesRankPairWith(hand)))
            {
                faults.Add(Fault.PickedRankPair);
            }
        }

        if (same && seat.Skips.Any(skip => skip.CouldSamePair && skip.Face == taken))
        {
            faults.Add(Fault.SkippedSamePairThenAteIt);
        }

        if (!same && seat.Skips.Any(skip => skip.CouldSamePair && skip.Face == hand))
        {
            faults.Add(Fault.SkippedSamePairThenAteRankPair);
        }

        if (!same && seat.Skips.Any(skip => skip.CouldRankPair && !skip.Face.IsChiChi && skip.Face.Rank == rank))
        {
            faults.Add(Fault.SkippedRankPairThenAteRankPair);
        }

        if (seat.Discards.Any(discarded => discarded.Face == taken))
        {
            faults.Add(Fault.DiscardedThenAteIt);
        }
        else if (!same && seat.Discards.Any(discarded => !discarded.Face.IsChiChi && discarded.Face.Rank == rank))
        {
            faults.Add(Fault.DiscardedThenAteRankPair);
        }

        if (!taken.IsChiChi && seat.Eats.Any(pair => !pair.IsSamePair && pair.Taken.Rank == rank))
        {
            faults.Add(Fault.AteRankPairThenRank);
        }

        if (!same && DiscardedWholeRankPair(seat))
        {
            faults.Add(Fault.RankPairsBothWays);
        }

        return faults;
    }

    /// <summary>The faults of discarding (or returning) a card of <paramref name="face"/>, still in the seat's hand.</summary>
    public static IReadOnlyList<Fault> OnDiscard(SeatState seat, Face face)
    {
        ArgumentNullException.ThrowIfNull(seat);
        var faults = new List<Fault>();
        if (seat.Skips.Any(skip => skip.CouldSamePair && skip.Face == face))
        {
            faults.Add(Fault.SkippedSamePairThenDiscarded);
        }

        if (seat.Eats.Any(pair => pair.Taken == face))
        {
            faults.Add(Fault.AteThenDiscardedIt);
        }
        else if (!face.IsChiChi && seat.Eats.Any(pair => !pair.IsSamePair && pair.Taken.Rank == face.Rank))
        {
            faults.Add(Fault.AteRankPairThenDiscardedRank);
        }

        if (seat.Discards.Any(discarded => discarded.Face == face && discarded.FromSamePair))
        {
            faults.Add(Fault.DiscardedWholeSamePair);
        }

        if (!face.IsChiChi
            && seat.Eats.Any(pair => !pair.IsSamePair)
            && seat.Discards.Any(discarded => discarded.Face != face && discarded.Face.MakesRankPairWith(face)))
        {
            faults.Add(Fault.RankPairsBothWays);
        }

        if (!seat.WaitsWhenAteRankPair.IsDefaultOrEmpty && InAPair(seat, face))
        {
            var rest = seat.Hand.Remove(seat.Hand.First(card => card.Face == face)).Select(card => card.Face);
            var waitsAfter = HandShape.WaitingFor(seat.LaidPairs, rest);
            if (waitsAfter.Count > 0 && !waitsAfter.SequenceEqual(seat.WaitsWhenAteRankPair))
            {
                faults.Add(Fault.RankPairChangedWait);
            }
        }

        return faults;
    }

    /// <summary>The faults of claiming a card of <paramref name="face"/>.</summary>
    public static IReadOnlyList<Fault> OnClaim(SeatState seat, Face face)
    {
        ArgumentNullException.ThrowIfNull(seat);
        return !face.IsChiChi && seat.Eats.Any(pair => !pair.IsSamePair && pair.Taken.Rank == face.Rank)
            ? [Fault.AteRankPairThenRank]
            : [];
    }

    private static bool DiscardedWholeRankPair(SeatState seat) =>
        seat.Discards.Any(first => seat.Discards.Any(second => second.Face != first.Face && second.Face.MakesRankPairWith(first.Face)));

    /// <summary>Whether a card of <paramref name="face"/> pairs with another card still in the hand.</summary>
    private static bool InAPair(SeatState seat, Face face) =>
        seat.Count(face) >= 2 || seat.Hand.Any(card => card.Face.MakesRankPairWith(face));
}
