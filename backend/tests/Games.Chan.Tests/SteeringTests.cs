using System.Collections.Immutable;

namespace Games.Chan.Tests;

/// <summary>
/// The levers' pure part (docs/THIET-KE-CHAN.md §15, owner-approved 2026-11-07): the deal chosen at the dealer's flip (a heaven win built
/// for a seat, a strongest or weakest hand, a bias by rank) and the stock policy a draw follows (fed seats, starved seats) — over every
/// choice of groups, and over thousands of rounds the Mốc brain plays at every seat.
/// </summary>
public sealed class SteeringTests
{
    [Fact]
    public void A_heaven_win_makes_the_target_the_dealer_with_twenty_winning_cards_whatever_groups_the_drawer_chose()
    {
        var source = new Seeded(new Random(408_11));
        var built = 0;
        for (var seats = Round.MinSeats; seats <= Round.MaxSeats; seats++)
        {
            for (var drawer = 0; drawer < seats; drawer++)
            {
                for (var target = 0; target < seats; target++)
                {
                    for (var stock = 1; stock <= RoundSetup.Groups; stock++)
                    {
                        for (var flip = 1; flip <= RoundSetup.Groups; flip++)
                        {
                            if (flip == stock)
                            {
                                continue;
                            }

                            var setup = new RoundSetup(seats, Shuffle.Deck(source), drawer, [.. Enumerable.Repeat(false, seats)], WinRule.Free);
                            var deck = DealSteering.HeavenWin(setup, stock, flip, target, source);
                            Assert.NotNull(deck);
                            Assert.Equal(Card.Deck.Order(), deck.Value.Order());
                            var dealt = DealSteering.Dealt(setup with { Deck = deck.Value }, stock, flip);
                            Assert.Equal(target, dealt.Dealer);
                            Assert.Equal(HandShape.CardsToWin, dealt.Seats[target].Hand.Length);

                            // The rules themselves offer the win once the deal's animation ends.
                            var opened = Round.Elapse(dealt, dealt.StageDeadline!.Value).Round;
                            Assert.Equal(Stage.Opening, opened.Stage);
                            Assert.True(opened.OptionsOf(target).HasFlag(SeatOptions.DeclareWin));
                            RandomRounds.AssertCardsKept(opened);
                            built++;
                        }
                    }
                }
            }
        }

        Assert.Equal(20 * ((2 * 2) + (3 * 3) + (4 * 4)), built);
    }

    [Fact]
    public void The_strongest_and_the_weakest_deals_tilt_the_target_seat_and_a_bias_ranks_hands_by_label()
    {
        var random = new Random(408_12);
        var source = new Seeded(random);
        int strongestTop = 0, weakestBottom = 0, agreeing = 0, disagreeing = 0, trials = 300;
        for (var trial = 0; trial < trials; trial++)
        {
            var seats = 2 + (trial % 3);
            var setup = RandomRounds.Setup(random, seats);
            var stock = 1 + random.Next(RoundSetup.Groups);
            var flip = 1 + ((stock + random.Next(RoundSetup.Groups - 1)) % RoundSetup.Groups);
            var target = random.Next(seats);

            var strong = Strengths(DealSteering.Dealt(setup with { Deck = DealSteering.Strongest(setup, stock, flip, target, source) }, stock, flip));
            strongestTop += strong[target] >= strong.Where((_, seat) => seat != target).Max() ? 1 : 0;
            var weak = Strengths(DealSteering.Dealt(setup with { Deck = DealSteering.Weakest(setup, stock, flip, target, source) }, stock, flip));
            weakestBottom += weak[target] <= weak.Where((_, seat) => seat != target).Min() ? 1 : 0;

            // A test account (3) above a bot (2) above the others (0).
            int[] ranks = [.. Enumerable.Range(0, seats).Select(seat => seat == target ? 3 : seat == (target + 1) % seats ? 2 : 0)];
            var biased = Strengths(DealSteering.Dealt(setup with { Deck = DealSteering.Bias(setup, stock, flip, ranks, source)!.Value }, stock, flip));
            for (var a = 0; a < seats; a++)
            {
                for (var b = 0; b < seats; b++)
                {
                    if (ranks[a] > ranks[b] && biased[a] != biased[b])
                    {
                        (biased[a] > biased[b] ? ref agreeing : ref disagreeing)++;
                    }
                }
            }

            Assert.Null(DealSteering.Bias(setup, stock, flip, [.. Enumerable.Repeat(0, seats)], source));
        }

        Assert.True(strongestTop >= trials * 9 / 10, $"the target held the strongest hand in {strongestTop} of {trials}");
        Assert.True(weakestBottom >= trials * 9 / 10, $"the target held the weakest hand in {weakestBottom} of {trials}");
        Assert.True(agreeing >= 10 * disagreeing, $"the bias agreed {agreeing}, disagreed {disagreeing}");
    }

