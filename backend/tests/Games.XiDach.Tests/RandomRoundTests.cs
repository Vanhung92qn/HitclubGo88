namespace Games.XiDach.Tests;

/// <summary>
/// A hundred thousand rounds of every shape — public tables of one to five players with cross bets, solo tables of one to three hands —
/// dealt from one deck, played by random players, the dealer by its plan, settled by the rules; every rule that must hold, holds.
/// </summary>
public sealed class RandomRoundTests(ITestOutputHelper output)
{
    [Fact]
    public void A_hundred_thousand_random_rounds_keep_every_rule()
    {
        var random = new SeededRandom(20_261_106);
        long mainStaked = 0;
        long mainBack = 0;
        long extras = 0;
        long pairStaked = 0;
        long pairBack = 0;
        var dealerNaturals = 0;
        for (var round = 0; round < 100_000; round++)
        {
            var solo = random.NextBelow(4) == 0;
            var playerIds = Enumerable.Range(1, solo ? 1 : 1 + random.NextBelow(5)).Select(i => (long)i).ToList();
            var keys = solo
                ? Enumerable.Range(0, 1 + random.NextBelow(3)).Select(no => new HandKey(1, no)).ToList()
                : playerIds.Select(id => new HandKey(id, 0)).ToList();

            var used = new List<Card>();
            var draw = Deck.Drawer(used, random);
            var cards = keys.ToDictionary(key => key, _ => new List<Card>());
            for (var pass = 0; pass < 2; pass++)
            {
                foreach (var key in keys)
                {
                    cards[key].Add(draw(cards[key]));
                }
            }

            var dealerTwo = new List<Card>();
            dealerTwo.Add(draw(dealerTwo));
            dealerTwo.Add(draw(dealerTwo));
            var dealerNatural = Hand.Of(dealerTwo).IsNatural;

            // The players draw while under a target of their own; some by "chống non".
            if (!dealerNatural)
            {
                foreach (var key in keys)
                {
                    var hand = Hand.Of(cards[key]);
                    if (hand.IsNatural)
                    {
                        continue;
                    }

                    if (random.NextBelow(5) == 0)
                    {
                        cards[key].AddRange(AutoDraw.Draws(cards[key], AutoDraw.LeastTarget, XiDachVariants.AutoDrawTo21.AutoDrawMost, draw));
                        continue;
                    }

                    var target = 12 + random.NextBelow(9);
                    while (hand.CanDraw && hand.Total < target)
                    {
                        hand = hand.With(draw(hand.Cards));
                    }

                    cards[key] = [.. hand.Cards];
                }
            }

            var open = dealerNatural
                ? []
                : keys.Where(key => !Hand.Of(cards[key]).IsNatural).Select(key => new OpenHand(key, cards[key].Count)).ToList();
            var plan = dealerNatural ? null : DealerPlan.Make(dealerTwo, open, draw);
            var dealerCards = plan?.DealerCards ?? dealerTwo;
            dealerNaturals += dealerNatural ? 1 : 0;

            // The dealer stops only of age, with five cards, bust — or when nothing is left to check.
            var dealer = Hand.Of(dealerCards);
            Assert.True(
                dealerNatural || open.Count == 0 || dealer.Total >= Hand.DealerAge || dealer.Kind == HandKind.FiveCards || dealer.IsBusted,
                $"round {round}: the dealer stopped at {dealer.Total} with {dealer.Cards.Count} cards");
            Assert.Equal(used.Count, used.Distinct().Count());
            Assert.All(cards.Values, hand => Assert.InRange(hand.Count, 2, Hand.MostCards));

            // Bets: a main on every hand, now and then a pair, a dealer pair, a cross bet.
            var hands = keys.Select(key => new HandBets(
                key,
                cards[key],
                plan?.CheckedAt.GetValueOrDefault(key, 2) ?? 2,
                1_000L * (1 + random.NextBelow(100)),
                random.NextBelow(3) == 0 ? 1_000L * (1 + random.NextBelow(10)) : 0)).ToList();
            var dealerPairs = playerIds.Where(_ => random.NextBelow(4) == 0).Select(id => new DealerPairBet(id, 1_000)).ToList();
            var crosses = solo
                ? []
                : playerIds.SelectMany(id => playerIds.Where(target => target != id && random.NextBelow(6) == 0).Select(target => new CrossBet(id, target, 2_000))).ToList();

            var settled = Settlement.Settle(dealerCards, hands, dealerPairs, crosses);

            // Every result is the table's for the cards the dealer had when the hand's result was fixed.
            foreach (var bets in hands)
            {
                var expected = Showdown.Of(Hand.Of(bets.Cards), Hand.Of(dealerCards.Take(bets.DealerCount).ToList()));
                Assert.Equal(expected, settled.Results[bets.Key]);
                if (Showdown.LosesWhateverTheDealer(Hand.Of(bets.Cards)) && !dealerNatural)
                {
                    Assert.Equal(HandResult.Lose, settled.Results[bets.Key]);
                }

                mainStaked += bets.MainStake;
                mainBack += Paytable.MainReturned(bets.MainStake, settled.Results[bets.Key]);
                extras += Paytable.MainExtra(bets.MainStake, settled.Results[bets.Key]);
            }

            // The money: what each player staked, got back and owes on top adds up to the bets and the paytable.
            var staked = hands.Sum(h => h.MainStake + h.PlayerPairStake) + dealerPairs.Sum(b => b.Stake) + crosses.Sum(b => b.Stake);
            Assert.Equal(staked, settled.Players.Sum(p => p.Stake));
            Assert.Equal(settled.Players.Sum(p => p.Stake + p.ExtraDue - p.Returned), settled.HouseNet);
            Assert.All(settled.Players, p => Assert.InRange(p.Returned, 0, Paytable.PairReturnMultiple * p.Stake));
            pairStaked += hands.Sum(h => h.PlayerPairStake) + dealerPairs.Sum(b => b.Stake) + crosses.Sum(b => b.Stake);
            pairBack += settled.Players.Sum(p => p.Returned)
                - hands.Sum(h => Paytable.MainReturned(h.MainStake, settled.Results[h.Key]));
        }

        var mainReturn = (double)(mainBack - extras) / mainStaked;
        var pairReturn = (double)pairBack / pairStaked;
        output.WriteLine($"main bets return {mainReturn:P2} (random players), pairs {pairReturn:P2}, dealer naturals {dealerNaturals}");

        // Not the house edge of a good player — a guard against a paytable gone wrong by a whole stake: one eats fifteen on 1 in 17 is 94 %.
        Assert.InRange(pairReturn, 0.90, 0.98);
        Assert.InRange(mainReturn, 0.70, 1.05);
    }
}
