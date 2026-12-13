using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.SamLoc.FoursOnly;

namespace Games.SamLoc.Tests;

/// <summary>
/// The Sunwin bots of Sâm pinned to what they did before the family could hold a second variant. Seeded rounds of two to
/// five players, dealt at random and dealt loaded with fours of a kind and twos, are played to their end by the bots
/// themselves, each seat by one of them in turn. At every answer to "Báo Sâm?" and at every turn, EVERY brain is asked what
/// it would do, not only the one that plays the seat: the novice, the baseline, the expert, every move <see cref="HumanPlay"/>
/// proposes, and the super-expert's move and best move for the intent of the round. Everything they say is written down with
/// the moves made, the chops and the outcome, and each round's record is hashed. The golden file holds those hashes as the
/// bots of commit 30dc6307 wrote them: a change that changes one decision of a Sunwin bot is red here, round by round.
/// <para>
/// The budgets are small, so that every brain is asked at every turn in a test that runs in seconds; a budget is a count,
/// never a clock, so the same seed searches the same positions. The file is written only by hand, from bots known to be
/// right: set <c>SAMLOC_WRITE_FOURS_ONLY_BOT_GOLDEN=1</c> and run this test once. Rewriting it to make the test green
/// defeats it.
/// </para>
/// </summary>
public sealed class FoursOnlyBotGoldenTests
{
    private const string GoldenName = "fours-only-bot-golden.txt";

    private const string WriteVariable = "SAMLOC_WRITE_FOURS_ONLY_BOT_GOLDEN";

    private const int RoundsOfEachSize = 60;

    private const int MostMovesInARound = 400;

    private static readonly NoviceBrain Novice = new(FoursOnlyRules.Rules);

    private static readonly BaselineBrain Baseline = new(FoursOnlyRules.Rules);

    private static readonly ExpertBrain Expert = new(FoursOnlyRules.Rules, deals: 2, moves: 3);

    private static readonly SuperExpertBrain SuperExpert = new(FoursOnlyRules.Rules, nodes: 600, aloneNodes: 200);

    /// <summary>Who plays a seat: its index in the round plus the round's number picks one, so every brain plays every seat.</summary>
    private enum Role
    {
        Baseline = 0,
        Expert = 1,
        SuperExpert = 2,
        Novice = 3,
    }

    [Fact]
    public void Every_decision_of_the_Sunwin_bots_is_what_it_was_before()
    {
        var lines = new List<string>();
        var tally = new Tally();
        for (var players = Deal.MinimumPlayers; players <= Deal.MaximumPlayers; players++)
        {
            var random = new Random(20261214 + (players * 41));
            for (var round = 0; round < RoundsOfEachSize; round++)
            {
                int[] seats = [.. Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players)];
                var deal = round % 2 == 1 ? LoadedDeal(seats, random) : Deal.Shuffle(seats, new SeededShuffleSource(random.Next()), random.Next(3) == 0 ? null : seats[random.Next(players)]);
                var intent = round % 3 == 2 ? RoundIntent.Give : RoundIntent.Win;
                var record = Play(deal, round, intent, random.Next(), tally);
                lines.Add($"{players} {round} {Hash(record)}");
            }
        }