    [Fact]
    public void A_draw_takes_the_first_card_that_serves_any_card_of_the_stock_and_a_plain_round_the_top_one()
    {
        var random = new Random(408_13);
        var checkedCases = 0;
        for (var trial = 0; trial < 5_000 && checkedCases < 200; trial++)
        {
            var setup = RandomRounds.Setup(random, 2);
            var dealt = DealSteering.Dealt(setup, 1, 2);
            var seat = random.Next(2);
            var wins = StockPolicy.WinningFaces(dealt, [seat]);
            if (wins.Count == 0)
            {
                // Make the seat wait: its hand of a heaven win less one card is nineteen cards waiting on at least that card's face.
                var heaven = DealSteering.Dealt(setup with { Deck = DealSteering.HeavenWin(setup, 1, 2, seat, new Seeded(random))!.Value }, 1, 2);
                var hand = heaven.Seats[seat].Hand.RemoveAt(random.Next(HandShape.CardsToWin));
                dealt = dealt with { Seats = dealt.Seats.SetItem(seat, dealt.Seats[seat] with { Hand = hand }) };
                wins = StockPolicy.WinningFaces(dealt, [seat]);
            }

            Assert.NotEmpty(wins);
            var taken = dealt.Seats.SelectMany(state => state.Hand).ToHashSet();
            var winning = Card.Deck.Where(card => !taken.Contains(card) && wins.Contains(card.Face)).ToList();
            var other = Card.Deck.Where(card => !taken.Contains(card) && !wins.Contains(card.Face)).ToList();
            if (winning.Count == 0 || other.Count < 3)
            {
                continue;
            }

            // Fed: its only winning card lies last — it is drawn (one card stays, whichever).
            var fed = dealt with { Stock = [.. other.Take(4), winning[0]], Setup = dealt.Setup with { Policy = new StockPolicy([seat], []) } };
            Assert.Equal(4, fed.Setup.Policy.Pick(fed));

            // Starved: every card wins for it but the last — the last is drawn, a winning card stays.
            var starved = dealt with { Stock = [.. Enumerable.Repeat(winning[0], 4), other[0]], Setup = dealt.Setup with { Policy = new StockPolicy([], [seat]) } };
            Assert.Equal(4, starved.Setup.Policy.Pick(starved));

            // Every card wins for it: the top one is drawn. And no policy: always the top one.
            var forced = dealt with { Stock = [.. Enumerable.Repeat(winning[0], 3)], Setup = dealt.Setup with { Policy = new StockPolicy([], [seat]) } };
            Assert.Equal(0, forced.Setup.Policy.Pick(forced));
            var plain = dealt with { Stock = [other[0], winning[0]] };
            Assert.Equal(0, plain.Setup.Policy.Pick(plain));

            // And the first card that serves is drawn when one does.
            var served = dealt with { Stock = [other[0], other[1], winning[0], other[2]], Setup = dealt.Setup with { Policy = new StockPolicy([seat], []) } };
            Assert.Equal(2, served.Setup.Policy.Pick(served));
            var spared = dealt with { Stock = [winning[0], winning[0], other[0], other[1]], Setup = dealt.Setup with { Policy = new StockPolicy([], [seat]) } };
            Assert.Equal(2, spared.Setup.Policy.Pick(spared));
            checkedCases++;
        }

        Assert.Equal(200, checkedCases);
    }

