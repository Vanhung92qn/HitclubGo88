namespace Games.SamLoc;

/// <summary>
/// The hand-written bot, "Mốc" (docs/THIET-KE-BOT-GAME-BAI.md §5.2): Tiến Lên's baseline — value a hand by the fewest plays it
/// needs, spend the lead on junk, keep twos and fours back, chop a two at once, never lead a single to a player holding one
/// card — turned to Sâm's own bills. The round ends at the first seat out, and "cóng" costs fifteen; a two still held costs
/// ten ("thối 2"), going out on a two costs fifteen to every other seat, and the seat before one holding a single card pays
/// for every loser should it let it out ("Báo 1"). It declares Sâm when the hand goes through in most deals of the cards it
/// has not seen (<see cref="SamOdds"/>), and plays every seat's declaration as the rules price it: the declarer leads its
/// way through, everybody else beats the declarer the moment it can. The baseline the expert must beat. What may be played on
/// what, and what each bill costs, are the round's rules.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    /// <summary>The deals of the unseen cards a declaration is measured over.</summary>
    public const int Deals = 300;

    /// <summary>
    /// The share of deals a declaration must go through in: it wins twenty cards from every other seat and loses as many,
    /// and a hand that strong mostly wins its round undeclared too.
    /// </summary>
    public const double DeclareOdds = 0.7;

    // An opponent holding this many cards goes out on its next lead of a single.
    private const int OneCard = 1;

    // A seat that has not played yet plays anything once an opponent holds this few: "cóng" is fifteen cards. And twos and
    // fours stop being kept back.
    private const int NearlyOut = 4;

    // Above this many cards a two is kept back for control.
    private const int ShortHand = 4;

    private readonly SamLocRules _rules;

    public BaselineBrain(SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
    }

    public bool Declares(CardSet hand, int players, IShuffleSource random) =>
        SamOdds.Best(hand, CardSet.FullDeck.Except(hand), players - 1, Deals, random, _rules).Odds >= DeclareOdds;

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        if (memory.Hand.IsEmpty)
        {
            throw new ArgumentException("A seat with no card left has no move to make.", nameof(memory));
        }

        var hand = new HandAnalysis(memory.Hand, _rules);
        var legal = hand.Legal(memory.OnTable).ToList();
        switch (memory.Declared)
        {
            case Declaration.Mine when memory.OnTable is null:
                return Move.Play(Declarer(memory, hand, legal, random).Cards);
            case Declaration.Another when memory.OnTable is not null:
                // Whatever beats the declarer ends the round, and the declarer pays twenty for every other seat.
                return legal.Count > 0 ? Move.Play(Cheapest(legal).Cards) : Move.Pass;
        }

        // Going out on a two pays fifteen to every other seat: only when holding the twos would cost more. A seat that leads
        // has to play something all the same.
        var outOnTwo = OutOnTwoIsCheaper(memory, _rules.Prices);
        var allowed = legal.FindAll(play => play.Length < memory.Hand.Count || !HasTwo(play) || outOnTwo);
        if (allowed.Count == 0 && memory.OnTable is null)
        {
            allowed = legal;
        }

        // Out in one play: nothing beats winning now.
        if (allowed.Find(play => play.Length == memory.Hand.Count) is { } finish)
        {
            return Move.Play(finish.Cards);
        }

        var guarded = memory.Opponents.Length > 0 && memory.Opponents[0] is { CardsLeft: OneCard, HasPassed: false };
        var danger = memory.Opponents.Any(opponent => opponent.CardsLeft == OneCard);
        var pick = memory.OnTable is { } onTable ? Follow(allowed, hand, memory, onTable, guarded, danger) : Lead(allowed, hand, memory, guarded || danger);
        if (pick is null && !memory.HasPlayed && allowed.Count > 0 && memory.Opponents.Any(opponent => opponent.CardsLeft <= NearlyOut))
        {
            pick = Cheapest(allowed);
        }

        return pick is null ? Move.Pass : Move.Play(pick.Cards);
    }

    // The declarer leads its way through: the plays of the way that goes through most often, the one most often beaten last.
    private static Combination Declarer(SeatMemory memory, HandAnalysis hand, List<Combination> legal, IShuffleSource random)
    {
        if (legal.Find(play => play.Length == memory.Hand.Count) is { } finish)
        {
            return finish;
        }

        var plan = memory.Opponents.Length > 0
            ? SamOdds.Best(memory.Hand, memory.Unseen, memory.Opponents.Length, Deals, random, hand.Rules)
            : SamPlan.None;
        return plan.Plays.IsEmpty ? legal.OrderBy(play => hand.TurnsAfter(play.Cards)).ThenByDescending(play => play.LowValue).First() : plan.Plays[0];
    }

    private static Combination Lead(List<Combination> legal, HandAnalysis hand, SeatMemory memory, bool oneCardLeft)
    {
        if (oneCardLeft)
        {
            // A player holding one card answers a single and nothing else: lead what it cannot answer — and never a single
            // below this seat's highest ("Báo 1": the seat after it going out would be this one's to pay).
            var many = legal.FindAll(play => play.Length > 1);
            return many.Count > 0 ? Fewest(many, hand, memory) : legal.MaxBy(play => play.LowValue)!;
        }

        // Near the end a two goes first, while something else is left to go out on: a two still held costs ten cards, and
        // going out on one costs fifteen to every other seat.
        var twos = legal.FindAll(HasTwo);
        if (twos.Count > 0 && hand.Turns <= 2 && memory.Hand.CountOfRank(Card.TwoRank) < memory.Hand.Count)
        {
            return Fewest(twos, hand, memory);
        }

        // Twos and fours (and pairs in a row) are kept back, and the lead is spent on junk: of the plays that leave the fewest turns, the one
        // carrying the weakest card, then the longest.
        var safe = legal.FindAll(play => !HasTwo(play) && !Combination.IsBomb(play.Kind));
        if (safe.Count == 0)
        {
            return Fewest(legal, hand, memory);
        }

        var fewest = safe.Min(play => Cost(hand, memory, play));
        return safe.Where(play => Cost(hand, memory, play) == fewest)
            .OrderBy(play => play.Cards.Lowest)
            .ThenByDescending(play => play.Length)
            .ThenBy(play => play.LowValue)
            .First();
    }

    private static Combination? Follow(List<Combination> legal, HandAnalysis hand, SeatMemory memory, Combination onTable, bool guarded, bool danger)
    {
        // A two or a pair of twos is chopped when it can be: the chopped seat pays ten cards for each.
        var chops = legal.FindAll(play => hand.Rules.IsChopOf(play, onTable));
        if (chops.Count > 0)
        {
            return Cheapest(chops);
        }

        if (legal.Count == 0)
        {
            return null;
        }

        var singles = legal.FindAll(play => play.Kind == CombinationKind.SingleCard);
        if (guarded && onTable.Kind == CombinationKind.SingleCard && singles.Count > 0)
        {
            // "Báo 1": passing on a single this seat could beat would make the seat after it going out this one's to pay.
            return singles.MaxBy(play => play.LowValue);
        }

        if (danger)
        {
            // Take the trick with what holds: the weakest single nothing unseen beats, else the strongest play.
            var unseen = memory.Unseen;
            return singles.Where(play => !play.IsSingleTwo && (unseen.IsEmpty || unseen.HighestRank <= play.LowValue))
                       .OrderBy(play => play.LowValue)
                       .FirstOrDefault()
                ?? legal.MaxBy(play => play.LowValue)!;
        }

        // While the hand is long and nobody is close, twos and fours (and pairs in a row) are kept back for control and for chops.
        var keep = memory.Hand.Count > ShortHand && memory.Opponents.All(opponent => opponent.CardsLeft > NearlyOut);
        var kept = keep ? legal.FindAll(play => !HasTwo(play) && !Combination.IsBomb(play.Kind)) : legal;
        return kept.Count == 0 ? null : Fewest(kept, hand, memory);
    }

    // The play that leaves the fewest turns; of those, the cheapest.
    private static Combination Fewest(List<Combination> plays, HandAnalysis hand, SeatMemory memory)
    {
        var fewest = plays.Min(play => Cost(hand, memory, play));
        return plays.Where(play => Cost(hand, memory, play) == fewest)
            .OrderBy(play => play.LowValue)
            .ThenByDescending(play => play.Length)
            .First();
    }

    // The turns the hand needs after the play — and two more when only twos would be left, which cannot go out without
    // paying fifteen to every other seat.
    private static int Cost(HandAnalysis hand, SeatMemory memory, Combination play)
    {
        var rest = memory.Hand.Except(play.Cards);
        return hand.TurnsAfter(play.Cards) + (!rest.IsEmpty && rest.CountOfRank(Card.TwoRank) == rest.Count ? 2 : 0);
    }

    // Going out on a two pays fifteen to every other seat; holding the hand costs its cards and what its twos (and, where they
    // cost, its fours) add, to the one seat that goes out.
    private static bool OutOnTwoIsCheaper(SeatMemory memory, SamLocPrices prices) =>
        prices.WentOutOnTwoCards * memory.Opponents.Length
            < memory.Hand.Count + prices.HeldExtraInCards(memory.Hand, neverPlayed: false);

    private static Combination Cheapest(List<Combination> plays) =>
        plays.OrderBy(play => play.LowValue).ThenBy(play => play.Length).First();

    private static bool HasTwo(Combination play) => play.Cards.CountOfRank(Card.TwoRank) > 0;
}
