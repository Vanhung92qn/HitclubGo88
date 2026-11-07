using System.Collections.Concurrent;

namespace Games.CoUp.Tests;

/// <summary>Tens of thousands of random rounds played to the end, checking what must always hold (docs/THIET-KE-CO-UP.md §4.8).</summary>
public sealed class RandomRoundTests
{
    private const int Rounds = 20_000;

    [Fact]
    public void Random_rounds_keep_every_invariant_and_always_end()
    {
        var ends = new ConcurrentDictionary<EndReason, int>();
        var refusals = 0;
        Parallel.For(0, Rounds, seed =>
        {
            var random = new Random(seed);
            var truth = Arrangement.Shuffle(new SeededRandom(seed));
            var round = Round.Start();
            while (round.End is null)
            {
                Assert.True(round.Ply < 2_000, $"Round {seed} did not end.");
                var legal = Moves.Legal(round.Board, round.ToMove);
                Assert.NotEmpty(legal);

                // Captures half the time when there are some, so that rounds also end by mate and not only by the 60-move rule.
                var captures = legal.Where(m => round.Board[m.To] is not null).ToList();
                var pool = captures.Count > 0 && random.Next(2) == 0 ? captures : legal;
                var side = round.ToMove;
                PlayResult result;
                do
                {
                    var move = pool[random.Next(pool.Count)];
                    result = round.Play(side, move, truth);
                    if (!result.Accepted)
                    {
                        Assert.True(result.Refused is Refusal.PerpetualCheck or Refusal.PerpetualChase, $"{move}: {result.Refused}");
                        Interlocked.Increment(ref refusals);
                        pool = legal;
                    }
                }
                while (!result.Accepted);

                Check(round, truth, side);
            }

            ends.AddOrUpdate(round.End.Reason, 1, (_, n) => n + 1);
        });

        // Every round ended, and by the ways a random game can end.
        Assert.Equal(Rounds, ends.Values.Sum());
        Assert.True(ends.GetValueOrDefault(EndReason.Checkmate) > 100, string.Join(", ", ends));
        Assert.True(ends.GetValueOrDefault(EndReason.NoCaptureDraw) > 100, string.Join(", ", ends));
    }

    private static void Check(Round round, Arrangement truth, Side moved)
    {
        var board = round.Board;

        // The side that moved is never left in check or facing the other general.
        Assert.False(Moves.InCheck(board, moved));
        Assert.False(Moves.FacesGeneral(board.Cells, board.General(moved), moved));

        foreach (var side in new[] { Side.Red, Side.Black })
        {
            // A face-down piece only stands on its own starting square, as the square's kind.
            var kinds = new List<PieceKind>();
            foreach (var (square, piece) in board.Pieces().Where(p => p.Piece.Side == side))
            {
                if (piece.Hidden)
                {
                    Assert.Equal(Squares.OriginKind(square), piece.Kind);
                    Assert.Equal(side, Squares.OriginSide(square));
                    kinds.Add(truth.KindAt(square));
                }
                else
                {
                    kinds.Add(piece.Kind);
                }
            }

            // Nothing appears or disappears: what stands plus what was taken is the side's full set.
            kinds.AddRange(round.Captures.Where(c => c.By != side).Select(c => c.Kind));
            foreach (var kind in Enum.GetValues<PieceKind>())
            {
                Assert.Equal(Pieces.PerSide(kind), kinds.Count(k => k == kind));
            }
        }
    }
}
