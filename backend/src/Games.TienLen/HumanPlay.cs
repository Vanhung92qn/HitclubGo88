using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// The temperament of ONE bot, the same every time it sits down: how much its hand of the moment moves it, how fond it is of a
/// run, how readily it keeps its cards back. By its id alone, so that a bot stays who it is and two bots differ.
/// </summary>
/// <param name="Whim">How far a move's worth wanders from one decision to the next: 0.5 to 1.5.</param>
/// <param name="LikesRuns">How gladly it plays a run early: 0 to 1.</param>
/// <param name="Holds">How readily it lets a trick go rather than spend on it: 0 to 1.</param>
public readonly record struct PlayStyle(double Whim, double LikesRuns, double Holds)
{
    // Multiples that spread consecutive ids evenly over each trait (the plastic number's powers, independent of each other).
    private const double First = 0.7548776662466927;
    private const double Second = 0.5698402909980532;
    private const double Third = 0.6180339887498949;

    public static PlayStyle Of(long playerId)
    {
        var id = Math.Abs((double)playerId);
        return new PlayStyle(0.5 + Fraction(id * First), Fraction(id * Second), Fraction(id * Third));
    }

    private static double Fraction(double value) => value - Math.Floor(value);
}

/// <summary>
/// What a person would think of playing, by what a person can see (docs/THIET-KE-BOT-GAME-BAI.md §4.10; the owner 2026-11-01: "chạy bài
/// lẻ bài nhớp trước, cân đối giữ bài, có nên bắt hay không, chạy bài nhỏ trước dần dần mới tới lớn, cần thì xé sảnh"): the hand
/// read as its groups and its junk; the junk and the low cards go first, the runs later, the twos and the bombs last; a trick is
/// caught with what the hand can spare, let go when catching it would cost too much, and caught at any price when somebody is
/// about to go out. Only cards a person sees go in: this hand, the table, how many cards each seat holds. What the other hands
/// hold is <see cref="SightSearch"/>'s to weigh, afterwards. A few moves come out, the most natural first; each decision's worth
/// wanders a little, so that a bot is not a formula.
/// </summary>
public static class HumanPlay
{
    /// <summary>The moves that come out at the most.</summary>
    public const int MostProposals = 3;

    // Holding this many cards a seat still has a plan to play by; holding this few it is at the end of its hand.
    private const int LongHand = 9;
    private const int ShortHand = 5;

    // A seat with this few cards is about to go out, and one with this few may be: "bắt" whatever it takes.
    private const int NearlyOut = 2;
    private const int GettingOut = 3;

    private const int NeverPlayedDangerAt = 3;

    // The worth of a lead: junk is what a lead is for; low cards before high; what breaks a group costs; length waits.
    private const double JunkWorth = 30;
    private const double HoldsTheLowestCard = 20;
    private const double PerLowRank = 3;
    private const double PerTopRank = 1.5;
    private const double PerBrokenTurn = 18;
    private const double ShortRunEarly = 10;
    private const double LongRunEarly = 26;
    private const double LongRunMidway = 12;
    private const double LikingARun = 14;
    private const double TwoOrBombLong = 60;
    private const double TwoOrBombShort = 20;
    private const double HighSingleLong = 12;
    private const double PerTurnLeftAtTheEnd = 10;
    private const double SingleToOneCard = 50;
    private const double PerRankToOneCard = 8;
    private const double GroupToOneCard = 20;
    private const double PairToTwoCards = 15;

    // The worth of a catch: what the hand can spare is worth catching with; a two is kept, a high card kept for later.
    private const double CatchWorth = 30;
    private const double CatchPerBrokenTurn = 20;
    private const double CatchPerRankOver = 2;
    private const double CatchPerTopRank = 1;
    private const double TwoOnALowCard = 45;
    private const double TwoOnAnAce = 15;
    private const double HighCardEarly = 10;
    private const double ChopWorth = 30;
    private const double SomebodyGoingOut = 25;
    private const double MustNotBeCaughtHolding = 40;

    // The worth of letting it go.
    private const double PassEarly = 8;
    private const double PassByTemper = 10;
    private const double PassWhenSomebodyGoingOut = 40;
    private const double PassWhenItsPlayerGetsOut = 15;

    // How far a move's worth wanders, by the bot's whim.
    private const double Wander = 7;

    private const int AceOrder = Card.AceRank - Card.LowestRank;
    private const int KingOrder = AceOrder - 1;

    /// <summary>The moves a person holding <paramref name="hand"/> would think of, the most natural first: at least one.</summary>
    /// <param name="othersLeft">How many cards each other seat holds, by anyone's count.</param>
    /// <param name="onTableByLeft">How many cards the seat that played <paramref name="onTable"/> holds; null with no play on the table.</param>
    /// <param name="rules">The rules of the round: the moves are among its plays.</param>
    public static ImmutableArray<Move> Propose(CardSet hand, Combination? onTable, ImmutableArray<int> othersLeft, int? onTableByLeft, PlayStyle style, IShuffleSource random, TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(rules);
        if (hand.IsEmpty)
        {
            throw new ArgumentException("A seat with no card left has no move to make.", nameof(hand));
        }

        var analysis = new HandAnalysis(hand, rules);
        var legal = analysis.Legal(onTable).ToList();
        if (legal.Find(play => play.Length == hand.Count) is { } finish)
        {
            return [Move.Play(finish.Cards)];
        }

        if (legal.Count == 0)
        {
            return [Move.Pass];
        }

        var read = new Reading(hand, analysis, othersLeft, onTableByLeft, style);
        var worths = new List<(Move Move, double Worth)>();
        foreach (var play in OfEachShape(legal))
        {
            var worth = onTable is null ? Lead(play, read) : Catch(play, onTable, read);
            worths.Add((Move.Play(play.Cards), worth + Wandering(style, random)));
        }

        if (onTable is not null)
        {
            worths.Add((Move.Pass, LetGo(read) + Wandering(style, random)));
        }

        return [.. worths.OrderByDescending(move => move.Worth).Take(MostProposals).Select(move => move.Move)];
    }

