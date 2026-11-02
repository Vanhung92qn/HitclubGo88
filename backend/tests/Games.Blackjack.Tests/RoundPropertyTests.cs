namespace Games.Blackjack.Tests;

/// <summary>100,000 rounds through every legal move: what no round may ever do.</summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 100_000;

    [Fact]
    public void No_round_breaks_the_money_or_the_shoe()
    {
        var random = new Random(20_261_102);
        var cards = new Seeded(1_302);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var i = 0; i < Rounds; i++)
        {
            var played = RandomRounds.Play(random, cards);
            var round = played.Final;
            Assert.Equal(RoundPhase.Finished, round.Phase);

            // Eight decks at the most, of each card.
            Assert.All(round.CardsOut().GroupBy(card => card.Code), group => Assert.True(group.Count() <= Shoe.Decks));

            // The escrow's story: what went in, less what left it, is what the settlement finds in it.
            var escrow = played.Bets.Sum(bet => bet.Bet) + played.Moves.Sum(move => move.Charged - move.Released);
            Assert.Equal(escrow, round.OpenStake);
            var settled = Settlement.Of(round);
            Assert.Equal(escrow, settled.Staked);

            // Sums to zero: every coin in and out is the player's, the escrow's or the house's.
            var wallets = -played.Bets.Sum(bet => bet.Bet) - played.PairBets.Sum(bet => bet.Amount)
                + played.Deal.Pairs.Sum(pair => pair.Returned)
                + played.Moves.Sum(move => move.Paid - move.Charged)
                + settled.Returned;
            var house = played.PairBets.Sum(bet => bet.Amount) - played.Deal.Pairs.Sum(pair => pair.Returned)
                + played.Moves.Sum(move => move.Released - move.Paid)
                + settled.HouseNet;
            Assert.Equal(0, wallets + house);

            foreach (var seat in settled.Seats)
            {
                Assert.All(seat.Hands, hand => Assert.True(hand.Returned >= 0 && hand.Returned <= hand.Bet * 5 / 2));
                Saw("settled seat");
            }

            foreach (var seat in round.Seats)
            {
                // A dealer's blackjack ends a round with hands nobody played; otherwise every hand was played out.
                Assert.All(seat.Hands, hand => Assert.True(hand.Done || round.DealerHasBlackjack));
                if (seat.IsSplit)
                {
                    Saw("split");
                }

                if (seat.Exit != SeatExit.None)
                {
                    Saw(seat.Exit.ToString());
                }

                if (seat.Insurance > 0)
                {
                    Saw("insurance");
                }

                foreach (var hand in seat.Hands.Where(hand => hand.Doubled))
                {
                    Assert.Equal(3, hand.Cards.Length);
                    Saw("double");
                }
            }

            if (round.DealerHasBlackjack)
            {
                Saw("dealer blackjack");
            }
        }

        // It saw what it says it checked.
        foreach (var what in new[] { "split", "double", "insurance", nameof(SeatExit.Surrendered), nameof(SeatExit.EvenMoney), "dealer blackjack", "settled seat" })
        {
            Assert.True(seen.GetValueOrDefault(what) > 50, $"{what}: {seen.GetValueOrDefault(what)}");
        }
    }

    [Fact]
    public void The_shoe_deals_every_card_alike()
    {
        // Uniform to within 5 standard deviations of each card's count: a card never drawn, a skewed pick, are far outside.
        var cards = new Seeded(52);
        var counts = new int[Card.Count];
        const int Draws = 520_000;
        for (var i = 0; i < Draws; i++)
        {
            counts[Shoe.Draw([], cards).Code]++;
        }

        var expected = Draws / (double)Card.Count;
        var tolerance = 5 * Math.Sqrt(expected);
        Assert.All(counts, count => Assert.InRange(count, expected - tolerance, expected + tolerance));
    }

    [Fact]
    public void A_shoe_never_gives_what_is_out_eight_times()
    {
        var used = Enumerable.Repeat(new Card(0), Shoe.Decks).ToList();
        var cards = new Seeded(7);
        for (var i = 0; i < 10_000; i++)
        {
            Assert.NotEqual(0, Shoe.Draw(used, cards).Code);
        }

        Assert.Throws<InvalidOperationException>(() => Shoe.Draw(Enumerable.Repeat(new Card(0), Shoe.Decks + 1), cards));
        Assert.Throws<InvalidOperationException>(() => Shoe.Draw(Enumerable.Range(0, Card.Count).SelectMany(code => Enumerable.Repeat(new Card(code), Shoe.Decks)), cards));
    }

    [Fact]
    public void A_source_out_of_range_is_caught()
    {
        Assert.Throws<InvalidOperationException>(() => Shoe.Draw([], new Fixed(Shoe.Size)));
        Assert.Throws<InvalidOperationException>(() => Shoe.Draw([], new Fixed(-1)));
    }

    [Fact]
    public void Playing_as_the_dealer_plays_leaves_the_house_a_plausible_edge()
    {
        // A sanity bound, not a measure of the house edge of optimal play: mimicking the dealer costs a player some 5 to 6 % in every
        // book, and a rule a branch off (a blackjack paid 2:1, the dealer drawing on 17) moves this well outside.
        var cards = new Seeded(17);
        long staked = 0;
        long returned = 0;
        for (var i = 0; i < 300_000; i++)
        {
            var dealt = Round.Deal([new SeatBet(0, 1, 1_000)], [], cards).Round;
            if (dealt.Phase == RoundPhase.Checking)
            {
                dealt = dealt.EndChecking();
            }

            while (dealt.Phase == RoundPhase.Playing)
            {
                var hand = dealt.Seats[0].Hands[dealt.Turn!.HandIndex];
                dealt = dealt.Apply(1, Hand.Points(hand.Cards) < 17 ? MoveKind.Hit : MoveKind.Stand, cards).Round;
            }

            if (dealt.Phase == RoundPhase.DealerTurn)
            {
                dealt = dealt.PlayDealer(cards);
            }

            var settled = Settlement.Of(dealt);
            staked += settled.Staked;
            returned += settled.Returned;
        }

        var edge = (staked - returned) / (double)staked;
        Assert.InRange(edge, 0.04, 0.075);
    }

    private sealed class Fixed(int value) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => value;
    }
}
