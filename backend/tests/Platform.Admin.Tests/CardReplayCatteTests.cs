using System.Globalization;
using Games.Catte;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Catte round (<see cref="CardReplays"/>; game 603, one version: the family's rules): the deal, one card a
/// step — face up a play, face down a "thiệp" (<c>down</c>) —, the machine's moves marked, and the rules playing it all again; a
/// record the rules refuse is told as such.
/// </summary>
public sealed class CardReplayCatteTests
{
    private const short Catte = 603;

    // Seat 0 leads. Round 1: K♠, A♠ wins, seat 2's time runs out — its lowest card face down, 2♦. Round 2: 10♥, 3♦ down, J♥ wins.
    // Round 3: 9♣, Q♣ wins, 4♦ down. Round 4: 8♠, 5♦ down, Q♠ wins — seat 2 is shut out. Round 5: 7♥, 9♥. Round 6 is the machine's.
    private static readonly Deal ThreeSeats = new(
        [new SeatHand(0, Cards("Ks Jh 9c Qs 7h Ac")), new SeatHand(1, Cards("As 10h Qc 8s 9h 2c")), new SeatHand(2, Cards("2d 3d 4d 5d Ad Ah"))],
        firstSeat: 0);

    private static readonly (int Seat, string Card, bool Up, bool Machine)[] Played =
    [
        (0, "Ks", true, false), (1, "As", true, false), (2, "2d", false, true),
        (1, "10h", true, false), (2, "3d", false, false), (0, "Jh", true, false),
        (0, "9c", true, false), (1, "Qc", true, false), (2, "4d", false, false),
        (1, "8s", true, false), (2, "5d", false, false), (0, "Qs", true, false),
        (0, "7h", true, false), (1, "9h", true, false),
    ];

    [Fact]
    public void A_settled_round_plays_again_one_card_a_step_face_up_or_down_the_machines_moves_marked()
    {
        var record = Recorded(Played);
        Assert.True(record.Replay().IsFinished);

        var replay = Assert.IsType<CardReplay>(CardReplays.Of(Catte, RoundTranscript.Format, record.Encode(), "{}"));
        Assert.True(replay.Replayed, replay.Problem);
        Assert.Equal(0, replay.FirstSeat);
        Assert.Equal([0, 1, 2], replay.Deal.Select(seat => seat.Seat));
        Assert.Equal([.. Cards("Ks Jh 9c Qs 7h Ac").Select(card => card.Code)], replay.Deal[0].Cards);
        Assert.Equal(Played.Select(step => (step.Seat, step.Up ? "play" : "down", Cards(step.Card).Single().Code, step.Machine)), replay.Steps.Select(step => (step.Seat!.Value, step.Kind, Assert.Single(step.Cards), step.Machine)));

        // An instant win (four aces) has no step: the deal alone, and it plays again.
        var instant = new RoundTranscript(new Deal([new SeatHand(0, Cards("As Ac Ad Ah 2s 3c")), new SeatHand(3, Cards("Ks Jh 9c Qs 7h 10c"))], firstSeat: 0));
        var won = Assert.IsType<CardReplay>(CardReplays.Of(Catte, RoundTranscript.Format, instant.Encode(), "{}"));
        Assert.True(won.Replayed, won.Problem);
        Assert.Empty(won.Steps);
    }

    [Fact]
    public void A_record_the_rules_refuse_is_told_as_such()
    {
        // Seat 2 lays 2♦ face down as its own move — and the rules take it; marked as the machine's, 3♦ is not the machine's move.
        var notTheMachines = Recorded([(0, "Ks", true, false), (1, "As", true, false), (2, "3d", false, true)]);
        var replay = Assert.IsType<CardReplay>(CardReplays.Of(Catte, RoundTranscript.Format, notTheMachines.Encode(), "{}"));
        Assert.False(replay.Replayed);
        Assert.Contains("is marked as the machine's", replay.Problem, StringComparison.Ordinal);

        // A card face up that does not beat the highest is refused.
        var low = Recorded([(0, "Ks", true, false), (1, "8s", true, false)]);
        var refused = Assert.IsType<CardReplay>(CardReplays.Of(Catte, RoundTranscript.Format, low.Encode(), "{}"));
        Assert.False(refused.Replayed);
        Assert.Contains("refused by the rules", refused.Problem, StringComparison.Ordinal);
    }

    private static RoundTranscript Recorded(IEnumerable<(int Seat, string Card, bool Up, bool Machine)> steps)
    {
        var transcript = new RoundTranscript(ThreeSeats);
        foreach (var (seat, card, up, machine) in steps)
        {
            var played = Cards(card).Single();
            transcript = transcript.With(seat, up ? Move.Up(played) : Move.Down(played), machine);
        }

        return transcript;
    }

    // A face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥).
    private static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ').Select(card =>
    {
        var face = card[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => 11,
            "Q" => 12,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        return Card.Of(face, (Suit)"scdh".IndexOf(card[^1], StringComparison.Ordinal));
    })]);
}
