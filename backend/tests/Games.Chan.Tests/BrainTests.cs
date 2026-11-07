namespace Games.Chan.Tests;

/// <summary>
/// The Mốc brain (docs/THIET-KE-CHAN.md §10) over thousands of rounds where it sits at every seat, the clock let run now and then: every move it
/// makes is accepted, every round ends, its eats and claims commit no fault, its discards none unless every card of its hand would, and its call
/// is always right.
/// </summary>
public sealed class BrainTests
{
    [Fact]
    public void Bots_at_every_seat_play_rounds_to_their_end_without_a_refused_move_or_an_avoidable_fault()
    {
        var random = new Random(408_10);
        var source = new Seeded(random);
        int wins = 0, draws = 0, claims = 0, eats = 0, calls = 0, discards = 0;
        for (var game = 0; game < 2_000; game++)
        {
            var seats = 2 + (game % 3);
            var setup = RandomRounds.Setup(random, seats, (WinRule)(1 + (game % 4)));
            var now = 1_000_000L;
            var round = Round.Start(setup, now).Round;
            for (var guard = 0; round.Stage != Stage.Ended; guard++)
            {
                Assert.True(guard < 5_000, "the round never ends");
                var moved = false;
                if (random.Next(12) != 0)
                {
                    foreach (var awaited in round.Awaited.OrderBy(_ => random.Next()))
                    {
                        var sight = SeatSight.Of(round, awaited.Seat);
                        if (ChanBrain.Decide(sight, source) is not { } move)
                        {
                            continue;
                        }

                        now = Math.Min(now + random.Next(0, 1_500), awaited.Deadline);
                        var change = Round.Apply(round, awaited.Seat, move, now);
                        Assert.True(change.Accepted, $"the brain's {move} in {round.Stage} was refused: {change.Refused}");
                        var faulted = (change.Moments.IsEmpty ? [] : change.Moments[0].Events).OfType<RoundEvent.Faulted>().Where(f => f.Seat == awaited.Seat).ToList();
                        switch (move)
                        {
                            case Move.Eat:
                                eats++;
                                Assert.Empty(faulted);
                                break;
                            case Move.Claim:
                                claims++;
                                Assert.Empty(faulted);
                                break;
                            case Move.Discard or Move.ReturnCard:
                                discards++;
                                if (faulted.Count > 0)
                                {
                                    Assert.All(sight.Own.Hand, card => Assert.NotEmpty(Faults.OnDiscard(sight.Own, card.Face)));
                                }

                                break;
                            case Move.CallOut:
                                calls++;
                                Assert.Equal(CallOutcome.Right, change.Round.Verdict!.Outcome);
                                break;
                        }

                        round = change.Round;
                        moved = true;
                        break;
                    }
                }

                if (!moved)
                {
                    now = Math.Max(now, round.NextDeadline!.Value);
                    round = Round.Elapse(round, now).Round;
                }
            }

            if (round.Winner is not null)
            {
                wins++;
            }
            else
            {
                draws++;
            }
        }

        // It saw what it decides: wins, draws, claims, eats, calls and discards in numbers.
        Assert.True(wins > 1_000 && draws > 100 && claims > 500 && eats > 5_000 && calls > 100 && discards > 20_000,
            $"wins {wins}, draws {draws}, claims {claims}, eats {eats}, calls {calls}, discards {discards}");
    }

    [Fact]
    public void A_seat_sees_its_own_hand_and_the_others_only_as_counts()
    {
        var random = new Random(408_11);
        var setup = RandomRounds.Setup(random, 4);
        var (round, _, _) = RandomRounds.Play(random, setup);
        for (var place = 0; place < 4; place++)
        {
            var sight = SeatSight.Of(round, place);
            Assert.Equal(round.Seats[place].Hand, sight.Own.Hand);
            Assert.Equal(round.Seats.Select(seat => seat.Hand.Length), sight.HandCounts);
            Assert.Equal(round.Stock.Length, sight.StockCount);

            // Nothing of the record carries a card that is in another seat's hand or the stock.
            var hidden = round.Seats.Where((_, seat) => seat != place).SelectMany(seat => seat.Hand).Concat(round.Stock).ToHashSet();
            var shown = sight.Own.Hand.Concat(sight.Laid.SelectMany(laid => laid.SelectMany(set => set.Cards))).Concat(sight.Spots.SelectMany(spot => spot));
            Assert.DoesNotContain(shown, hidden.Contains);
        }
    }

    private sealed class Seeded(Random random) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}
