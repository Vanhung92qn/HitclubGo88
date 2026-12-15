using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.Lieng.OneBettingRound;

namespace Games.Lieng.Tests;

/// <summary>
/// A golden record of Sunwin's Liêng as the rules play it today: twenty thousand rounds made from one seed, two to nine seats,
/// every kind of move, the machine's moves, refused moves and shown cards on the way. Every step — what was asked, what the
/// rules answered, every event and the state after it — and every round's transcript is written out in one spelling and
/// hashed. A version of the rules added beside Sunwin's must leave Sunwin's rounds byte for byte as they were: this hash was
/// frozen BEFORE the code that adds one was written (docs/cong/SO-LUAT-NHOM-A.md §14.5).
/// </summary>
public sealed class SunwinGoldenRoundsTests
{
    private const int Rounds = 20_000;

    private const int Seed = 20261215;

    private const string SunwinRoundsSha256 = "68dc5395ce2f71caad656379c60ca11974fc79b5f9608fe5185adb5b9800f134";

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
            var seats = setup.Deal.Seats.ToArray();
            var text = new StringBuilder();
            Write(text, setup);

            var start = Round.Start(setup);
            var state = start.State;
            Write(text, "start", start.Events);
            var transcript = new LiengRoundTranscript(setup);
            while (!state.IsFinished)
            {
                Write(text, state);

                // Sunwin's version has one betting round: the number is not in the record, which was frozen before it existed.
                Assert.Equal(1, state.BettingRound);
                switch (random.Next(8))
                {
                    case 0:
                        var showing = seats[random.Next(players)];
                        int[] codes = [.. state.SeatOf(showing).Hand.Cards.OrderBy(_ => random.Next()).Take(random.Next(1, 3)).Select(c => c.Code)];
                        var shown = Round.Show(state, showing, codes);
                        text.Append(CultureInfo.InvariantCulture, $"show {showing} [{string.Join(' ', codes)}]");
                        Write(text, shown);
                        if (shown.Accepted)
                        {
                            Saw("show");
                            state = shown.State;
                            transcript = transcript.With(RecordedStep.Showing(showing, ((CardsShown)shown.Events[0]).Cards));
                        }
                        else
                        {
                            Saw($"show refused {shown.Refusal}");
                        }

                        continue;

                    case 1:
                        // Asked of anybody, its turn or not: the rules' answer is part of the record, and changes nothing.
                        var asker = seats[random.Next(players)];
                        var asked = random.Next(4) switch
                        {
                            0 => Move.Check,
                            1 => Move.Call,
                            2 => Move.Fold,
                            _ => Move.Raise(random.Next(-1, 4) * setup.Stake),
                        };
                        var refusal = Round.Check(state, asker, asked);
                        var range = Round.RaiseRange(state, asker);
                        text.Append(CultureInfo.InvariantCulture, $"ask {asker} {asked.Kind}:{asked.Extra} -> {refusal?.ToString() ?? "ok"} range {range?.Least.ToString(CultureInfo.InvariantCulture) ?? "-"} {range?.Most.ToString(CultureInfo.InvariantCulture) ?? "-"}\n");
                        if (refusal is { } refused)
                        {
                            Saw($"refused {refused}");
                        }

                        continue;
                }

                if (state.Phase == RoundPhase.Squeeze)
                {
                    var opened = Round.OpenBetting(state);
                    text.Append("open");
                    Write(text, opened);
                    Saw(opened.State.IsFinished ? "nobody could bet" : "open");
                    state = opened.State;
                    transcript = transcript.With(RecordedStep.Opening);
                    continue;
                }

                var turn = state.TurnSeat!.Value;
                var (move, byMachine) = RandomRounds.Choose(state, turn, Round.RaiseRange(state, turn), random);
                var result = Round.Apply(state, turn, move, byMachine);
                text.Append(CultureInfo.InvariantCulture, $"move {turn} {move.Kind}:{move.Extra} {(byMachine ? "machine" : "player")}");
                Write(text, result);
                Assert.True(result.Accepted, $"round {round}: seat {turn} {move} refused with {result.Refusal}");
                Assert.All(result.Events.OfType<SeatActed>(), acted => Assert.Equal(1, acted.BettingRound));
                Saw(byMachine ? "machine" : move.Kind.ToString());
                if (result.Events.OfType<SeatActed>().Any(e => e.Move.Action == SeatAction.AllIn)
                    || result.Events.OfType<RoundFinished>().Any(e => e.Outcome.LastMove?.Action == SeatAction.AllIn))
                {
                    Saw("all in");
                }

                state = result.State;
                transcript = transcript.With(RecordedStep.Of(turn, move, byMachine));
            }

