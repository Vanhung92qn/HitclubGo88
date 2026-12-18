namespace Games.TienLen;

/// <summary>
/// The hand-written bot, "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.1): the abilities the earlier rebuild measured and kept
/// (_ke-thua/CardGame-rules/TienLen/TienLenBrainOptions.cs — value a hand by the fewest plays it needs, spend the lead on
/// junk, keep twos and bombs back, chop a two at once), turned to these rules: going out first is what pays, and a seat that
/// never played when somebody goes out pays dearly ("cóng": 26 cards, or knocked out where the round goes on to every place).
/// So an opponent holding one card is an emergency at any table — a single is never led to it — and a seat that has not
/// played yet takes any play once somebody is close. It is the baseline the expert must beat, and the policy the expert
/// plays its rollouts with. Its plays are the table's rules' (<see cref="HandAnalysis.Legal"/>). Deterministic: the same
/// memory, the same move.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    // An opponent holding this many cards goes out on its next lead.
    private const int OneCard = 1;

    // A seat that has not played yet plays anything once an opponent holds this few: "cóng" is 26 cards.
    private const int NearlyOut = 3;

    // Above this many cards a two is kept back for control.
    private const int ShortHand = 4;

    private readonly TienLenRules _rules;

    /// <param name="rules">The rules of the table's rounds: its plays are theirs.</param>
    public BaselineBrain(TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (memory.Hand.IsEmpty)
        {
            throw new ArgumentException("A seat with no card left has no move to make.", nameof(memory));
        }

        var hand = new HandAnalysis(memory.Hand, _rules);
        var legal = hand.Legal(memory.OnTable).ToList();

        // Out in one play: nothing beats winning now.
        if (legal.Find(play => play.Length == memory.Hand.Count) is { } finish)
        {
            return Move.Play(finish.Cards);
        }

        var danger = memory.Opponents.Any(opponent => opponent.CardsLeft == OneCard);
        var pick = memory.OnTable is { } onTable ? Follow(legal, hand, memory, onTable, danger) : Lead(legal, hand, danger);
        if (pick is null && !memory.HasPlayed && legal.Count > 0 && memory.Opponents.Any(opponent => opponent.CardsLeft <= NearlyOut))
        {
            pick = Cheapest(legal);
        }

        return pick is null ? Move.Pass : Move.Play(pick.Cards);
    }

    private static Combination Lead(List<Combination> legal, HandAnalysis hand, bool danger)
    {
        if (danger)
        {
            // A player holding one card answers a single and nothing else: lead what it cannot answer.
            var many = legal.FindAll(play => play.Length > 1);
            return many.Count > 0 ? Fewest(many, hand) : legal.MaxBy(play => play.Top)!;
        }

        // Twos and bombs are kept back, and the lead is spent on junk: of the plays that leave the fewest turns, the one
        // carrying the weakest card, then the longest.
        var safe = legal.FindAll(play => !play.IsBomb && !HasTwo(play));
        if (safe.Count == 0)
        {
            return Fewest(legal, hand);
        }

        var fewest = safe.Min(play => hand.TurnsAfter(play.Cards));
        return safe.Where(play => hand.TurnsAfter(play.Cards) == fewest)
            .OrderBy(play => play.Cards.Lowest)
            .ThenByDescending(play => play.Length)
            .ThenBy(play => play.Top)
            .First();
    }

    private static Combination? Follow(List<Combination> legal, HandAnalysis hand, SeatMemory memory, Combination onTable, bool danger)
    {
        // A two, a pair of twos or a bomb is chopped when it can be: the chopped seat pays for it. (A bomb beats nothing
        // else, so with anything else on the table there is no bomb among the legal plays.)
        var bombs = legal.FindAll(play => play.IsBomb);
        if (onTable.CanBeChopped && bombs.Count > 0)
        {
            return Cheapest(bombs);
        }

        if (legal.Count == 0)
        {
            return null;
        }

        if (danger)
        {
            // Take the trick with what holds: the weakest single nothing unseen beats, else the strongest play.
            var unseen = memory.Unseen;
            return legal.Where(play => play.Kind == CombinationKind.SingleCard && !play.Top.IsTwo && (unseen.IsEmpty || unseen.Highest < play.Top))
                       .OrderBy(play => play.Top)
                       .FirstOrDefault()
                ?? legal.MaxBy(play => play.Top)!;
        }

        // While the hand is long a two is kept for control — unless it answers a two.
        var kept = memory.Hand.Count > ShortHand && !onTable.Top.IsTwo ? legal.FindAll(play => !HasTwo(play)) : legal;
        return kept.Count == 0 ? null : Fewest(kept, hand);
    }

    // The play that leaves the fewest turns; of those, the cheapest.
    private static Combination Fewest(List<Combination> plays, HandAnalysis hand)
    {
        var fewest = plays.Min(play => hand.TurnsAfter(play.Cards));
        return plays.Where(play => hand.TurnsAfter(play.Cards) == fewest)
            .OrderBy(play => play.Top)
            .ThenByDescending(play => play.Length)
            .First();
    }

    private static Combination Cheapest(List<Combination> plays) =>
        plays.OrderBy(play => play.Top).ThenBy(play => play.Length).First();

    private static bool HasTwo(Combination play) => play.Cards.HighestRank == Card.TwoRank;
}