    [Theory]
    [InlineData(PolicyKind.WinEarly)]
    [InlineData(PolicyKind.NeverWin)]
    [InlineData(PolicyKind.AutoLose)]
    public void Over_rounds_the_brain_plays_a_policy_feeds_its_fed_seats_and_starves_its_starved_ones_and_replays_exactly(PolicyKind kind)
    {
        var random = new Random(408_14 + (int)kind);
        var source = new Seeded(random);
        var ways = new List<string>();
        var passedOver = 0;
        int rounds = 1_000, fedWins = 0, starvedWins = 0, otherWins = 0, draws = 0, fedServed = 0, starvedForced = 0;
        for (var game = 0; game < rounds; game++)
        {
            var seats = 2 + (game % 3);
            var setup = RandomRounds.Setup(random, seats, (WinRule)(1 + (game % 4)));
            var target = random.Next(seats);
            var others = Enumerable.Range(0, seats).Where(seat => seat != target).ToImmutableArray();
            var policy = kind switch
            {
                PolicyKind.WinEarly => new StockPolicy([target], others),
                PolicyKind.NeverWin => new StockPolicy([], [target]),
                // The bots fed (one or more), the people starved.
                _ => new StockPolicy([.. Enumerable.Range(0, seats).Where(seat => seat == target || (seat != (target + 1) % seats && random.Next(2) == 0))], []),
            };
            if (kind == PolicyKind.AutoLose)
            {
                policy = policy with { Starved = [.. Enumerable.Range(0, seats).Where(seat => !policy.Fed.Contains(seat))] };
            }

            setup = setup with { Policy = policy };

            var now = 1_000_000L;
            var round = Round.Start(setup, now).Round;
            var calls = new List<Call>();
            for (var guard = 0; round.Stage != Stage.Ended; guard++)
            {
                Assert.True(guard < 5_000, "the round never ends");
                RoundChange change;
                var awaited = random.Next(12) == 0 ? null : round.Awaited.OrderBy(_ => random.Next()).FirstOrDefault();
                var move = awaited is null ? null : ChanBrain.Decide(SeatSight.Of(round, awaited.Seat), source);
                if (awaited is not null && move is not null)
                {
                    now = Math.Min(now + random.Next(0, 1_500), awaited.Deadline);
                    calls.Add(new Call.Play(awaited.Seat, move, now));
                    change = Round.Apply(round, awaited.Seat, move, now);
                    Assert.True(change.Accepted);
                }
                else
                {
                    now = Math.Max(now, round.NextDeadline!.Value);
                    calls.Add(new Call.Tick(now));
                    change = Round.Elapse(round, now);
                }

                var before = round;
                foreach (var moment in change.Moments)
                {
                    if (moment.Events.OfType<RoundEvent.Drew>().FirstOrDefault() is { } drew)
                    {
                        draws++;
                        // The card drawn, and the cards passed over sent to the bottom in their order.
                        var drawable = before.Stock;
                        var index = before.Stock.IndexOf(drew.Card);
                        Assert.True(index >= 0, "the card drawn was not in the stock");
                        Assert.Equal([.. before.Stock[(index + 1)..], .. before.Stock[..index]], moment.Round.Stock);
                        passedOver += index > 0 ? 1 : 0;
                        var fedFaces = StockPolicy.WinningFaces(before, policy.Fed);
                        var starvedFaces = StockPolicy.WinningFaces(before, policy.Starved);
                        if (drawable.Any(card => fedFaces.Contains(card.Face) && !starvedFaces.Contains(card.Face)))
                        {
                            // A card that serves a fed seat was there: it is the one drawn, and a fed seat may win on it.
                            Assert.Contains(drew.Card.Face, fedFaces);
                            Assert.DoesNotContain(drew.Card.Face, starvedFaces);
                            Assert.Contains(moment.Round.Awaited, entry => policy.Fed.Contains(entry.Seat) && (entry.Options & (SeatOptions.DeclareWin | SeatOptions.ClaimWin)) != 0);
                            fedServed++;
                        }

                        if (starvedFaces.Contains(drew.Card.Face))
                        {
                            // Only when no drawable card spared every starved seat.
                            Assert.All(drawable, card => Assert.Contains(card.Face, starvedFaces));
                            starvedForced++;
                        }
                        else if (moment.Round.Exposure?.Card == drew.Card)
                        {
                            Assert.DoesNotContain(moment.Round.Awaited, entry => policy.Starved.Contains(entry.Seat) && (entry.Options & (SeatOptions.DeclareWin | SeatOptions.ClaimWin)) != 0);
                        }
                    }

                    RandomRounds.AssertCardsKept(moment.Round);
                    before = moment.Round;
                }

                round = change.Round;
            }

            Assert.Equal(RandomRounds.Fingerprint(round), RandomRounds.Fingerprint(RandomRounds.Replay(setup, calls)));
            if (round.Winner is { } winner)
            {
                if (policy.Fed.Contains(winner))
                {
                    fedWins++;
                }
                else if (policy.Starved.Contains(winner))
                {
                    starvedWins++;
                    ways.Add($"{round.Win!.Way}/{round.Win.WinningCard}/{round.StockDraws}");
                }
                else
                {
                    otherWins++;
                }
            }
        }

        // What a policy can do: a starved seat still wins when every card left in the stock lets it (the stock's end), on a claim of a
        // discard (chíu ù), or as dealt — a few rounds in a hundred.
        var said = $"{kind}: fed {fedWins}, starved {starvedWins}, other {otherWins} wins of {rounds}; {draws} draws, {passedOver} below the top, fed served {fedServed}, starved forced {starvedForced}; starved wins {string.Join(' ', ways.GroupBy(way => way.Split('/')[0]).Select(group => $"{group.Key} {group.Count()}"))}";
        Console.WriteLine(said);
        Assert.True(draws > 10_000, said);
        Assert.True(passedOver > 100, said);
        // One seat starved: it wins ~5 rounds in 100 (left alone, about one in the table's seats); all but the fed one: ~11 in 100 between them.
        Assert.True(starvedWins * 100 <= rounds * (kind == PolicyKind.WinEarly ? 12 : 6), said);
        if (kind != PolicyKind.NeverWin)
        {
            Assert.True(fedServed > 100, said);
            Assert.True(fedWins * 100 >= rounds * 70, said);
        }

        Assert.True(starvedForced * 100 < draws, said);
    }

