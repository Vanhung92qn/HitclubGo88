using Games.SamLoc;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// How strong ten dealt cards are, for the admin's deal levers (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): an instant win
/// above any other hand, the rarer kinds first (the rules' own order); any other hand by what takes tricks and ends a
/// round — its twos, four of a kind (it chops a two), triples and pairs, its ranks, runs that shed cards, few low cards
/// left alone. Sâm reads ranks only: suits count for nothing here. A heuristic that only ORDERS hands for the levers.
/// </summary>
internal static class SamLocStrength
{
    /// <summary>Every instant win is above this; no other hand reaches it.</summary>
    public const long InstantWin = 1_000_000;

    // What keeps every other hand above zero: the penalties of ten lone low cards are far below it.
    private const long Floor = 1_000;

    private const int PerRank = 2;
    private const int PerTwo = 40;
    private const int FourOfAKind = 60;
    private const int Triple = 20;
    private const int Pair = 6;
    private const int PerCardInARun = 4;
    private const int LoneLowCard = 8;
    private const int ShortestRun = 3;

    // A card of this rank or below that has no neighbour is hard to shed.
    private const int LowRank = 10;

    public static long Of(CardSet hand)
    {
        if (InstantWins.Find(hand) is { } kind)
        {
            var order = InstantWins.InForce;
            return InstantWin + order.Length - order.IndexOf(kind);
        }

        var score = Floor;
        int run = 0, longestRun = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            var count = hand.CountOfRank(rank);
            score += count * (rank - Card.LowestRank + 1) * PerRank;
            if (rank == Card.TwoRank)
            {
                score += count * PerTwo;
                continue;
            }

            score += count switch
            {
                4 => FourOfAKind,
                3 => Triple,
                2 => Pair,
                _ => 0,
            };

            run = count > 0 ? run + 1 : 0;
            longestRun = Math.Max(longestRun, run);

            var below = rank > Card.LowestRank && hand.CountOfRank(rank - 1) > 0;
            var above = rank < Card.AceRank && hand.CountOfRank(rank + 1) > 0;
            if (count == 1 && rank <= LowRank && !below && !above)
            {
                score -= LoneLowCard;
            }
        }

        if (longestRun >= ShortestRun)
        {
            score += PerCardInARun * longestRun;
        }

        return score;
    }
}
