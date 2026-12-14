using Games.Phom.FlatEats;
using Games.Phom.RisingEats;

namespace Games.Phom.Tests;

/// <summary>
/// Whole rounds played at random from seeded deals — 10,000 of them under each version's rules, two, three and four players on
/// seats of any number.
/// The client never ends or unblocks a round by itself: a state machine that gets stuck is a frozen table with money
/// inside, and no error anywhere. After EVERY move: the 52 cards are each in one place, the eaten cards can still be laid,
/// nobody has more than four discards, a turn starts with a card to draw, an eat costs what the version says; at the end the
/// right seat covers, the money balances, no seat owes more than the hold, and the round's transcript plays again to the same end.
/// </summary>
public sealed class RoundPropertyTests
{
    [Theory]
    [InlineData(nameof(FlatEats), 2, 3_000)]
    [InlineData(nameof(FlatEats), 3, 3_000)]
    [InlineData(nameof(FlatEats), 4, 4_000)]
    [InlineData(nameof(RisingEats), 2, 3_000)]
    [InlineData(nameof(RisingEats), 3, 3_000)]
    [InlineData(nameof(RisingEats), 4, 4_000)]
    public void Every_random_round_ends_keeps_its_52_cards_balances_and_replays(string version, int players, int rounds)
    {
        var rising = version == nameof(RisingEats);
        PhomRuleSet rules = rising ? RisingEatsRules.Rules : FlatEatsRules.Rules;
        var random = new Random((rising ? 20261214 : 20261026) + players);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
            int? wantedFirst = random.Next(2) == 0 ? seats[random.Next(players)] : null;
            var deal = Deal.Shuffle(seats, wantedFirst, new SeededShuffleSource(random.Next()));
            var start = Round.Start(deal, rules);
            var state = start.State;
            var transcript = new RoundTranscript(deal);
            var outside = deal.Hands.Aggregate(CardSet.FullDeck, (deck, h) => deck.Except(h.Hand)).Except(CardSet.Of([.. deal.Stock]));

            Assert.True(deal.Stock.Length == (4 * players) - 1, context);
            Assert.True(start.Events.Single() is RoundStarted { FirstSeat: var first } && first == deal.FirstSeat, context);
            Assert.True(wantedFirst is null || deal.FirstSeat == wantedFirst, context);
            Check(state, outside, context);

            var moves = 0;
            RoundState? last = null;
            while (!state.IsFinished)
            {
                Assert.True(++moves <= 300, $"{context}: the round does not end");
                var seat = state.TurnSeat ?? throw new Xunit.Sdk.XunitException($"{context}: nobody is to act in a round that is not over");
                Assert.False(state.SeatOf(seat).IsDone, context);
                if (state.Step == TurnStep.Take)
                {
                    Assert.False(state.Stock.IsEmpty, $"{context}: a turn starts with nothing to draw");
                }

                // Somebody else, or something wrong, is refused, and a refusal changes nothing.
                var stranger = seats[random.Next(players)];
                var nonsense = Wrong(state, random);
                var refused = Round.Apply(state, stranger, nonsense);
                if (!refused.Accepted)
                {
                    Assert.True(ReferenceEquals(refused.State, state) && refused.Events.IsEmpty, context);
                }

                var move = RandomRounds.Choose(state, random, out var byMachine);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move} (machine {byMachine}) refused with {result.Refusal}");
                var told = result.Events[0];
                Saw(byMachine ? $"machine {move.Kind}" : move.Kind.ToString());

                // A lay or a send in the laying turn that leaves one card ends the round, told after it — under the rules that say
                // so, and then always; the hand it was laid from could have declared.
                var leftOne = told is MeldsLaid or CardsSent && state.IsLayingTurn && result.State.HandOf(seat).Count == 1;
                Assert.True(result.Events.Length == (leftOne && rules.WinsWithOneCardLeft ? 2 : 1), $"{context}: {string.Join(", ", result.Events)}");
                if (result.Events.Length == 2)
                {
                    Assert.True(result.Events[1] is RoundFinished { Outcome: var won } && ReferenceEquals(won, result.State.Outcome), context);
                    Assert.True(told is CardsSent || Round.Wins(state.HandOf(seat), state.SeatOf(seat).Eaten) is not null, $"{context}: a lay down to one card from a hand that cannot declare");
                }

                last = state;
                transcript = transcript.With(seat, move, byMachine);
                var after = result.State;

                switch (told)
                {
                    case CardDrawn drawn:
                        Assert.True(drawn.Seat == seat && drawn.Card == state.Stock[0] && after.HandOf(seat) == state.HandOf(seat).With(drawn.Card), context);
                        Saw(drawn.NoMeld ? "móm drawn" : "drawn");
                        break;
                    case CardEaten { Eat: var eat }:
                        Assert.True(eat.EaterSeat == seat && state.LastDiscard == (eat.VictimSeat, eat.Card), context);
                        Assert.True(eat.IsFinal == state.IsLayingTurn && eat.PriceInStakes == PriceOf(rising, state.Eats.Count(e => e.EaterSeat == seat), eat.IsFinal), context);
                        Saw($"eat price {eat.PriceInStakes}");
                        Assert.True(after.SeatOf(eat.VictimSeat).Discards.Length == state.SeatOf(eat.VictimSeat).Discards.Length - 1, context);
                        Saw(eat.IsFinal ? "final eat" : "eat");
                        break;
                    case MeldsLaid laid:
                        Assert.True(laid.Seat == seat && after.SeatOf(seat).HasLaid && after.SeatOf(seat).Eaten.IsEmpty && !after.HandOf(seat).IsEmpty, context);
                        Assert.True(laid.Melds.All(m => Meld.Classify(m.Meld.Cards) == m.Meld), context);
                        Assert.True(state.SeatOf(seat).Eaten.All(e => laid.Melds.Count(m => m.Meld.Cards.Contains(e)) == 1), context);
                        Assert.True(laid.Melds.All(m => m.Meld.Cards.Intersect(state.SeatOf(seat).Eaten).Count <= 1), context);
                        break;
                    case CardsSent sent:
                        Assert.True(sent.Seat == seat && sent.Cards.All(s => state.Table.Single(m => m.Id == s.MeldId).Seat != seat), context);
                        Assert.True(after.Table.All(m => Meld.Classify(m.Meld.Cards) == m.Meld), context);
                        break;
                    case CardDiscarded discarded:
                        Assert.True(discarded.Seat == seat && discarded.NextSeat == after.TurnSeat && after.LastDiscard == (seat, discarded.Card), context);
                        Assert.True(after.Step == TurnStep.Take && !after.SeatOf(discarded.NextSeat).IsDone, context);
                        Saw(after.IsLayingTurn ? "laying turn" : "turn");
                        Saw(state.SeatOf(seat).HasLaid && state.SeatOf(seat).Discards.Length == 3 ? "turn after laying" : "plain turn");
                        break;
                    case RoundFinished finished:
                        Assert.True(ReferenceEquals(finished.Outcome, after.Outcome), context);
                        break;
                    default:
                        throw new Xunit.Sdk.XunitException($"{context}: {told}");
                }

                state = after;
                if (!state.IsFinished)
                {
                    Check(state, outside, context);
                    var viewer = seats[random.Next(players)];
                    var view = Round.ViewOf(state, viewer);
                    Assert.True(view.Hand == state.HandOf(viewer) && CardSet.Of([.. view.Arranged]) == view.Hand && view.Arranged.Length == view.Hand.Count, context);
                    Assert.True(view.Others.All(o => o.CardsLeft == state.HandOf(o.Seat).Count), context);
                }
            }