    [Fact]
    public void A_seat_cannot_eat_with_its_last_card_there_would_be_nothing_to_discard()
    {
        // Found by the policies: a seat of nine laid pairs and one loose card ate with it and then had to discard from an empty hand.
        var setup = RandomRounds.Setup(new Random(408_16), 2);
        var dealt = DealSteering.Dealt(setup, 1, 2);
        var seat = dealt.Next(dealt.Dealer);
        var last = dealt.Seats[seat].Hand[0];
        var offered = Card.Deck.First(card => card.Face == last.Face && card != last && !dealt.Seats.Any(state => state.Hand.Contains(card)));
        var turn = dealt with
        {
            Seats = dealt.Seats.SetItem(seat, dealt.Seats[seat] with { Hand = [last] }).SetItem(dealt.Dealer, dealt.Seats[dealt.Dealer] with { Spot = [offered] }),
            Stage = Stage.Turn,
            Actor = seat,
            Offered = offered,
            OfferedFrom = dealt.Dealer,
            StageDeadline = null,
            Awaited = [new Awaited(seat, SeatOptions.Eat | SeatOptions.Draw, 1_000)],
        };
        Assert.Equal(Refusal.BadCard, Round.Apply(turn, seat, new Move.Eat(last), 0).Refused);

        // With a second card it may.
        var two = turn with { Seats = turn.Seats.SetItem(seat, turn.Seats[seat] with { Hand = [last, dealt.Seats[seat].Hand[1]] }) };
        Assert.True(Round.Apply(two, seat, new Move.Eat(last), 0).Accepted);
    }

    [Fact]
    public void A_policy_naming_seats_off_the_table_or_a_seat_both_fed_and_starved_does_not_start()
    {
        var setup = RandomRounds.Setup(new Random(408_15), 3);
        Assert.Throws<ArgumentException>(() => Round.Start(setup with { Policy = new StockPolicy([3], []) }, 0));
        Assert.Throws<ArgumentException>(() => Round.Start(setup with { Policy = new StockPolicy([1], [1]) }, 0));
        Assert.Throws<ArgumentException>(() => Round.Start(setup with { Policy = new StockPolicy([], [0, 0]) }, 0));
        Assert.Equal(Stage.DealerDraw, Round.Start(setup with { Policy = new StockPolicy([0], [1, 2]) }, 0).Round.Stage);
    }

    public enum PolicyKind
    {
        WinEarly,
        NeverWin,
        AutoLose,
    }

    private static int[] Strengths(Round dealt) => [.. dealt.Seats.Select(seat => DealSteering.Strength(seat.Hand))];

    private sealed class Seeded(Random random) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}
