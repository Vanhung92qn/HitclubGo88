using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// Cards as a test writes them: a rank (3…10, J, Q, K, A, 2) and a suit letter (s ♠, c ♣, d ♦, h ♥), separated by
/// spaces — "3s 10h Jd 2c". The wire's own numbers are pinned elsewhere (Games.TienLen.Tests.CardTests, against the
/// client's table of codes); this notation only makes a round readable.
/// </summary>
internal static class TestCards
{
    private static readonly string[] Ranks = ["3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A", "2"];

    public static Card CardOf(string text)
    {
        var rank = Array.IndexOf(Ranks, text[..^1]);
        var suit = "scdh".IndexOf(text[^1], StringComparison.Ordinal);
        Assert.True(rank >= 0 && suit >= 0, $"'{text}' is not a card.");
        return Card.Of(Card.LowestRank + rank, (Suit)suit);
    }

    public static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(CardOf)]);

    /// <summary>The wire's codes of these cards, in the order written.</summary>
    public static int[] Codes(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(card => CardOf(card).Code)];

    /// <summary>The wire's codes of a set of cards, the weakest card first: the order every frame carries them in.</summary>
    public static int[] Codes(CardSet cards) => [.. cards.Select(card => card.Code)];

    /// <summary>The codes as a frame's text has them: <c>[8,12,16]</c>.</summary>
    public static string Wire(CardSet cards) => $"[{string.Join(',', Codes(cards).Select(code => code.ToString(CultureInfo.InvariantCulture)))}]";

    public static string Wire(string cards) => Wire(Cards(cards));

    /// <summary>The body of a 253 that plays these cards, in the order written: whole numbers as a decoded frame holds them.</summary>
    public static JsonObject Play(string cards) => Play(Codes(cards));

    public static JsonObject Play(IEnumerable<int> codes) =>
        new() { ["cmd"] = TienLenWire.Play, ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode?)JsonValue.Create((long)code))]) };

    /// <summary>The body of a 254.</summary>
    public static JsonObject Pass() => new() { ["cmd"] = TienLenWire.Pass };

    /// <summary>
    /// A deal in which each seat is given only the cards the test cares about. Every hand is completed to thirteen with
    /// cards that make nothing of it: one card a rank, of the ranks the test did not name first, the suits taken in
    /// turn, and one rank between the four and the ace left out — so the cards added bring no pair to speak of, no run
    /// of every rank and no hand of one colour: no instant win that the test did not write itself.
    /// </summary>
    public static Deal DealWith(int firstSeat, params (int Seat, string Cards)[] named)
    {
        var wanted = named.OrderBy(hand => hand.Seat).Select(hand => (hand.Seat, Hand: Cards(hand.Cards))).ToArray();
        var free = wanted.Aggregate(CardSet.FullDeck, (deck, hand) => deck.Except(hand.Hand));
        var hands = new List<SeatHand>();
        for (var index = 0; index < wanted.Length; index++)
        {
            var (seat, hand) = wanted[index];
            var namedRanks = hand.Select(card => card.Rank).ToHashSet();
            var leftOut = Enumerable.Range(Card.LowestRank + 1, Card.AceRank - Card.LowestRank).First(rank => !namedRanks.Contains(rank));
            int[] ranks = [.. Enumerable.Range(Card.LowestRank, Card.RankCount).Where(rank => rank != leftOut).OrderBy(namedRanks.Contains)];
            while (hand.Count < Deal.HandSize)
            {
                var before = hand.Count;
                foreach (var rank in ranks)
                {
                    var suits = Enumerable.Range(0, Card.SuitCount).Select(turn => Card.Of(rank, (Suit)((index + hand.Count + turn) % Card.SuitCount)));
                    if (hand.Count < Deal.HandSize && suits.Where(free.Contains).Select(card => (Card?)card).FirstOrDefault() is { } card)
                    {
                        hand = hand.Union(CardSet.Of(card));
                        free = free.Except(CardSet.Of(card));
                    }
                }

                Assert.True(hand.Count > before, "No card is left to complete a hand with.");
            }

            hands.Add(new SeatHand(seat, hand));
        }

        return new Deal(hands, firstSeat);
    }

    /// <summary>A deal for seats 0, 1, 2… with every hand written out in full.</summary>
    public static Deal DealOf(int firstSeat, params string[] hands) => new(hands.Select((cards, seat) => new SeatHand(seat, Cards(cards))), firstSeat);
}

