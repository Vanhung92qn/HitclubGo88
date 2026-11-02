namespace Games.Poker;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: its hole, and whether a person plays it.</summary>
public readonly record struct SeenHole(Hole Hole, bool IsPerson);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, §5.6; a sandbox feature the owner asked for:
/// docs/TINH-NANG-CHO-PHEP.md). It reads every hole but not the cards of the board still to come — nobody's view holds them — so it knows
/// its share of the pot against the people exactly, up to what the board will do. Where a person sits, the bots at the table are one side:
/// <list type="bullet">
/// <item>the bot with the side's strongest hand, when the side's best share is above a person's and so is its own, bets up to what the person's own hand is likely
///   to pay — and now and then, with the person yet to act, checks first, for a bet to raise: not every strong hand bets;</item>
/// <item>the other bots keep out of its way: they check, follow a little with a hand a player would stay in with, fold the rest;</item>
/// <item>when a person is ahead a bot follows only as a player with the odds would — a draw the pot pays for, and now and then a hand
///   too good to fold — and a person holding little is now and then bet out of a pot;</item>
/// <item>told to give the round, nobody raises; the bots follow small bets to the river, where a hand that beats the person's folds.</item>
/// </list>
/// The raises vary, as a person's do, and stay within what the seat may raise. Pure, but for <c>random</c>.
/// </summary>
/// <param name="bluffPercent">The share of the spots, out of 100, in which a bot behind a weak person tries to bet it out.</param>
public sealed class SuperExpertBrain(int bluffPercent = SuperExpertBrain.DefaultBluffPercent)
{
    /// <inheritdoc cref="SuperExpertBrain" path="/param[@name='bluffPercent']"/>
    public const int DefaultBluffPercent = 25;

    /// <summary>A person's hand above this place among all holes is not bet out of a pot.</summary>
    public const double BluffUpTo = 0.55;

    // The boards a share against known holes is measured over.
    private const int Deals = 300;

    // A share of the pot this many times a fair part of it is ahead of the people.
    private const double AheadAt = 1.1;

    // How much of the pot a raise puts in, by the place among all holes of the hand that is to pay for it.
    private static readonly (double Place, int Part)[] PaysUpTo =
    [
        (0.85, 100),
        (0.60, 75),
        (0.30, 50),
        (0.00, 33),
    ];

    // Raises of a seat on one street at the most: past that it calls, as a player that has shown enough.
    private const int MostStreetRaises = 2;

    // The shares, out of 100, of the spots where the holder of the best hand checks first, and a hand too good to fold follows.
    private const int CheckFirstPercent = 25;
    private const int StubbornPercent = 50;

    // A bot that only keeps a player's company stays in for this many big blinds at the most.
    private const long CompanyBigBlinds = 3;

    // A hand this far up among all holes stays in for a small call; this far, it is hard to fold at all.
    private const double WorthStayingFor = 0.5;
    private const double HardToFold = 0.85;

    /// <summary>The move of the seat <paramref name="memory"/> belongs to, seeing every other seat's hole in <paramref name="others"/>, by the player id of <see cref="Opponent.PlayerId"/>.</summary>
    public Move Decide(SeatMemory memory, IReadOnlyDictionary<long, SeenHole> others, RoundIntent intent, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(random);
        var still = memory.Opponents.Where(opponent => !opponent.Folded).Select(opponent => others[opponent.PlayerId]).ToList();
        var people = still.FindAll(seat => seat.IsPerson).ConvertAll(seat => seat.Hole);
        var bots = still.FindAll(seat => !seat.IsPerson).ConvertAll(seat => seat.Hole);
        var mine = PokerOdds.ShareKnown(memory.Hole, [.. people, .. bots], memory.Board, Deals, random);
        if (people.Count == 0)
        {
            return AmongBots(memory, mine, random);
        }

        var againstPeople = PokerOdds.ShareKnown(memory.Hole, people, memory.Board, Deals, random);
        if (intent == RoundIntent.Give)
        {
            return Giving(memory, againstPeople, random);
        }

        var best = bots.Count == 0 ? againstPeople : Math.Max(againstPeople, bots.Max(bot => PokerOdds.ShareKnown(bot, people, memory.Board, Deals, random)));
        var board = memory.IsPreflop ? null : HoleStrength.ReadBoard(memory.Board);
        var person = people.Max(hole => Place(hole, board));
        var ahead = best >= AheadAt / (people.Count + 1);
        return !ahead ? Behind(memory, againstPeople, person, board, random)
            : againstPeople >= AheadAt / (people.Count + 1) && bots.TrueForAll(bot => Above(memory.Hole, bot, board)) ? Extract(memory, person, random)
            : InCompany(memory, board);
    }

