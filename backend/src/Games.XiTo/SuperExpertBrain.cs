using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: every card it has so far, its hole card too, and whether a person plays them.</summary>
public readonly record struct SeenHand(ImmutableArray<Card> Cards, bool IsPerson);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, §5.7; a sandbox feature the owner asked
/// for: docs/TINH-NANG-CHO-PHEP.md). It reads every hole card, but no card of a later street — the rules' view of a seat holds
/// none, so what is to come is dealt out over many deals. Where a person sits, the bots at the table are one side:
/// <list type="bullet">
/// <item>the bot likeliest to win, when the side is ahead of every person still in, bets what the person's hand is likely to pay
///   — not at every chance: the surer it is, the more often — and calls what the pot covers;</item>
/// <item>the other bots keep out of its way: they check, and call a little while they have some chance;</item>
/// <item>behind a person, a bot calls what the pot covers, and now and then a small bet it should not, or bets a person holding little out of a pot;</item>
/// <item>told to give the round, a bot never raises, gives way to a bet when it is ahead, and at the last street folds whatever would beat the person.</item>
/// </list>
/// Among bots alone it plays cheaply to the last street. Pure, but for <c>random</c>.
/// </summary>
/// <param name="bluffPercent">How often, out of 100, a bot behind tries to bet out a person holding a pair at the most, while nobody raised.</param>
public sealed class SuperExpertBrain(int bluffPercent = SuperExpertBrain.DefaultBluffPercent)
{
    /// <inheritdoc cref="SuperExpertBrain" path="/param[@name='bluffPercent']"/>
    public const int DefaultBluffPercent = 15;

    /// <summary>The deals of the cards to come a decision is measured over.</summary>
    public const int Deals = 300;

    /// <summary>The side counts as ahead when a bot wins this share of the deals.</summary>
    public const double AheadAt = 0.5;

    // At this chance a bot bets everything against a person holding a full house or better.
    private const double SureAt = 0.9;

    // One seat in this many turns up the higher card: a player who always turns up the lower one tells the table its hole card is higher.
    private const int HigherCardUpOneIn = 5;

    // Raises of the seat in one round at the most: past that it calls, as a player that has shown enough.
    private const int MostRaises = 4;

    // A bot that only keeps a player's company stays in for this many stakes at the most.
    private const long CompanyStakes = 3;

    // A call a bot behind should not make: at the most so many stakes, one time in so many, before the last street and at it.
    private const long FloatStakes = 2;
    private const int FloatOneIn = 4;
    private const long LastFloatStakes = 1;
    private const int LastFloatOneIn = 10;

    // The most stakes a bot reckons a person holding a full house or better goes along with in a street: the bot's own choice,
    // NOT a rule. Sunwin's cap on a raise (twenty stakes) was its model when it was set, and it stays so in every version — a
    // version without a cap (XiToRuleSet.MostRaiseStakes null) does not change how the bot reads a person.
    private const long PersonPaysMostStakes = 20;

    /// <summary>Which card a seat turns up, as a player does: the lower most times, keeping the higher hidden, but not every time.</summary>
    public static Card Reveal(Card first, Card second, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var (lower, higher) = first < second ? (first, second) : (second, first);
        return random.NextBelow(HigherCardUpOneIn) == 0 ? higher : lower;
    }

    /// <summary>The move of the seat <paramref name="memory"/> belongs to, seeing every other seat's cards in <paramref name="others"/>, by the player id of <see cref="Opponent.PlayerId"/>.</summary>
    public Move Decide(SeatMemory memory, IReadOnlyDictionary<long, SeenHand> others, RoundIntent intent, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(random);
        ImmutableArray<Card> mine = [memory.Hole, .. memory.UpCards];
        var still = memory.Opponents.Where(opponent => !opponent.Folded).Select(opponent => others[opponent.PlayerId]).ToArray();
        var folded = memory.Opponents.Where(opponent => opponent.Folded).SelectMany(opponent => others[opponent.PlayerId].Cards).ToArray();
        var people = Array.FindAll(still, seat => seat.IsPerson);
        var bots = Array.FindAll(still, seat => !seat.IsPerson);
        if (people.Length == 0)
        {
            return AmongBots(memory, XiToOdds.Chances([mine, .. bots.Select(seat => seat.Cards)], folded, Deals, random), random);
        }

        if (intent == RoundIntent.Give)
        {
            var over = XiToOdds.Chances([mine, .. people.Select(seat => seat.Cards)], folded.Concat(bots.SelectMany(seat => seat.Cards)), Deals, random)[0];
            return Giving(memory, over, random);
        }

        // In the order mine, the other bots, the people.
        var chances = XiToOdds.Chances([mine, .. bots.Select(seat => seat.Cards), .. people.Select(seat => seat.Cards)], folded, Deals, random);
        var side = chances.Take(1 + bots.Length).Sum();
        var leads = chances.Skip(1).Take(bots.Length).All(chance => chance <= chances[0]);
        var person = people.Max(seat => KindOf(seat.Cards));
        return side < AheadAt ? Behind(memory, chances[0], person, random)
            : leads ? Extract(memory, chances[0], person, random)
            : InCompany(memory, chances[0], random);
    }

