using System.Collections.Immutable;
using Games.TienLen;

namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// How strong thirteen dealt cards are, for the admin's deal levers (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): an instant
/// win in force above any other hand, the earlier kinds of its list first; any other hand by what takes tricks and ends a
/// round — its twos, the bombs that chop them (four of a kind, three pairs in a row), its ranks, runs that shed cards,
/// few low cards left alone. A heuristic that only ORDERS hands for the levers: it decides nothing of a round.
/// </summary>
internal static class TienLenStrength
{
    /// <summary>Every instant win is above this; no other hand reaches it.</summary>
    public const long InstantWin = 1_000_000;

    // What keeps every other hand above zero: the penalties of thirteen lone low cards are far below it.
    private const long Floor = 1_000;

    private const int PerRank = 2;
    private const int PerTwo = 40;
    private const int FourOfAKind = 60;
    private const int Triple = 15;
    private const int PerPairInARow = 25;
    private const int PerCardInARun = 4;
    private const int LoneLowCard = 8;
    private const int ShortestBomb = 3;
    private const int ShortestRun = 3;

    // A card of this rank or below that has no neighbour is hard to shed.
    private const int LowRank = 10;

    public static long Of(CardSet hand, ImmutableArray<InstantWinKind> inForce)
    {
        if (InstantWins.Find(hand, inForce) is { } kind)
        {
            return InstantWin + inForce.Length - inForce.IndexOf(kind);
        }

        var score = Floor;
        int run = 0, longestRun = 0, pairRun = 0, longestPairRun = 0;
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
                _ => 0,
            };

            // Runs and pairs in a row never take a two.
            run = count > 0 ? run + 1 : 0;
            longestRun = Math.Max(longestRun, run);
            pairRun = count >= 2 ? pairRun + 1 : 0;
            longestPairRun = Math.Max(longestPairRun, pairRun);

            var below = rank > Card.LowestRank && hand.CountOfRank(rank - 1) > 0;
            var above = rank < Card.AceRank && hand.CountOfRank(rank + 1) > 0;
            if (count == 1 && rank <= LowRank && !below && !above)
            {
                score -= LoneLowCard;
            }
        }

        if (longestPairRun >= ShortestBomb)
        {
            score += PerPairInARow * longestPairRun;
        }

        if (longestRun >= ShortestRun)
        {
            score += PerCardInARun * longestRun;
        }

        return score;
    }
}
