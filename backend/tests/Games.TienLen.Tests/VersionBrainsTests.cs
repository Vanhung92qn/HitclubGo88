using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The bots of Hitclub's and Go88's Tiến Lên (docs/THIET-KE-BOT-GAME-BAI.md §5.1): every brain plays the rules of its table —
/// Đếm Lá 2001 (the bombs priced heavy, a chain of chops paid to its last chopper) and Miền Nam 3001 (played on to every place,
/// paid in stakes, four pair-straights never lead a free trick) — and through those rules and their settlement the expert still
/// beats the baseline it plays its rounds out with.
/// </summary>
public sealed class VersionBrainsTests(ITestOutputHelper output)
{
    private const int MostMovesInARound = 400;

    private static readonly TienLenRules HeavyBombs = TienLenVariants.Of(TienLenVariants.HeavyBombsGameId).OtherRounds;
    private static readonly TienLenRules StakeMultiples = TienLenVariants.Of(TienLenVariants.StakeMultiplesGameId).OtherRounds;

    [Fact]
    public void Four_pair_straights_lead_only_where_the_rules_let_them()
    {
        var hand = Cards("3s 3c 4s 4c 5s 5c 6s 6c");
        var memory = new SeatMemory(hand, HasPlayed: true, [new Opponent(1, 5, HasPassed: false)], OnTable: null, OnTableBy: null, CardSet.Empty);
        Assert.Contains(new HandAnalysis(hand, HeavyBombs).Legal(null), play => play.Cards == hand);
        Assert.DoesNotContain(new HandAnalysis(hand, StakeMultiples).Legal(null), play => play.Cards == hand);

        // At Đếm Lá the hand goes out in one play; at Miền Nam no brain leads what the rules refuse.
        Assert.Equal(hand, new BaselineBrain(HeavyBombs).Decide(memory, new SeededShuffleSource(1)).Cards);
        ISeatBrain[] brains = [new NoviceBrain(StakeMultiples), new BaselineBrain(StakeMultiples), new ExpertBrain(StakeMultiples)];
        var decided = 0;
        for (var seed = 0; seed < 40; seed++)
        {
            foreach (var brain in brains)
            {
                var move = brain.Decide(memory, new SeededShuffleSource(seed));
                Assert.True(StakeMultiples.MayLead(Combination.Classify(move.Cards)!), $"{brain.GetType().Name} led {move.Cards}.");
                decided++;
            }
        }

        Assert.Equal(120, decided);

        // The super-expert searches rounds that end at the first seat out: Miền Nam's are refused, not searched by other rules.
        Assert.False(SuperExpertBrain.Plays(StakeMultiples));
        Assert.Throws<ArgumentException>(() => new SuperExpertBrain(StakeMultiples));
        Assert.True(SuperExpertBrain.Plays(HeavyBombs));
    }

    /// <summary>
    /// Ten thousand decisions or more, of every brain at every position of seeded rounds of both versions and of two to four seats:
    /// each is a move the round takes (<see cref="Round.Check"/>). At Miền Nam the positions include the round after a seat has gone
    /// out and beside seats knocked out ("cóng"): there one seat of three or four sits the round out, passing whenever it may.
    /// </summary>
    [Fact]
    public void Every_brain_makes_only_moves_the_rules_take_at_both_versions()
    {
        var random = new SeededShuffleSource(20261219);
        var style = new PlayStyle(1, 0.5, 0.5);
        var decisions = 0;
        var afterAPlace = 0;
        var besideKnockedOut = 0;
        for (var round = 0; decisions < 10_000; round++)
        {
            var rules = round % 2 == 0 ? HeavyBombs : StakeMultiples;
            var seats = 2 + (round / 2 % 3);
            ISeatBrain[] brains = [new NoviceBrain(rules), new BaselineBrain(rules), new ExpertBrain(rules, deals: 2, moves: 3)];
            var sees = SuperExpertBrain.Plays(rules) ? new SuperExpertBrain(rules, nodes: 600, aloneNodes: 200) : null;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), rules).State;
            var played = CardSet.Empty;
            var hasPlayed = new bool[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var memory = BrainArena.MemoryOf(state, seat, hasPlayed[seat], played);
                var made = new List<Move>();
                foreach (var brain in brains)
                {
                    made.Add(brain.Decide(memory, new SeededShuffleSource((round * 1_000) + moves)));
                }

                if (sees is not null)
                {
                    var sight = SightArena.SightOf(state, seat, (seat + 1) % seats);
                    made.Add(sees.Decide(sight, moves % 2 == 0 ? RoundIntent.Win : RoundIntent.Give, style, new SeededShuffleSource(moves)));
                }

                foreach (var move in made)
                {
                    Assert.True(Round.Check(state, seat, move) is null, $"{move.Cards} by seat {seat} refused: {Round.Check(state, seat, move)}.");
                }

                decisions += made.Count;
                afterAPlace += state.Placed.IsEmpty ? 0 : 1;
                besideKnockedOut += state.KnockedOut.IsEmpty ? 0 : 1;

                // The round goes on by the baseline's move, or one time in three by the novice's: positions of every kind. At Miền Nam
                // the last seat of three or four passes whenever it may, and is knocked out when somebody goes out first.
                var sitsOut = rules == StakeMultiples && seats > 2 && seat == seats - 1 && state.OnTable is not null;
                var next = sitsOut ? Move.Pass : random.NextBelow(3) == 0 ? made[0] : made[1];
                state = Round.Apply(state, seat, next).State;
                if (!next.IsPass)
                {
                    played = played.Union(next.Cards);
                    hasPlayed[seat] = true;
                }
            }
        }

        output.WriteLine($"{decisions} decisions; {afterAPlace} positions after a place was taken, {besideKnockedOut} beside a seat knocked out");

        // A check that looked at nothing proves nothing: each kind of position was decided at.
        Assert.True(afterAPlace > 100 && besideKnockedOut > 0, "Positions of every kind.");
    }

    /// <summary>
    /// The expert against the baseline at Miền Nam, on the same deals with every seat rotated (§6), played on to every place and paid
    /// by places: its money a round must be above 0 by more than twice its standard error at both sizes of table — the money of a
    /// round played out to its real end, not to the first seat out.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void At_stake_multiples_the_expert_beats_the_baseline_beyond_chance(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("expert", new ExpertBrain(StakeMultiples))];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain(StakeMultiples)));
        }

        var expertNets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 120, seed: 20261220, duplicate: true, netsOf: nets => expertNets.Add(nets[0]), rules: StakeMultiples);
        var mean = expertNets.Average();
        var error = Math.Sqrt(expertNets.Sum(net => (net - mean) * (net - mean)) / (expertNets.Count - 1) / expertNets.Count);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        output.WriteLine($"expert: {mean:N0} ± {error:N0} a round");
        Assert.True(mean > 2 * error, $"The expert's {mean:N0} a round is not beyond chance (± {error:N0}).");
        Assert.True(standings.Skip(1).All(baseline => baseline.Net < standings[0].Net), "The expert does not take the most money.");
    }
}
