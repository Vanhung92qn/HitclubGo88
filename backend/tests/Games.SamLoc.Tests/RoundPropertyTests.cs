using Games.SamLoc.FoursOnly;
using Games.SamLoc.PairStraights;

namespace Games.SamLoc.Tests;

/// <summary>
/// Ten thousand whole rounds of each variant played at random from seeded deals — two to five players on seats of any number,
/// answers to "Báo Sâm?" at random, the machine's move now and then. The client never ends or unblocks a round by itself: a state
/// machine that gets stuck is a frozen table with money inside, and no error anywhere. Every round is settled, its
/// transcript written, read back and played again.
/// </summary>
public sealed class RoundPropertyTests
{
    [Theory]
    [InlineData("FoursOnly", 2, 3_000)]
    [InlineData("FoursOnly", 3, 2_500)]
    [InlineData("FoursOnly", 4, 2_500)]
    [InlineData("FoursOnly", 5, 2_000)]
    [InlineData("PairStraights", 2, 3_000)]
    [InlineData("PairStraights", 3, 2_500)]
    [InlineData("PairStraights", 4, 2_500)]
    [InlineData("PairStraights", 5, 2_000)]
    public void Every_random_round_ends_keeps_its_52_cards_balances_and_owes_no_seat_more_than_its_hold(string variant, int players, int rounds)
    {
        var (rules, rake) = variant == "FoursOnly"
            ? ((SamLocRules)FoursOnlyRules.Rules, FoursOnlyRules.DefaultRakeBasisPoints)
            : (PairStraightsRules.Rules, PairStraightsRules.DefaultRakeBasisPoints);
        var random = new Random((variant == "FoursOnly" ? 20261026 : 20261213) + players);
        var endings = Enum.GetValues<RoundEnding>().ToDictionary(ending => ending, _ => 0);
        var chops = 0;
        var chained = 0;
        var timeouts = 0;
        var resets = 0;

        for (var round = 0; round < rounds; round++)
        {
            var context = $"{players} players, round {round}";
            int[] seats = [.. Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players)];
            int? previous = random.Next(3) == 0 ? null : seats[random.Next(players)];
            var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()), previous);
            Assert.True(previous is null || deal.FirstSeat == previous, context);

            var start = Round.Start(deal, rules);
            var state = start.State;
            var transcript = new SamLocRoundTranscript(deal);

            if (!state.IsFinished)
            {
                Assert.True(start.Events.Single() is RoundStarted started && started.Hands.SequenceEqual(deal.Hands), context);
                (state, transcript) = Ask(state, transcript, random, context);
                var opened = Round.OpenPlay(state);
                var told = Assert.IsType<PlayOpened>(Assert.Single(opened.Events));
                Assert.True(told.LeaderSeat == (state.DeclarerSeat ?? deal.FirstSeat) && told.DeclarerSeat == state.DeclarerSeat, context);
                state = opened.State;
            }

            var undealt = deal.Hands.Aggregate(CardSet.FullDeck, (deck, h) => deck.Except(h.Hand));
            var pile = CardSet.Empty;
            var clientPasses = 0;
            var moves = 0;
            while (!state.IsFinished)
            {
                Assert.True(++moves <= Deal.HandSize * players * players, $"{context}: the round does not end");
                var seat = state.TurnSeat ?? throw new Xunit.Sdk.XunitException($"{context}: nobody is to act in a round that is not over");
                var acting = state.Seats.Single(s => s.Seat == seat);
                Assert.True(!acting.HasPassed && !acting.Hand.IsEmpty, $"{context}: the turn is with a seat that passed or holds nothing");

                // Anybody else is refused, and a refusal changes nothing.
                var other = seats[random.Next(players)];
                if (other != seat)
                {
                    var refused = Round.Pass(state, other);
                    Assert.True(refused.Refusal == MoveRefusal.NotYourTurn && ReferenceEquals(refused.State, state) && refused.Events.IsEmpty, context);
                }

                // A seat answering a declared round passes more often, or nobody would ever win a declaration.
                Move move;
                if (state.DeclarerSeat is { } declarer && declarer != seat && state.OnTable is not null && random.Next(10) < 8)
                {
                    move = Move.Pass;
                }
                else
                {
                    move = RandomRounds.Choose(state, random, out var timedOut);
                    timeouts += timedOut ? 1 : 0;
                }

                var byMachine = move == Round.TimeoutMove(state) && random.Next(2) == 0;
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{context}: seat {seat} {move} refused with {result.Refusal}");
                transcript = transcript.With(seat, move, byMachine);
                var after = result.State;

                if (move.IsPass)
                {
                    // The client clears its table by counting passes (SamFullScreenGameView.ts:1116-1122): a new trick when
                    // the count reaches the opponents that hold cards — every other seat, since a round ends at the first
                    // empty hand. The server must reset exactly then.
                    clientPasses++;
                    var clientResets = clientPasses >= players - 1;
                    clientPasses = clientResets ? 0 : clientPasses;
                    var reset = result.Events.OfType<TrickReset>().SingleOrDefault();
                    Assert.True(clientResets == (reset is not null), $"{context}: the client and the server disagree on a new trick");
                    resets += reset is null ? 0 : 1;
                    Assert.True(result.Events[0] == new TurnPassed(seat, after.TurnSeat!.Value), context);
                    Assert.True(after.HandOf(seat) == state.HandOf(seat), context);
                }
                else
                {
                    var play = rules.Classify(move.Cards) ?? throw new Xunit.Sdk.XunitException($"{context}: {move.Cards} was accepted");
                    Assert.True(state.OnTable is null ? state.Rules.CanLead(play) : state.Rules.Beats(play, state.OnTable), $"{context}: {play.Cards} was accepted on {state.OnTable?.Cards}");
                    Assert.True(state.HandOf(seat).ContainsAll(move.Cards) && !pile.Overlaps(move.Cards), context);
                    pile = pile.Union(move.Cards);

                    // A chop is what the rules call one, in a round nobody declared, owed by the seat that played what it chopped at
                    // the rules' price of it; it chops a chop when what it chopped was one.
                    var chopped = state.DeclarerSeat is null && state.OnTable is { } onTable && state.Rules.IsChopOf(play, onTable);
                    Assert.True(chopped == (result.Chop is not null), $"{context}: a chop that is not one, or one missed");
                    if (result.Chop is { } chop)
                    {
                        chops++;
                        chained += chop.ChopsAChop ? 1 : 0;
                        Assert.True(chop.ChopperSeat == seat && chop.ChoppedSeat == state.OnTableSeat && chop.PriceInCards == rules.ChopPriceInCards(state.OnTable!), context);
                        Assert.True(chop.ChopsAChop == state.OnTableIsAChop, context);
                    }

                    var told = Assert.Single(result.Events);
                    if (after.IsFinished)
                    {
                        Assert.True(told is RoundFinished finished && ReferenceEquals(finished.Outcome, after.Outcome), context);
                    }
                    else
                    {
                        Assert.True(told == new CardsPlayed(seat, play, after.HandOf(seat).Count, after.TurnSeat!.Value), $"{context}: {told}");
                        Assert.True(state.DeclarerSeat is null || state.DeclarerSeat == seat, $"{context}: a seat played on the declarer and the round went on");
                    }
                }

                // Nobody else's cards moved; the 52 cards are in the hands, in the pile or never dealt, each once.
                Assert.True(after.Seats.Where(s => s.Seat != seat).All(s => s.Hand == state.HandOf(s.Seat)), context);
                var inHands = after.Seats.Aggregate(CardSet.Empty, (all, s) => all.Union(s.Hand));
                Assert.True(inHands.Count == after.Seats.Sum(s => s.Hand.Count), $"{context}: two seats hold the same card");
                Assert.True(inHands.Union(pile).Union(undealt) == CardSet.FullDeck && inHands.Count + pile.Count + undealt.Count == Card.DeckSize, context);
                state = after;
            }

            var outcome = state.Outcome!;
            endings[outcome.Ending]++;
            AssertEnding(outcome, deal, context);
            AssertMoney(outcome, players, random.Next(1, 1_000_000), rake, context);

            // The record: written, read back to the same bytes, played again to the same end.
            var bytes = transcript.Encode();
            var read = SamLocRoundTranscript.Decode(SamLocRoundTranscript.Format, bytes);
            Assert.True(read.Encode().AsSpan().SequenceEqual(bytes), context);
            var replayed = read.Replay(rules).Outcome ?? throw new Xunit.Sdk.XunitException($"{context}: the replay does not end the round");
            Assert.True(
                replayed.Ending == outcome.Ending && replayed.FinisherSeat == outcome.FinisherSeat && replayed.GatekeeperSeat == outcome.GatekeeperSeat
                && replayed.Hands.SequenceEqual(outcome.Hands) && replayed.Chops.SequenceEqual(outcome.Chops),
                $"{context}: the replay ends otherwise");
        }

        // The run met every way a round can end, chops, the machine's moves and new tricks: it looked at what it checks.
        Assert.All(endings, pair => Assert.True(pair.Value > 0, $"{players} players: no round ended {pair.Key} ({string.Join(", ", endings)})"));
        Assert.True(chops > 0 && timeouts > 0 && resets > 0, $"chops {chops}, timeouts {timeouts}, resets {resets}");
        // A chop of a chop takes two bombs in one trick: FoursOnly chops nothing but twos, so never; at random, fewer than five
        // players hold too few bombs for one in a few thousand rounds — the five-player row sees them, PairStraightsTests builds them.
        Assert.True(rules.ChainedChops == ChainedChopPayee.EachChopper ? chained == 0 : players < Deal.MaximumPlayers || chained > 0, $"{variant}: {chained} chops of a chop");
    }

    // The asking: each seat, in a random order, declares now and then, declines often, says nothing sometimes; the play
    // starts when it settles or when the clock would run out.
    private static (SamLocRoundState, SamLocRoundTranscript) Ask(SamLocRoundState state, SamLocRoundTranscript transcript, Random random, string context)
    {
        foreach (var seat in state.Seats.Select(s => s.Seat).OrderBy(_ => random.Next()).ToArray())
        {
            if (Round.DeclaringSettled(state))
            {
                break;
            }

            var roll = random.Next(100);
            if (roll >= 60)
            {
                continue;
            }

            var declare = roll < 6;
            var answered = Round.Answer(state, seat, declare);
            if (declare && state.DeclarerSeat is not null)
            {
                Assert.True(answered.Refusal == MoveRefusal.SamTaken, context);
                continue;
            }

            Assert.True(answered.Accepted, $"{context}: seat {seat} answered and was refused: {answered.Refusal}");
            Assert.True(answered.Events.Single() == (declare ? new SamDeclared(seat) : new SamDeclined(seat)), context);
            Assert.True(Round.Answer(answered.State, seat, !declare).Refusal == MoveRefusal.AlreadyAnswered, context);
            state = answered.State;
            transcript = transcript.With(seat, declare ? Move.Declare : Move.Decline, byMachine: false);
        }

        return (state, transcript);
    }

    private static void AssertEnding(RoundOutcome outcome, Deal deal, string context)
    {
        var emptyHands = outcome.Hands.Count(h => h.Hand.IsEmpty);
        switch (outcome.Ending)
        {
            case RoundEnding.InstantWin:
                Assert.True(outcome.Hands.SequenceEqual(deal.Hands) && InstantWins.Winner(deal) == outcome.InstantWin, context);
                break;
            case RoundEnding.SamBlocked:
                Assert.True(emptyHands <= 1 && outcome.DeclarerSeat is { } d && d != outcome.FinisherSeat, context);
                break;
            default:
                Assert.True(emptyHands == 1 && outcome.Hands.Single(h => h.Hand.IsEmpty).Seat == outcome.FinisherSeat, context);
                Assert.True((outcome.Ending == RoundEnding.WentOutOnTwo) == (outcome.FinishingPlay!.Cards.CountOfRank(Card.TwoRank) > 0 && outcome.DeclarerSeat is null), context);
                Assert.True((outcome.Ending == RoundEnding.SamWon) == (outcome.DeclarerSeat == outcome.FinisherSeat), context);
                break;
        }
    }

    // The money of the round: nothing created, nothing lost, nobody above the amount held at the deal.
    private static void AssertMoney(RoundOutcome outcome, int players, long stake, int rake, string context)
    {
        var hold = outcome.Rules.MaximumLoss(stake, players);
        var settled = Settlement.Settle(outcome, stake, rake);
        Assert.True(settled.Seats.Sum(s => s.Net) + settled.Rake == 0, context);
        Assert.True(settled.Seats.All(s => s.OwedInCards <= outcome.Rules.Prices.MaximumBillInCards(players) && s.Net >= -hold), context);
        Assert.True(settled.Collected >= 0 && settled.Collected <= (players - 1) * hold, context);
        Assert.True(settled.Rake >= 0 && settled.Rake <= Settlement.RakeOf(settled.Collected, rake), context);
        Assert.True(settled.Seats.Length == players, context);
    }
}
