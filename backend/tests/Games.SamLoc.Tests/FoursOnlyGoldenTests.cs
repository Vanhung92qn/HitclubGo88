using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.SamLoc.FoursOnly;

namespace Games.SamLoc.Tests;

/// <summary>
/// Sunwin's Sâm pinned to what its rules did before the family could hold a second variant. Seeded random rounds of two
/// to five players, dealt at random and dealt loaded with fours of a kind and twos, are played out; everything the rules
/// say on the way is written down — the deal, every answer to "Báo Sâm?" and every refusal of one, the opening of the
/// play, at every turn the move a timeout would make and the verdict on a pass and on a random part of the hand, every
/// move, chop and event, the state after every step, the outcome, the settlement and the hold — and each round's record
/// is hashed. The golden file holds those hashes as the rules of commit c6367e98 wrote them: a change of the rules that
/// changes anything a Sunwin round does is red here, round by round, whatever the other tests say.
/// <para>
/// The file is written only by hand, from rules known to be right: set <c>SAMLOC_WRITE_FOURS_ONLY_GOLDEN=1</c> and run
/// this test once. Rewriting it to make the test green defeats it.
/// </para>
/// </summary>
public sealed class FoursOnlyGoldenTests
{
    private const string GoldenName = "fours-only-golden.txt";

    private const string WriteVariable = "SAMLOC_WRITE_FOURS_ONLY_GOLDEN";

    private const int RoundsOfEachSize = 600;

    // An odd stake among them, so that the rake is rounded down in the record too.
    private static readonly long[] Stakes = [100, 74, 1_000, 2_000_000];

    [Fact]
    public void Every_round_of_the_Sunwin_rules_does_what_it_did_before()
    {
        var lines = new List<string>();
        var tally = new Tally();
        for (var players = Deal.MinimumPlayers; players <= Deal.MaximumPlayers; players++)
        {
            var random = new Random(20261213 + (players * 37));
            for (var round = 0; round < RoundsOfEachSize; round++)
            {
                int[] seats = [.. Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players)];
                var deal = round % 3 == 2 ? LoadedDeal(seats, random) : Deal.Shuffle(seats, new SeededShuffleSource(random.Next()), random.Next(3) == 0 ? null : seats[random.Next(players)]);
                var record = Play(deal, Stakes[round % Stakes.Length], random, tally);
                lines.Add($"{players} {round} {Hash(record)}");
            }
        }

