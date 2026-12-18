using System.Security.Cryptography;
using System.Text;

namespace Games.TienLen.Tests;

/// <summary>
/// Every brain decides the bots' Tiến Lên 1 (Sunwin's light bombs) move for move as it did before its table's rules were handed
/// to it: the decisions of every brain at a few hundred positions of seeded rounds, written out in order and hashed, against
/// the hash the same positions gave when the brains still weighed every move by rules of their own (main f3d795c31).
/// </summary>
public sealed class LightBombsBrainDecisionsTests(ITestOutputHelper output)
{
    // The hash of the decisions below, measured on main f3d795c31.
    private const string Pinned = "C632C018E38E70FAE6BB64222A673667E1ACD6B9B78F953F6F347AA78551E965";

    // What the bots of Tiến Lên 1 are handed (TienLenBotGame).
    private static readonly TienLenRules Rules = TienLenVariants.Of(TienLenVariants.LightBombsGameId).OtherRounds;

    private const int Rounds = 12;
    private const int MostMovesInARound = 400;

    [Fact]
    public void The_brains_make_every_light_bombs_move_they_made_before()
    {
        var written = new StringBuilder();
        var random = new SeededShuffleSource(20261218);
        var decisions = 0;
        var style = new PlayStyle(1, 0.5, 0.5);
        for (var round = 0; round < Rounds; round++)
        {
            var seats = round % 2 == 0 ? 4 : 2;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), TestRounds.NoInstantWins).State;
            var played = CardSet.Empty;
            var hasPlayed = new bool[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var memory = SightArena.MemoryOf(state, seat, hasPlayed[seat], played);
                var sight = SightArena.SightOf(state, seat, (seat + 1) % seats);
                var seed = (round * 1_000) + moves;
                Move[] made =
                [
                    new NoviceBrain(Rules).Decide(memory, new SeededShuffleSource(seed)),
                    new BaselineBrain(Rules).Decide(memory, new SeededShuffleSource(seed)),
                    new ExpertBrain(Rules, deals: 4, moves: 4).Decide(memory, new SeededShuffleSource(seed)),
                    new SuperExpertBrain(Rules, nodes: 1_500, aloneNodes: 300).Decide(sight, RoundIntent.Win, style, new SeededShuffleSource(seed)),
                    new SuperExpertBrain(Rules, nodes: 1_500, aloneNodes: 300).Decide(sight, RoundIntent.Give, style, new SeededShuffleSource(seed)),
                    new SuperExpertBrain(Rules, nodes: 1_500, aloneNodes: 300).Best(sight, RoundIntent.Win),
                    new SuperExpertBrain(Rules, nodes: 1_500, aloneNodes: 300).Best(sight, RoundIntent.Give),
                ];
                foreach (var move in made)
                {
                    written.Append(move.IsPass ? "pass" : string.Join(',', move.Cards.Select(card => card.Code))).Append(';');
                }

                written.Append('\n');
                decisions += made.Length;

                // The round goes on by the baseline's move, or one time in three by the novice's: positions of every kind.
                var next = random.NextBelow(3) == 0 ? made[0] : made[1];
                var result = Round.Apply(state, seat, next);
                Assert.True(result.Accepted, $"A move the rules refuse: {result.Refusal}");
                if (!next.IsPass)
                {
                    played = played.Union(next.Cards);
                    hasPlayed[seat] = true;
                }

                state = result.State;
            }
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(written.ToString())));
        output.WriteLine($"{decisions} decisions, {hash}");

        // A hash of nothing proves nothing: the positions were played, every brain at each of them.
        Assert.Equal(2_534, decisions);
        Assert.Equal(Pinned, hash);
    }
}
