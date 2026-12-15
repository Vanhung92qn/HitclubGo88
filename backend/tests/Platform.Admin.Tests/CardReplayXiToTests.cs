using Games.XiTo;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Xì Tố round (<see cref="CardReplays"/>) plays it again under the version of its own game id
/// (<see cref="XiToVariants"/>): a record of the Hitclub and Go88 version, 2007, whose betting opens on the third card — and the same
/// record is no round of Sunwin's, 7, whose betting opens on the cards turned, with another seat first.
/// </summary>
public sealed class CardReplayXiToTests
{
    private const long Stake = 100;

    [Fact]
    public void A_round_of_each_version_plays_again_under_its_own_rules_and_a_record_of_2007_is_no_round_of_7()
    {
        // 2007: the three cards turned, then three seats check through streets 2, 3 and 4 — seat 1's pair of eights opens each —, and
        // the hands are shown.
        var checks = Revealed(XiToVariants.UncappedThreeStreetsGameId);
        for (var move = 0; move < 9; move++)
        {
            checks = checks.With(RecordedStep.Of((move + 1) % 3, Move.Check, byMachine: false));
        }

        var end = checks.Replay();
        Assert.True(end.IsFinished);
        var three = Assert.IsType<CardReplay>(CardReplays.Of(XiToVariants.UncappedThreeStreetsGameId, XiToRoundTranscript.Format, checks.Encode(), "{}"));
        Assert.True(three.Replayed, three.Problem);
        Assert.Equal(12, three.Steps.Count);
        Assert.Equal(["reveal", "reveal", "reveal", "check", "check", "check", "check", "check", "check", "check", "check", "check"], three.Steps.Select(step => step.Kind));

        // The street after each step: the third card comes with the last card turned, and no move closes its street.
        Assert.Equal([1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4, 4], three.Steps.Select(step => step.Street!.Value));

        // 7: seat 0's ace opens Sunwin's first street, seat 1's pair the three after it; four streets of checks play again there.
        var sunwin = Revealed(XiToVariants.CappedFourStreetsGameId);
        for (var move = 0; move < 12; move++)
        {
            sunwin = sunwin.With(RecordedStep.Of(move < 3 ? move : (move + 1) % 3, Move.Check, byMachine: false));
        }

        var four = Assert.IsType<CardReplay>(CardReplays.Of(XiToVariants.CappedFourStreetsGameId, XiToRoundTranscript.Format, sunwin.Encode(), "{}"));
        Assert.True(four.Replayed, four.Problem);
        Assert.Equal(15, four.Steps.Count);

        // The record of 2007 named a round of 7: its first move is seat 1's, whose turn it is not; the page says so.
        var crossed = Assert.IsType<CardReplay>(CardReplays.Of(XiToVariants.CappedFourStreetsGameId, XiToRoundTranscript.Format, checks.Encode(), "{}"));
        Assert.False(crossed.Replayed);
        Assert.Contains("Step 3 (Check of seat 1) is refused by the rules: NotYourTurn", crossed.Problem, StringComparison.Ordinal);

        // An id no game of the card tables has is no replay at all.
        Assert.Null(CardReplays.Of(1007, XiToRoundTranscript.Format, checks.Encode(), "{}"));
    }

    // Three seats at a stake of 100, each card in the order it is dealt: seat 0 A♠ 7♣ | 7♦ 9♠ T♥ turns the ace up, seat 1 8♦ K♣ | 8♣ 9♦ J♥
    // the eight its third card pairs, seat 2 K♥ Q♣ | 9♣ T♦ J♦ the king — and ends with the straight.
    private static XiToRoundTranscript Revealed(int gameId)
    {
        var deal = new Deal(
        [
            new SeatCards(0, [Card.Of(1, Suit.Spades), Card.Of(7, Suit.Clubs), Card.Of(7, Suit.Diamonds), Card.Of(9, Suit.Spades), Card.Of(10, Suit.Hearts)]),
            new SeatCards(1, [Card.Of(8, Suit.Diamonds), Card.Of(13, Suit.Clubs), Card.Of(8, Suit.Clubs), Card.Of(9, Suit.Diamonds), Card.Of(11, Suit.Hearts)]),
            new SeatCards(2, [Card.Of(13, Suit.Hearts), Card.Of(12, Suit.Clubs), Card.Of(9, Suit.Clubs), Card.Of(10, Suit.Diamonds), Card.Of(11, Suit.Diamonds)]),
        ]);
        var setup = new RoundSetup(XiToVariants.Of(gameId).Rules, deal, new Dictionary<int, long> { [0] = 10_000, [1] = 5_000, [2] = 3_000 }, Stake, XiToVariants.RakeBasisPoints);
        return new XiToRoundTranscript(setup)
            .With(RecordedStep.Revealing(0, Card.Of(1, Suit.Spades)))
            .With(RecordedStep.Revealing(1, Card.Of(8, Suit.Diamonds)))
            .With(RecordedStep.Revealing(2, Card.Of(13, Suit.Hearts)));
    }
}