        // The rounds pinned are of every kind there is to pin: each way a round ends, each chop, the money of each. (The
        // run of c6367e98 met 57 instant wins, 120 declarations won, 467 blocked, 32 rounds gone out on a two, 483 paid
        // by the gatekeeper, 236 twos and 36 pairs of twos chopped, 72 seats that never played, 136 holding twos.)
        Assert.True(
            tally.Endings[RoundEnding.InstantWin] >= 30 && tally.Endings[RoundEnding.SamWon] >= 60 && tally.Endings[RoundEnding.SamBlocked] >= 200
            && tally.Endings[RoundEnding.WentOutOnTwo] >= 20 && tally.Endings[RoundEnding.GatekeeperPays] >= 200 && tally.Endings[RoundEnding.WentOut] >= 800
            && tally.TwoChopped >= 120 && tally.PairOfTwosChopped >= 20 && tally.NeverPlayed >= 40 && tally.HeldTwos >= 80 && tally.Timeouts >= 4_000,
            tally.ToString());

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        Assert.Equal(lines.Count, golden.Length);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the rules of c6367e98 wrote '{golden[i]}', these write '{lines[i]}'.");
        }
    }

    /// <summary>
    /// A deal loaded for chops: one seat holds a four of a kind and another one or two twos, or one seat holds two fours of
    /// a kind and another a pair of twos; the rest of the deck is dealt at random. Some of these win at the deal.
    /// </summary>
    private static Deal LoadedDeal(int[] seats, Random random)
    {
        var order = seats.OrderBy(_ => random.Next()).ToArray();
        var (chopper, baiter) = (order[0], order[1]);
        var twoFours = random.Next(2) == 0;
        int[] ranks = [.. Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1).OrderBy(_ => random.Next()).Take(twoFours ? 2 : 1)];
        var set = ranks.Aggregate(CardSet.Empty, (cards, rank) => cards.Union(CardSet.AllOfRank(rank)));
        var bait = CardSet.Of([.. CardSet.AllOfRank(Card.TwoRank).OrderBy(_ => random.Next()).Take(twoFours ? 2 : 1 + random.Next(2))]);
        var hands = seats.ToDictionary(seat => seat, seat => seat == chopper ? set : seat == baiter ? bait : CardSet.Empty);
        Card[] free = [.. CardSet.FullDeck.Except(set).Except(bait).OrderBy(_ => random.Next())];
        var next = 0;
        foreach (var seat in seats.Order())
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                hands[seat] = hands[seat].Union(CardSet.Of(free[next++]));
            }
        }

        return new Deal(seats.Select(seat => new SeatHand(seat, hands[seat])), seats[random.Next(seats.Length)]);
    }

    // The round played to its end by a seeded player, and everything the rules said on the way, in words.
    private static string Play(Deal deal, long stake, Random random, Tally tally)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"deal first {deal.FirstSeat} {string.Join(' ', deal.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
        var start = Round.Start(deal, FoursOnlyRules.Rules);
        Write(record, start.Events);
        var state = start.State;
        Write(record, state);

        if (!state.IsFinished)
        {
            state = Ask(state, random, record);
            var opened = Round.OpenPlay(state);
            Write(record, opened.Events);
            state = opened.State;
            Write(record, state);
        }

        while (!state.IsFinished)
        {
            var seat = state.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
            var timeout = Round.TimeoutMove(state);
            record.Append(CultureInfo.InvariantCulture, $"timeout {Move(timeout)}\n");
            var part = RandomPart(state.HandOf(seat), random);
            record.Append(CultureInfo.InvariantCulture, $"check pass {Verdict(Round.Check(state, seat, Games.SamLoc.Move.Pass))} {Cards(part)} {Verdict(Round.Check(state, seat, Games.SamLoc.Move.Play(part)))}\n");

            var move = Choose(state, random, timeout, out var timedOut);
            tally.Timeouts += timedOut ? 1 : 0;
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: refused with {result.Refusal}");
            record.Append(CultureInfo.InvariantCulture, $"seat {seat} {Move(move)}\n");
            if (result.Chop is { } chop)
            {
                Write(record, "chop", chop);
                tally.TwoChopped += chop.Chopped.IsSingleTwo ? 1 : 0;
                tally.PairOfTwosChopped += chop.Chopped.IsPairOfTwos ? 1 : 0;
            }

            Write(record, result.Events);
            state = result.State;
            Write(record, state);
        }

        var outcome = state.Outcome!;
        tally.Endings[outcome.Ending]++;
        var players = outcome.Hands.Length;
        record.Append(CultureInfo.InvariantCulture, $"hold {FoursOnlyRules.Rules.Prices.MaximumBillInCards(players)} {FoursOnlyRules.Rules.MaximumLoss(stake, players)}\n");
        var settlement = Settlement.Settle(outcome, stake, FoursOnlyRules.DefaultRakeBasisPoints);
        Write(record, settlement);
        tally.NeverPlayed += settlement.Seats.Count(seat => seat.Owes.Any(line => line.Reason == SettlementReason.NeverPlayed));
        tally.HeldTwos += settlement.Seats.Count(seat => seat.Owes.Any(line => line.Reason == SettlementReason.HeldTwo));
        return record.ToString();
    }

    // The asking: each seat, in a random order, declares now and then, declines often, says nothing sometimes, and is
    // sometimes refused (a second answer, a second declaration); the play opens when it settles or the clock would run out.
    private static SamLocRoundState Ask(SamLocRoundState state, Random random, StringBuilder record)
    {
        foreach (var seat in state.Seats.Select(s => s.Seat).OrderBy(_ => random.Next()).ToArray())
        {
            record.Append(CultureInfo.InvariantCulture, $"settled {Round.DeclaringSettled(state)}\n");
            if (Round.DeclaringSettled(state) && random.Next(2) == 0)
            {
                break;
            }

            var roll = random.Next(100);
            if (roll >= 60)
            {
                continue;
            }

            var declare = roll < 8;
            var answered = Round.Answer(state, seat, declare);
            record.Append(CultureInfo.InvariantCulture, $"answer {seat} {declare} {Verdict(answered.Refusal)}\n");
            Write(record, answered.Events);
            if (!answered.Accepted)
            {
                continue;
            }

            state = answered.State;
            Write(record, state);
            var again = Round.Answer(state, seat, random.Next(2) == 0);
            record.Append(CultureInfo.InvariantCulture, $"again {seat} {Verdict(again.Refusal)}\n");
        }

        return state;
    }

    /// <summary>
    /// One move for the seat to act, owing nothing to how the rules find plays: the plays offered are the subsets of the hand
    /// the rules take (<see cref="RandomRounds.LegalPlays"/>), and which of them are chops is read from their shapes.
    /// <list type="bullet">
    /// <item>The timeout move one time in ten.</item>
    /// <item>A seat answering a declarer passes four times in five, or nobody would ever win a declaration.</item>
    /// <item>A four of a kind, or two, on twos four times in five when the seat has one, so that chops are pinned.</item>
    /// <item>A lead of the seat's twos alone one time in three when it holds some, so that twos come out to be chopped.</item>
    /// <item>Else a pass about one time in three when a pass is allowed, else any play the rules take.</item>
    /// </list>
    /// </summary>
    private static Move Choose(SamLocRoundState state, Random random, Move timeout, out bool timedOut)
    {
        timedOut = random.Next(10) == 0;
        if (timedOut)
        {
            return timeout;
        }

        var seat = state.TurnSeat!.Value;
        if (state.DeclarerSeat is { } declarer && declarer != seat && state.OnTable is not null && random.Next(5) != 0)
        {
            return Games.SamLoc.Move.Pass;
        }

        var plays = RandomRounds.LegalPlays(state);
        if (state.OnTable is { } onTable && onTable.Cards.CountOfRank(Card.TwoRank) == onTable.Length)
        {
            var chops = plays.Where(cards => Combination.Classify(cards)?.Kind is CombinationKind.FourOfAKind or CombinationKind.TwoFoursOfAKind).ToList();
            if (chops.Count > 0 && random.Next(5) != 0)
            {
                return Games.SamLoc.Move.Play(chops[random.Next(chops.Count)]);
            }
        }

        if (state.OnTable is null && random.Next(3) == 0)
        {
            var twos = plays.Where(cards => cards.CountOfRank(Card.TwoRank) == cards.Count).OrderByDescending(cards => cards.Count).ToList();
            if (twos.Count > 0)
            {
                return Games.SamLoc.Move.Play(twos[0]);
            }
        }

        return state.OnTable is not null && (plays.Count == 0 || random.Next(100) < 35) ? Games.SamLoc.Move.Pass : Games.SamLoc.Move.Play(plays[random.Next(plays.Count)]);
    }

    // A random non-empty part of the hand: what the rules say of it is pinned too, a refusal included.
    private static CardSet RandomPart(CardSet hand, Random random)
    {
        var cards = hand.ToArray();
        var part = CardSet.Empty;
        while (part.IsEmpty)
        {
            part = CardSet.Of([.. cards.Where(_ => random.Next(3) == 0)]);
        }

        return part;
    }

    private static void Write(StringBuilder record, IEnumerable<RoundEvent> events)
    {
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundStarted started:
                    record.Append(CultureInfo.InvariantCulture, $"started {string.Join(' ', started.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
                    break;
                case SamDeclined declined:
                    record.Append(CultureInfo.InvariantCulture, $"declined {declined.Seat}\n");
                    break;
                case SamDeclared declared:
                    record.Append(CultureInfo.InvariantCulture, $"declared {declared.Seat}\n");
                    break;
                case PlayOpened opened:
                    record.Append(CultureInfo.InvariantCulture, $"opened leader {opened.LeaderSeat} declarer {Seat(opened.DeclarerSeat)}\n");
                    break;
                case CardsPlayed played:
                    record.Append(CultureInfo.InvariantCulture, $"played {played.Seat} {Play(played.Play)} left {played.CardsLeft} next {played.NextSeat}\n");
                    break;
                case TurnPassed passed:
                    record.Append(CultureInfo.InvariantCulture, $"passed {passed.Seat} next {passed.NextSeat}\n");
                    break;
                case TrickReset reset:
                    record.Append(CultureInfo.InvariantCulture, $"reset {reset.LeaderSeat}\n");
                    break;
                case RoundFinished finished:
                    Write(record, finished.Outcome);
                    break;
                default:
                    record.Append(CultureInfo.InvariantCulture, $"event {happened.GetType().Name}\n");
                    break;
            }
        }
    }

    private static void Write(StringBuilder record, RoundOutcome outcome)
    {
        record.Append(CultureInfo.InvariantCulture,
            $"finished {outcome.Ending} winner {Seat(outcome.WinnerSeat)} finisher {Seat(outcome.FinisherSeat)} by {(outcome.FinishingPlay is { } play ? Play(play) : "-")} "
            + $"instant {(outcome.InstantWin is { } instant ? $"{instant.Seat}:{instant.Kind}" : "-")} declarer {Seat(outcome.DeclarerSeat)} gatekeeper {Seat(outcome.GatekeeperSeat)}\n");
        record.Append(CultureInfo.InvariantCulture, $"hands {string.Join(' ', outcome.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
        foreach (var chop in outcome.Chops)
        {
            Write(record, "owed", chop);
        }
    }

    private static void Write(StringBuilder record, SamLocRoundState state)
    {
        record.Append(CultureInfo.InvariantCulture,
            $"state {state.Phase} first {state.FirstSeat} declarer {Seat(state.DeclarerSeat)} turn {Seat(state.TurnSeat)} table {(state.OnTable is { } onTable ? Play(onTable) : "-")} "
            + $"by {Seat(state.OnTableSeat)} gatekeeper {Seat(state.GatekeeperAtFault)} chops {state.Chops.Length}");
        foreach (var seat in state.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Hand.Count}{(seat.HasPassed ? "p" : string.Empty)}{seat.Answer switch { SamAnswer.Declared => "D", SamAnswer.Declined => "N", _ => string.Empty }}");
        }

        record.Append('\n');
    }

    private static void Write(StringBuilder record, string what, Chop chop) =>
        record.Append(CultureInfo.InvariantCulture, $"{what} {chop.ChopperSeat} chops {chop.ChoppedSeat} {Play(chop.Chopped)} price {chop.PriceInCards}\n");

    private static void Write(StringBuilder record, RoundSettlement settlement)
    {
        record.Append(CultureInfo.InvariantCulture, $"settled stake {settlement.Stake} rake {settlement.Rake} on {settlement.Collected}\n");
        foreach (var seat in settlement.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $"seat {seat.Seat} net {seat.Net} rake {seat.RakePaid} mark {seat.Mark} owes {Lines(seat.Owes)} receives {Lines(seat.Receives)}\n");
        }
    }

    private static string Lines(IEnumerable<SettlementLine> lines) =>
        string.Join(',', lines.Select(line => $"{line.Reason}x{line.Count}={line.Cards}/{line.Amount}"));

    private static string Verdict(MoveRefusal? refusal) => refusal?.ToString() ?? "ok";

    private static string Seat(int? seat) => seat?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static string Move(Move move) => move.Kind == MoveKind.Play ? Cards(move.Cards) : move.Kind.ToString();

    private static string Play(Combination play) => $"{play.Kind}/{play.Length}/{play.LowValue}[{Cards(play.Cards)}]";

    private static string Cards(CardSet cards) => string.Join(',', cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture)));

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);

    /// <summary>What the rounds pinned held: the floors above are asked of it.</summary>
    private sealed class Tally
    {
        public Dictionary<RoundEnding, int> Endings { get; } = Enum.GetValues<RoundEnding>().ToDictionary(ending => ending, _ => 0);

        public int TwoChopped { get; set; }

        public int PairOfTwosChopped { get; set; }

        public int NeverPlayed { get; set; }

        public int HeldTwos { get; set; }

        public int Timeouts { get; set; }

        public override string ToString() =>
            $"{string.Join(", ", Endings.Select(pair => $"{pair.Key} {pair.Value}"))}; twos chopped {TwoChopped}, pairs of twos chopped {PairOfTwosChopped}, "
            + $"never played {NeverPlayed}, holding twos {HeldTwos}, timeouts {Timeouts}";
    }
}
