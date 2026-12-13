using Games.SamLoc;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Sâm Lốc round (<see cref="CardReplays"/>) plays it again under the version of its own game id
/// (<see cref="SamLocVariants"/>): a record of the Hitclub and Go88 version, 2002, under its rules, and never under Sunwin's — whose
/// record does not even read as a round of the other.
/// </summary>
public sealed class CardReplaySamLocTests
{
    // Seat 0 leads four sevens, seat 1 chops them with four pairs in a row: a chop at Hitclub's and Go88's tables, at Sunwin's no
    // play at all (pairs in a row are no shape there).
    private static readonly Deal FourPairsOnAFour = new(
        [
            new SeatHand(0, Cards("7s 7c 7d 7h 9s Jc Kd Ah 2d 10h")),
            new SeatHand(1, Cards("3h 3d 4h 4d 5h 5d 6h 6d 8c Qs")),
        ],
        firstSeat: 0);

    private static readonly byte[] Record = new SamLocRoundTranscript(FourPairsOnAFour)
        .With(0, Move.Decline, byMachine: false)
        .With(1, Move.Decline, byMachine: false)
        .With(0, Move.Play(Cards("7s 7c 7d 7h")), byMachine: false)
        .With(1, Move.Play(Cards("3h 3d 4h 4d 5h 5d 6h 6d")), byMachine: false)
        .Encode();

    [Fact]
    public void A_round_of_the_hitclub_version_plays_again_under_its_rules_and_one_of_sunwin_under_sunwins()
    {
        var replay = Assert.IsType<CardReplay>(CardReplays.Of(SamLocVariants.PairStraightsGameId, SamLocRoundTranscript.Format, Record, "{}"));
        Assert.True(replay.Replayed, replay.Problem);
        Assert.Equal(4, replay.Steps.Count);

        // The same record named a round of Sunwin's: four pairs in a row are refused there, and the page says so.
        var sunwin = Assert.IsType<CardReplay>(CardReplays.Of(SamLocVariants.FoursOnlyGameId, SamLocRoundTranscript.Format, Record, "{}"));
        Assert.False(sunwin.Replayed);
        Assert.Contains("refused", sunwin.Problem, StringComparison.Ordinal);
    }

    private static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ').Select(CardOf)]);

    private static Card CardOf(string text)
    {
        var rank = text[..^1] switch
        {
            "J" => 11,
            "Q" => 12,
            "K" => 13,
            "A" => 14,
            "2" => Card.TwoRank,
            var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture),
        };
        var suit = text[^1] switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            _ => Suit.Hearts,
        };
        return Card.Of(rank, suit);
    }
}
