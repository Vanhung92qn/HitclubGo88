using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>
/// Sunwin's Phỏm pinned to what its rules did before the family could hold a second variant (docs/cong/SO-LUAT-NHOM-A.md
/// §17.2): one card eaten 1, the final card 4, a win 5 from each seat, the seat three of whose cards the winner ate covers.
/// <list type="bullet">
/// <item>Rounds of two, three and four seats played at random from seeded deals (<see cref="RandomRounds"/>, the machine's
/// move now and then), some dealt a dry hand so that "ù khan" is played too, and the rounds the tests script by hand. Every
/// step is written down — the move, its event, the state after it, the rules' answer to the seat's other moves and to wrong
/// moves of any seat, the machine's move, a seat's view — then the outcome, the money at a stake and a rake, the transcript
/// and its replay. Each block of rounds is hashed.</item>
/// <item>The bots' moves at steps of those rounds: every brain, the two that play rounds out in their heads included.</item>
/// <item>The hold at the deal, seat count by seat count, and the stakes it refuses.</item>
/// </list>
/// The golden file holds the hashes the rules wrote then: a change that changes anything a Sunwin round does is red here,
/// block by block. It is written only by hand, from rules known to be right: set <c>PHOM_WRITE_FLAT_EATS_GOLDEN=1</c> and
/// run this class once. Rewriting it to make the test green defeats it.
/// </summary>
public sealed class FlatEatsGoldenTests
{
    private const string GoldenName = "flat-eats-golden.txt";

    private const string WriteVariable = "PHOM_WRITE_FLAT_EATS_GOLDEN";

    private const int RoundsPerSeatCount = 1_000;

    private const int RoundsPerLine = 20;

    // An odd stake among them, so that the rake is rounded down in the record too.
    private static readonly long[] Stakes = [1, 74, 100, 1_000, 50_000];

    private static readonly int[] RakesBasisPoints = [Settlement.DefaultRakeBasisPoints, 0, 350];

