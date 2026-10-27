using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.SamLoc;
using MessagePack;
using Platform.GameHost.Tables;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// Cards as a test writes them: a rank (3…10, J, Q, K, A, 2) and a suit letter (s ♠, c ♣, d ♦, h ♥), separated by
/// spaces — "3s 10h Jd 2c". The wire's own numbers are pinned elsewhere (Games.SamLoc.Tests, against the client's table
/// of codes); this notation only makes a round readable.
/// </summary>
internal static class TestCards
{
    private static readonly string[] Ranks = ["3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A", "2"];

    // The cards that complete a hand, in an order that makes no instant win: one card a rank, never an ace or a two, the
    // queen or the ten left out of every run of ten, the colours mixed — the aces and the twos last (as Games.SamLoc.Tests).
    private static readonly int[] FillerRanks = [3, 5, 7, 9, 11, 13, 4, 6, 8, 10, 12];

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

    /// <summary>The body of a 705 that plays these cards, in the order written: whole numbers as a decoded frame holds them.</summary>
    public static JsonObject Play(string cards) => Play(Codes(cards));

    public static JsonObject Play(IEnumerable<int> codes) =>
        new() { ["cmd"] = SamLocWire.Play, ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode?)JsonValue.Create((long)code))]) };

    /// <summary>The body of a 706.</summary>
    public static JsonObject Pass() => new() { ["cmd"] = SamLocWire.Pass };

    /// <summary>The body of a 704: "Báo Sâm" or "Không Sâm".</summary>
    public static JsonObject Answer(bool declare) => new() { ["cmd"] = SamLocWire.Declare, ["ib"] = declare };

    /// <summary>A deal for seats 0, 1, 2… with every hand written out in full.</summary>
    public static Deal DealOf(int firstSeat, params string[] hands) => new(hands.Select((cards, seat) => new SeatHand(seat, Cards(cards))), firstSeat);

    /// <summary>A deal for seats 0, 1, 2… where each hand is given only the cards the test cares about (see the other overload).</summary>
    public static Deal DealWith(int firstSeat, params string[] named) => DealWith(firstSeat, [.. named.Select((cards, seat) => (seat, cards))]);

    /// <summary>
    /// A deal in which each seat is given only the cards the test cares about; it is completed to ten with cards no hand
    /// names (<see cref="FillerRanks"/>), the lowest seat served first. A deal that would win at once is refused: these
    /// rounds are about play (a test that wants an instant win writes the hands out, <see cref="DealOf"/>).
    /// </summary>
    public static Deal DealWith(int firstSeat, params (int Seat, string Cards)[] named)
    {
        var wanted = named.OrderBy(hand => hand.Seat).Select(hand => (hand.Seat, Hand: Cards(hand.Cards))).ToArray();
        var taken = wanted.Aggregate(CardSet.Empty, (all, hand) => all.Union(hand.Hand));
        var free = new Queue<Card>(Filler().Where(card => !taken.Contains(card)));
        var hands = new List<SeatHand>();
        foreach (var (seat, cards) in wanted)
        {
            var hand = cards;
            while (hand.Count < Deal.HandSize)
            {
                hand = hand.Union(CardSet.Of(free.Dequeue()));
            }

            hands.Add(new SeatHand(seat, hand));
        }

        var deal = new Deal(hands, firstSeat);
        Assert.True(InstantWins.Winner(deal) is null, "The deal wins at once.");
        return deal;
    }

    /// <summary>A deal of these seats drawn from <paramref name="random"/>: the test's own shuffle, never the game's.</summary>
    public static Deal RandomDeal(Random random, IReadOnlyList<int> seats)
    {
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToArray();
        random.Shuffle(deck);
        var ordered = seats.Order().ToArray();
        return new Deal(
            ordered.Select((seat, index) => new SeatHand(seat, CardSet.Of(deck.AsSpan(index * Deal.HandSize, Deal.HandSize)))),
            ordered[random.Next(ordered.Length)]);
    }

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
            if (Round.Check(state, seat, Move.Play(subset)) is null)
            {
                plays.Add(subset);
            }
        }

        return plays;
    }

    private static IEnumerable<Card> Filler()
    {
        for (var pass = 0; pass < Card.SuitCount; pass++)
        {
            for (var i = 0; i < FillerRanks.Length; i++)
            {
                yield return Card.Of(FillerRanks[i], (Suit)((i + pass) % Card.SuitCount));
            }
        }

        foreach (var rank in new[] { Card.AceRank, Card.TwoRank })
        {
            for (var suit = 0; suit < Card.SuitCount; suit++)
            {
                yield return Card.Of(rank, (Suit)suit);
            }
        }
    }
}

