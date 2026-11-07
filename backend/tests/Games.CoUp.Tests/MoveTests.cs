using static Games.CoUp.Tests.Positions;

namespace Games.CoUp.Tests;

// The generals stand on different files (f0 / e9) unless a test is about them facing each other.
public sealed class MoveTests
{
    [Fact]
    public void The_opening_gives_each_side_the_44_moves_of_xiangqi()
    {
        // Every face-down piece moves as the piece of its square; a face-down advisor stays in the palace.
        Assert.Equal(44, Moves.Legal(Board.Opening(), Side.Red).Count);
        Assert.Equal(44, Moves.Legal(Board.Opening(), Side.Black).Count);
    }

    [Fact]
    public void A_face_down_advisor_stays_in_its_palace_a_face_up_one_goes_anywhere()
    {
        Assert.Equal([Sq("e1")], Moves.LegalTargets(Of("rGd1", "bGe9", "r*f0"), Sq("f0")));
        Assert.Equal(new[] { Sq("e1"), Sq("g1") }.Order(), Moves.LegalTargets(Of("rGd1", "bGe9", "rSf0"), Sq("f0")).Order());
    }

    [Fact]
    public void A_face_up_elephant_crosses_the_river_and_is_stopped_by_its_eye()
    {
        var targets = Moves.LegalTargets(Of("rGf0", "bGe9", "rTg4"), Sq("g4"));
        Assert.Contains(Sq("i6"), targets);
        Assert.Contains(Sq("e6"), targets);

        Assert.DoesNotContain(Sq("i6"), Moves.LegalTargets(Of("rGf0", "bGe9", "rTg4", "bBh5"), Sq("g4")));
    }

    [Fact]
    public void A_pawn_steps_sideways_only_across_the_river_and_never_back()
    {
        Assert.Equal([Sq("i5")], Moves.LegalTargets(Of("rGf0", "bGe9", "rBi4"), Sq("i4")));
        Assert.Equal(new[] { Sq("h5"), Sq("i6") }.Order(), Moves.LegalTargets(Of("rGf0", "bGe9", "rBi5"), Sq("i5")).Order());
        Assert.Equal(new[] { Sq("h4"), Sq("i3") }.Order(), Moves.LegalTargets(Of("rGf0", "bGe9", "bBi4"), Sq("i4")).Order());
    }

    [Fact]
    public void A_cannon_takes_over_exactly_one_screen()
    {
        var targets = Moves.LegalTargets(Of("rGf0", "bGe9", "rPe2", "rBe3", "bMe7", "bXe8"), Sq("e2"));
        Assert.Contains(Sq("e7"), targets);
        Assert.DoesNotContain(Sq("e8"), targets);
        Assert.DoesNotContain(Sq("e3"), targets);
    }

    [Fact]
    public void A_face_down_piece_takes_as_the_piece_of_its_square()
    {
        // The opening's face-down cannon on h2 takes the face-down horse on h9 over the cannon on h7.
        Assert.Contains(Sq("h9"), Moves.LegalTargets(Board.Opening(), Sq("h2")));
    }

    [Fact]
    public void A_horse_is_stopped_by_its_leg()
    {
        Assert.Contains(Sq("g2"), Moves.LegalTargets(Of("rGf0", "bGe9", "rMh0"), Sq("h0")));
        Assert.DoesNotContain(Sq("g2"), Moves.LegalTargets(Of("rGf0", "bGe9", "rMh0", "rBh1"), Sq("h0")));
    }

    [Fact]
    public void Generals_may_never_face_each_other()
    {
        // The chariot between the generals may move along the file but not off it.
        var targets = Moves.LegalTargets(Of("rGe0", "bGe9", "rXe5"), Sq("e5"));
        Assert.Contains(Sq("e6"), targets);
        Assert.DoesNotContain(Sq("d5"), targets);

        // A general may not step onto the open file of the other.
        Assert.DoesNotContain(Sq("e0"), Moves.LegalTargets(Of("rGf0", "bGe9"), Sq("f0")));
    }

    [Fact]
    public void A_move_that_leaves_the_own_general_attacked_is_illegal()
    {
        var pinned = Of("rGe0", "bGe9", "rXe3", "bXe7");
        Assert.All(Moves.LegalTargets(pinned, Sq("e3")), to => Assert.Equal(Squares.File(Sq("e3")), Squares.File(to)));
        Assert.False(Moves.InCheck(pinned, Side.Red));
        Assert.True(Moves.InCheck(Of("rGe0", "bGe9", "bXe7", "rXd3"), Side.Red));
    }
}
