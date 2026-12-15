using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.XiTo.CappedFourStreets;

namespace Games.XiTo.Tests;

/// <summary>
/// A golden record of Sunwin's Xì Tố as the rules play it today: twenty thousand rounds made from one seed, two to five seats,
/// every card chosen to turn up, the time to choose running out, every kind of move, the machine's moves, refused moves and
/// refused choices, and what a seat sees on the way. Every step — what was asked, what the rules answered, every event and the
/// state after it — and every round's transcript is written out in one spelling and hashed. A version of the rules added
/// beside Sunwin's must leave Sunwin's rounds byte for byte as they were: this hash was frozen BEFORE the code that adds one was
/// written (docs/cong/SO-LUAT-NHOM-A.md §16).
/// </summary>
public sealed class SunwinGoldenRoundsTests
{
    private const int Rounds = 20_000;

    private const int Seed = 20261215;

    private const string SunwinRoundsSha256 = "e60ef8ccf958c8ed46b1cfe3535f86974fa4958cbb86b1392c19f0554c5007f1";

    [Fact]
    public void Sunwin_rounds_play_as_they_were_frozen()
    {
        var random = new Random(Seed);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var seen = new Dictionary<string, int>();
        void Saw(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;

        for (var round = 0; round < Rounds; round++)
        {
            var players = 2 + (round % (Deal.MaximumPlayers - 1));
            var setup = RandomRounds.Setup(random, players);
            var seats = setup.Deal.SeatNumbers.ToArray();
            var text = new StringBuilder();
            Write(text, setup);

            var start = Round.Start(setup);
            var state = start.State;
            Write(text, "start", start.Events);
            var transcript = new XiToRoundTranscript(setup);
            while (!state.IsFinished)
            {
                Write(text, state);

                // Sunwin's version bets from the first street, right after the cards are turned, under a cap of twenty stakes.
                if (state.Phase == RoundPhase.Betting)
                {
                    Saw($"street {state.Street}");
                }

                switch (random.Next(8))
                {
                    case 0:
                        // Asked of anybody, its turn or not: the rules' answer is part of the record, and changes nothing.
                        var asker = seats[random.Next(players)];
                        var asked = random.Next(4) switch
                        {
                            0 => Move.Check,
                            1 => Move.Call,
                            2 => Move.Fold,
                            _ => Move.Raise(random.Next(-1, 30) * setup.Stake),
                        };
                        var refusal = Round.Check(state, asker, asked);
                        var range = Round.RaiseRange(state, asker);
                        text.Append(CultureInfo.InvariantCulture, $"ask {asker} {asked.Kind}:{asked.Extra} -> {refusal?.ToString() ?? "ok"} range {Spell(range)}\n");
                        if (refusal is { } refused)
                        {
                            Saw($"refused {refused}");
                        }

                        if (range is { } capped && capped.Most < capped.AllIn)
                        {
                            Saw("capped");
                        }

                        continue;

                    case 1:
                        // A card chosen by anybody, at any time: accepted only from a seat of the round still choosing, and one of its two.
                        var chooser = seats[random.Next(players)];
                        var code = RandomRounds.RevealCode(state, chooser, random);
                        var chosen = Round.Reveal(state, chooser, code);
                        text.Append(CultureInfo.InvariantCulture, $"reveal {chooser} {code}");
                        Write(text, chosen);
                        if (chosen.Accepted)
                        {
                            Saw("reveal");
                            state = chosen.State;
                            transcript = transcript.With(RecordedStep.Revealing(chooser, new Card((int)code)));
                        }
                        else
                        {
                            Saw($"reveal refused {chosen.Refusal}");
                        }

                        continue;

                    case 2:
                        // What one seat sees, and what the table sees: no card it may not see is in either.
                        var looking = seats[random.Next(players)];
                        Write(text, Round.ViewOf(state, looking));
                        Write(text, Round.PublicOf(state));
                        continue;
                }

                if (state.Phase == RoundPhase.Reveal)
                {
                    if (random.Next(4) != 0)
                    {
                        continue;
                    }

                    var timedOut = Round.RevealTimeout(state);
                    text.Append("reveal timeout");
                    Write(text, timedOut);
                    Saw("reveal timeout");
                    state = timedOut.State;
                    transcript = transcript.With(RecordedStep.Timeout);
                    continue;
                }

                var turn = state.TurnSeat!.Value;
                var turnRange = Round.RaiseRange(state, turn);
                var (move, byMachine) = RandomRounds.Choose(state, turn, turnRange, random);
                var result = Round.Apply(state, turn, move, byMachine);
                text.Append(CultureInfo.InvariantCulture, $"move {turn} {move.Kind}:{move.Extra} {(byMachine ? "machine" : "player")}");
                Write(text, result);
                if (!result.Accepted)
                {
                    Saw($"refused {result.Refusal}");
                    continue;
                }

                Saw(byMachine ? "machine" : move.Kind.ToString());
                if (move.Kind == MoveKind.Raise && turnRange is { } taken && move.Extra == taken.AllIn && taken.AllIn > taken.Most)
                {
                    Saw("raised everything above the cap");
                }

                if (result.Events.OfType<SeatActed>().Any(e => e.Move.Action == SeatAction.AllIn)
                    || result.Events.OfType<StreetDealt>().Any(e => e.Closing?.Action == SeatAction.AllIn)
                    || result.Events.OfType<RoundFinished>().Any(e => e.Outcome.LastMove?.Action == SeatAction.AllIn))
                {
                    Saw("all in");
                }

                state = result.State;
                transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
            }

            var outcome = state.Outcome!;
            Saw(outcome.Showdown ? "showdown" : "left alone");
            if (outcome.LastMove is null)
            {
                Saw("nobody could bet");
            }

            if (outcome.Pots.Length >= 2)
            {
                Saw("side pots");
            }

            if (outcome.Rake > 0)
            {
                Saw("raked");
            }

            var bytes = transcript.Encode();
            Assert.Equal(bytes, XiToRoundTranscript.Decode(bytes, CappedFourStreetsRules.Rules).Encode());
            text.Append("transcript ").Append(Convert.ToHexStringLower(bytes)).Append('\n');
            hash.AppendData(Encoding.UTF8.GetBytes(text.ToString()));
        }

        // The record saw every road a round takes: a hash over rounds that never raise, fold or split a pot proves little.
        string[] roads =
        [
            "reveal", "reveal timeout", "street 1", "street 2", "street 3", "street 4", "Check", "Call", "Raise", "Fold", "machine",
            "all in", "capped", "raised everything above the cap", "showdown", "left alone", "nobody could bet", "side pots", "raked",
            "refused NotYourTurn", "refused MustCallOrFold", "refused CannotRaise", "refused RaiseOutOfRange", "refused Revealing",
            "refused Folded",
            "reveal refused CardNotHeld", "reveal refused AlreadyRevealed", "reveal refused NotRevealing",
        ];
        Assert.All(roads, road => Assert.True(seen.GetValueOrDefault(road) > 0, $"no round took the road \"{road}\""));
        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        Assert.True(actual == SunwinRoundsSha256, $"Sunwin's rounds hash to {actual}, frozen {SunwinRoundsSha256}; roads: {string.Join(", ", seen.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} {r.Value}"))}");
    }

    private static void Write(StringBuilder text, RoundSetup setup)
    {
        text.Append(CultureInfo.InvariantCulture, $"setup stake {setup.Stake} rake {setup.RakeBasisPoints}");
        foreach (var (seat, chips) in setup.Chips)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat}:{chips}:{Codes(setup.Deal.CardsOf(seat))}");
        }

        text.Append('\n');
    }

    private static void Write(StringBuilder text, XiToRoundState state)
    {
        text.Append(CultureInfo.InvariantCulture, $"state {state.Phase} street {state.Street} turn {Seat(state.TurnSeat)} max {state.MaxBet}");
        foreach (var seat in state.Seats)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Committed}:{seat.StreetBet}:{(seat.Folded ? 'f' : 'i')}:{seat.Action}:{(seat.HasActed ? 'a' : 'w')}");
            text.Append(CultureInfo.InvariantCulture, $":{seat.Revealed?.Code.ToString(CultureInfo.InvariantCulture) ?? "-"}:{(seat.RevealedByMachine ? 'm' : 'p')}:{Seat(seat.FoldedInStreet)}");
        }

        text.Append('\n');
    }

    private static void Write(StringBuilder text, RoundView view)
    {
        text.Append(CultureInfo.InvariantCulture, $"view {view.Seat} dealt {Codes(view.Dealt)} up {Codes(view.UpCards)} hole {view.Hole?.Code.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        text.Append(CultureInfo.InvariantCulture, $" {view.Committed}:{view.StreetBet}:{view.Action} {view.Phase} street {view.Street} turn {Seat(view.TurnSeat)} max {view.MaxBet} range {Spell(view.RaiseRange)}");
        Write(text, view.Others);
        text.Append(" pots ").Append(Pots(view.Pots)).Append('\n');
    }

    private static void Write(StringBuilder text, PublicView view)
    {
        text.Append(CultureInfo.InvariantCulture, $"public {view.Phase} street {view.Street} turn {Seat(view.TurnSeat)} max {view.MaxBet}");
        Write(text, view.Seats);
        text.Append(" pots ").Append(Pots(view.Pots)).Append('\n');
    }

    private static void Write(StringBuilder text, IEnumerable<OtherSeat> seats)
    {
        foreach (var seat in seats)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Chips}:{seat.Committed}:{seat.StreetBet}:{(seat.Folded ? 'f' : 'i')}:{seat.Action}:{Codes(seat.UpCards)}");
        }
    }

    private static void Write(StringBuilder text, MoveResult result)
    {
        text.Append(" -> ").Append(result.Refusal?.ToString() ?? "ok").Append('\n');
        Write(text, "events", result.Events);
    }

    private static void Write(StringBuilder text, string label, IEnumerable<RoundEvent> events)
    {
        foreach (var e in events)
        {
            text.Append(label).Append(' ');
            switch (e)
            {
                case RoundDealt dealt:
                    text.Append(CultureInfo.InvariantCulture, $"dealt ante {dealt.Ante}");
                    foreach (var cards in dealt.Cards)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" {cards.Seat}:{cards.First.Code},{cards.Second.Code}");
                    }

                    break;

                case RevealChosen chosen:
                    text.Append(CultureInfo.InvariantCulture, $"chosen {chosen.Seat}");
                    break;

                case CardsRevealed turned:
                    text.Append(CultureInfo.InvariantCulture, $"turned first {Seat(turned.FirstSeat)}");
                    foreach (var card in turned.Cards)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" {card.Seat}:{card.Card.Code}:{(card.ByMachine ? 'm' : 'p')}");
                    }

                    break;

                case SeatActed acted:
                    text.Append(CultureInfo.InvariantCulture, $"acted {Spell(acted.Move)} max {acted.MaxBet} next {acted.NextSeat}");
                    break;

                case StreetDealt street:
                    text.Append(CultureInfo.InvariantCulture, $"street {street.Street} closing {Spell(street.Closing ?? throw new InvalidOperationException("Sunwin's rules dealt a street that no move closed."))} first {street.FirstSeat} pots {Pots(street.Pots)}");
                    foreach (var seat in street.Seats)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{Codes(seat.UpCards)}:{seat.Remaining}");
                    }

                    break;

                case RoundFinished finished:
                    var outcome = finished.Outcome;
                    text.Append(CultureInfo.InvariantCulture, $"finished last {(outcome.LastMove is { } last ? Spell(last) : "-")} rake {outcome.Rake} collected {outcome.Collected}");
                    foreach (var pot in outcome.Pots)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" pot {pot.Index}:{pot.Amount}:{string.Join(',', pot.Contenders)}:{pot.Winner}:{pot.Take}:{pot.Rake}");
                    }

                    foreach (var seat in outcome.Seats)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" seat {seat.Seat}:{seat.Bet}:{seat.Won}:{seat.RakePaid}:{seat.ChipsAfter}:{(seat.Folded ? 'f' : 'i')}");
                    }

                    foreach (var hand in outcome.Shown)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" hand {hand.Seat}:{Codes(hand.Cards)}:{hand.Hand.Kind}:{hand.Hand.Label}:{hand.Hand.Key}");
                    }

                    break;

                default:
                    throw new InvalidOperationException($"An event the record does not spell: {e.GetType().Name}.");
            }

            text.Append('\n');
        }
    }

    private static string Spell(LastMove move) =>
        string.Create(CultureInfo.InvariantCulture, $"{move.Seat}:{move.Action}:{move.StreetBet}:{move.Remaining}:{(move.ByMachine ? 'm' : 'p')}");

    private static string Spell(RaiseRange? range) =>
        range is { } r ? string.Create(CultureInfo.InvariantCulture, $"{r.Least}..{r.Most}|{r.AllIn}") : "-";

    private static string Seat(int? seat) => seat?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static string Pots(IEnumerable<PotSoFar> pots) =>
        string.Join(',', pots.Select(pot => string.Create(CultureInfo.InvariantCulture, $"{pot.Index}:{pot.Amount}")));

    private static string Codes(IEnumerable<Card> cards) => string.Join(',', cards.Select(c => c.Code));
}
