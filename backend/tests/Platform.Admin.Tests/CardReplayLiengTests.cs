using Games.Lieng;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's replay of a Liêng round (<see cref="CardReplays"/>) plays it again under the version of its own game id
/// (<see cref="LiengVariants"/>): a record of the Hitclub and Go88 version, 2005, under its three betting rounds — and the same record
/// is no round of Sunwin's, 5, whose one betting round ended at the first round of checks.
/// </summary>
public sealed class CardReplayLiengTests
{
    private const long Stake = 100;

    [Fact]
    public void A_round_of_each_version_plays_again_under_its_own_rules_and_three_rounds_of_checks_are_no_round_of_5()
    {
        // 2005: three seats check through all three betting rounds, then the hands are shown.
        var checks = Transcript(LiengVariants.ThreeBettingRoundsGameId).With(RecordedStep.Opening);
        for (var move = 0; move < 9; move++)
        {
            checks = checks.With(RecordedStep.Of(move % 3, Move.Check, byMachine: false));
        }

        var end = checks.Replay();
        Assert.True(end.IsFinished);
        Assert.Equal(3, end.BettingRound);
        var three = Assert.IsType<CardReplay>(CardReplays.Of(LiengVariants.ThreeBettingRoundsGameId, LiengRoundTranscript.Format, checks.Encode(), "{}"));
        Assert.True(three.Replayed, three.Problem);
        Assert.Equal(10, three.Steps.Count);
        Assert.Equal(["open", "check", "check", "check", "check", "check", "check", "check", "check", "check"], three.Steps.Select(step => step.Kind));

        // 5: the first three checks end Sunwin's round; a record of them alone plays again there.
        var sunwin = Transcript(LiengVariants.OneBettingRoundGameId).With(RecordedStep.Opening);
        for (var move = 0; move < 3; move++)
        {
            sunwin = sunwin.With(RecordedStep.Of(move, Move.Check, byMachine: false));
        }

        var one = Assert.IsType<CardReplay>(CardReplays.Of(LiengVariants.OneBettingRoundGameId, LiengRoundTranscript.Format, sunwin.Encode(), "{}"));
        Assert.True(one.Replayed, one.Problem);
        Assert.Equal(4, one.Steps.Count);

        // The record of 2005 named a round of 5: nothing moves after its end; the page says so.
        var crossed = Assert.IsType<CardReplay>(CardReplays.Of(LiengVariants.OneBettingRoundGameId, LiengRoundTranscript.Format, checks.Encode(), "{}"));
        Assert.False(crossed.Replayed);
        Assert.StartsWith("Luật không chơi lại được bản chép: Step 4 (Check of seat 0) is refused by the rules: RoundFinished", crossed.Problem, StringComparison.Ordinal);

        // An id no game of the card tables has is no replay at all.
        Assert.Null(CardReplays.Of(1005, LiengRoundTranscript.Format, checks.Encode(), "{}"));
    }

    // Three seats of 1,000 chips at a stake of 100, seat 0 first: two points, a straight, a triple.
    private static LiengRoundTranscript Transcript(int gameId) => new(new RoundSetup(
        LiengVariants.Of(gameId).Rules,
        new Deal(
        [
            new SeatHand(0, Hand.Of(Card.Of(2, Suit.Spades), Card.Of(3, Suit.Clubs), Card.Of(7, Suit.Diamonds))),
            new SeatHand(1, Hand.Of(Card.Of(12, Suit.Spades), Card.Of(13, Suit.Spades), Card.Of(1, Suit.Spades))),
            new SeatHand(2, Hand.Of(Card.Of(1, Suit.Diamonds), Card.Of(1, Suit.Hearts), Card.Of(1, Suit.Clubs))),
        ]),
        new Dictionary<int, long> { [0] = 1_000, [1] = 1_000, [2] = 1_000 },
        Stake,
        LiengVariants.RakeBasisPoints,
        firstSeat: 0));
}
