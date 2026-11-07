using System.Collections.Immutable;

namespace Games.Poker.Aof;

/// <summary>How a bot plays Poker AOF: the admin's "Sức chơi" (docs/THIET-KE-POKER-AOF.md §10).</summary>
public enum AofSkill
{
    /// <summary>"Mới tập": the chart read through a haze — often off by a lot, sometimes a whim.</summary>
    Novice = 1,

    /// <summary>"Mốc": a push/fold chart by the hole's strength, the seats still to act and the all-ins already in.</summary>
    Baseline = 2,

    /// <summary>"Cao thủ": the chart to open; facing an all-in, the hole's chance against the pot's price.</summary>
    Expert = 3,
}

/// <summary>What a seat sees of another (or of itself): the public facts of the hand — its chips at the deal, what it put in, what it did. No card.</summary>
public sealed record AofSeenSeat(int Seat, long Chips, long Committed, AofAction Action)
{
    public bool Folded => Action is AofAction.Fold or AofAction.TimedOut;
}

/// <summary>
/// What a bot's seat sees when the table asks it to move (CLAUDE.md rule 17: exactly what its player would see on the client): its own two
/// cards, the public facts of every seat, the blinds and the button, and the seats still to decide after it. Built from the hand (which
/// holds no card) and the seat's own hole — never from the table's other holes, nor the board, which nobody has seen yet.
/// </summary>
public sealed record AofBotView(int Seat, Hole Mine, long SmallBlind, long BigBlind, int Button, ImmutableArray<AofSeenSeat> Seats, ImmutableArray<int> ToActAfter)
{
    /// <summary>The view of <paramref name="seat"/>, whose turn it is, with its own <paramref name="mine"/>.</summary>
    public static AofBotView Of(AofHand hand, int seat, Hole mine)
    {
        ArgumentNullException.ThrowIfNull(hand);
        if (hand.TurnSeat != seat)
        {
            throw new InvalidOperationException($"Seat {seat} is not the one to act.");
        }

        var order = hand.Setup.Order;
        var at = order.IndexOf(seat);
        ImmutableArray<int> after =
        [
            .. order.Skip(at + 1).Where(s => hand.SeatOf(s) is { Action: AofAction.None, Remaining: > 0 }),
        ];
        return new AofBotView(
            seat,
            mine,
            hand.Setup.SmallBlind,
            hand.Setup.BigBlind,
            hand.Setup.Button,
            [.. hand.Seats.Select(s => new AofSeenSeat(s.Seat, s.Chips, s.Committed, s.Action))],
            after);
    }

    public AofSeenSeat Me => Seats.Single(s => s.Seat == Seat);

    /// <summary>Everything put in so far.</summary>
    public long Pot => Seats.Sum(s => s.Committed);

    /// <summary>The seats already all in, but this one.</summary>
    public int AllIns => Seats.Count(s => s.Seat != Seat && s.Action == AofAction.AllIn);
}

/// <summary>
/// A bot's push/fold (docs/THIET-KE-POKER-AOF.md §10), pure: the move from the seat's view, its skill and a source of chance. The strength of
/// a hole is its place among the 1,326 holes before the flop (<see cref="HoleStrength.Preflop"/>, 0 the weakest, 1 the strongest); a seat
/// opens with the top share of holes the seats behind it allow, and calls an all-in with a narrower top share — narrower still with each
/// all-in in and each seat yet to speak.
/// </summary>
public static class AofBrain
{
    // The top share of holes a seat opens all in with, by the seats still to decide after it (one: heads-up, the small blind's push).
    private static readonly double[] OpenShare = [1.0, 0.55, 0.38, 0.28];

    // The top share of holes a seat calls with, by the all-ins already in.
    private static readonly double[] CallShare = [1.0, 0.36, 0.17, 0.10];

    // Each seat yet to speak behind a caller narrows its call by this much (it may wake a bigger hand), never below the floor.
    private const double CallBehindNarrowing = 0.07;
    private const double CallFloor = 0.06;