            var outcome = state.Outcome!;
            Saw($"ending {outcome.Ending}");
            if (outcome.Ending == RoundEnding.Played)
            {
                Assert.True(state.Stock.IsEmpty && state.Seats.All(s => s.Discards.Length == Deal.TurnsPerSeat), $"{context}: a round played out uses the whole stock");

                // The places: the seats that laid by points, then by who laid first; a seat that never laid is "móm".
                var laid = state.Seats.Where(s => s.HasLaid).OrderBy(s => s.Hand.Points).ThenBy(s => s.LaidOrder).Select(s => s.Seat).ToList();
                ResultPlace[] byPosition = [ResultPlace.First, ResultPlace.Second, ResultPlace.Third, ResultPlace.Last];
                Assert.True(laid.Select(seat => outcome.SeatOf(seat).Place).SequenceEqual(byPosition.Take(laid.Count)), context);
                Assert.True(state.Seats.Where(s => !s.HasLaid && s.Seat != outcome.WinnerSeat).All(s => outcome.SeatOf(s.Seat).Place == ResultPlace.NoMeld), context);
                Assert.True(outcome.Seats.All(s => s.Points == s.Hand.Points && s.Hand == state.HandOf(s.Seat)), context);
                Assert.True(laid.Count > 0 || outcome.SeatOf(outcome.WinnerSeat).Points == state.Seats.Min(s => s.Hand.Points), context);
                Saw(state.Seats.All(s => !s.HasLaid) ? "nobody laid" : state.Seats.Any(s => !s.HasLaid) ? "móm" : "everybody laid");
            }
            else
            {
                // Who covers, worked out again: Sunwin, the seat three of whose cards the winner ate; Hitclub and Go88, for a win in the
                // winner's laying turn, the seat that ate the last final card — unless the winner did.
                var finalEat = outcome.Eats.LastOrDefault(eat => eat.IsFinal);
                int? covering = rising
                    ? last!.TurnSeat == outcome.WinnerSeat && last.IsLayingTurn && finalEat is not null && finalEat.EaterSeat != outcome.WinnerSeat ? finalEat.EaterSeat : null
                    : outcome.Eats.Where(eat => eat.EaterSeat == outcome.WinnerSeat).GroupBy(eat => eat.VictimSeat).Where(eats => eats.Count() >= 3).Select(eats => (int?)eats.Key).SingleOrDefault();
                Assert.True(outcome.CoveringSeat == covering, $"{context}: seat {outcome.CoveringSeat} covers, not {covering}");
                Saw(outcome.CoveringSeat is null ? "win" : "covered win");
                Saw($"place {outcome.SeatOf(outcome.WinnerSeat).Place}");
            }