/// <summary>
/// The frame's source of chance as a test writes it: it makes the rules' shuffle deal exactly the deals planned, in
/// order. The shuffle fills the deck from its last place down with the card it draws, so each answer is where the card
/// wanted at that place lies at that moment; the last answer of a deal is the place of the deal's first seat among the
/// seats dealt in (the game uses it unless the previous winner is dealt in). A draw that was not planned throws: a game
/// that asks chance for more than its deal is found out.
/// </summary>
internal sealed class DealingSource : IRandomSource
{
    private readonly Queue<(int Answer, int Bound)> _answers = new();

    public DealingSource()
    {
    }

    public DealingSource(Deal first) => Plan(first);

    /// <summary>The numbers planned and not drawn yet.</summary>
    public int Left => _answers.Count;

    /// <summary>The next deal the shuffle will make: these hands for these seats, this seat to lead.</summary>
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

        return planned.Answer;
    }
}

/// <summary>What a test's table is: who sits where, and what a round is dealt from.</summary>
internal static class TestTables
{
    /// <summary>The player a test puts at a seat: 1001 at seat 0, 1002 at seat 1… — above every card code (0…51).</summary>
    public static long PlayerAt(int seat) => 1001 + seat;

    public static string Uid(int seat) => PlayerAt(seat).ToString(CultureInfo.InvariantCulture);

    /// <summary>The request the frame would hand the game for these seats, with what the game remembered of the table's last round.</summary>
    public static DealRequest Request(long stake, object? memory, params int[] seats) =>
        new([.. seats.Order().Select(seat => new DealtSeat(seat, PlayerAt(seat)))], stake, memory);

    public static DealRequest Request(Deal deal, long stake = 1_000, object? memory = null) =>
        Request(stake, memory, [.. deal.Hands.Select(hand => hand.Seat)]);

    /// <summary>The settlement's rows as a table would hand them back: every seat of the deal, its net, and a balance.</summary>
    public static ImmutableArray<SeatPayout> Paid(RoundEnd end, long balanceBefore = 500_000) =>
        [.. end.Seats.Select(seat => new SeatPayout(seat.Seat, seat.Net, balanceBefore + seat.Net))];
}

/// <summary>
/// The hidden-card scan of the bytes a socket was sent (docs/THIET-KE-P6.md V1, scanner a) at a Sâm table. It reads no
/// frame's type and no C# type at all: each recorded frame is decoded from its own bytes — the MessagePack ones by the
/// MessagePack library, the JSON ones by System.Text.Json, neither by the platform's codec — and every whole number from
/// 0 to 51 that stands in ANY array inside it is taken for a card. (Player ids in a test are above 1,000, and a frame
/// carries them as text.)
/// </summary>
internal static class CardScan
{
    /// <summary>
    /// The cards the frame shows, read from both of its encodings (they must show the same). Null for the frame of a
    /// result (cmd 701), which may show every card.
    /// </summary>
    public static CardSet? CardsShown(byte[] messagePack, byte[] json, string where)
    {
        using var fromMessagePack = JsonDocument.Parse(MessagePackSerializer.ConvertToJson(messagePack));
        using var fromJson = JsonDocument.Parse(json);
        var first = CardsShown(fromMessagePack.RootElement, where);
        var second = CardsShown(fromJson.RootElement, where);
        Assert.True(first == second, $"{where}: the two encodings of a frame show different cards");
        return first;
    }

    private static CardSet? CardsShown(JsonElement frame, string where)
    {
        Assert.True(frame.ValueKind == JsonValueKind.Array && frame.GetArrayLength() >= 2, $"{where}: a frame is an array");
        var cards = CardSet.Empty;
        if (frame[0].GetInt64() != TableWire.ExtensionResponse)
        {
            // The answers to JoinRoom and LeaveRoom: plain values, nothing that could hold a card.
            Assert.All(frame.EnumerateArray(), item => Assert.True(item.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object), $"{where}: a join or leave answer holds a list"));
            return cards;
        }

        var payload = frame[1];
        if (payload.TryGetProperty("cmd", out var cmd) && cmd.ValueKind == JsonValueKind.Number && cmd.GetInt64() == SamLocWire.Finish)
        {
            return null;
        }

        Collect(payload, insideArray: false, ref cards, where);
        return cards;
    }

    private static void Collect(JsonElement element, bool insideArray, ref CardSet cards, string where)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value, insideArray: false, ref cards, where);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, insideArray: true, ref cards, where);
                }

                break;
            case JsonValueKind.Number when insideArray:
                var number = element.GetDouble();
                if (number == Math.Floor(number) && number is >= 0 and < Card.DeckSize)
                {
                    var card = CardSet.Of(new Card((int)number));
                    Assert.False(cards.Overlaps(card), $"{where}: a frame shows a card twice");
                    cards = cards.Union(card);
                }

                break;
            default:
                break;
        }
    }
}
