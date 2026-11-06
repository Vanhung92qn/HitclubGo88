using static Games.CoUp.Tests.Positions;

namespace Games.CoUp.Tests;

public sealed class RoundTests
{
    [Fact]
    public void A_face_down_piece_turns_over_into_what_the_arrangement_says_when_it_moves()
    {
        var round = Round.Start();
        var played = round.Play(Side.Red, M("h2", "e2"), Swapped("h2", "i0")).Played!;

        Assert.True(played.Flipped);
        Assert.Equal(PieceKind.Chariot, played.Kind);
        Assert.Equal(new Piece(Side.Red, PieceKind.Chariot, false), round.Board[Sq("e2")]);
        Assert.Null(round.Board[Sq("h2")]);
        Assert.Equal("h2-e2=X", Notation.Of(played));
        Assert.Equal(Side.Black, round.ToMove);
    }

    [Fact]
    public void Taking_a_face_down_piece_records_what_it_really_was()
    {
        var round = Round.Start();
        var played = round.Play(Side.Red, M("h2", "h9"), Swapped("h9", "i9")).Played!;

        Assert.Equal(PieceKind.Chariot, played.Captured);
        Assert.True(played.CapturedHidden);
        Assert.Equal(new Capture(1, Side.Red, PieceKind.Chariot, true, Sq("h9")), Assert.Single(round.Captures));
        Assert.Equal(1, round.LastCapturePly);
        Assert.Equal(1, round.Lost(Side.Black));
    }

    [Fact]
    public void Wrong_turn_wrong_piece_and_illegal_moves_are_refused_without_change()
    {
        var round = Round.Start();
        var truth = Arrangement.Standard();
        Assert.Equal(Refusal.NotYourTurn, round.Play(Side.Black, M("h7", "e7"), truth).Refused);
        Assert.Equal(Refusal.NotYourPiece, round.Play(Side.Red, M("h7", "e7"), truth).Refused);
        Assert.Equal(Refusal.Illegal, round.Play(Side.Red, M("f0", "g1"), truth).Refused);
        Assert.Equal(0, round.Ply);
        Assert.Equal(Board.Opening().Key(), round.Board.Key());
    }

    [Fact]
    public void Checkmate_ends_the_round_for_the_side_that_gave_it()
    {
        var round = Round.At(Of("rGe0", "bGd9", "rXi5"), Side.Red);
        var played = round.Play(Side.Red, M("i5", "d5"), Arrangement.Standard()).Played!;

        Assert.Equal(MoveStatus.Checkmate, played.Status);
        Assert.Equal(new RoundEnd(Side.Red, EndReason.Checkmate), round.End);
        Assert.Equal(Refusal.Over, round.Play(Side.Black, M("d9", "d8"), Arrangement.Standard()).Refused);
    }

    [Fact]
    public void Having_no_move_without_being_in_check_loses_too()
    {
        var round = Round.At(Of("rGe0", "bGf9", "rXi7"), Side.Red);
        var played = round.Play(Side.Red, M("i7", "i8"), Arrangement.Standard()).Played!;

        Assert.Equal(MoveStatus.Stalemate, played.Status);
        Assert.Equal(new RoundEnd(Side.Red, EndReason.Stalemate), round.End);
    }

    [Fact]
    public void A_check_status_tells_the_client_to_draw_the_arrow()
    {
        var round = Round.At(Of("rGf0", "bGe9", "rXi2"), Side.Red);
        Assert.Equal(MoveStatus.Check, round.Play(Side.Red, M("i2", "i9"), Arrangement.Standard()).Played!.Status);
        Assert.Null(round.End);
    }

    [Fact]
    public void The_third_repeat_of_a_checking_position_is_refused()
    {
        var round = Round.At(Of("rGf0", "bGe9", "rXi2"), Side.Red);
        var truth = Arrangement.Standard();
        Move[] script =
        [
            M("i2", "i9"), M("e9", "e8"), M("i9", "i8"), M("e8", "e9"),
            M("i8", "i9"), M("e9", "e8"), M("i9", "i8"), M("e8", "e9"),
        ];
        foreach (var move in script)
        {
            Assert.True(round.Play(round.ToMove, move, truth).Accepted, $"{move} should play");
        }

        Assert.Equal(Refusal.PerpetualCheck, round.Play(Side.Red, M("i8", "i9"), truth).Refused);

        // Any other move is fine, and it breaks the run.
        Assert.True(round.Play(Side.Red, M("f0", "f1"), truth).Accepted);
    }

    [Fact]
    public void The_seventh_move_in_a_row_chasing_the_same_piece_is_refused()
    {
        var round = Round.At(Of("rGf0", "bGe9", "rXi4", "bSa6"), Side.Red);
        var truth = Arrangement.Standard();
        var red = new[] { M("i4", "i6"), M("i6", "i7"), M("i7", "i6"), M("i6", "i7"), M("i7", "i6"), M("i6", "i7") };
        var black = new[] { M("a6", "b7"), M("b7", "a6") };
        for (var i = 0; i < red.Length; i++)
        {
            Assert.True(round.Play(Side.Red, red[i], truth).Accepted, $"chase {i + 1} should play");
            Assert.True(round.Play(Side.Black, black[i % 2], truth).Accepted);
        }

        Assert.Equal(Refusal.PerpetualChase, round.Play(Side.Red, M("i7", "i6"), truth).Refused);
        Assert.True(round.Play(Side.Red, M("i7", "i8"), truth).Accepted);
    }