/// <summary>
/// The frame's source of chance as a test writes it: it makes the rules' shuffle deal exactly the deals planned, in
/// order. The shuffle fills the deck from its last place down with the card it draws, so each answer is where the card
/// wanted at that place lies at that moment; the last answer of a deal is the place of the seat that plays first among
/// the seats dealt in. A draw that was not planned throws: a game that asks chance for more than its deal is found out.
/// </summary>
internal sealed class DealingSource : IRandomSource
{
    private readonly Queue<(int Answer, int Bound)> _answers = new();

    /// <summary>How many numbers were drawn so far.</summary>
    public int Drawn { get; private set; }

    /// <summary>The numbers planned and not drawn yet.</summary>
    public int Left => _answers.Count;

    public DealingSource()
    {
    }

    public DealingSource(Deal first) => Plan(first);

    /// <summary>The next deal the shuffle will make: these hands for these seats, this seat to play first.</summary>
    public void Plan(Deal deal)
    {
        List<int> wanted = [.. deal.Hands.SelectMany(hand => hand.Hand).Select(card => card.Code)];
        wanted.AddRange(Enumerable.Range(0, Card.DeckSize).Except(wanted).ToList());

        List<int> deck = [.. Enumerable.Range(0, Card.DeckSize)];
        for (var last = deck.Count - 1; last > 0; last--)
        {
            var at = deck.IndexOf(wanted[last], 0, last + 1);
            _answers.Enqueue((at, last + 1));
            (deck[last], deck[at]) = (deck[at], deck[last]);
        }

        _answers.Enqueue((deal.Hands.IndexOf(deal.Hands.Single(hand => hand.Seat == deal.FirstSeat)), deal.Hands.Length));
    }

    public int NextBelow(int exclusiveUpperBound)
    {
        if (!_answers.TryDequeue(out var planned))
        {
            throw new InvalidOperationException("A number was drawn that no deal of the test planned.");
        }

        if (planned.Bound != exclusiveUpperBound)
        {
            throw new InvalidOperationException($"A number below {exclusiveUpperBound} was drawn where the planned deal draws one below {planned.Bound}.");
        }

        Drawn++;
        return planned.Answer;
    }
}

/// <summary>What a test's table is: who sits where, and what a round is dealt from.</summary>
internal static class TestTables
{
    /// <summary>The player a test puts at a seat: 1001 at seat 0, 1002 at seat 1… — above every card code (0…51).</summary>
    public static long PlayerAt(int seat) => 1001 + seat;

    public static string Uid(int seat) => PlayerAt(seat).ToString(CultureInfo.InvariantCulture);

    /// <summary>The request the frame would hand the game for these seats.</summary>
    /// <param name="opening">The table's first round: no memory yet.</param>
    public static DealRequest Request(long stake, bool opening, params int[] seats) =>
        new([.. seats.Order().Select(seat => new DealtSeat(seat, PlayerAt(seat)))], stake, opening ? null : "a round was dealt here");

    public static DealRequest Request(Deal deal, long stake = 1_000, bool opening = false) =>
        Request(stake, opening, [.. deal.Hands.Select(hand => hand.Seat)]);

    /// <summary>The settlement's rows as a table would hand them back: every seat of the deal, its net, and a balance.</summary>
    public static ImmutableArray<SeatPayout> Paid(RoundEnd end, long balanceBefore = 500_000) =>
        [.. end.Seats.Select(seat => new SeatPayout(seat.Seat, seat.Net, balanceBefore + seat.Net))];
}