    [Fact]
    public void Every_round_of_the_Sunwin_rules_does_what_it_did_before()
    {
        var lines = new List<string>();
        var tally = new Dictionary<string, int>(StringComparer.Ordinal);
        void Saw(string what) => tally[what] = tally.GetValueOrDefault(what) + 1;

        RecordHolds(lines);
        RecordScripted(lines, Saw);
        for (var players = Deal.MinimumPlayers; players <= Deal.MaximumPlayers; players++)
        {
            RecordRounds(lines, players, Saw);
        }

        // What the record holds, as its last line: pinned with the rest.
        lines.Add("seen " + string.Join(", ", tally.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Key} {x.Value}"))));

        // It saw every way a round can go: about half of what the run that wrote the golden file met (its last line).
        foreach (var (what, floor) in Floors)
        {
            Assert.True(tally.GetValueOrDefault(what) >= floor, $"Saw {what} {tally.GetValueOrDefault(what)} times, fewer than {floor}. {lines[^1]}");
        }

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        Assert.Equal(golden.Length, lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the Sunwin rules wrote '{golden[i]}', these write '{lines[i]}'.");
        }
    }

    // About half of what the run that wrote the golden file saw (its last line).
    private static readonly (string What, int Floor)[] Floors =
    [
        ("ending Played", 1_000), ("ending Win", 360), ("ending DryWin", 110), ("covered", 100), ("covered at 2", 35), ("covered at 3", 40),
        ("covered at 4", 33), ("eat", 1_400), ("final eat", 280), ("móm", 640), ("place Win", 180), ("place FullWin", 70),
        ("place CoveredWin", 65), ("place CoveredFullWin", 40), ("Lay", 2_000), ("Send", 400), ("machine", 1_700), ("refusal", 150_000),
        ("brain baseline", 2_600), ("brain novice", 2_600), ("brain expert", 650), ("brain super", 650),
    ];

    // The hold at the deal for each count of seats, at stakes up to the largest it takes.
    private static void RecordHolds(List<string> lines)
    {
        for (var players = Deal.MinimumPlayers; players <= Deal.MaximumPlayers; players++)
        {
            var record = new StringBuilder();
            record.Append(CultureInfo.InvariantCulture, $"hold {players} owed {FlatEatsRules.Rules.MaximumOwedInStakes(players)}");
            // The largest stake each count of seats takes, and the next one up: the hold of every other seat stays JavaScript-safe.
            foreach (var stake in new long[] { 0, 1, 74, 1_000_000, 90_981_810_653_949, 90_981_810_653_950, 204_709_073_971_386, 204_709_073_971_387, 818_836_295_885_544, 818_836_295_885_545 })
            {
                string loss;
                try
                {
                    loss = FlatEatsRules.Rules.MaximumLoss(stake, players).ToString(CultureInfo.InvariantCulture);
                }
                catch (ArgumentOutOfRangeException)
                {
                    loss = "refused";
                }

                record.Append(CultureInfo.InvariantCulture, $" {stake}:{loss}");
            }

            lines.Add(record.ToString());
        }
    }

    // The rounds the tests play move by move: the win paid for by the seat whose three cards the winner ate (the whole hold of
    // two seats), and the same round won with two of them.
    private static void RecordScripted(List<string> lines, Action<string> saw)
    {
        var covered = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "7s 9c Kd 2h 3c 8h 10c Qs Jh 6d",
                [1] = "5s 6s 9h 9d Jd Qd Ac 2d 4s",
            },
            "10h 3d 8c 5c");
        (int, Move)[] coveredMoves =
        [
            (0, Move.Discard(C("7s"))), (1, Move.Eat), (1, Move.Discard(C("2d"))), (0, Move.Draw), (0, Move.Discard(C("9c"))),
            (1, Move.Eat), (1, Move.Discard(C("4s"))), (0, Move.Draw), (0, Move.Discard(C("10h"))), (1, Move.Draw), (1, Move.Discard(C("8c"))),
            (0, Move.Draw), (0, Move.Discard(C("Kd"))), (1, Move.Eat), (1, Move.Declare),
        ];
        var plain = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "7s 9c 5h 2h 3c 8h 10c Qs Jh 6d",
                [1] = "5s 6s 9h 9d Jd Qd Ac 2d 4s",
            },
            "10h 3d 8c 5c Kd");
        (int, Move)[] plainMoves =
        [
            (0, Move.Discard(C("7s"))), (1, Move.Eat), (1, Move.Discard(C("2d"))), (0, Move.Draw), (0, Move.Discard(C("9c"))),
            (1, Move.Eat), (1, Move.Discard(C("4s"))), (0, Move.Draw), (0, Move.Discard(C("10h"))), (1, Move.Draw), (1, Move.Discard(C("8c"))),
            (0, Move.Draw), (0, Move.Discard(C("5h"))), (1, Move.Draw), (1, Move.Declare),
        ];

        foreach (var (name, deal, moves) in new[] { ("covered", covered, coveredMoves), ("plain", plain, plainMoves) })
        {
            var random = new Random(20261214);
            var record = new StringBuilder();
            record.Append(CultureInfo.InvariantCulture, $"scripted {name}\n");
            var queue = new Queue<(int Seat, Move Move)>(moves);
            Play(record, deal, random, saw, (_, _) => (queue.Dequeue().Move, false), brains: false);
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"scripted {name} {Hash(record.ToString())}"));
        }
    }

    // Rounds at random, a block of them a line.
    private static void RecordRounds(List<string> lines, int players, Action<string> saw)
    {
        var random = new Random(20261214 + players);
        var block = new StringBuilder();
        for (var round = 0; round < RoundsPerSeatCount; round++)
        {
            int[] seats = [.. Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players)];
            int? wantedFirst = random.Next(2) == 0 ? seats[random.Next(players)] : null;

            // Most deals shuffled; some built so that a dry win, a win at the deal or a win at the first card comes up.
            var kind = random.Next(20) switch
            {
                < 2 => DealKind.Dry,
                2 => DealKind.WonAtDeal,
                < 5 => DealKind.OneCardShort,
                < 7 => DealKind.Baited,
                _ => DealKind.Shuffled,
            };

            // Half the rounds played at random, half by players that eat every card they may; a baited round as its bait says.
            var eager = random.Next(2) == 0;
            Deal deal;
            Chooser choose = eager ? Eager : RandomRounds.Choose;
            if (kind == DealKind.Baited)
            {
                (deal, choose) = BaitedRound(seats, full: random.Next(2) == 0, random);
            }
            else
            {
                deal = kind == DealKind.Shuffled ? Deal.Shuffle(seats, wantedFirst, new SeededShuffleSource(random.Next())) : CraftedDeal(seats, kind, random);
            }

            block.Append(CultureInfo.InvariantCulture, $"round {players} {round} {kind} eager {eager}\n");
            Play(block, deal, random, saw, choose, brains: true);
            if ((round + 1) % RoundsPerLine == 0)
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"rounds {players} {round + 1 - RoundsPerLine}-{round} {Hash(block.ToString())}"));
                block.Clear();
            }
        }
    }

    private enum DealKind
    {
        Shuffled,

        /// <summary>One seat holds a dealt hand of no meld and no cạ ("ù khan").</summary>
        Dry,

        /// <summary>The first seat holds ten cards in melds, or nine and one over: it may declare at once.</summary>
        WonAtDeal,

        /// <summary>A seat holds nine cards in three melds: a draw makes "ù", an eat that extends a meld "ù tròn".</summary>
        OneCardShort,

        /// <summary>
        /// The seat before a winner-to-be holds three cards that complete three pairs of its: it throws them, the winner eats
        /// them and declares — a win the victim covers, "ù đền", or "ù đền tròn" when every card ends in a meld.
        /// </summary>
        Baited,
    }

    // The deal of a baited round and the way its seats play: the victim throws its baits, the winner eats them, throws its spare
    // cards and declares; everybody else, and both of them when their part is not to be played, plays as Eager.
    private static (Deal Deal, Chooser Choose) BaitedRound(int[] seats, bool full, Random random)
    {
        var ordered = seats.Order().ToArray();
        var first = ordered[random.Next(ordered.Length)];
        var winner = ordered[random.Next(ordered.Length)];
        var victim = ordered[(Array.IndexOf(ordered, winner) + ordered.Length - 1) % ordered.Length];

        // Three faces: two of each in the winner's hand (three of the first when every card is to end in a meld), the next
        // suit of each the victim's bait.
        var faces = Enumerable.Range(1, Card.KingFace).OrderBy(_ => random.Next()).Take(3).ToArray();
        var held = CardSet.Empty;
        var baits = CardSet.Empty;
        for (var i = 0; i < faces.Length; i++)
        {
            var suits = Enum.GetValues<Suit>().OrderBy(_ => random.Next()).ToArray();
            var keep = full && i == 0 ? 3 : 2;
            foreach (var suit in suits.Take(keep))
            {
                held = held.With(Card.Of(faces[i], suit));
            }

            baits = baits.With(Card.Of(faces[i], suits[keep]));
        }

        var deck = new Queue<Card>(Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code))
            .Where(card => !held.Contains(card) && !baits.Contains(card)).OrderBy(_ => random.Next()));
        CardSet Fill(CardSet hand, int size)
        {
            while (hand.Count < size)
            {
                hand = hand.With(deck.Dequeue());
            }

            return hand;
        }

        int SizeOf(int seat) => seat == first ? Deal.HandSize + 1 : Deal.HandSize;
        var winnerHand = Fill(held, SizeOf(winner));
        var spares = winnerHand.Except(held);
        var victimHand = Fill(baits, SizeOf(victim));
        var hands = ordered.Select(seat => new SeatHand(seat, seat == winner ? winnerHand : seat == victim ? victimHand : Fill(CardSet.Empty, SizeOf(seat)))).ToList();
        var deal = new Deal(hands, first, [.. Enumerable.Range(0, Deal.StockSize(ordered.Length)).Select(_ => deck.Dequeue())]);

        Move Choose(RoundState state, Random r, out bool byMachine)
        {
            byMachine = false;
            var seat = state.TurnSeat!.Value;
            var own = state.SeatOf(seat);
            if (seat == winner && state.Step == TurnStep.Take)
            {
                return state.LastDiscard is { } discard && baits.Contains(discard.Card) && Round.Check(state, seat, Move.Eat) is null ? Move.Eat : Move.Draw;
            }

            if (seat == winner && !own.HasLaid && Round.Wins(own.Hand, own.Eaten) is not null)
            {
                return Move.Declare;
            }

            var mine = seat == winner ? spares : seat == victim ? baits : CardSet.Empty;
            if (state.Step == TurnStep.Act)
            {
                foreach (var card in own.Hand.Intersect(mine))
                {
                    if (Round.Check(state, seat, Move.Discard(card)) is null)
                    {
                        return Move.Discard(card);
                    }
                }
            }

            return Eager(state, r, out byMachine);
        }

        return (deal, Choose);
    }

    // "Mốc" with a random move now and then: it eats every card it may, lays, sends, declares.
    private static Move Eager(RoundState state, Random random, out bool byMachine)
    {
        if (random.Next(5) == 0)
        {
            return RandomRounds.Choose(state, random, out byMachine);
        }

        byMachine = false;
        return new BaselineBrain().Decide(MemoryOf(state, state.TurnSeat!.Value), new SeededShuffleSource(random.Next()));
    }

    private delegate Move Chooser(RoundState state, Random random, out bool byMachine);

    private static void Play(StringBuilder record, Deal deal, Random random, Action<string> saw, Func<RoundState, Random, (Move Move, bool ByMachine)> choose, bool brains) =>
        Play(record, deal, random, saw, (RoundState state, Random r, out bool byMachine) =>
        {
            var (move, machine) = choose(state, r);
            byMachine = machine;
            return move;
        }, brains);

    private static void Play(StringBuilder record, Deal deal, Random random, Action<string> saw, Chooser choose, bool brains)
    {
        record.Append(CultureInfo.InvariantCulture, $"deal first {deal.FirstSeat} stock {Cards(deal.Stock)}\n");
        foreach (var hand in deal.Hands)
        {
            record.Append(CultureInfo.InvariantCulture, $"hand {hand.Seat} {Cards(hand.Hand)}\n");
        }

        var start = Round.Start(deal, FlatEatsRules.Rules);
        record.Append(Describe(Assert.Single(start.Events))).Append('\n');
        var state = start.State;
        var transcript = new RoundTranscript(deal);
        var seats = deal.Hands.Select(h => h.Seat).ToArray();
        for (var step = 0; !state.IsFinished; step++)
        {
            Assert.True(step < 300, "A round that does not end.");
            var seat = state.TurnSeat!.Value;
            record.Append(CultureInfo.InvariantCulture, $"step {step}\n");

            // The rules' answer to the seat's own moves, and to wrong moves of any seat.
            foreach (var probe in new[] { Move.Draw, Move.Eat, Move.Declare, Move.Lay(CardSet.Empty) })
            {
                record.Append(CultureInfo.InvariantCulture, $"check {seat} {Describe(probe)} {Refusal(Round.Check(state, seat, probe), saw)}\n");
            }

            for (var wrong = 0; wrong < 2; wrong++)
            {
                var stranger = seats[random.Next(seats.Length)];
                var nonsense = Wrong(random);
                record.Append(CultureInfo.InvariantCulture, $"check {stranger} {Describe(nonsense)} {Refusal(Round.Check(state, stranger, nonsense), saw)}\n");
            }

            record.Append(CultureInfo.InvariantCulture, $"timeout {Describe(Round.TimeoutMove(state))}\n");
            record.Append(Describe(Round.ViewOf(state, seats[random.Next(seats.Length)]))).Append('\n');
            if (brains && random.Next(12) == 0)
            {
                RecordBrains(record, state, seat, random, saw);
            }

            var move = choose(state, random, out var byMachine);
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move} refused: {result.Refusal}");
            saw(move.Kind.ToString());
            if (byMachine)
            {
                saw("machine");
            }

            record.Append(CultureInfo.InvariantCulture, $"move {seat} {Describe(move)} machine {byMachine}\n");
            var told = Assert.Single(result.Events);
            record.Append(Describe(told)).Append('\n');
            if (told is CardEaten { Eat: var eat })
            {
                saw(eat.IsFinal ? "final eat" : "eat");
            }

            transcript = transcript.With(seat, move, byMachine);
            state = result.State;
            record.Append(Describe(state)).Append('\n');
        }

        var outcome = state.Outcome!;
        record.Append(Describe(outcome)).Append('\n');
        saw($"ending {outcome.Ending}");
        saw($"place {outcome.SeatOf(outcome.WinnerSeat).Place}");
        if (outcome.CoveringSeat is not null)
        {
            saw("covered");
            saw($"covered at {outcome.Seats.Length}");
        }

        if (outcome.Seats.Any(s => s.Place == ResultPlace.NoMeld))
        {
            saw("móm");
        }

        // The money, at a stake and a rake drawn for the round; the same round at the smallest stake without a rake.
        var stake = Stakes[random.Next(Stakes.Length)];
        var rake = RakesBasisPoints[random.Next(RakesBasisPoints.Length)];
        record.Append(Describe(Settlement.Settle(outcome, stake, rake))).Append('\n');
        record.Append(Describe(Settlement.Settle(outcome, 1, 0))).Append('\n');

        // The transcript: its bytes, and the round played again from them.
        var bytes = transcript.Encode();
        var replayed = RoundTranscript.Decode(RoundTranscript.Format, bytes).Replay(FlatEatsRules.Rules);
        record.Append(CultureInfo.InvariantCulture, $"transcript {Convert.ToHexString(bytes)}\n");
        record.Append("replayed ").Append(Describe(replayed.Outcome!)).Append('\n');
    }

    // Each brain's move for the seat to act: the cheap ones every time, the ones that play rounds out in their heads small.
    private static void RecordBrains(StringBuilder record, RoundState state, int seat, Random random, Action<string> saw)
    {
        var memory = MemoryOf(state, seat);
        var seed = random.Next();
        record.Append(CultureInfo.InvariantCulture, $"brain baseline {Describe(new BaselineBrain().Decide(memory, new SeededShuffleSource(seed)))}\n");
        record.Append(CultureInfo.InvariantCulture, $"brain novice {Describe(new NoviceBrain().Decide(memory, new SeededShuffleSource(seed)))}\n");
        saw("brain baseline");
        saw("brain novice");
        if (random.Next(4) == 0)
        {
            record.Append(CultureInfo.InvariantCulture, $"brain expert {Describe(new ExpertBrain(FlatEatsRules.Rules, deals: 4, moves: 3).Decide(memory, new SeededShuffleSource(seed)))}\n");
            saw("brain expert");

            var count = state.Seats.Length;
            var others = Enumerable.Range(1, count - 1)
                .Select(step => state.Seats[(Index(state, seat) + step) % count].Seat)
                .Select(other => new SeenHand(state.SeatOf(other).Hand, IsPerson: random.Next(2) == 0))
                .ToImmutableArray();
            var intent = random.Next(2) == 0 ? RoundIntent.Win : RoundIntent.Give;
            record.Append(CultureInfo.InvariantCulture, $"brain super {intent} {Describe(new SuperExpertBrain(FlatEatsRules.Rules, deals: 3, moves: 3).Decide(memory, others, intent, new SeededShuffleSource(seed)))}\n");
            saw("brain super");
        }
    }

    // The seat's memory as BrainArena.MemoryOf builds it, for seats of any numbers: the others numbered from the seat in the order
    // of play (ascending seat, around).
    private static SeatMemory MemoryOf(RoundState state, int seat)
    {
        var own = state.SeatOf(seat);
        var count = state.Seats.Length;
        var at = Index(state, seat);
        int From(int other) => ((Index(state, other) - at) % count + count) % count;
        var table = new SeenTable(
            [.. Enumerable.Range(0, count).Select(step => state.Seats[(at + step) % count]).Select(s => new SeenSeat(s.Hand.Count, s.Eaten, s.Discards, s.LaidOrder, s.HasActed))],
            [.. state.Table.Select(laid => laid with { Seat = From(laid.Seat) })],
            state.Stock.Length,
            state.LastDiscard is { } discard ? (From(discard.Seat), discard.Card) : null,
            [.. state.Eats.Select(eat => eat with { EaterSeat = From(eat.EaterSeat), VictimSeat = From(eat.VictimSeat) })],
            state.TurnSeat == seat ? state.LastMove : null,
            state.TurnSeat == seat && state.LastMove == MoveKind.Draw ? state.Drawn : null);
        return new SeatMemory(
            own.Hand,
            own.Eaten,
            own.HasLaid,
            own.Discards.Length,
            state.Step,
            state.Step == TurnStep.Take && Round.Check(state, seat, Move.Eat) is null,
            !own.HasActed && Melds.IsDryWin(own.Hand),
            [.. state.Table.Where(meld => meld.Seat != seat)]) { Table = table };
    }

    // One seat's hand built for the kind of deal; the other hands and the stock from what is left, shuffled.
    private static Deal CraftedDeal(int[] seats, DealKind kind, Random random)
    {
        var ordered = seats.Order().ToArray();
        var first = ordered[random.Next(ordered.Length)];
        var chosen = kind == DealKind.WonAtDeal ? first : ordered[random.Next(ordered.Length)];
        var size = chosen == first ? Deal.HandSize + 1 : Deal.HandSize;
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).OrderBy(_ => random.Next()).ToList();
        CardSet hand;
        if (kind == DealKind.Dry)
        {
            // Card by card from the shuffled deck, while the hand stays dry.
            hand = CardSet.Empty;
            foreach (var card in deck)
            {
                if (hand.Count < size && Melds.IsDryWin(hand.With(card)))
                {
                    hand = hand.With(card);
                }
            }
        }
        else
        {
            // Melds of three (or one of four to make ten), then a card over if the hand is still short of its size.
            int[] sizes = size == Deal.HandSize + 1 && random.Next(2) == 0 ? [3, 3, 4] : [3, 3, 3];
            hand = MeldedHand(sizes, random);
            foreach (var card in deck)
            {
                if (hand.Count < size && !hand.Contains(card))
                {
                    hand = hand.With(card);
                }
            }
        }

        Assert.Equal(size, hand.Count);
        var rest = new Queue<Card>(deck.Where(card => !hand.Contains(card)));
        var hands = ordered.Select(seat => seat == chosen ? new SeatHand(seat, hand)
            : new SeatHand(seat, CardSet.Of([.. Enumerable.Range(0, seat == first ? Deal.HandSize + 1 : Deal.HandSize).Select(_ => rest.Dequeue())]))).ToList();
        return new Deal(hands, first, [.. Enumerable.Range(0, Deal.StockSize(ordered.Length)).Select(_ => rest.Dequeue())]);
    }

    // Disjoint melds of these sizes, each a set ("bộ ba", "tứ quý") or a run in one suit ("dây").
    private static CardSet MeldedHand(int[] sizes, Random random)
    {
        var hand = CardSet.Empty;
        foreach (var size in sizes)
        {
            while (true)
            {
                CardSet meld;
                if (random.Next(2) == 0)
                {
                    var face = 1 + random.Next(Card.KingFace);
                    meld = CardSet.Of([.. Enum.GetValues<Suit>().OrderBy(_ => random.Next()).Take(size).Select(suit => Card.Of(face, suit))]);
                }
                else
                {
                    var suit = (Suit)random.Next(Card.SuitCount);
                    var low = 1 + random.Next(Card.KingFace - size + 1);
                    meld = CardSet.Of([.. Enumerable.Range(low, size).Select(face => Card.Of(face, suit))]);
                }

                if (!meld.Overlaps(hand))
                {
                    hand = hand.Union(meld);
                    break;
                }
            }
        }

        return hand;
    }

    // A move picked without looking: of any kind, of any cards, often wrong.
    private static Move Wrong(Random random)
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

    private static string Refusal(MoveRefusal? refusal, Action<string> saw)
    {
        if (refusal is null)
        {
            return "ok";
        }

        saw("refusal");
        return refusal.Value.ToString();
    }

    private static int Index(RoundState state, int seat)
    {
        for (var i = 0; i < state.Seats.Length; i++)
        {
            if (state.Seats[i].Seat == seat)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Seat {seat} is not in the round.");
    }

    // Everything below writes each field by hand: a record's own ToString would change the record when a field is added.
    private static string Describe(Move move) => string.Create(CultureInfo.InvariantCulture, $"{move.Kind}[{Cards(move.Cards)}]");

    private static string Describe(RoundEvent told) => told switch
    {
        RoundStarted started => string.Create(
            CultureInfo.InvariantCulture,
            $"started first {started.FirstSeat} stock {started.StockLeft} declare {string.Join(',', started.MayDeclare)} hands {string.Join(' ', started.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}"),
        CardDrawn drawn => string.Create(CultureInfo.InvariantCulture, $"drawn {drawn.Seat} {drawn.Card.Code} stock {drawn.StockLeft} noMeld {drawn.NoMeld}"),
        CardEaten eaten => "eaten " + Describe(eaten.Eat),
        MeldsLaid laid => string.Create(CultureInfo.InvariantCulture, $"laid {laid.Seat} {Describe(laid.Melds)}"),
        CardsSent sent => string.Create(CultureInfo.InvariantCulture, $"sent {sent.Seat} {string.Join(' ', sent.Cards.Select(c => $"{c.MeldId}:{c.Card.Code}"))}"),
        CardDiscarded discarded => string.Create(CultureInfo.InvariantCulture, $"discarded {discarded.Seat} {discarded.Card.Code} next {discarded.NextSeat}"),
        RoundFinished finished => "finished " + Describe(finished.Outcome),
        _ => throw new InvalidOperationException($"An event the record does not know: {told.GetType().Name}."),
    };

    private static string Describe(Eat eat) =>
        string.Create(CultureInfo.InvariantCulture, $"{eat.EaterSeat}<{eat.VictimSeat} {eat.Card.Code} final {eat.IsFinal} price {eat.PriceInStakes}");

    private static string Describe(ImmutableArray<LaidMeld> melds) =>
        string.Join(' ', melds.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Id}/{m.Seat}/{m.Meld.Kind}:{Cards(m.Meld.Cards)}")));

    private static string Describe(RoundState state)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"state turn {state.TurnSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"} {state.Step} laying {state.IsLayingTurn}");
        record.Append(CultureInfo.InvariantCulture, $" last {state.LastMove?.ToString() ?? "-"} stock {Cards(state.Stock)} drawn {state.Drawn?.Code.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        record.Append(CultureInfo.InvariantCulture, $" discard {(state.LastDiscard is { } d ? $"{d.Seat}:{d.Card.Code}" : "-")} finished {state.IsFinished}");
        foreach (var seat in state.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $" | {seat.Seat} hand {Cards(seat.Hand)} eaten {Cards(seat.Eaten)} discards {Cards(seat.Discards)}");
            record.Append(CultureInfo.InvariantCulture, $" laid {seat.LaidOrder?.ToString(CultureInfo.InvariantCulture) ?? "-"} acted {seat.HasActed} done {seat.IsDone}");
        }

        record.Append(" | table ").Append(Describe(state.Table));
        record.Append(" | eats ").Append(string.Join(' ', state.Eats.Select(Describe)));
        return record.ToString();
    }

    private static string Describe(RoundView view)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"view {view.Seat} hand {Cards(view.Hand)} eaten {Cards(view.Eaten)} discards {Cards(view.Discards)} laid {view.HasLaid}");
        foreach (var other in view.Others)
        {
            record.Append(CultureInfo.InvariantCulture, $" | {other.Seat} left {other.CardsLeft} discards {Cards(other.Discards)} eaten {Cards(other.Eaten)} laid {other.HasLaid}");
        }

        record.Append(" | table ").Append(Describe(view.Table));
        record.Append(CultureInfo.InvariantCulture, $" | stock {view.StockLeft} turn {view.TurnSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"} {view.Step} laying {view.IsLayingTurn}");
        record.Append(CultureInfo.InvariantCulture, $" last {view.LastMove?.ToString() ?? "-"} eat {view.MayEat} dry {view.MayDeclareDry} lay {Cards(view.ToLay)} send {Cards(view.Sendable)}");
        record.Append(CultureInfo.InvariantCulture, $" arranged {Cards(view.Arranged)} discard {(view.LastDiscard is { } d ? $"{d.Seat}:{d.Card.Code}" : "-")}");
        record.Append(CultureInfo.InvariantCulture, $" drawn {view.Drawn?.Code.ToString(CultureInfo.InvariantCulture) ?? "-"} lastEat {(view.LastEat is { } e ? Describe(e) : "-")}");
        return record.ToString();
    }

    private static string Describe(RoundOutcome outcome)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"outcome {outcome.Ending} winner {outcome.WinnerSeat} finishing {outcome.FinishingSeat}");
        record.Append(CultureInfo.InvariantCulture, $" covering {outcome.CoveringSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        record.Append(CultureInfo.InvariantCulture, $" melds {string.Join(' ', outcome.WinningMelds.Select(m => $"{m.Kind}:{Cards(m.Cards)}"))}");
        record.Append(CultureInfo.InvariantCulture, $" lastDiscard {outcome.LastDiscard?.Code.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        foreach (var seat in outcome.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $" | {seat.Seat} hand {Cards(seat.Hand)} points {seat.Points} place {seat.Place} laid {seat.HasLaid}");
        }

        record.Append(" | eats ").Append(string.Join(' ', outcome.Eats.Select(Describe)));
        record.Append(" | table ").Append(Describe(outcome.Table));
        return record.ToString();
    }

    private static string Describe(RoundSettlement settlement)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"settled winner {settlement.WinnerSeat} stake {settlement.Stake} rake {settlement.RakeBasisPoints}");
        record.Append(CultureInfo.InvariantCulture, $" collected {settlement.Collected} took {settlement.Rake} eats {settlement.Eats.Length}");
        foreach (var seat in settlement.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $" | {seat.Seat} owes {Describe(seat.Owes)} receives {Describe(seat.Receives)}");
            record.Append(CultureInfo.InvariantCulture, $" rakePaid {seat.RakePaid} owed {seat.OwedInStakes} net {seat.Net}");
        }

        return record.ToString();
    }

    private static string Describe(ImmutableArray<SettlementLine> lines) =>
        "[" + string.Join(' ', lines.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Reason}:{l.Count}:{l.Stakes}:{l.Amount}"))) + "]";

    private static string Cards(CardSet cards) => string.Join(',', cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture)));

    private static string Cards(IEnumerable<Card> cards) => string.Join(',', cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture)));

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);
}
