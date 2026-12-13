using System.Numerics;
using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>Deals and rounds as the tests set them up.</summary>
internal static class TestRounds
{
    /// <summary>The word a scripted move uses for a pass.</summary>
    public const string Pass = "pass";

    /// <summary>The word a scripted move uses for "Báo Sâm".</summary>
    public const string Declare = "declare";

    /// <summary>The word a scripted move uses for "Không Sâm".</summary>
    public const string Decline = "decline";

    // The cards that complete a hand, in an order that makes no instant win: one card a rank, never an ace or a two, the
    // queen or the ten left out of every run of ten, the colours mixed — the aces and the twos last.
    private static readonly int[] FillerRanks = [3, 5, 7, 9, 11, 13, 4, 6, 8, 10, 12];

    /// <summary>A deal for seats 0, 1, 2… with every hand written out in full.</summary>
    public static Deal DealOf(int firstSeat, params string[] hands) =>
        new(hands.Select((cards, seat) => new SeatHand(seat, Cards(cards))), firstSeat);

    /// <summary>
    /// A deal for seats 0, 1, 2… where each hand is given only the cards the test cares about; it is completed to ten
    /// with cards no hand names (<see cref="FillerRanks"/>), the lowest seat served first. For rounds whose point is a few
    /// cards.
    /// </summary>
    public static Deal DealWith(int firstSeat, params string[] namedCards) =>
        DealWith(firstSeat, [.. namedCards.Select((cards, seat) => (seat, cards))]);

    /// <summary>The same, for seats of any number.</summary>
    public static Deal DealWith(int firstSeat, params (int Seat, string Cards)[] namedCards)
    {
        var named = namedCards.OrderBy(n => n.Seat).Select(n => (n.Seat, Hand: Cards(n.Cards))).ToArray();
        var taken = named.Aggregate(CardSet.Empty, (all, n) => all.Union(n.Hand));
        var free = new Queue<Card>(Filler().Where(card => !taken.Contains(card)));
        var hands = new List<SeatHand>();
        foreach (var (seat, namedHand) in named)
        {
            var hand = namedHand;
            while (hand.Count < Deal.HandSize)
            {
                hand = hand.Union(CardSet.Of(free.Dequeue()));
            }

            hands.Add(new SeatHand(seat, hand));
        }

        return new Deal(hands, firstSeat);
    }

    public static Move Play(string cards) => Games.SamLoc.Move.Play(Cards(cards));

    /// <summary>The round of a deal that has no instant win, under <paramref name="rules"/> (Sunwin's when none): these rounds are about play.</summary>
    public static SamLocRoundState Started(Deal deal, SamLocRules? rules = null)
    {
        var start = Round.Start(deal, rules ?? FoursOnlyRules.Rules);
        Assert.True(start.State.Phase == RoundPhase.Declaring, $"The deal wins at once: {start.State.Outcome?.InstantWin}.");
        return start.State;
    }

    /// <summary>The round of a deal, nobody declaring: the play started.</summary>
    public static SamLocRoundState Playing(Deal deal, SamLocRules? rules = null) => Round.OpenPlay(Started(deal, rules)).State;

    /// <summary>A move as a client sends it: card codes for a play, <see cref="Pass"/>, <see cref="Declare"/> or <see cref="Decline"/>.</summary>
    public static MoveResult Move(this SamLocRoundState state, int seat, string move) => move switch
    {
        Pass => Round.Pass(state, seat),
        Declare => Round.Answer(state, seat, declare: true),
        Decline => Round.Answer(state, seat, declare: false),
        _ => Round.Play(state, seat, Codes(move)),
    };

    /// <summary>The state after these moves, each of which must be accepted.</summary>
    public static SamLocRoundState After(this SamLocRoundState state, params (int Seat, string Move)[] moves)
    {
        foreach (var (seat, move) in moves)
        {
            var result = state.Move(seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: refused with {result.Refusal}");
            state = result.State;
        }

        return state;
    }

    /// <summary>The play started on this state.</summary>
    public static SamLocRoundState Opened(this SamLocRoundState state) => Round.OpenPlay(state).State;

    private static IEnumerable<Card> Filler()
    {
        for (var pass = 0; pass < Card.SuitCount; pass++)
        {
            for (var i = 0; i < FillerRanks.Length; i++)
            {
                yield return Card.Of(FillerRanks[i], (Suit)((i + pass) % Card.SuitCount));
            }
        }

        // Only a table of five takes these, and then six of them at most: four aces and two twos win nothing.
        foreach (var rank in new[] { Card.AceRank, Card.TwoRank })
        {
            for (var suit = 0; suit < Card.SuitCount; suit++)
            {
                yield return Card.Of(rank, (Suit)suit);
            }
        }
    }
}

/// <summary>Moves made at random for whole-round tests.</summary>
internal static class RandomRounds
{
    /// <summary>
    /// Every play the rules take from the seat to act, found by offering every subset of its hand: deliberately dumb, so
    /// that it shares no shortcut with the rules.
    /// </summary>
    public static List<CardSet> LegalPlays(SamLocRoundState state)
    {
        var seat = state.TurnSeat ?? throw new InvalidOperationException("Nobody is to act.");
        var cards = state.HandOf(seat).ToArray();
        var subsets = new CardSet[1 << cards.Length];
        var plays = new List<CardSet>();
        for (var mask = 1; mask < subsets.Length; mask++)
        {
            var subset = subsets[mask & (mask - 1)].Union(CardSet.Of(cards[BitOperations.TrailingZeroCount(mask)]));
            subsets[mask] = subset;
            if (Round.Check(state, seat, Games.SamLoc.Move.Play(subset)) is null)
            {
                plays.Add(subset);
            }
        }

        return plays;
    }

    /// <summary>One move for the seat to act: the timeout move one time in ten, else a pass or any legal play.</summary>
    public static Move Choose(SamLocRoundState state, Random random, out bool timedOut)
    {
        timedOut = random.Next(10) == 0;
        if (timedOut)
        {
            return Round.TimeoutMove(state);
        }

        var plays = LegalPlays(state);
        return state.OnTable is not null && (plays.Count == 0 || random.Next(100) < 35)
            ? Games.SamLoc.Move.Pass
            : Games.SamLoc.Move.Play(plays[random.Next(plays.Count)]);
    }
}