            // The money: every bill paid, no seat beyond the hold, nothing created or lost.
            var stake = 1 + random.Next(1_000_000);
            var settlement = Settlement.Settle(outcome, stake, Settlement.DefaultRakeBasisPoints);
            Assert.True(settlement.Seats.Sum(s => s.Net) + settlement.Rake == 0, context);
            Assert.True(settlement.Seats.All(s => s.Net >= -rules.MaximumLoss(stake, players)), context);
            Assert.True(settlement.Seats.All(s => s.OwedInStakes <= rules.MaximumOwedInStakes(players)), context);

            // Hitclub and Go88 at three and four seats: below the hold, at most 7 × (n − 2) + 5 + 10 × (n − 1) — 32 and 49 (§17.2).
            Assert.True(!rising || players == 2 || settlement.Seats.All(s => s.OwedInStakes <= (7 * (players - 2)) + 5 + (10 * (players - 1))), context);
            Saw($"most owed {settlement.Seats.Max(s => s.OwedInStakes)}");

            // The transcript: the same bytes read back to the same round, and the round played again to the same end.
            var decoded = RoundTranscript.Decode(RoundTranscript.Format, transcript.Encode());
            Assert.Equal(transcript.Encode(), decoded.Encode());
            var replayed = decoded.Replay(rules).Outcome!;
            Assert.True(replayed.WinnerSeat == outcome.WinnerSeat && replayed.Ending == outcome.Ending && replayed.Seats.SequenceEqual(outcome.Seats), context);
            Assert.True(replayed.Eats.SequenceEqual(outcome.Eats), context);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, seen.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}: {s.Value}")));

        // The checks above looked at every kind of round: a check that never saw what it guards proves nothing.
        List<string> mustSee = ["Eat", "final eat", "Lay", "Send", "Discard", "Declare", "machine Draw", "machine Discard", "machine Lay", "móm drawn",
            "laying turn", "turn after laying", "ending Played", "ending Win", "ending DryWin", "win", "móm", "everybody laid", "eat price 1", "eat price 4"];
        if (rising)
        {
            // A win by a send at two seats needs the other seat laid before the winner's laying turn: no random round of two seats
            // reaches it; RisingEatsTests' scripted rounds do.
            mustSee.AddRange(["eat price 2", "ending LaidWin", "covered win"]);
            if (players > 2)
            {
                mustSee.Add("ending SentWin");
            }
        }

        Assert.All(mustSee, what => Assert.True(seen.ContainsKey(what), $"{version}, {players} players: no round had \"{what}\"; seen: {string.Join(", ", seen.Keys.Order())}"));

        // A covered win of Sunwin needs a winner that ate three cards of one seat: the random rounds of three and four seats reach
        // it; at two seats it is MaximumLossTests' scripted round, the one that owes the whole hold.
        Assert.True(players == 2 || seen.ContainsKey("covered win"), $"{version}, {players} players: no round had a covered win");
    }

    // F1, written out again: Sunwin 1 a card; Hitclub and Go88 1 for the first card a seat eats and 2 for every later one. The final
    // card 4 in both.
    private static int PriceOf(bool rising, int eatenBefore, bool isFinal) =>
        isFinal ? 4 : !rising || eatenBefore == 0 ? 1 : 2;

    // Everything a seat may see stays apart: each of the 52 cards is in one hand, one pile, one meld, the stock, or the
    // part of the deck the round does not use — and the eaten cards of a seat that has not laid can still be laid.
    private static void Check(RoundState state, CardSet outside, string context)
    {
        var places = new List<CardSet> { outside, CardSet.Of([.. state.Stock]) };
        places.AddRange(state.Seats.Select(s => s.Hand));
        places.AddRange(state.Seats.Select(s => CardSet.Of([.. s.Discards])));
        places.AddRange(state.Table.Select(m => m.Meld.Cards));
        Assert.True(places.Sum(p => p.Count) == Card.DeckSize, $"{context}: {places.Sum(p => p.Count)} cards");
        Assert.True(places.Aggregate(CardSet.Empty, (all, p) => all.Union(p)) == CardSet.FullDeck, $"{context}: a card is in two places");

        foreach (var seat in state.Seats)
        {
            Assert.True(seat.Discards.Length <= Deal.TurnsPerSeat && seat.Hand.ContainsAll(seat.Eaten), context);
            Assert.True(seat.HasLaid ? seat.Eaten.IsEmpty : Melds.CanLayEaten(seat.Hand, seat.Eaten), $"{context}: seat {seat.Seat} cannot lay what it ate");
            var held = seat.Seat == state.TurnSeat && state.Step == TurnStep.Act ? 10 : 9;
            Assert.True(seat.HasLaid || seat.Hand.Count == held, $"{context}: seat {seat.Seat} holds {seat.Hand.Count} cards");
        }
    }

    // A move picked without looking: of any kind, of any cards, often wrong.
    private static Move Wrong(RoundState state, Random random)
    {
        var cards = CardSet.Of([.. Enumerable.Range(0, random.Next(4)).Select(_ => new Card(random.Next(Card.DeckSize))).Distinct()]);
        return (MoveKind)(1 + random.Next(6)) switch
        {
            MoveKind.Draw => Move.Draw,
            MoveKind.Eat => Move.Eat,
            MoveKind.Lay => Move.Lay(cards),
            MoveKind.Send => Move.Send(cards),
            MoveKind.Discard when !cards.IsEmpty => Move.Discard(cards.Lowest),
            MoveKind.Discard => Move.Discard(new Card(random.Next(Card.DeckSize))),
            _ => Move.Declare,
        };
    }
}
