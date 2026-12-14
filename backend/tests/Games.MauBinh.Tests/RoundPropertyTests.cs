using Games.MauBinh.FlatScoops;

namespace Games.MauBinh.Tests;

/// <summary>
/// Ten thousand rounds, every seat playing a different way — rows in a random order (often fouled), rows as dealt,
/// a Mậu Binh declared, nothing at all (laid out at the close) — on hands that are now and then built to be a Mậu Binh.
/// Every round must keep every invariant of the money.
/// </summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 10_000;
    private static readonly long[] Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];

    [Fact]
    public void Ten_thousand_rounds_keep_every_invariant()
    {
        var rnd = new TestGenerator(20261027);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var r = 0; r < Rounds; r++)
        {
            var players = 2 + rnd.NextBelow(3);
            var seats = Enumerable.Range(0, 4).OrderBy(_ => rnd.Next()).Take(players).ToArray();
            var deal = rnd.NextBelow(20) == 0 ? RiggedDeal(seats, rnd) : Deal.Shuffle(seats, rnd);
            var round = Round.Start(deal, FlatScoopsRules.Rules);
            foreach (var hand in deal.Hands)
            {
                var codes = hand.Cards.Select(c => c.Code).ToArray();
                // A hand dealt as a Mậu Binh is declared four times in five.
                var behaviour = Naturals.Of(Arrangement.Of(hand.Cards)) is not null && rnd.NextBelow(5) != 0 ? 7 : rnd.NextBelow(10);
                switch (behaviour)
                {
                    case < 4:
                        var shuffled = codes.OrderBy(_ => rnd.Next()).ToArray();
                        round = Accepted(round.Update(hand.Seat, shuffled));
                        round = Accepted(round.Submit(hand.Seat, shuffled));
                        break;
                    case < 7:
                        round = Accepted(round.Submit(hand.Seat, codes));
                        if (rnd.NextBelow(4) == 0)
                        {
                            round = Accepted(round.Rearrange(hand.Seat));
                            round = Accepted(round.Submit(hand.Seat, codes));
                        }

                        break;
                    case < 9:
                        var answer = round.Declare(hand.Seat, codes);
                        Assert.Equal(Naturals.Of(Arrangement.Of(hand.Cards)), answer.Natural);
                        if (!answer.Accepted)
                        {
                            Assert.Equal(RoundRefusal.NotANatural, answer.Refusal);
                            Assert.Same(round, answer.Next);
                            round = Accepted(round.Submit(hand.Seat, codes));
                        }
                        else
                        {
                            round = answer.Next;
                        }

                        break;
                    default:
                        // Says nothing: laid out at the close.
                        break;
                }
            }

            var stake = Stakes[rnd.NextBelow(Stakes.Length)];
            var closed = round.Close(stake);
            Check(closed, closed.Settlement, stake, Saw);
            if (r % 10 == 0)
            {
                // The record of one round in ten, written and read back, settles the same way.
                var record = RoundTranscript.Of(round, closed);
                var read = RoundTranscript.Decode(record.Encode(), FlatScoopsRules.Rules);
                Assert.NotNull(read);
                Assert.Equal(record.Encode(), read.Encode());
                Assert.Equal(closed.Settlement.Seats.Select(x => (x.Seat, x.Net, x.Rake)), read.Replay(stake, Settlement.DefaultRakeBasisPoints).Seats.Select(x => (x.Seat, x.Net, x.Rake)));
                Saw("record");
            }
        }

        // It saw every way a round can go.
        foreach (var what in new[] { "compared", "natural", "fouled", "scoop", "scoopAll", "arranged", "rake", "tieRow", "naturalVsNatural", "record" })
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"No round showed {what}.");
        }
    }

    private static Round Accepted(RoundMove move)
    {
        Assert.True(move.Accepted, $"refused: {move.Refusal}");
        return move.Next;
    }

    private static void Check(RoundClosed round, Settlement s, long stake, Action<string> saw)
    {
        var seats = s.Seats;
        var n = seats.Length;
        var hold = Settlement.MaximumLoss(FlatScoopsRules.Rules, stake, n);
        Assert.Equal(0, seats.Sum(x => x.Total));
        Assert.Equal(0, seats.Sum(x => x.Net) + s.Rake);
        Assert.Equal(s.Rake, seats.Sum(x => x.Rake));
        Assert.True(s.Rake <= Settlement.RakeOf(s.Collected, s.RakeBasisPoints));
        Assert.Equal(seats.Select(x => x.Seat).Order(), seats.Select(x => x.Seat));

        foreach (var seat in seats)
        {
            Assert.InRange(seat.Net, -hold, hold);
            Assert.Equal(seat.Total * stake, seat.Gross);
            Assert.Equal(seat.Gross > 0 ? Settlement.RakeOf(seat.Gross, Settlement.DefaultRakeBasisPoints) : 0, seat.Rake);
            Assert.Equal(3, seat.Rows.Length);
            foreach (var row in seat.Rows)
            {
                Assert.Equal(seats.Select(x => x.Seat).Where(x => x != seat.Seat), row.Select(c => c.Opponent));
            }

            var play = round.Plays.Single(p => p.Seat == seat.Seat);
            Assert.Equal(play.Natural, seat.Natural);
            var standing = play.Natural is not null ? SeatStanding.Natural : FlatScoopsRules.Rules.IsFouled(play.Arrangement) ? SeatStanding.Fouled : SeatStanding.Compared;
            Assert.Equal(standing, seat.Standing);
            saw(standing.ToString().ToLowerInvariant());
            if (seat.Scoop > 0)
            {
                saw("scoop");
            }

            if (seat.ScoopAll > 0)
            {
                saw("scoopAll");
            }

            if (seat.Rake > 0)
            {
                saw("rake");
            }
        }

        // Every cell is the negative of its mirror; cells against a seat not compared are 0.
        foreach (var a in seats)
        {
            foreach (var b in seats.Where(x => x.Seat != a.Seat))
            {
                for (var row = 0; row < 3; row++)
                {
                    var cell = a.Rows[row].Single(c => c.Opponent == b.Seat).Chi;
                    Assert.Equal(-cell, b.Rows[row].Single(c => c.Opponent == a.Seat).Chi);
                    if (a.Standing != SeatStanding.Compared || b.Standing != SeatStanding.Compared)
                    {
                        Assert.Equal(0, cell);
                    }
                    else if (cell == 0)
                    {
                        saw("tieRow");
                    }
                }

                if (a.Standing == SeatStanding.Natural && b.Standing == SeatStanding.Natural)
                {
                    saw("naturalVsNatural");
                }
            }
        }

        foreach (var seat in round.Arranged)
        {
            Assert.False(FlatScoopsRules.Rules.IsFouled(round.Plays.Single(p => p.Seat == seat).Arrangement));
            saw("arranged");
        }

        Assert.Equal(seats.Count(x => x.Standing == SeatStanding.Compared) >= 2, s.AnyCompared);
        Assert.Equal(seats.Any(x => x.Standing != SeatStanding.Compared), s.AnyShowdown);
        Assert.Equal(seats.Any(x => x.Scoop != 0), s.AnyScoop);
        Assert.Equal(seats.Any(x => x.ScoopAll != 0), s.AnyScoopAll);
    }

    // The first seat gets a hand built to be a Mậu Binh (a dragon, six pairs or thirteen of one colour); the rest are dealt
    // from what is left.
    private static Deal RiggedDeal(int[] seats, TestGenerator rnd)
    {
        var ordered = seats.Order().ToArray();
        var deck = Enumerable.Range(0, 52).Select(c => new Card(c)).OrderBy(_ => rnd.Next()).ToList();
        List<Card> first = rnd.NextBelow(3) switch
        {
            0 => [.. Enumerable.Range(2, 13).Select(rank => deck.First(c => c.Rank == rank))],
            1 => [.. deck.GroupBy(c => c.Rank).Take(6).SelectMany(g => g.Take(2)).Append(deck.First(c => c.Rank == deck.GroupBy(x => x.Rank).ElementAt(6).Key))],
            _ => [.. deck.Where(c => c.IsRed).Take(13)],
        };
        var rest = deck.Except(first).ToList();
        var hands = new List<SeatHand> { new(ordered[0], [.. first]) };
        if (rnd.NextBelow(2) == 0)
        {
            // A second one: a dragon from what is left (every rank still has a card).
            List<Card> second = [.. Enumerable.Range(2, 13).Select(rank => rest.First(c => c.Rank == rank))];
            hands.Add(new SeatHand(ordered[1], [.. second]));
            rest = [.. rest.Except(second)];
        }

        var dealt = hands.Count;
        for (var i = dealt; i < ordered.Length; i++)
        {
            hands.Add(new SeatHand(ordered[i], [.. rest.Skip((i - dealt) * 13).Take(13)]));
        }

        return new Deal(hands);
    }
}