        // The rounds pinned are of every kind the bots meet: each brain declaring and asked to, each kind of chop chosen, a
        // round given away, every way a round ends.
        Assert.True(
            tally.Endings[RoundEnding.SamWon] + tally.Endings[RoundEnding.SamBlocked] >= 5 && tally.Endings[RoundEnding.WentOut] >= 100
            && tally.Endings[RoundEnding.GatekeeperPays] >= 5 && tally.Endings[RoundEnding.InstantWin] >= 3
            && tally.TwoChopped >= 20 && tally.PairOfTwosChopped >= 3 && tally.Declares >= 10 && tally.Turns >= 4_000
            && tally.ChopsProposed >= 40 && tally.Played.Values.All(count => count >= 500),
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
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the bots of 30dc6307 wrote '{golden[i]}', these write '{lines[i]}'.");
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

    // The round played to its end by the bots, and every brain's answer on the way, in words.
    private static string Play(Deal deal, int round, RoundIntent intent, int seed, Tally tally)
    {
        var record = new StringBuilder();
        record.Append(CultureInfo.InvariantCulture, $"deal first {deal.FirstSeat} intent {intent} {string.Join(' ', deal.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
        var state = Round.Start(deal, FoursOnlyRules.Rules).State;
        var players = state.Seats.Length;
        Role RoleOf(int seat) => (Role)((IndexOf(state, seat) + round) % 4);

        // The person the super-expert plays against: the first seat no super-expert plays.
        var person = state.Seats.Select(held => held.Seat).First(seat => RoleOf(seat) != Role.SuperExpert);
        var draws = 0;
        IShuffleSource Source() => new SeededShuffleSource(unchecked((seed * 31) + draws++));

        if (!state.IsFinished)
        {
            foreach (var seat in state.Seats.Select(held => held.Seat).ToList())
            {
                var hand = state.HandOf(seat);
                var sight = SightArena.SightOf(state, seat, person);
                bool[] answers = [
                    Novice.Declares(hand, players, Source()),
                    Baseline.Declares(hand, players, Source()),
                    Expert.Declares(hand, players, Source()),
                    SuperExpert.Declares(sight, intent),
                ];
                record.Append(CultureInfo.InvariantCulture, $"asked {seat} {string.Join(',', answers)}\n");
                var declares = state.DeclarerSeat is null && answers[(int)(RoleOf(seat) switch { Role.Novice => 0, Role.Baseline => 1, Role.Expert => 2, _ => 3 })];
                tally.Declares += declares ? 1 : 0;
                var answered = Round.Answer(state, seat, declares);
                Assert.True(answered.Accepted, $"seat {seat} answered {declares}: refused with {answered.Refusal}");
                state = answered.State;
            }

            state = Round.OpenPlay(state).State;
        }

        var played = CardSet.Empty;
        var hasPlayed = new Dictionary<int, bool>(state.Seats.Select(held => KeyValuePair.Create(held.Seat, false)));
        for (var moves = 0; !state.IsFinished; moves++)
        {
            Assert.True(moves < MostMovesInARound, "A round that does not end.");
            var seat = state.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
            var memory = SightArena.MemoryOf(state, seat, hasPlayed[seat], played);
            var sight = SightArena.SightOf(state, seat, person);
            var style = PlayStyle.Of(1_000 + seat);
            var novice = Novice.Decide(memory, Source());
            var baseline = Baseline.Decide(memory, Source());
            var expert = Expert.Decide(memory, Source());
            var proposals = HumanPlay.Propose(state.HandOf(seat), state.OnTable, OpenTableOf(sight), style, Source(), FoursOnlyRules.Rules);
            var superExpert = SuperExpert.Decide(sight, intent, style, Source());
            var best = SuperExpert.Best(sight, intent);
            record.Append(CultureInfo.InvariantCulture,
                $"turn {seat} novice {Move(novice)} baseline {Move(baseline)} expert {Move(expert)} human {string.Join('|', proposals.Select(Move))} super {Move(superExpert)} best {Move(best)}\n");
            tally.Turns++;
            tally.ChopsProposed += state.OnTable is { } onTable && proposals.Any(move => !move.IsPass && Combination.Classify(move.Cards) is { } play && FoursOnlyRules.Rules.IsChopOf(play, onTable)) ? 1 : 0;

            var role = RoleOf(seat);
            var move = role switch { Role.Novice => novice, Role.Baseline => baseline, Role.Expert => expert, _ => superExpert };
            tally.Played[role]++;
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"seat {seat} ({role}) {move}: refused with {result.Refusal}");
            record.Append(CultureInfo.InvariantCulture, $"seat {seat} {role} {Move(move)}\n");
            if (result.Chop is { } chop)
            {
                record.Append(CultureInfo.InvariantCulture, $"chop {chop.ChopperSeat} chops {chop.ChoppedSeat} {Play(chop.Chopped)} price {chop.PriceInCards}\n");
                tally.TwoChopped += chop.Chopped.IsSingleTwo ? 1 : 0;
                tally.PairOfTwosChopped += chop.Chopped.IsPairOfTwos ? 1 : 0;
            }

            if (!move.IsPass)
            {
                played = played.Union(move.Cards);
                hasPlayed[seat] = true;
            }

            state = result.State;
        }

        var outcome = state.Outcome!;
        tally.Endings[outcome.Ending]++;
        record.Append(CultureInfo.InvariantCulture,
            $"finished {outcome.Ending} winner {Seat(outcome.WinnerSeat)} finisher {Seat(outcome.FinisherSeat)} declarer {Seat(outcome.DeclarerSeat)} gatekeeper {Seat(outcome.GatekeeperSeat)}\n");
        var settlement = Settlement.Settle(outcome, stake: 1_000, FoursOnlyRules.DefaultRakeBasisPoints);
        record.Append(CultureInfo.InvariantCulture, $"net {string.Join(' ', settlement.Seats.Select(line => $"{line.Seat}:{line.Net}"))}\n");
        return record.ToString();
    }

    // What a person at the table knows when the super-expert proposes as one: the other counts, the count of whoever played
    // the table, and whether the next seat is one card from out — as SuperExpertBrain.Decide builds it.
    private static OpenTable OpenTableOf(TableSight sight)
    {
        var next = sight.Seats[(sight.Me + 1) % sight.Seats.Length];
        return new OpenTable(
            sight.Seats.Where((_, at) => at != sight.Me).Select(seat => seat.Hand.Count).ToImmutableArray(),
            sight.OnTableBy is { } by ? sight.Seats[by].Hand.Count : null,
            next.Hand.Count == 1 && !next.HasPassed);
    }

    private static int IndexOf(SamLocRoundState state, int seat)
    {
        for (var at = 0; at < state.Seats.Length; at++)
        {
            if (state.Seats[at].Seat == seat)
            {
                return at;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(seat), seat, "A seat not dealt in.");
    }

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

        public Dictionary<Role, int> Played { get; } = Enum.GetValues<Role>().ToDictionary(role => role, _ => 0);

        public int TwoChopped { get; set; }

        public int PairOfTwosChopped { get; set; }

        public int Declares { get; set; }

        public int Turns { get; set; }

        public int ChopsProposed { get; set; }

        public override string ToString() =>
            $"{string.Join(", ", Endings.Select(pair => $"{pair.Key} {pair.Value}"))}; played {string.Join(", ", Played.Select(pair => $"{pair.Key} {pair.Value}"))}; "
            + $"twos chopped {TwoChopped}, pairs of twos chopped {PairOfTwosChopped}, declares {Declares}, turns {Turns}, chops proposed {ChopsProposed}";
    }
}