    /// <summary>
    /// 🔴 A refusal never tells what a face-down piece is (review 2026-11-07, H1). After six moves of Red's chariot chasing Black's advisor, a
    /// face-down piece's first move goes where it would chase the advisor too were it a chariot: it plays whatever it is — a move that turns a
    /// piece over is never refused for repetition. Refused only when it is a chariot, it would tell Red so without turning it over (0044, the piece
    /// still face down). The chariot's own seventh chase stays refused whatever the face-down pieces are.
    /// </summary>
    [Fact]
    public void A_refusal_never_tells_what_a_face_down_piece_is()
    {
        foreach (var (truth, kind) in new[] { (Arrangement.Standard(), PieceKind.Pawn), (Swapped("a3", "i0"), PieceKind.Chariot) })
        {
            Assert.Equal(kind, truth.KindAt(Sq("a3")));
            var flipped = ChasedSixTimes(truth).Play(Side.Red, M("a3", "a4"), truth);
            Assert.True(flipped.Accepted, $"{kind}: {flipped.Refused}");
            Assert.Equal(Refusal.PerpetualChase, ChasedSixTimes(truth).Play(Side.Red, M("i7", "i6"), truth).Refused);
        }

        static Round ChasedSixTimes(Arrangement truth)
        {
            var round = Round.At(Of("rGf0", "bGe9", "rXi4", "bSa6", "r*a3"), Side.Red);
            var red = new[] { M("i4", "i6"), M("i6", "i7"), M("i7", "i6"), M("i6", "i7"), M("i7", "i6"), M("i6", "i7") };
            var black = new[] { M("a6", "b7"), M("b7", "a6") };
            for (var i = 0; i < red.Length; i++)
            {
                Assert.True(round.Play(Side.Red, red[i], truth).Accepted, $"chase {i + 1} should play");
                Assert.True(round.Play(Side.Black, black[i % 2], truth).Accepted);
            }

            return round;
        }
    }

    [Fact]
    public void Sixty_moves_without_a_capture_draw_the_round()
    {
        var round = Round.At(Of("rGf0", "bGe9", "rXi2", "bXa7"), Side.Red);
        var truth = Arrangement.Standard();
        for (var ply = 0; ply < Round.NoCaptureLimit; ply++)
        {
            Assert.Null(round.End);
            var move = round.ToMove == Side.Red
                ? (round.Board[Sq("i2")] is null ? M("h2", "i2") : M("i2", "h2"))
                : (round.Board[Sq("a7")] is null ? M("b7", "a7") : M("a7", "b7"));
            Assert.True(round.Play(round.ToMove, move, truth).Accepted);
        }

        Assert.Equal(new RoundEnd(null, EndReason.NoCaptureDraw), round.End);
    }

    [Fact]
    public void Resigning_running_out_of_time_leaving_and_agreeing_end_the_round_once()
    {
        var resigned = Round.Start();
        resigned.Resign(Side.Red);
        Assert.Equal(new RoundEnd(Side.Black, EndReason.Resign), resigned.End);
        Assert.Throws<InvalidOperationException>(() => resigned.TimeOut(Side.Black));

        var timed = Round.Start();
        timed.TimeOut(Side.Black);
        Assert.Equal(new RoundEnd(Side.Red, EndReason.Timeout), timed.End);

        var left = Round.Start();
        left.Abandon(Side.Red);
        Assert.Equal(new RoundEnd(Side.Black, EndReason.Abandon), left.End);

        var drawn = Round.Start();
        drawn.AgreeDraw();
        Assert.True(drawn.End!.IsDraw);
    }

    [Fact]
    public void A_draw_may_be_offered_after_losing_five_pieces_once()
    {
        var round = Round.Start();
        Assert.False(round.MayOfferDraw(Side.Black, alreadyOffered: false));

        var truth = Arrangement.Standard();
        // Red's cannons take both horses and both advisors, then a pawn takes a pawn, while Black only pushes pawns.
        Move[] script =
        [
            M("h2", "h9"), M("i6", "i5"), M("b2", "b9"), M("i5", "i4"), M("h9", "f9"), M("a6", "a5"),
            M("b9", "d9"), M("a5", "a4"), M("i3", "i4"),
        ];
        foreach (var move in script)
        {
            Assert.True(round.Play(round.ToMove, move, truth).Accepted, $"{move} should play");
        }

        Assert.Equal(5, round.Lost(Side.Black));
        Assert.True(round.MayOfferDraw(Side.Black, alreadyOffered: false));
        Assert.False(round.MayOfferDraw(Side.Black, alreadyOffered: true));
        Assert.False(round.MayOfferDraw(Side.Red, alreadyOffered: false));
    }

    [Fact]
    public void A_round_rebuilt_from_its_moves_is_the_same_round()
    {
        var truth = Arrangement.Shuffle(new SeededRandom(402));
        var round = Round.Start();
        var moves = new List<Move>();
        var random = new Random(7);
        while (round.End is null && moves.Count < 120)
        {
            var legal = Moves.Legal(round.Board, round.ToMove);
            var move = legal[random.Next(legal.Count)];
            if (round.Play(round.ToMove, move, truth).Accepted)
            {
                moves.Add(move);
            }
        }

        var again = Round.Replay(truth, moves);
        Assert.Equal(round.Board.Key(), again.Board.Key());
        Assert.Equal(round.Captures, again.Captures);
        Assert.Equal(round.End, again.End);
    }
}
