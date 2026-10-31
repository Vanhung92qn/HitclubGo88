namespace Games.Lieng;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: its cards, and whether a person plays them.</summary>
public readonly record struct SeenHand(Hand Hand, bool IsPerson);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F; a sandbox feature the owner asked
/// for: docs/TINH-NANG-CHO-PHEP.md). It reads every hand, so the showdown holds no secret for it, and what is left of Liêng is how
/// much a person can be made to pay. Where a person sits, the bots at the table are one side:
/// <list type="bullet">
/// <item>the bot that holds the side's best hand, when it beats every person still in, bets the table up to what the person's
///   own hand is likely to pay — a little against a weak hand, which would fold, everything against a monster;</item>
/// <item>the other bots keep out of its way: they check, call a little with a hand a player would stay in with, fold the rest;</item>
/// <item>when a person holds the best hand no bot pays to see it: every bot checks while it is free and folds to a bet — but
///   a person holding little is now and then bet out of a pot by a bot holding less;</item>
/// <item>told to give the round, a bot with the better hand folds it, and the others stay in cheaply, so that the person wins a
///   small pot from players who seemed to have something.</item>
/// </list>
/// The raises vary, as a person's do, and stay within what the seat may raise. Pure, but for <c>random</c>.
/// </summary>
/// <param name="bluffPercent">The share of the hands, out of 100, in which a bot that cannot win the showdown tries to bet a weak person out.</param>
public sealed class SuperExpertBrain(int bluffPercent = SuperExpertBrain.DefaultBluffPercent)
{
    /// <inheritdoc cref="SuperExpertBrain" path="/param[@name='bluffPercent']"/>
    public const int DefaultBluffPercent = 25;

    /// <summary>A person's hand above this share of all hands is not bet out of a pot.</summary>
    public const double BluffUpTo = 0.55;

    // How high a person will follow the table's bet, in stakes, by how many of all hands its own hand beats.
    private static readonly (double Strength, long Stakes)[] PaysUpTo =
    [
        (0.97, long.MaxValue),
        (0.90, 30),
        (0.78, 14),
        (0.60, 6),
        (0.40, 3),
        (0.00, 2),
    ];

    // Raises of the seat in one round at the most: past that it calls, as a player that has shown enough.
    private const int MostRaises = 3;

    // A bot that only keeps a player's company stays in for this many stakes at the most.
    private const long CompanyStakes = 3;

    // With this much of all hands beaten, a player stays in for a small call.
    private const double WorthStayingFor = 0.5;

    /// <summary>The move of the seat <paramref name="memory"/> belongs to, seeing every other seat's cards in <paramref name="others"/>, by the player id of <see cref="Opponent.PlayerId"/>.</summary>
    public Move Decide(SeatMemory memory, IReadOnlyDictionary<long, SeenHand> others, RoundIntent intent, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(random);
        var still = memory.Opponents.Where(opponent => !opponent.Folded).Select(opponent => others[opponent.PlayerId]).ToList();
        var people = still.FindAll(seat => seat.IsPerson).ConvertAll(seat => seat.Hand);
        var bots = still.FindAll(seat => !seat.IsPerson).ConvertAll(seat => seat.Hand);
        if (people.Count == 0)
        {
            return AmongBots(memory, bots, random);
        }

        var person = people.Max(Hand.Strength)!;
        var bestBot = bots.Append(memory.Hand).Max(Hand.Strength)!;
        var ahead = Hand.Compare(bestBot, person) > 0;
        var mine = ReferenceEquals(bestBot, memory.Hand);
        return intent == RoundIntent.Give
            ? Giving(memory, person, random)
            : !ahead ? Behind(memory, person, random)
            : mine ? Extract(memory, person, random)
            : InCompany(memory);
    }

    // The side's best hand beats every person still in, and it is this seat's: the table's bet goes up to what the person will pay.
    private static Move Extract(SeatMemory memory, Hand person, IShuffleSource random)
    {
        if (memory.Raises < MostRaises && memory.RaiseRange is { } range)
        {
            var strength = HandStrength.Of(person);
            var stakes = Array.Find(PaysUpTo, rung => strength >= rung.Strength).Stakes;
            var target = stakes == long.MaxValue ? long.MaxValue : memory.Stake * Varied(stakes, random);
            var extra = stakes == long.MaxValue ? range.Most : target - memory.MaxBet;

            // The table's first raise is always made: a player with the winning hand bets it, and a weak hand may yet follow.
            extra = memory.Raises == 0 ? Math.Max(extra, range.Least) : extra;
            if (extra >= range.Least)
            {
                return Move.Raise(InSteps(Math.Min(extra, range.Most), memory.Stake, range));
            }
        }

        return memory.ToCall == 0 ? Move.Check : Move.Call;
    }

    // Another bot holds the side's best hand: this one keeps a player's company.
    private static Move InCompany(SeatMemory memory)
    {
        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return memory.ToCall <= CompanyStakes * memory.Stake && HandStrength.Of(memory.Hand) >= WorthStayingFor ? Move.Call : Move.Fold;
    }

    // A person holds the best hand: no bot pays to see it, but one holding little may be bet out of the pot.
    private Move Behind(SeatMemory memory, Hand person, IShuffleSource random)
    {
        if (memory.ToCall > 0)
        {
            return Move.Fold;
        }

        var nobodyRaised = memory.Raises == 0 && memory.Opponents.All(opponent => opponent.Raises == 0);
        if (nobodyRaised && memory.RaiseRange is { } range && HandStrength.Of(person) <= BluffUpTo && random.NextBelow(100) < bluffPercent)
        {
            return Move.Raise(InSteps(Math.Min(memory.Stake * Varied(4, random), range.Most), memory.Stake, range));
        }

        return Move.Check;
    }

    // The round is the person's: a better hand is folded, a worse one stays in cheaply for the person to take its chips.
    private static Move Giving(SeatMemory memory, Hand person, IShuffleSource random)
    {
        if (Hand.Compare(memory.Hand, person) > 0)
        {
            return Move.Fold;
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        // Most of the time a small bet is followed: the person wins something from players who seemed to have something.
        return memory.ToCall <= CompanyStakes * memory.Stake && random.NextBelow(4) > 0 ? Move.Call : Move.Fold;
    }

    // Only bots are left: nobody's money but the house's and nobody to fool. A round like any other, cheaply.
    private static Move AmongBots(SeatMemory memory, List<Hand> others, IShuffleSource random)
    {
        var best = others.TrueForAll(other => Hand.Compare(memory.Hand, other) > 0);
        if (memory.ToCall == 0)
        {
            return best && memory.Raises == 0 && memory.RaiseRange is { } range && random.NextBelow(3) == 0 ? Move.Raise(range.Least) : Move.Check;
        }

        return best || (memory.ToCall <= 2 * memory.Stake && random.NextBelow(2) == 0) ? Move.Call : Move.Fold;
    }

    // A number a little above or below, as a person's bets are: three quarters to five quarters of it, one at the least.
    private static long Varied(long stakes, IShuffleSource random) => Math.Max(1, (stakes * (3 + random.NextBelow(3))) / 4);

    // On the table's steps of the stake, as the client offers them, within what the seat may raise; the most is a step too.
    private static long InSteps(long extra, long stake, RaiseRange range)
    {
        if (extra >= range.Most)
        {
            return range.Most;
        }

        return Math.Clamp(extra / stake * stake, range.Least, range.Most);
    }
}
