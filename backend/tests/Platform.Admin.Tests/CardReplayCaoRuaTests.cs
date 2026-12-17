using System.Collections.Immutable;
using System.Globalization;
using Games.CaoRua;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Cào Rùa round (<see cref="CardReplays"/>; game 604, one version: the family's rules — contract
/// docs/cong/go88/HOP-DONG-CAO-RUA.md §16 R8): the deal, every card a seat turned over ("Lật") one a step, then the draws after a tie
/// ("Rút thêm"), a round of draws at a time, as the rules make them of the deal; the rules playing the reveals again. A record the
/// rules refuse is told as such.
/// </summary>
public sealed class CardReplayCaoRuaTests
{
    private const short CaoRua = 604;

    // Seats 0 and 1 at 9, seat 2 at 7. The tie draws Q♣ and 10♥ — 0 and 0, tied again —, then 4♦ and 6♠: seat 1 wins.
    private static readonly Deal TiedTwice = DealOf([(0, "9s 8c 2d"), (1, "As 3h 5c"), (2, "Kd 10s 7h")], stockFirst: "Qc 10h 4d 6s");

    // Seat 0 drags 8♣ over, then "Lật tất cả" turns its other two; seat 1 turns all three at once; seat 2 turns nothing — the round
    // ended on its clock, and the result showed seat 2's cards: no step of its own.
    private static readonly (int Seat, string Card)[] Turned = [(0, "8c"), (0, "9s"), (0, "2d"), (1, "As"), (1, "3h"), (1, "5c")];

    [Fact]
    public void A_settled_round_plays_again_its_cards_turned_one_a_step_then_the_draws_of_each_tie()
    {
        var record = new RoundTranscript(TiedTwice, [.. Turned.Select(step => new RecordedReveal(step.Seat, C(step.Card)))]);
        var replay = Assert.IsType<CardReplay>(CardReplays.Of(CaoRua, RoundTranscript.Format, record.Encode(), "{}"));

        Assert.True(replay.Replayed, replay.Problem);
        Assert.Equal([0, 1, 2], replay.Deal.Select(seat => seat.Seat));
        Assert.Equal(Codes("9s 8c 2d"), replay.Deal[0].Cards);
        Assert.Equal(Codes("Kd 10s 7h"), replay.Deal[2].Cards);
        Assert.Null(replay.FirstSeat);
        Assert.Empty(replay.Board);

        (int Seat, string Kind, string Card, int Street)[] expected =
        [
            .. Turned.Select(step => (step.Seat, "flip", step.Card, 0)),
            (0, "extraDraw", "Qc", 1), (1, "extraDraw", "10h", 1),
            (0, "extraDraw", "4d", 2), (1, "extraDraw", "6s", 2),
        ];
        Assert.Equal(
            expected.Select(step => (step.Seat, step.Kind, C(step.Card).Code, false, (int?)step.Street)),
            replay.Steps.Select(step => (step.Seat!.Value, step.Kind, Assert.Single(step.Cards), step.Machine, step.Street)));

        // No tie, no draw: a round of cards turned and nothing else — and one where nobody turned a card is the deal alone.
        var plain = DealOf([(0, "9s 8c 2d"), (1, "Kd 10s 7h")]);
        var nothingTurned = Assert.IsType<CardReplay>(CardReplays.Of(CaoRua, RoundTranscript.Format, new RoundTranscript(plain).Encode(), "{}"));
        Assert.True(nothingTurned.Replayed, nothingTurned.Problem);
        Assert.Empty(nothingTurned.Steps);
    }

    [Fact]
    public void A_record_the_rules_refuse_is_told_as_such()
    {
        // A card that is not the seat's.
        var notItsCard = new RoundTranscript(TiedTwice, [new RecordedReveal(0, C("8c")), new RecordedReveal(1, C("Kd"))]);
        var refused = Assert.IsType<CardReplay>(CardReplays.Of(CaoRua, RoundTranscript.Format, notItsCard.Encode(), "{}"));
        Assert.False(refused.Replayed);
        Assert.Contains("refused by the rules", refused.Problem, StringComparison.Ordinal);

        // A card turned twice: a reveal records only what it turned.
        var twice = new RoundTranscript(TiedTwice, [new RecordedReveal(0, C("8c")), new RecordedReveal(0, C("8c"))]);
        var again = Assert.IsType<CardReplay>(CardReplays.Of(CaoRua, RoundTranscript.Format, twice.Encode(), "{}"));
        Assert.False(again.Replayed);
        Assert.Contains("was turned over already", again.Problem, StringComparison.Ordinal);

        // A record of another format does not read at all.
        var unread = Assert.IsType<CardReplay>(CardReplays.Of(CaoRua, 2, new RoundTranscript(TiedTwice).Encode(), "{}"));
        Assert.False(unread.Replayed);
        Assert.Empty(unread.Deal);
        Assert.StartsWith("Bản chép ván không đọc được", unread.Problem, StringComparison.Ordinal);
    }

    // A deal of chosen hands, by ascending seat; the stock starts with the cards a tie draws first and goes on by ascending code.
    private static Deal DealOf(IReadOnlyList<(int Seat, string Cards)> hands, string stockFirst = "")
    {
        var seats = hands.Select(hand => new SeatHand(hand.Seat, [.. Hand(hand.Cards)])).ToArray();
        var first = Hand(stockFirst);
        var used = seats.SelectMany(seat => seat.Cards).Concat(first).Select(card => card.Code).ToHashSet();
        return new Deal(seats, first.Concat(Enumerable.Range(0, Card.DeckSize).Where(code => !used.Contains(code)).Select(code => new Card(code))));
    }

    private static ImmutableArray<int> Codes(string text) => [.. Hand(text).Select(card => card.Code)];

    private static IEnumerable<Card> Hand(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C);

    // A face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥).
    private static Card C(string text)
    {
        var face = text[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => Card.JackFace,
            "Q" => Card.QueenFace,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        return Card.Of(face, (Suit)"scdh".IndexOf(text[^1], StringComparison.Ordinal));
    }
}
