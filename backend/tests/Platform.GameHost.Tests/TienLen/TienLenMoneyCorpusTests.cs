using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;
using static Platform.GameHost.Tests.TienLen.TestTables;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// The money of Tiến Lên as the server TELLS and SETTLES it, written out for a second reading (docs/THIET-KE-P6.md §8,
/// check V11): the end-to-end harness has a money module of its own, written from the rule sheet and the contract and
/// not from these rules (e2e/tienlen-rules.mjs), and the two are held against each other on a file of rounds —
/// e2e/testdata/tienlen-money.jsonl. A line is one round played through the real game class: what the table was told —
/// every play, the chop amount on the frame of a chop, the result's last play and cards left, exactly as the frames
/// carry them — and what the settlement answered: a net a seat, the rake, the base it was taken from. Every 251 is read
/// off its bytes in BOTH codecs the client speaks, and the chop amount must be the same in MessagePack as in JSON.
/// <para>
/// This test keeps that file TRUE: it plays the same rounds again (seeded) and the text must be the file's, byte for
/// byte. A change of the rules, of a price or of a frame turns it red here, in CI; the file is then written again
/// (<c>TLMN_MONEY_CORPUS_OUT</c> = e2e/testdata/tienlen-money.jsonl), and the harness's own test
/// (<c>node --test e2e/tienlen-rules.test.mjs</c>) says whether the second reading still agrees.
/// </para>
/// <para>
/// What is in it: rounds as chance and a player that likes to chop make them — two, three and four seats, every stake,
/// opening rounds, hands that win at the deal —; then every round of a larger run that money is most easily wrong
/// about: a winner that ends below zero, a round that ends on the three of spades; and rounds DIRECTED to end on a chop —
/// the one chop no 251 tells, which the harness has to read off the 252.
/// </para>
/// </summary>
public sealed class TienLenMoneyCorpusTests
{
    private const string OutVariable = "TLMN_MONEY_CORPUS_OUT";

    /// <summary>With <see cref="OutVariable"/>: write this many rounds as they come, none chosen — a larger file for one comparison by hand.</summary>
    private const string RoundsVariable = "TLMN_MONEY_CORPUS_ROUNDS";

    private const int Seed = 20_261_010;
    private const int AsTheyCome = 1_000;
    private const int Searched = 7_000;
    private const int Directed = 1_400;