    // The side's best share is above the people's, and it is this seat's: the pot goes up by what the person will pay.
    private static Move Extract(SeatMemory memory, double person, IShuffleSource random)
    {
        var free = memory.ToCall == 0;
        if (free && !memory.IsRiver && memory.YetToAct > 0 && random.NextBelow(100) < CheckFirstPercent)
        {
            return Move.Check;
        }

        if (memory.StreetRaises < MostStreetRaises && memory.RaiseRange is { } range)
        {
            var part = Array.Find(PaysUpTo, rung => person >= rung.Place).Part;
            return Move.Raise(BettingFrame.Sized(memory, Varied(part, random), range));
        }

        return free ? Move.Check : Move.Call;
    }

    // Another bot holds the side's best hand: this one keeps a player's company.
    private static Move InCompany(SeatMemory memory, HoleStrength.OnBoard? board)
    {
        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return memory.ToCall <= CompanyBigBlinds * BigBlind(memory) && Place(memory.Hole, board) >= WorthStayingFor ? Move.Call : Move.Fold;
    }

    // A person is ahead: no bot pays to see it beyond what a player would, but one holding little may be bet out of the pot.
    private Move Behind(SeatMemory memory, double share, double person, HoleStrength.OnBoard? board, IShuffleSource random)
    {
        if (memory.ToCall > 0)
        {
            var paid = share * (memory.Pot + memory.ToCall) >= memory.ToCall;
            var cannotLetGo = Place(memory.Hole, board) >= HardToFold && memory.ToCall * 2 <= memory.Pot && random.NextBelow(100) < StubbornPercent;
            return paid || cannotLetGo ? Move.Call : Move.Fold;
        }

        if (!memory.IsPreflop && memory.MaxBet == 0 && person <= BluffUpTo && memory.RaiseRange is { } range && random.NextBelow(100) < bluffPercent)
        {
            return Move.Raise(BettingFrame.Sized(memory, Varied(50, random), range));
        }

        return Move.Check;
    }

    // The round is the person's: small bets are followed to the river, for the person to take the chips, and there a better hand folds.
    private static Move Giving(SeatMemory memory, double share, IShuffleSource random)
    {
        if (memory.IsRiver && share > 0.5)
        {
            return Move.Fold;
        }

        if (memory.ToCall == 0)
        {
            return Move.Check;
        }

        return memory.ToCall <= CompanyBigBlinds * BigBlind(memory) && random.NextBelow(4) > 0 ? Move.Call : Move.Fold;
    }

    // Only bots are left: nobody's money but the house's and nobody to fool. A round like any other, cheaply, and on to the river.
    private static Move AmongBots(SeatMemory memory, double share, IShuffleSource random)
    {
        if (memory.ToCall == 0)
        {
            return share * memory.SeatsIn >= AheadAt && memory.StreetRaises == 0 && memory.RaiseRange is { } range && random.NextBelow(4) == 0 ? Move.Raise(range.Least) : Move.Check;
        }

        return memory.ToCall <= 2 * BigBlind(memory) || share * (memory.Pot + memory.ToCall) >= memory.ToCall ? Move.Call : Move.Fold;
    }

    private static double Place(Hole hole, HoleStrength.OnBoard? board) => board?.Of(hole) ?? HoleStrength.Preflop(hole);

    // Which of two bots the side bets with: by a reckoning with no chance in it, each bot of the side reaching the same one, a tie going by
    // the cards. A sampled share would let two of them each take itself for the best, and raise each other for the house's rake.
    private static bool Above(Hole hole, Hole other, HoleStrength.OnBoard? board)
    {
        var (mine, theirs) = (Place(hole, board), Place(other, board));
        return mine != theirs ? mine > theirs : Highest(hole) > Highest(other);
    }

    private static int Highest(Hole hole) => Math.Max(hole.First.Code, hole.Second.Code);

    private static long BigBlind(SeatMemory memory) => memory.Stake * RoundSetup.BigBlindStakes;

    // A number a little above or below, as a person's bets are: three quarters to five quarters of it.
    private static int Varied(int part, IShuffleSource random) => part * (3 + random.NextBelow(3)) / 4;
}
