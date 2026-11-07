using static Games.CoUp.Tests.Positions;

namespace Games.CoUp.Tests;

public sealed class ClockTests
{
    [Fact]
    public void A_turn_is_at_normal_speed_up_to_the_turn_limit_then_the_bank_runs_faster()
    {
        var five = ClockRules.FiveMinutes;
        Assert.Equal(20_000, CoUpClock.Spent(20_000, five));
        Assert.Equal(30_000, CoUpClock.Spent(30_000, five));
        Assert.Equal(50_000, CoUpClock.Spent(40_000, five));
        Assert.Equal(50_000, CoUpClock.Spent(50_000, ClockRules.TenMinutes));
        Assert.Equal(90_000, CoUpClock.Spent(70_000, ClockRules.TenMinutes));
    }

    [Fact]
    public void The_bank_runs_out_at_the_allowance_and_not_a_millisecond_before()
    {
        var five = ClockRules.FiveMinutes;
        Assert.Equal(165_000, CoUpClock.Allowance(300_000, five));
        Assert.False(CoUpClock.IsOut(300_000, 164_999, five));
        Assert.True(CoUpClock.IsOut(300_000, 165_000, five));
        Assert.Equal(240_000, CoUpClock.Allowance(600_000, ClockRules.TenMinutes));

        // A bank below the turn limit runs at normal speed; an odd remainder rounds up.
        Assert.Equal(10_000, CoUpClock.Allowance(10_000, five));
        Assert.Equal(30_001, CoUpClock.Allowance(30_001, five));
        Assert.True(CoUpClock.Spent(30_001, five) >= 30_001);
        Assert.Equal(0, CoUpClock.BankAfter(30_001, 30_001, five));
        Assert.Equal(280_000, CoUpClock.BankAfter(300_000, 20_000, five));
    }

    [Fact]
    public void Tables_are_five_or_ten_minutes()
    {
        Assert.Equal(new ClockRules(300_000, 30_000, 2), ClockRules.ForMinutes(5));
        Assert.Equal(new ClockRules(600_000, 60_000, 3), ClockRules.ForMinutes(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClockRules.ForMinutes(7));
    }
}

public sealed class NotationTests
{
    [Fact]
    public void Points_are_lettered_from_reds_right_and_numbered_from_reds_back_rank()
    {
        Assert.Equal("e0", Notation.Point(4));
        Assert.Equal("e9", Notation.Point(85));
        Assert.Equal(8, Notation.Square("a0"));
        Assert.Equal(0, Notation.Square("i0"));
        Assert.Throws<FormatException>(() => Notation.Square("j0"));
    }

    [Fact]
    public void The_rules_image_examples_read_as_written()
    {
        // HD4: "Nước đầu tiên, Đỏ đi quân úp từ h2 bình e2 lật lên thành Pháo: h2–e2=P; nước thứ hai … Pháo từ e2 thoái e1: Pe2/e1".
        var round = Round.Start();
        var first = round.Play(Side.Red, M("h2", "e2"), Arrangement.Standard()).Played!;
        Assert.Equal("h2-e2=P", Notation.Of(first));
        Assert.True(round.Play(Side.Black, M("c6", "c5"), Arrangement.Standard()).Accepted);
        Assert.Equal("Pe2/e1", Notation.Of(round.Play(Side.Red, M("e2", "e1"), Arrangement.Standard()).Played!));
    }

    [Fact]
    public void Forward_is_towards_the_other_side_for_black_too()
    {
        var round = Round.At(Of("rGf0", "bGe9", "bXa7"), Side.Black);
        Assert.Equal("Xa7.a5", Notation.Of(round.Play(Side.Black, M("a7", "a5"), Arrangement.Standard()).Played!));
    }
}

public sealed class ArrangementTests
{
    [Fact]
    public void A_shuffle_gives_each_side_its_exact_set_and_reads_back()
    {
        var arrangement = Arrangement.Shuffle(new SeededRandom(1));
        var again = Arrangement.Parse(arrangement.Encode());
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            var kinds = Squares.HiddenOrigins(side).Select(arrangement.KindAt).ToList();
            foreach (var kind in Enum.GetValues<PieceKind>().Where(k => k != PieceKind.General))
            {
                Assert.Equal(Pieces.PerSide(kind), kinds.Count(k => k == kind));
            }

            Assert.Equal(kinds, Squares.HiddenOrigins(side).Select(again.KindAt));
        }
    }

    [Fact]
    public void A_shuffle_puts_every_kind_everywhere_evenly()
    {
        const int Runs = 30_000;
        var random = new SeededRandom(402);
        var chariotsOnA0 = 0;
        var pawnsOnE9Neighbour = 0;
        for (var i = 0; i < Runs; i++)
        {
            var arrangement = Arrangement.Shuffle(random);
            chariotsOnA0 += arrangement.KindAt(Sq("a0")) == PieceKind.Chariot ? 1 : 0;
            pawnsOnE9Neighbour += arrangement.KindAt(Sq("d9")) == PieceKind.Pawn ? 1 : 0;
        }

        Assert.InRange(chariotsOnA0 / (double)Runs, (2 / 15.0) - 0.01, (2 / 15.0) + 0.01);
        Assert.InRange(pawnsOnE9Neighbour / (double)Runs, (5 / 15.0) - 0.012, (5 / 15.0) + 0.012);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("643254321111111643254321111111")]
    [InlineData("643254321111110643254321111111")]
    public void Anything_but_each_sides_exact_set_is_refused(string text) =>
        Assert.Throws<FormatException>(() => Arrangement.Parse(text));

    [Fact]
    public void The_secret_never_prints()
    {
        var arrangement = Arrangement.Shuffle(new SeededRandom(3));
        Assert.DoesNotContain(arrangement.Encode(), $"{arrangement}", StringComparison.Ordinal);
        Assert.Equal("Arrangement(hidden)", arrangement.ToString());
    }
}