    // Deep stacks (beyond twelve big blinds) open a little tighter: more is risked for the blinds.
    private const double DeepStackBlinds = 12;
    private const double DeepOpenFactor = 0.85;

    // A call that costs little against the pot widens the range.
    private const double CheapCall = 0.5;
    private const double CheapWidening = 0.12;

    // The novice: its strength read off by up to this much either way, and one move in ten on a whim.
    private const double NoviceHaze = 0.25;
    private const int NoviceWhimPerTen = 1;

    // The expert's estimate: the hole against random holes, less this much for each all-in (a push is no random hole).
    private const int ExpertDraws = 600;
    private const double ExpertRangePenalty = 0.07;

    /// <summary>The bot's move.</summary>
    public static AofMove Decide(AofBotView view, AofSkill skill, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(random);
        var strength = HoleStrength.Preflop(view.Mine);
        switch (skill)
        {
            case AofSkill.Novice:
                if (random.NextBelow(10) < NoviceWhimPerTen)
                {
                    return random.NextBelow(2) == 0 ? AofMove.AllIn : AofMove.Fold;
                }

                return Chart(view, strength + (((random.NextBelow(2001) / 1000.0) - 1) * NoviceHaze));

            case AofSkill.Expert when view.AllIns > 0:
                return Expert(view, random);

            default:
                return Chart(view, strength);
        }
    }

    /// <summary>The chart: all in when the hole is in the top share the seat's spot allows, else fold.</summary>
    public static AofMove Chart(AofBotView view, double strength)
    {
        ArgumentNullException.ThrowIfNull(view);
        return strength >= 1 - Share(view) ? AofMove.AllIn : AofMove.Fold;
    }

    /// <summary>The top share of holes the seat's spot plays all in.</summary>
    public static double Share(AofBotView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var behind = view.ToActAfter.Length;
        if (view.AllIns == 0)
        {
            var open = OpenShare[Math.Min(behind, OpenShare.Length - 1)];
            return Depth(view) > DeepStackBlinds ? open * DeepOpenFactor : open;
        }

        var call = CallShare[Math.Min(view.AllIns, CallShare.Length - 1)] - (behind * CallBehindNarrowing);
        // Only against one all-in: against two, a pot that looks cheap is two hands to beat.
        if (view.AllIns == 1 && Cost(view) <= view.Pot * CheapCall)
        {
            call += CheapWidening;
        }

        return Math.Max(CallFloor, call);
    }

    // Facing an all-in: the hole's chance against as many holes as are still in, read down for the range a push shows, against the price.
    private static AofMove Expert(AofBotView view, IShuffleSource random)
    {
        var opponents = view.Seats.Count(s => s.Seat != view.Seat && !s.Folded);
        var chance = AofOdds.AtDeal(view.Mine, opponents, ExpertDraws, random) - (view.AllIns * ExpertRangePenalty);
        var cost = Cost(view);
        var price = (double)cost / (view.Pot + cost);
        return chance >= price ? AofMove.AllIn : AofMove.Fold;
    }

    // What calling costs: the most it can be asked for, less what the seat put in already.
    private static long Cost(AofBotView view)
    {
        var me = view.Me;
        var asked = view.Seats.Where(s => s.Seat != view.Seat && s.Action == AofAction.AllIn).Select(s => s.Committed).DefaultIfEmpty(0).Max();
        return Math.Max(0, Math.Min(me.Chips, asked) - me.Committed);
    }

    // The deepest stack the seat can lose to or win from, in big blinds.
    private static double Depth(AofBotView view)
    {
        var others = view.Seats.Where(s => s.Seat != view.Seat && !s.Folded).Select(s => s.Chips).DefaultIfEmpty(0).Max();
        return (double)Math.Min(view.Me.Chips, others) / view.BigBlind;
    }
}