            var outcome = state.Outcome!;
            Saw(outcome.Showdown ? "showdown" : "left alone");
            if (outcome.Pots.Length >= 2)
            {
                Saw("side pots");
            }

            if (outcome.Rake > 0)
            {
                Saw("raked");
            }

            var bytes = transcript.Encode();
            Assert.Equal(bytes, LiengRoundTranscript.Decode(bytes, OneBettingRoundRules.Rules).Encode());
            text.Append("transcript ").Append(Convert.ToHexStringLower(bytes)).Append('\n');
            hash.AppendData(Encoding.UTF8.GetBytes(text.ToString()));
        }

        // The record saw every road a round takes: a hash over rounds that never raise, fold or split a pot proves little.
        string[] roads =
        [
            "open", "nobody could bet", "show", "Check", "Call", "Raise", "Fold", "machine", "all in", "showdown", "left alone",
            "side pots", "raked", "refused NotYourTurn", "refused MustCallOrFold", "refused RaiseOutOfRange", "refused BettingNotOpen",
            "show refused TooManyShown", "show refused AlreadyShown",
        ];
        Assert.All(roads, road => Assert.True(seen.GetValueOrDefault(road) > 0, $"no round took the road \"{road}\""));
        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        Assert.True(actual == SunwinRoundsSha256, $"Sunwin's rounds hash to {actual}, frozen {SunwinRoundsSha256}; roads: {string.Join(", ", seen.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} {r.Value}"))}");
    }

    private static void Write(StringBuilder text, RoundSetup setup)
    {
        text.Append(CultureInfo.InvariantCulture, $"setup stake {setup.Stake} rake {setup.RakeBasisPoints} first {setup.FirstSeat}");
        foreach (var (seat, chips) in setup.Chips)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat}:{chips}:{Codes(setup.Deal.HandOf(seat).Cards)}");
        }

        text.Append('\n');
    }

    private static void Write(StringBuilder text, LiengRoundState state)
    {
        text.Append(CultureInfo.InvariantCulture, $"state {state.Phase} turn {state.TurnSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"} max {state.MaxBet}");
        foreach (var seat in state.Seats)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Bet}:{(seat.Folded ? 'f' : 'i')}:{seat.Action}:{(seat.HasActed ? 'a' : 'w')}:{Codes(seat.Shown)}");
        }

        text.Append('\n');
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
                    foreach (var hand in dealt.Hands)
                    {
                        text.Append(CultureInfo.InvariantCulture, $" {hand.Seat}:{Codes(hand.Hand.Cards)}");
                    }

                    break;

                case BettingOpened opened:
                    text.Append(CultureInfo.InvariantCulture, $"opened {opened.TurnSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
                    break;

                case SeatActed acted:
                    text.Append(CultureInfo.InvariantCulture, $"acted {Spell(acted.Move)} max {acted.MaxBet} next {acted.NextSeat}");
                    break;

                case CardsShown shown:
                    text.Append(CultureInfo.InvariantCulture, $"shown {shown.Seat}:{Codes(shown.Cards)}");
                    break;

                case RoundFinished finished:
                    var outcome = finished.Outcome;
                    text.Append(CultureInfo.InvariantCulture, $"finished last {(outcome.LastMove is { } last ? Spell(last) : "-")} winner {outcome.Winner} rake {outcome.Rake}");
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
                        text.Append(CultureInfo.InvariantCulture, $" hand {hand.Seat}:{Codes(hand.Hand.Cards)}");
                    }

                    break;

                default:
                    throw new InvalidOperationException($"An event the record does not spell: {e.GetType().Name}.");
            }

            text.Append('\n');
        }
    }

    private static string Spell(LastMove move) =>
        string.Create(CultureInfo.InvariantCulture, $"{move.Seat}:{move.Action}:{move.Bet}:{move.Remaining}:{(move.ByMachine ? 'm' : 'p')}");

    private static string Codes(IEnumerable<Card> cards) => string.Join(',', cards.Select(c => c.Code));
}