    private static readonly TienLenGame Game = new(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
    private static readonly string Frozen = Path.Combine(AppContext.BaseDirectory, "TestData", "tienlen-money.jsonl");

    [Fact]
    public void The_file_of_settled_rounds_is_what_the_game_tells_and_settles_today()
    {
        var output = Environment.GetEnvironmentVariable(OutVariable);
        var many = int.TryParse(Environment.GetEnvironmentVariable(RoundsVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? asked : 0;
        var rounds = output is { Length: > 0 } && many > 0 ? Unchosen(many) : Chosen();
        var text = new StringBuilder();
        var id = 0;
        foreach (var round in rounds)
        {
            text.Append(round.Line(++id)).Append('\n');
        }

        var said = $"{rounds.Count} rounds ({rounds.Count(round => round.Seats == 2)} / {rounds.Count(round => round.Seats == 3)} / {rounds.Count(round => round.Seats == 4)} of two / three / four seats): "
            + $"{rounds.Sum(round => round.Chops)} chops, {rounds.Count(round => round.EndsOnAChop)} rounds ended by one, {rounds.Count(round => round.InstantWin)} won at the deal, "
            + $"{rounds.Count(round => round.WinnerBelowZero)} whose winner ended below zero, {rounds.Count(round => round.ThreeOfSpadesFinish)} ended on the three of spades, "
            + $"{rounds.Sum(round => round.ChopAmountsReadTwice)} chop amounts told";
        TestContext.Current.TestOutputHelper?.WriteLine(said);

        if (output is { Length: > 0 })
        {
            // The file is being written: there is nothing to hold it against yet.
            File.WriteAllText(output, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        // What the second reading must meet is in the file, each many times.
        Assert.True(rounds.Count >= 1_500 && rounds.Count(round => round.EndsOnAChop) >= 50 && rounds.Count(round => round.WinnerBelowZero) >= 100, said);
        Assert.True(rounds.Count(round => round.InstantWin) >= 100 && rounds.Count(round => round.ThreeOfSpadesFinish) >= 20 && rounds.Sum(round => round.Chops) > 500, said);
        // Every chop a 251 told - all but the one that ends a round - was read in both codecs.
        Assert.True(rounds.Sum(round => round.ChopAmountsReadTwice) == rounds.Sum(round => round.Chops) - rounds.Count(round => round.EndsOnAChop), said);

        var frozen = File.ReadAllText(Frozen).Split('\n');
        var written = text.ToString().Split('\n');
        for (var at = 0; at < Math.Min(frozen.Length, written.Length); at++)
        {
            if (frozen[at] != written[at])
            {
                Assert.Fail($"Line {at + 1} of e2e/testdata/tienlen-money.jsonl is not what the game tells and settles today (write the file again: {OutVariable}).\nfile:  {frozen[at]}\ntoday: {written[at]}");
            }
        }

        Assert.Equal(frozen.Length, written.Length);
    }

    /// <summary>A round that was played, and what the file says of it.</summary>
    private sealed record PlayedRound(long Stake, string[] Uids, List<string> Plays, string Result, long[] Nets, long Collected, long Rake, int Chops, bool EndsOnAChop, bool InstantWin, bool WinnerBelowZero, bool ThreeOfSpadesFinish, int ChopAmountsReadTwice)
    {
        public int Seats => Uids.Length;

        public string Line(int id) => string.Create(CultureInfo.InvariantCulture,
            $$$"""{"id":{{{id}}},"stake":{{{Stake}}},"rakeBp":{{{Game.Rules.RakeBasisPoints}}},"uids":[{{{Quoted(Uids)}}}],"plays":[{{{string.Join(',', Plays)}}}],"result":{{{Result}}},"expected":{"nets":[{{{string.Join(',', Nets.Select(net => net.ToString(CultureInfo.InvariantCulture)))}}}],"collected":{{{Collected}}},"rake":{{{Rake}}}}}""");

        private static string Quoted(string[] uids) => string.Join(',', uids.Select(uid => '"' + uid + '"'));
    }

    private static List<PlayedRound> Chosen()
    {
        var random = new Random(Seed);
        var rounds = new List<PlayedRound>();
        for (var i = 0; i < AsTheyCome; i++)
        {
            rounds.Add(ByChance(random));
        }

        // Of a larger run, the rounds money is most easily wrong about — rare as chance makes them.
        var (belowZero, threeOfSpades) = (0, 0);
        for (var i = 0; i < Searched; i++)
        {
            var round = ByChance(random);
            if ((round.WinnerBelowZero && belowZero < 220) || (round.ThreeOfSpadesFinish && threeOfSpades < 60))
            {
                belowZero += round.WinnerBelowZero ? 1 : 0;
                threeOfSpades += round.ThreeOfSpadesFinish ? 1 : 0;
                rounds.Add(round);
            }
        }

        var endedByAChop = 0;
        for (var i = 0; i < Directed && endedByAChop < 320; i++)
        {
            var round = TowardsAChopThatEndsIt(random);
            if (round.EndsOnAChop)
            {
                endedByAChop++;
                rounds.Add(round);
            }
        }

        return rounds;
    }

    private static List<PlayedRound> Unchosen(int count)
    {
        var random = new Random(Seed + 1);
        var rounds = new List<PlayedRound>(count);
        for (var i = 0; i < count; i++)
        {
            rounds.Add(i % 8 == 7 ? TowardsAChopThatEndsIt(random) : ByChance(random));
        }

        return rounds;
    }

    private static int[] SeatsOf(Random random)
    {
        var count = 2 + random.Next(3);
        return [.. Enumerable.Range(0, 4).OrderBy(_ => random.Next()).Take(count).Order()];
    }

    private static long StakeOf(Random random) => Game.Rules.Stakes[random.Next(Game.Rules.Stakes.Length)];

    private static PlayedRound ByChance(Random random)
    {
        var opening = random.Next(4) == 0;
        var deal = TablePlay.DealFor(SeatsOf(random), opening, random);
        return PlayOut(deal, StakeOf(random), opening, state => TablePlay.Choose(state, random));
    }

    /// <summary>
    /// A round steered to END on a chop: one seat holds a set and sheds every other card; another holds a two and plays
    /// it only once the first has nothing but its set. Everybody else plays low cards one at a time, or passes. Not every
    /// such round gets there — the caller keeps those that did.
    /// </summary>
    private static PlayedRound TowardsAChopThatEndsIt(Random random)
    {
        var seats = SeatsOf(random);
        var order = seats.OrderBy(_ => random.Next()).ToArray();
        var (chopper, baiter) = (order[0], order[1]);
        var rank = random.Next(Card.LowestRank, Card.AceRank - 2);
        var kind = random.Next(4);
        var set = kind switch
        {
            0 or 1 => CardSet.AllOfRank(random.Next(Card.LowestRank, Card.AceRank + 1)),
            2 => Pairs(rank, 3, random),
            _ => Pairs(rank, 4, random),
        };

        // Three pairs in a row chop one two; the other sets a pair of twos as well.
        var twos = CardSet.AllOfRank(Card.TwoRank).OrderBy(_ => random.Next()).Take(kind == 2 || random.Next(2) == 0 ? 1 : 2).ToArray();
        var bait = CardSet.Of(twos);
        var hands = seats.ToDictionary(seat => seat, seat => seat == chopper ? set : seat == baiter ? bait : CardSet.Empty);
        var free = CardSet.FullDeck.Except(set).Except(bait);
        foreach (var seat in seats)
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                // No two by chance while another card is free: a two that is no bait wins tricks, or is chopped too early.
                Card[] plain = [.. free.Where(one => !one.IsTwo)];
                var card = plain.Length > 0 ? plain[random.Next(plain.Length)] : free.ElementAt(random.Next(free.Count));
                hands[seat] = hands[seat].Union(CardSet.Of(card));
                free = free.Except(CardSet.Of(card));
            }
        }

        var deal = new Deal(seats.Select(seat => new SeatHand(seat, hands[seat])), seats[random.Next(seats.Length)]);
        return PlayOut(deal, StakeOf(random), opening: false, state =>
        {
            var seat = state.TurnSeat ?? throw new InvalidOperationException("The round is over.");
            var hand = state.HandOf(seat);
            bool Legal(CardSet cards) => Round.Check(state, seat, Move.Play(cards)) is null;
            Move Low(CardSet from) => from.Select(card => CardSet.Of(card)).Where(Legal).Select(cards => (Move?)Move.Play(cards)).FirstOrDefault() ?? Move.Pass;
            var onlyTheSetIsLeft = state.HandOf(chopper).Count == set.Count && state.HandOf(chopper).ContainsAll(set);
            if (seat == chopper && hand.ContainsAll(set))
            {
                // Its set on a two the moment nothing else is left; before that only now and then, and never to lead.
                if (state.OnTable is not null && Legal(set) && (hand.Count == set.Count || random.Next(100) < 10))
                {
                    return Move.Play(set);
                }

                var shed = Low(hand.Except(set));
                return shed.IsPass && state.OnTable is null ? Move.Play(set) : shed;
            }

            if (seat == baiter && hand.ContainsAll(bait))
            {
                if (onlyTheSetIsLeft && Legal(bait))
                {
                    return Move.Play(bait);
                }

                var other = Low(hand.Except(bait));
                return other.IsPass && state.OnTable is null ? Move.Play(bait) : other.IsPass || state.OnTable is null || random.Next(100) < 50 ? other : Move.Pass;
            }

            var low = Low(hand);
            return state.OnTable is null || random.Next(100) < 40 ? low : Move.Pass;
        });
    }

    private static CardSet Pairs(int lowestRank, int length, Random random)
    {
        var cards = CardSet.Empty;
        for (var rank = lowestRank; rank < lowestRank + length; rank++)
        {
            cards = cards.Union(CardSet.Of(CardSet.AllOfRank(rank).OrderBy(_ => random.Next()).Take(2).ToArray()));
        }

        return cards;
    }

    /// <summary>
    /// One round through the game class — the deal, then every move the chooser makes for the seat to act — and what the
    /// table was told of it, read off the FRAMES: a play or a pass from each 251, the result from the 252.
    /// </summary>
    private static PlayedRound PlayOut(Deal deal, long stake, bool opening, Func<RoundState, Move> choose)
    {
        var request = Request(deal, stake, opening);
        string[] uids = [.. request.Seats.Select(seat => Uid(seat.Seat))];
        var step = Assert.IsType<RoundStep.Moved>(Game.Deal(request, new DealingSource(deal)).Begin());
        var shadow = Round.Start(deal, opening ? LightBombsRules.OpeningRound : LightBombsRules.OtherRounds).State;
        var plays = new List<string>();
        var (chops, endsOnAChop, chopAmountsReadTwice) = (0, false, 0);
        while (step.Finished is null)
        {
            var seat = shadow.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
            var move = choose(shadow);
            var taken = Round.Apply(shadow, seat, move);
            Assert.True(taken.Accepted, $"The chooser made a move the rules refuse: {taken.Refusal}.");
            shadow = taken.State;
            chops += taken.Chop is null ? 0 : 1;
            endsOnAChop = taken.Chop is not null && shadow.IsFinished;
            step = Assert.IsType<RoundStep.Moved>(move.IsPass ? step.Next.Handle(seat, TienLenWire.Pass, Pass()) : step.Next.Handle(seat, TienLenWire.Play, Play(Codes(move.Cards))));
            foreach (var told in step.Tell)
            {
                // Read off the bytes, in both codecs the client speaks: the file holds what JSON says, and MessagePack
                // must say the same chop amount (an integer, or none at all).
                var frame = Assert.IsType<Narration.Public>(told).Frame.ToWire();
                var body = WireCodec.DecodeJson(WireCodec.EncodeJson(frame))![1]!.AsObject();
                var packed = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame))![1]!.AsObject();
                Assert.Equal(TienLenWire.Move, (long)body["cmd"]!);
                Assert.Equal(TienLenWire.Move, (long)packed["cmd"]!);
                Assert.Equal(body["fP"]!["mX"] is { } inJson ? (long?)inJson : null, packed["fP"]!["mX"] is { } inPack ? (long?)inPack : null);
                chopAmountsReadTwice += body["fP"]!["mX"] is null ? 0 : 1;
                var from = body["fP"]!.AsObject();
                var index = Array.IndexOf(uids, (string)from["uid"]!);
                plays.Add((long)from["pS"]! == 2
                    ? $"[{index}]"
                    : from["mX"] is { } amount ? $"[{index},{from["dCs"]!.ToJsonString()},{(long)amount}]" : $"[{index},{from["dCs"]!.ToJsonString()}]");
            }
        }

        var end = step.Finished;
        long[] nets = [.. request.Seats.Select(dealt => end.Seats.Single(seat => seat.Seat == dealt.Seat).Net)];
        var outcome = shadow.Outcome ?? throw new InvalidOperationException("The game ended a round the rules have not.");
        return new PlayedRound(
            stake, uids, plays, end.Result.Tell(Paid(end)).ToWire()[1]!.ToJsonString(), nets, end.Collected, end.Rake, chops, endsOnAChop,
            InstantWin: outcome.InstantWin is not null,
            WinnerBelowZero: end.Seats.Single(seat => seat.Seat == outcome.WinnerSeat).Net < 0,
            ThreeOfSpadesFinish: outcome.ThreeOfSpadesFinish,
            ChopAmountsReadTwice: chopAmountsReadTwice);
    }
}
