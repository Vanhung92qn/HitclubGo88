using System.Collections.Immutable;

namespace Games.XiTo.Tests;

/// <summary>
/// Whole rounds played at random, a hundred thousand of them, two to five seats, chips from one ante to two hundred, every
/// kind of move — refused ones too — and choices left to the clock. The client never ends or unblocks a round by itself: a
/// round that gets stuck is a frozen table with chips inside, and a settlement off by one chip is money made or lost with
/// no error anywhere. A hole card or a card of a later street in a public event is a hand given away. So every round must
/// end, every chip must be where the rules say, and every public event must hold only cards already face up. Each version
/// plays its own hundred thousand: Sunwin's (7) and Hitclub's and Go88's (2007), whose betting opens on the third card with
/// no cap on a raise.
/// </summary>
public sealed class RoundPropertyTests
{
    private const int Rounds = 100_000;

    [Theory]
    [InlineData(XiToVariants.CappedFourStreetsGameId)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId)]
    public void Every_random_round_ends_tells_no_hidden_card_and_puts_every_chip_where_the_rules_say(int gameId)
    {
        var rules = XiToVariants.Of(gameId).Rules;
        var random = new Random(20261028);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < Rounds; round++)
        {
            var players = 2 + (round % (Deal.MaximumPlayers - 1));
            var context = $"game {gameId}, round {round}, {players} players";
            var setup = RandomRounds.Setup(random, players, rules);
            var seats = setup.Deal.SeatNumbers.ToArray();

            var state = Round.Start(setup).State;
            var transcript = new XiToRoundTranscript(setup);
            var pots = ImmutableArray<PotSoFar>.Empty;
            var foldedIn = new Dictionary<int, int>();
            var steps = 0;
            while (!state.IsFinished)
            {
                if (++steps > 2_000)
                {
                    Assert.Fail($"{context}: the round does not end");
                }

                Holds(state, context);
                if (state.Phase == RoundPhase.Betting && state.Street < rules.FirstBettingStreet)
                {
                    Assert.Fail($"{context}: a seat bets in street {state.Street}, before the version's first, {rules.FirstBettingStreet}");
                }

                MoveResult result;
                if (state.Phase == RoundPhase.Reveal)
                {
                    Assert.Equal(MoveRefusal.Revealing, Round.Apply(state, seats[random.Next(players)], Move.Check).Refusal);
                    if (random.Next(8) == 0)
                    {
                        Saw("reveal timeout");
                        result = Round.RevealTimeout(state);
                        transcript = transcript.With(RecordedStep.Timeout);
                    }
                    else
                    {
                        var seat = seats[random.Next(players)];
                        result = Round.Reveal(state, seat, RandomRounds.RevealCode(state, seat, random));
                        if (result.Accepted)
                        {
                            transcript = transcript.With(RecordedStep.Revealing(seat, result.State.SeatOf(seat).Revealed!.Value));
                        }
                    }
                }
                else
                {
                    var turn = state.TurnSeat!.Value;
                    if (random.Next(10) == 0)
                    {
                        var other = seats[random.Next(players)];
                        if (other != turn)
                        {
                            var refused = Round.Apply(state, other, Move.Call);
                            Assert.Contains(refused.Refusal, new MoveRefusal?[] { MoveRefusal.NotYourTurn, MoveRefusal.Folded });
                            Assert.Same(state, refused.State);
                        }
                    }

                    var range = Round.RaiseRange(state, turn);
                    if (range is { } offered)
                    {
                        // Up to the version's cap above the call, or to everything anybody could answer when it has none.
                        var most = rules.MostRaiseStakes is { } cap ? Math.Min(cap * setup.Stake, offered.AllIn) : offered.AllIn;
                        Assert.Equal(most, offered.Most);
                        if (offered.Most > XiToVariants.Of(XiToVariants.CappedFourStreetsGameId).Rules.MostRaiseStakes!.Value * setup.Stake)
                        {
                            Saw("above twenty stakes");
                        }
                    }

                    var (move, byMachine) = RandomRounds.Choose(state, turn, range, random);
                    result = Round.Apply(state, turn, move, byMachine);
                    if (result.Accepted)
                    {
                        Saw(move.Kind.ToString());
                        transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
                        if (move.Kind == MoveKind.Fold)
                        {
                            foldedIn[turn] = state.Street;
                        }
                    }
                }

                if (!result.Accepted)
                {
                    Saw("refused");
                    Assert.Same(state, result.State);
                    Assert.Empty(result.Events);
                    continue;
                }

                pots = TellsNothingHidden(state, result, pots, context, Saw);
                OpensWhereTheVersionSays(rules, state, result, context, Saw);
                state = result.State;
                SeesNothingHidden(state, seats[random.Next(players)], foldedIn, context, Saw);
            }

            Settled(state, transcript, pots, context, Saw);
        }

        // The run saw every path it claims to check.
        string[] paths = ["reveal timeout", "Raise", "Fold", "Check", "Call", "refused", "street 4", "showdown", "left alone", "dealt out", "side pots", "rake", "folded seat seen"];
        string[] versionPaths = rules.FirstBettingStreet == 1 ? ["opened on the cards turned"] : ["third card dealt with the turn", "above twenty stakes"];
        foreach (var path in paths.Concat(versionPaths))
        {
            Assert.True(seen.GetValueOrDefault(path) > 0, $"no round took the path {path}");
        }
    }

    // The betting opens in the version's first street: on the cards turned, a seat named to bet; or, the third card dealt in
    // the same step, a street that no move closed, its pots the antes.
    private static void OpensWhereTheVersionSays(XiToRuleSet rules, XiToRoundState before, MoveResult result, string context, Action<string> saw)
    {
        if (result.Events.OfType<CardsRevealed>().SingleOrDefault() is not { } turned)
        {
            Assert.All(result.Events.OfType<StreetDealt>(), street => Assert.NotNull(street.Closing));
            return;
        }

        var dealt = result.Events.OfType<StreetDealt>().ToArray();
        if (result.State.IsFinished)
        {
            Assert.Null(turned.FirstSeat);
            Assert.Empty(dealt);
            return;
        }

        if (rules.FirstBettingStreet == 1)
        {
            Assert.NotNull(turned.FirstSeat);
            Assert.Empty(dealt);
            Assert.Equal((RoundPhase.Betting, 1, before.MaxBet), (result.State.Phase, result.State.Street, result.State.MaxBet));
            saw("opened on the cards turned");
            return;
        }

        Assert.Null(turned.FirstSeat);
        var street = Assert.Single(dealt);
        if (street.Closing is not null || street.Street != 2 || result.Events[^1] != street)
        {
            Assert.Fail($"{context}: the cards turned are followed by street {street.Street}, closed by {street.Closing}");
        }

        Assert.Equal((RoundPhase.Betting, 2, 0L, (int?)street.FirstSeat), (result.State.Phase, result.State.Street, result.State.MaxBet, result.State.TurnSeat));
        Assert.All(result.State.Seats, seat => Assert.Equal((0L, false, before.Setup.Stake), (seat.StreetBet, seat.HasActed, seat.Committed)));
        Assert.Equal(before.Seats.Length * before.Setup.Stake, street.Pots.Sum(pot => pot.Amount));
        var opener = result.State.Seats.Where(seat => seat.CanBet).MaxBy(seat => new Showing(seat.UpCards(2)).Key);
        Assert.Equal(opener.Seat, street.FirstSeat);
        saw("third card dealt with the turn");
    }

    // What holds at every moment of a round.
    private static void Holds(XiToRoundState state, string context)
    {
        Assert.InRange(state.Street, 1, Round.Streets);
        foreach (var seat in state.Seats)
        {
            if (seat.StreetBet < 0 || seat.StreetBet > seat.Committed || seat.Committed > seat.Chips)
            {
                Assert.Fail($"{context}: seat {seat.Seat} bets {seat.StreetBet} in the street, {seat.Committed} in all, of {seat.Chips}");
            }

            if (!seat.Folded && seat.StreetBet > state.MaxBet)
            {
                Assert.Fail($"{context}: seat {seat.Seat} is above the street's bet");
            }
        }

        if (state.Phase == RoundPhase.Betting)
        {
            var turn = state.SeatOf(state.TurnSeat!.Value);
            if (!turn.CanBet || (state.Seats.Count(s => s.CanBet) < 2 && turn.StreetBet == state.MaxBet))
            {
                Assert.Fail($"{context}: seat {turn.Seat} is to act and cannot, or has nobody to bet against");
            }
        }
    }

    // What one seat may see of the round, worked out here from the seats' own cards and from the street each folded in — not
    // from the rules' helpers: its own cards dealt so far, the others' cards face up, a folded seat's only up to its fold.
    private static void SeesNothingHidden(XiToRoundState state, int viewer, Dictionary<int, int> foldedIn, string context, Action<string> saw)
    {
        int Reached(int seat) => Math.Min(state.Street, foldedIn.GetValueOrDefault(seat, state.Street));

        var view = Round.ViewOf(state, viewer);
        var own = state.SeatOf(viewer);
        if (!view.Dealt.SequenceEqual(own.Cards[..(Deal.DealtFirst + Reached(viewer) - 1)]))
        {
            Assert.Fail($"{context}: seat {viewer} sees {string.Join(' ', view.Dealt)} of its own");
        }

        foreach (var other in view.Others)
        {
            var seat = state.SeatOf(other.Seat);
            ImmutableArray<Card> faceUp = state.Phase == RoundPhase.Reveal
                ? []
                : [seat.Revealed!.Value, .. seat.Cards[Deal.DealtFirst..(Deal.DealtFirst + Reached(other.Seat) - 1)]];
            if (!faceUp.SequenceEqual(other.UpCards))
            {
                Assert.Fail($"{context}: seat {viewer} sees {string.Join(' ', other.UpCards)} of seat {other.Seat}");
            }

            if (seat.Folded && Reached(other.Seat) < state.Street)
            {
                saw("folded seat seen");
            }
        }
    }

    // Every public event holds only cards face up — read from the seat's own cards, not from the rules' helpers — and the
    // pots of a street's end only grow, under the same numbers.
    private static ImmutableArray<PotSoFar> TellsNothingHidden(XiToRoundState before, MoveResult result, ImmutableArray<PotSoFar> pots, string context, Action<string> saw)
    {
        foreach (var happened in result.Events)
        {
            switch (happened)
            {
                case RevealChosen chosen:
                    Assert.Equal(RoundPhase.Reveal, before.Phase);
                    Assert.True(before.SeatOf(chosen.Seat).Revealed is null, $"{context}: seat {chosen.Seat} chose twice");
                    break;

                case CardsRevealed turned:
                    Assert.Equal(before.Seats.Select(s => s.Seat), turned.Cards.Select(c => c.Seat));
                    foreach (var (seat, card, _) in turned.Cards)
                    {
                        var cards = before.SeatOf(seat).Cards;
                        Assert.True(card == cards[0] || card == cards[1], $"{context}: seat {seat} turned up {card}, not one of its first two");
                        Assert.Equal(card, result.State.SeatOf(seat).Revealed);
                    }

                    break;

                case SeatActed acted:
                    Assert.Equal((int?)acted.NextSeat, result.State.TurnSeat);
                    break;

                case StreetDealt street:
                    Assert.Equal(before.Street + 1, street.Street);
                    Assert.Equal(before.Seats.Where(s => !result.State.SeatOf(s.Seat).Folded).Select(s => s.Seat), street.Seats.Select(s => s.Seat));
                    foreach (var (seat, upCards, remaining) in street.Seats)
                    {
                        var own = result.State.SeatOf(seat);
                        ImmutableArray<Card> faceUp = [own.Revealed!.Value, .. own.Cards[Deal.DealtFirst..(Deal.DealtFirst + street.Street - 1)]];
                        if (!faceUp.SequenceEqual(upCards))
                        {
                            Assert.Fail($"{context}: seat {seat} is told with {string.Join(' ', upCards)}");
                        }

                        Assert.DoesNotContain(own.Hole!.Value, upCards);
                        Assert.Equal(own.Remaining, remaining);
                    }

                    Assert.True(street.Pots.Length >= pots.Length, $"{context}: a pot went away");
                    for (var i = 0; i < street.Pots.Length; i++)
                    {
                        Assert.Equal(i, street.Pots[i].Index);
                        Assert.True(i >= pots.Length || street.Pots[i].Amount >= pots[i].Amount, $"{context}: pot {i} shrank");
                    }

                    Assert.Equal(result.State.Seats.Sum(s => s.Committed), street.Pots.Sum(p => p.Amount));
                    saw($"street {street.Street}");
                    pots = street.Pots;
                    break;

                case RoundFinished:
                    Assert.True(result.State.IsFinished);
                    break;

                default:
                    Assert.Fail($"{context}: an event {happened.GetType().Name} nobody tells");
                    break;
            }
        }

        return pots;
    }

    private static void Settled(XiToRoundState state, XiToRoundTranscript transcript, ImmutableArray<PotSoFar> pots, string context, Action<string> saw)
    {
        var outcome = state.Outcome!;
        var setup = state.Setup;
        var rate = setup.RakeBasisPoints;

        // Money: nothing made, nothing lost, nobody below what it brought.
        Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
        Assert.Equal(state.Seats.Sum(s => s.Committed), outcome.Pots.Sum(p => p.Amount));
        foreach (var result in outcome.Seats)
        {
            var seat = state.SeatOf(result.Seat);
            Assert.Equal(seat.Committed, result.Bet);
            Assert.True(result.Net >= -result.Bet, $"{context}: seat {result.Seat} lost more than it put in");
            Assert.Equal(seat.Chips + result.Net, result.ChipsAfter);
            Assert.True(result.ChipsAfter >= 0, $"{context}: seat {result.Seat} ends below zero");
        }

        Assert.InRange(outcome.Collected, 0, setup.Chips.Values.Sum() - setup.Chips.Values.Min());
        Assert.True(outcome.Rake <= (long)((Int128)outcome.Collected * rate / RoundSetup.BasisPointsWhole));
        if (outcome.Rake > 0)
        {
            saw("rake");
        }

        // The pots: each to the best hand among the seats still in that reached it, its rake ⌊take × rate⌋.
        var inPlay = state.Seats.Where(s => !s.Folded).ToArray();
        foreach (var pot in outcome.Pots)
        {
            Assert.NotEmpty(pot.Contenders);
            Assert.All(pot.Contenders, seat => Assert.False(state.SeatOf(seat).Folded, $"{context}: a folded seat contests pot {pot.Index}"));
            Assert.Equal(pot.Contenders.MaxBy(seat => new Hand(state.SeatOf(seat).Cards).Key), pot.Winner);
            Assert.Equal((long)((Int128)pot.Take * rate / RoundSetup.BasisPointsWhole), pot.Rake);
            Assert.True(pot.Index >= pots.Length || pot.Amount >= pots[pot.Index].Amount, $"{context}: pot {pot.Index} paid less than it held");
        }

        if (outcome.Pots.Length > 1)
        {
            saw("side pots");
        }

        // What became public: the hands of the seats still in, only when two or more were.
        if (inPlay.Length >= 2)
        {
            saw("showdown");
            Assert.Equal(inPlay.Select(s => s.Seat), outcome.Shown.Select(s => s.Seat));
            foreach (var shown in outcome.Shown)
            {
                var seat = state.SeatOf(shown.Seat);
                Assert.Equal([seat.Hole!.Value, seat.Revealed!.Value, .. seat.Cards[Deal.DealtFirst..]], shown.Cards);
            }

            if (state.Street < Round.Streets)
            {
                saw("dealt out");
            }
        }
        else
        {
            saw("left alone");
            Assert.Empty(outcome.Shown);
        }

        // The record plays the round again to the same end, and reads back from its bytes to the same bytes.
        var replayed = transcript.Replay().Outcome!;
        Assert.Equal(outcome.Seats, replayed.Seats);
        Assert.Equal(outcome.Pots.Select(p => (p.Amount, p.Winner, p.Rake)), replayed.Pots.Select(p => (p.Amount, p.Winner, p.Rake)));
        var bytes = transcript.Encode();
        Assert.Equal(bytes, XiToRoundTranscript.Decode(bytes, setup.Rules).Encode());
    }
}