    // What cards make so far: five judged whole, fewer as a showing — no run and no flush short of five.
    private static HandKind KindOf(ImmutableArray<Card> cards) => cards.Length == Hand.Size ? new Hand(cards).Kind : new Showing(cards).Kind;

    // The seat the side's money stands on: it raises as often as it is sure, by what a person with that hand pays in a street.
    private static Move Extract(SeatMemory memory, double chance, HandKind person, IShuffleSource random)
    {
        if (memory.Raises < MostRaises && memory.RaiseRange is { } range && random.NextBelow(100) < chance * 100)
        {
            if (person >= HandKind.FullHouse && chance >= SureAt)
            {
                return Move.Raise(range.AllIn);
            }

            var stakes = Varied(PaysInAStreet(person) * (memory.Street > 2 ? 2 : 1), random);
            return Move.Raise(InSteps(memory.Stake * stakes, memory.Stake, range));
        }

        return Answer(memory, chance);
    }

    // Another bot carries the side's hopes: this one keeps a player's company, for little.
    private static Move InCompany(SeatMemory memory, double chance, IShuffleSource random)
    {
        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return memory.ToCall <= CompanyStakes * memory.Stake && (chance > 0 || random.NextBelow(FloatOneIn) == 0) ? Move.Call : Move.Fold;
    }

    // A person is ahead: the bot pays what the pot covers; but it does not always give up a small bet, nor let a weak hand have the pot for free.
    private Move Behind(SeatMemory memory, double chance, HandKind person, IShuffleSource random)
    {
        if (memory.ToCall == 0)
        {
            var nobodyRaised = memory.Raises == 0 && memory.Opponents.All(opponent => opponent.Raises == 0);
            return nobodyRaised && person <= HandKind.Pair && memory.Street < Round.Streets && memory.RaiseRange is { } range && random.NextBelow(100) < bluffPercent
                ? Move.Raise(InSteps(memory.Stake * Varied(3, random), memory.Stake, range))
                : Move.Check;
        }

        if (Answer(memory, chance) == Move.Call)
        {
            return Move.Call;
        }

        var (stakes, oneIn) = memory.Street < Round.Streets ? (FloatStakes, FloatOneIn) : (LastFloatStakes, LastFloatOneIn);
        return memory.ToCall <= stakes * memory.Stake && random.NextBelow(oneIn) == 0 ? Move.Call : Move.Fold;
    }

    // The round is the person's: a free look is taken, a bet is answered only by a hand that is behind and only when small, and
    // at the last street, every card known, a hand that would beat the person folds.
    private static Move Giving(SeatMemory memory, double over, IShuffleSource random)
    {
        if (memory.Street == Round.Streets && over > 0)
        {
            return Move.Fold;
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return over <= AheadAt && memory.ToCall <= CompanyStakes * memory.Stake && random.NextBelow(FloatOneIn) > 0 ? Move.Call : Move.Fold;
    }

    // Only bots are left: nobody's money but the house's and nobody to fool. Cheaply to the last street, so that a round staged for
    // a person gets there (docs/THIET-KE-BOT-GAME-BAI.md §4.8).
    private static Move AmongBots(SeatMemory memory, double[] chances, IShuffleSource random)
    {
        var best = chances.Skip(1).All(chance => chance < chances[0]);
        if (memory.ToCall == 0)
        {
            return best && memory.Raises == 0 && memory.RaiseRange is { } range && random.NextBelow(6) == 0 ? Move.Raise(range.Least) : Move.Check;
        }

        return best || memory.ToCall <= FloatStakes * memory.Stake || random.NextBelow(2) == 0 ? Move.Call : Move.Fold;
    }

    // What the seat answers when it does not raise: free when free, else what the pot pays for the risk.
    private static Move Answer(SeatMemory memory, double chance)
    {
        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return chance * (memory.Pot + memory.ToCall) >= memory.ToCall ? Move.Call : Move.Fold;
    }

    // The stakes a person holding that much goes along with in a street.
    private static long PaysInAStreet(HandKind person) => person switch
    {
        HandKind.HighCard => 1,
        HandKind.Pair => 2,
        HandKind.TwoPair => 4,
        HandKind.Triple => 8,
        HandKind.Straight or HandKind.Flush => 12,
        _ => PersonPaysMostStakes,
    };

    // A number a little above or below, as a person's bets are: three quarters to five quarters of it, one at the least.
    private static long Varied(long stakes, IShuffleSource random) => Math.Max(1, (stakes * (3 + random.NextBelow(3))) / 4);

    // Within what the seat may raise: on the stake's steps, as the client offers them; the most is a step too.
    private static long InSteps(long extra, long stake, RaiseRange range) =>
        extra >= range.Most ? range.Most : Math.Clamp(extra / stake * stake, range.Least, range.Most);
}
