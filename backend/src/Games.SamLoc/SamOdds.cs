using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>A way to empty a declarer's hand, the plays in the order to lead them, and the share of deals in which nobody beats it.</summary>
/// <param name="Plays">The plays to lead, the last one the play most often beaten: the round is over the moment it is down.</param>
/// <param name="Odds">The share of the deals measured in which no other seat could beat any play but the last; 0 for none.</param>
public sealed record SamPlan(ImmutableArray<Combination> Plays, double Odds)
{
    public static SamPlan None { get; } = new([], 0);
}

/// <summary>
/// The odds of a declaration (docs/THIET-KE-BOT-GAME-BAI.md §5.2). A declarer leads every trick and must never be beaten —
/// "Khi người chơi báo sâm có người bắt được thua 20 lá" — and the round is over the moment its last card is down: so a way
/// to empty its hand goes through when no other seat can beat any of its plays but the last. Every other seat holds its ten
/// cards all along (a play on the declarer ends the round), so the odds are measured by dealing the cards the declarer has
/// not seen to the other seats at random, many times — what they could hold, never what they do.
/// </summary>
public static class SamOdds
{
    /// <summary>A hand that needs more plays than this is never measured: two plays in a row that nobody beats are rare already.</summary>
    public const int MostPlays = 3;

    // The ways of emptying a hand measured at the most: a hand of three plays rarely has more.
    private const int MostSplits = 64;

    /// <summary>
    /// The best way for <paramref name="hand"/> to go through as a declaration, against <paramref name="opponents"/> seats of
    /// ten cards drawn from <paramref name="unseen"/>, measured over <paramref name="deals"/> deals; <see cref="SamPlan.None"/>
    /// for a hand that needs more than <see cref="MostPlays"/> plays. Plays and what beats them are those of <paramref name="rules"/>.
    /// </summary>
    public static SamPlan Best(CardSet hand, CardSet unseen, int opponents, int deals, IShuffleSource random, SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deals);
        if (opponents is < Deal.MinimumPlayers - 1 or > Deal.MaximumPlayers - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(opponents), opponents, $"A round has {Deal.MinimumPlayers - 1} to {Deal.MaximumPlayers - 1} other seats.");
        }

        if (hand.IsEmpty)
        {
            return SamPlan.None;
        }

        var analysis = new HandAnalysis(hand, rules);
        if (analysis.Turns > MostPlays)
        {
            return SamPlan.None;
        }

        var splits = analysis.FewestSplits(MostSplits);
        var pool = unseen.Except(hand).ToArray();
        var dealt = Math.Min(opponents * Deal.HandSize, pool.Length);
        var hands = new CardSet[opponents];

        // For each split, how many deals beat exactly which of its plays (bit i: play i is beaten).
        var counts = new int[splits.Count, 1 << MostPlays];
        for (var deal = 0; deal < deals; deal++)
        {
            for (var i = 0; i < dealt; i++)
            {
                var chosen = i + random.NextBelow(pool.Length - i);
                (pool[i], pool[chosen]) = (pool[chosen], pool[i]);
            }

            for (var seat = 0; seat < opponents; seat++)
            {
                var from = Math.Min(seat * Deal.HandSize, dealt);
                hands[seat] = CardSet.Of(pool.AsSpan(from, Math.Min(Deal.HandSize, dealt - from)));
            }

            for (var split = 0; split < splits.Count; split++)
            {
                var beaten = 0;
                for (var play = 0; play < splits[split].Length; play++)
                {
                    if (hands.Any(cards => CanBeat(cards, splits[split][play], rules)))
                    {
                        beaten |= 1 << play;
                    }
                }

                counts[split, beaten]++;
            }
        }

        var best = SamPlan.None;
        for (var split = 0; split < splits.Count; split++)
        {
            var plays = splits[split];
            for (var last = 0; last < plays.Length; last++)
            {
                var through = 0;
                for (var beaten = 0; beaten < 1 << plays.Length; beaten++)
                {
                    through += (beaten & ~(1 << last)) == 0 ? counts[split, beaten] : 0;
                }

                var odds = through / (double)deals;
                if (odds > best.Odds)
                {
                    best = new SamPlan([.. plays.Where((_, index) => index != last), plays[last]], odds);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Whether <paramref name="cards"/> — another seat's hand — hold a play that beats <paramref name="play"/> by
    /// <paramref name="rules"/> (<see cref="SamLocRules.HasPlayOn"/>).
    /// </summary>
    public static bool CanBeat(CardSet cards, Combination play, SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(rules);
        return rules.HasPlayOn(cards, play);
    }
}
