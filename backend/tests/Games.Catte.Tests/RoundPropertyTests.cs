namespace Games.Catte.Tests;

/// <summary>Random rounds of every size, played by random moves the rules take: what must hold of every round.</summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 20_000;

    [Fact]
    public void Every_round_ends_and_pays_what_it_owes_and_no_seat_more_than_the_hold()
    {
        var endings = new Dictionary<RoundEnding, int>();
        for (var seed = 0; seed < Rounds; seed++)
        {
            var random = new Random(seed);
            var players = Deal.MinimumPlayers + (seed % (Deal.MaximumPlayers - 1));
            var deal = RandomRounds.Dealt(players, seed);
            var start = Round.Start(deal);
            var state = start.State;
            var transcript = new RoundTranscript(deal);
            var told = start.Events.ToList();
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var move = RandomRounds.Choose(state, random, out var byMachine);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"Seed {seed}: a legal move refused, {result.Refusal}.");
                state = result.State;
                transcript = transcript.With(seat, move, byMachine);
                told.AddRange(result.Events);
            }

            var outcome = state.Outcome!;
            endings[outcome.Ending] = endings.GetValueOrDefault(outcome.Ending) + 1;

            // The events tell the round: one card a move, the end last; a card face down is never told.
            Assert.Equal(transcript.Moves.Length, told.OfType<CardPlayed>().Count());
            Assert.Equal(outcome, Assert.IsType<RoundFinished>(told[^1]).Outcome);
            Assert.All(told.OfType<CardPlayed>().Zip(transcript.Moves), pair => Assert.Equal(pair.Second.Move.FaceUp ? pair.Second.Move.Card : null, pair.First.Shown));

            // One winner who pays nothing; every loser pays 1 to 12 stakes; the bills are those of the ending.
            Assert.Equal(0, outcome.SeatOf(outcome.WinnerSeat).Bill);
            foreach (var seat in outcome.Seats.Where(seat => seat.Seat != outcome.WinnerSeat))
            {
                // The rule sheet's numbers (resources/Help/luatCHoiCatte.png), written out: a change of a constant is seen here.
                var bill = outcome.Ending switch
                {
                    RoundEnding.InstantWin => 12,
                    _ when seat.ShutOut => 8 + (2 * seat.Hand.Count(card => card.IsAce)),
                    _ => 6 - seat.TricksWon,
                };
                Assert.Equal(bill, seat.Bill);
                Assert.InRange(seat.Bill, 1, Settlement.MaximumLossInStakes);
            }

            var stake = 1 + (seed % 997);
            var money = Settlement.Settle(outcome, stake, Settlement.DefaultRakeBasisPoints);
            Assert.Equal(0, money.Seats.Sum(seat => seat.Net) + money.Rake);
            Assert.All(money.Seats, seat => Assert.True(seat.Net >= -Settlement.MaximumLoss(stake)));
            Assert.Equal(outcome.WinnerSeat, Assert.Single(money.Seats, seat => seat.Net > 0).Seat);

            // The transcript plays the same round again, and reads back from its bytes.
            Assert.True(transcript.Moves.Length <= RoundTranscript.MostMoves);
            AssertSame(outcome, transcript.Replay().Outcome!);
            AssertSame(outcome, RoundTranscript.Decode(RoundTranscript.Format, transcript.Encode()).Replay().Outcome!);
        }

        // The random rounds reached every ending: the checks above saw each.
        Assert.All(Enum.GetValues<RoundEnding>(), ending => Assert.True(endings.GetValueOrDefault(ending) > 10, $"{ending}: {endings.GetValueOrDefault(ending)} rounds."));
    }

    private static void AssertSame(RoundOutcome expected, RoundOutcome actual)
    {
        Assert.Equal((expected.Ending, expected.WinnerSeat, expected.ShowdownLeader, expected.WinnerKind), (actual.Ending, actual.WinnerSeat, actual.ShowdownLeader, actual.WinnerKind));
        Assert.Equal(expected.Seats, actual.Seats);
    }

    [Fact]
    public void No_view_holds_another_seat_s_cards_and_the_table_never_a_card_face_down()
    {
        for (var seed = 0; seed < 2_000; seed++)
        {
            var random = new Random(seed);
            var deal = RandomRounds.Dealt(Deal.MinimumPlayers + (seed % (Deal.MaximumPlayers - 1)), seed);
            var state = Round.Start(deal).State;
            var faceDown = CardSet.Empty;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var move = RandomRounds.Choose(state, random, out _);
                state = state.Do(seat, move);
                faceDown = move.FaceUp ? faceDown : faceDown.With(move.Card);

                var seen = Round.PublicOf(state);
                var shown = seen.Seats.SelectMany(open => open.Played).Select(card => card.Card).OfType<Card>().ToHashSet();
                Assert.DoesNotContain(shown, faceDown.Contains);
                foreach (var other in state.Seats)
                {
                    var view = Round.ViewOf(state, other.Seat);
                    Assert.Equal(other.Hand, view.Hand);
                }
            }
        }
    }
}