    // What a seat reads off its hand and the table once, for every play.
    private sealed record Reading(CardSet Hand, HandAnalysis Analysis, ImmutableArray<int> OthersLeft, int? OnTableByLeft, PlayStyle Style)
    {
        public int Turns { get; } = Analysis.Turns;

        public bool OneCardSomewhere { get; } = OthersLeft.Contains(1);

        public bool TwoCardsSomewhere { get; } = OthersLeft.Contains(2);

        public bool SomebodyGoingOut { get; } = OthersLeft.Any(left => left <= NearlyOut);

        public bool MayBeCaughtHolding { get; } = Hand.Count == Deal.HandSize && OthersLeft.Any(left => left <= NeverPlayedDangerAt);

        /// <summary>How many more turns the play leaves than the plan the hand was read by: 0 for a play the plan holds.</summary>
        public int Broken(Combination play) => Analysis.TurnsAfter(play.Cards) - (Turns - 1);
    }

    // Of the plays of one shape and the same ranks, the one that spends the lowest suits: a person does not weigh which three it is.
    private static IEnumerable<Combination> OfEachShape(List<Combination> legal) =>
        legal.GroupBy(play => (play.Kind, play.Length, play.Cards.LowestRank, play.Cards.HighestRank)).Select(same => same.MinBy(play => play.Top)!);

    private static double Lead(Combination play, Reading read)
    {
        var low = play.Cards.LowestRank - Card.LowestRank;
        var top = play.Cards.HighestRank - Card.LowestRank;
        var count = read.Hand.Count;
        var broken = read.Broken(play);
        var worth = -(low * PerLowRank) - (top * PerTopRank) - (broken * PerBrokenTurn);
        if (play.Kind == CombinationKind.SingleCard && broken == 0)
        {
            worth += JunkWorth;
        }

        if (play.Cards.Contains(read.Hand.Lowest))
        {
            worth += HoldsTheLowestCard;
        }

        if (play.Kind == CombinationKind.Straight)
        {
            worth += read.Style.LikesRuns * LikingARun;
            worth -= play.Length >= 5
                ? (count >= LongHand ? LongRunEarly : count > ShortHand ? LongRunMidway : 0)
                : (count >= LongHand ? ShortRunEarly : 0);
        }

        if (play.IsBomb || play.Top.IsTwo)
        {
            worth -= count > ShortHand ? TwoOrBombLong : TwoOrBombShort;
        }
        else if (play.Kind == CombinationKind.SingleCard && top >= KingOrder && count > ShortHand)
        {
            worth -= HighSingleLong;
        }

        if (count <= ShortHand)
        {
            worth -= read.Analysis.TurnsAfter(play.Cards) * PerTurnLeftAtTheEnd;
        }

        // A seat holding one card answers a single and nothing else: a group goes first, and of the singles only height counts.
        if (read.OneCardSomewhere)
        {
            if (play.Kind == CombinationKind.SingleCard)
            {
                return (top * PerRankToOneCard) - SingleToOneCard;
            }

            worth += GroupToOneCard;
        }

        // One holding two answers a pair.
        return read.TwoCardsSomewhere && play.Kind == CombinationKind.Pair ? worth - PairToTwoCards : worth;
    }

    private static double Catch(Combination play, Combination onTable, Reading read)
    {
        var top = play.Cards.HighestRank - Card.LowestRank;
        var count = read.Hand.Count;
        var worth = CatchWorth - (read.Broken(play) * CatchPerBrokenTurn) - (top * CatchPerTopRank)
            - ((play.Cards.HighestRank - onTable.Cards.HighestRank) * CatchPerRankOver);
        if (play.IsBomb)
        {
            // A bomb goes on a table only to chop: the chopped seat pays for it.
            worth += ChopWorth;
        }
        else if (play.Top.IsTwo && !read.SomebodyGoingOut && count >= ShortHand)
        {
            worth -= onTable.Cards.HighestRank >= Card.AceRank ? TwoOnAnAce : TwoOnALowCard;
        }
        else if (top >= KingOrder && count >= LongHand)
        {
            worth -= HighCardEarly;
        }

        if (read.SomebodyGoingOut || read.OnTableByLeft <= NearlyOut)
        {
            worth += SomebodyGoingOut;
        }

        return read.MayBeCaughtHolding ? worth + MustNotBeCaughtHolding : worth;
    }

    private static double LetGo(Reading read)
    {
        var worth = read.Style.Holds * PassByTemper;
        if (read.Hand.Count >= LongHand)
        {
            worth += PassEarly;
        }

        if (read.SomebodyGoingOut || read.MayBeCaughtHolding)
        {
            worth -= PassWhenSomebodyGoingOut;
        }
        else if (read.OnTableByLeft <= GettingOut)
        {
            worth -= PassWhenItsPlayerGetsOut;
        }

        return worth;
    }

    private static double Wandering(PlayStyle style, IShuffleSource random) => ((random.NextBelow(2_001) / 1_000.0) - 1) * Wander * style.Whim;
}
