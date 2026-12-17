namespace Games.CaoRua.Tests;

/// <summary>
/// Many rounds dealt at random (seeded, so a failure replays): what every round must hold — the money adds up to what the house
/// paid, nobody loses more than the table holds, the winner is the best hand after the draws.
/// </summary>
public sealed class RoundPropertyTests
{
    /// <summary>The stakes of the table (§17 Q3: the client's eight chips).</summary>
    private static readonly long[] Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000];

    [Fact]
    public void Every_round_pays_what_the_house_paid_in_and_no_seat_loses_more_than_its_stake()
    {
        var random = new Random(20261218);
        var source = new SeededShuffleSource(20261218);
        var rounds = 0;
        var draws = 0;
        var worst = 0L;
        for (var i = 0; i < 60_000; i++)
        {
            var seats = Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(random.Next(Deal.MinimumPlayers, Deal.MaximumPlayers + 1)).ToArray();
            var stake = Stakes[random.Next(Stakes.Length)];
            var deal = Deal.Shuffle(seats, source);
            var outcome = RoundOutcome.Of(deal);
            var money = Settlement.Settle(outcome, stake, Settlement.DefaultRakeBasisPoints);

            Assert.Equal(money.HousePaid, money.Seats.Sum(seat => seat.Net) + money.Rake);
            Assert.Equal(outcome.JqkHeartsSeat is null ? 0 : Settlement.JqkHeartsBonusStakes * stake, money.HousePaid);
            Assert.Equal((outcome.Scores.Length - outcome.Winners.Length) * stake, money.Collected);
            Assert.True(money.Rake <= money.Collected * Settlement.DefaultRakeBasisPoints / 10_000);
            Assert.All(money.Seats, seat => Assert.True(seat.Net >= -Settlement.MaximumLoss(stake)));
            worst = Math.Min(worst, money.Seats.Min(seat => seat.Net) / stake);

            // The winners are of the best rank, and are the best of the last round of drawing; more than one only when the stock ran out.
            var best = outcome.Scores.Max(score => score.Score.Rank);
            Assert.All(outcome.Winners, seat => Assert.Equal(best, outcome.ScoreOf(seat).Rank));
            if (outcome.ExtraRounds.Length > 0)
            {
                var last = outcome.ExtraRounds[^1];
                var top = last.Max(draw => draw.Card.Points);
                Assert.Equal(last.Where(draw => draw.Card.Points == top).Select(draw => draw.Seat), outcome.Winners);
                draws++;
            }

            if (outcome.Winners.Length > 1)
            {
                Assert.True(deal.Stock.Length - outcome.ExtraRounds.Sum(round => round.Length) < outcome.Winners.Length);
            }

            rounds++;
        }

        // It saw what it judges: rounds, rounds decided by drawing, and the most a seat lost is its stake, reached.
        Assert.Equal(60_000, rounds);
        Assert.True(draws > 1_000, $"{draws} rounds were decided by drawing");
        Assert.Equal(-Settlement.MaximumLossInStakes, worst);
    }

    [Fact]
    public void A_seat_dealt_J_Q_K_of_hearts_is_paid_three_stakes_by_the_house_in_rounds_dealt_at_random()
    {
        // Deal the three hearts to a random seat among random others: whoever wins, the house pays exactly three stakes.
        var source = new SeededShuffleSource(18);
        var random = new Random(18);
        for (var i = 0; i < 2_000; i++)
        {
            var seats = Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(random.Next(2, 10)).Order().ToArray();
            var holder = seats[random.Next(seats.Length)];
            var others = Deal.Shuffle(seats, source);
            var hearts = RoundOutcome.JqkHeartsCodes.Select(code => new Card(code)).ToArray();
            var pool = others.Hands.SelectMany(hand => hand.Cards).Concat(others.Stock).Where(card => !hearts.Contains(card)).ToArray();
            var hands = seats.Select((seat, at) => new SeatHand(seat, seat == holder ? [.. hearts] : [.. pool.Skip(at * 3).Take(3)])).ToArray();
            var deal = Deal.WithHands(hands, source);

            var outcome = RoundOutcome.Of(deal);
            var money = Settlement.Settle(outcome, 1_000, Settlement.DefaultRakeBasisPoints);
            Assert.Equal(holder, outcome.JqkHeartsSeat);
            Assert.Equal(3_000, money.HousePaid);
            Assert.True(money.Seats.Single(seat => seat.Seat == holder).Net >= 2_000);
            Assert.Equal(money.HousePaid, money.Seats.Sum(seat => seat.Net) + money.Rake);
        }
    }
}
