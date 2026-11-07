using static Games.CoUp.Tests.Positions;

namespace Games.CoUp.Tests;

/// <summary>The money of the rules images LC4–LC5 (docs/THIET-KE-CO-UP.md §5).</summary>
public sealed class PayoutTests
{
    private const long Stake = 10_000;

    [Fact]
    public void A_chariot_mate_with_the_general_guarding_pays_the_stake_and_three_stakes_of_check_money()
    {
        var round = Round.At(Of("rGe0", "bGd9", "rXi5"), Side.Red);
        Assert.True(round.Play(Side.Red, M("i5", "d5"), Arrangement.Standard()).Accepted);

        var payout = CoUpPayout.Of(Stake, round.End!, round.Captures, round.Board);

        Assert.Equal([PieceKind.Chariot], payout.Check!.Checkers);
        Assert.Equal([PieceKind.General], payout.Check.Guards);
        Assert.Equal(30_000, payout.CheckMoney);
        Assert.Equal(40_000, payout.Amount);
        Assert.Equal(800, payout.Rake);
        Assert.Equal(39_200, payout.Net(Side.Red));
        Assert.Equal(-40_000, payout.Net(Side.Black));
    }

    [Fact]
    public void A_stalemate_pays_five_stakes_of_check_money()
    {
        var payout = CoUpPayout.Of(Stake, new RoundEnd(Side.Red, EndReason.Stalemate), [], Of("rGe0", "bGf9", "rXi8"));
        Assert.Equal(50_000, payout.CheckMoney);
        Assert.Equal(60_000, payout.Amount);
        Assert.Null(payout.Check);
    }

    [Fact]
    public void Check_money_is_capped_at_five_stakes_as_in_the_rules_example()
    {
        // "Pháo Lồng, Xe Pháo Mã, Tốt: 5 + 5 + 2 = 12 lần tiền bàn = 5 lần tiền bàn".
        var analysis = new CheckAnalysis([Formation.DoubleCannon, Formation.ChariotCannonHorse], [PieceKind.Pawn], []);
        Assert.Equal(Rates.CheckCapBp, analysis.Bp);
    }

    [Fact]
    public void A_cannon_screened_by_the_other_cannon_is_a_double_cannon()
    {
        var analysis = CoUpPayout.Analyze(Of("rGf0", "bGe9", "rPe5", "rPe6"), Side.Red);
        Assert.Equal([Formation.DoubleCannon], analysis.Formations);
        Assert.Empty(analysis.Checkers);
        Assert.Equal([PieceKind.General], analysis.Guards);
    }

    [Fact]
    public void A_chariot_a_cannon_and_a_horse_all_checking_are_a_chariot_cannon_horse()
    {
        var analysis = CoUpPayout.Analyze(Of("rGf0", "bGe9", "rXi9", "rPe5", "rBe7", "rMd7"), Side.Red);
        Assert.Equal([Formation.ChariotCannonHorse], analysis.Formations);
        Assert.Empty(analysis.Checkers);
        Assert.Equal(new[] { PieceKind.General, PieceKind.Pawn }.Order(), analysis.Guards.Order());
    }

    [Fact]
    public void The_winner_does_not_pay_capture_money_and_the_loser_is_not_paid_it()
    {
        Capture[] captures = [new(1, Side.Red, PieceKind.Chariot, true, 0)];
        var payout = CoUpPayout.Of(Stake, new RoundEnd(Side.Black, EndReason.Checkmate), captures, Of("rGd0", "bGe9", "bXd4"));

        Assert.True(payout.Protected);
        Assert.Equal(0, payout.CaptureMoney);
        Assert.Equal(7_500, payout.CaptureNet(Side.Red));
        Assert.Equal(Stake + 30_000, payout.Amount);
        Assert.Equal(Side.Black, payout.Gainer);
    }

    [Fact]
    public void A_winner_who_took_more_is_paid_the_difference_capped_at_four_stakes()
    {
        var all = Enumerable.Repeat(PieceKind.Chariot, 20).Select((kind, i) => new Capture(i + 1, Side.Red, kind, false, 0)).ToList();
        var payout = CoUpPayout.Of(Stake, new RoundEnd(Side.Red, EndReason.Stalemate), all, Of("rGe0", "bGf9", "rXi8"));
        Assert.Equal(40_000, payout.CaptureMoney);
        Assert.Equal(Stake + 40_000 + 50_000, payout.Amount);

        // All fifteen pieces of a side are worth exactly four stakes (the rules image's cap is never cut by real play).
        var fifteen = new[] { PieceKind.Advisor, PieceKind.Advisor, PieceKind.Elephant, PieceKind.Elephant, PieceKind.Horse, PieceKind.Horse,
            PieceKind.Cannon, PieceKind.Cannon, PieceKind.Chariot, PieceKind.Chariot, PieceKind.Pawn, PieceKind.Pawn, PieceKind.Pawn,
            PieceKind.Pawn, PieceKind.Pawn };
        Assert.Equal(Rates.CaptureCapBp, fifteen.Sum(Rates.CaptureBp));
    }

    [Theory]
    [InlineData(EndReason.Resign)]
    [InlineData(EndReason.Timeout)]
    [InlineData(EndReason.Abandon)]
    public void Giving_up_running_out_of_time_or_leaving_loses_ten_stakes(EndReason reason)
    {
        var payout = CoUpPayout.Of(Stake, new RoundEnd(Side.Black, reason), [], Board.Opening());
        Assert.Equal(100_000, payout.Amount);
        Assert.Equal(2_000, payout.Rake);
        Assert.Equal(98_000, payout.Net(Side.Black));
        Assert.Equal(-100_000, payout.Net(Side.Red));
    }

    [Fact]
    public void A_draw_moves_only_the_capture_money_and_the_house_takes_its_two_percent()
    {
        Capture[] captures = [new(1, Side.Red, PieceKind.Chariot, true, 0), new(2, Side.Black, PieceKind.Pawn, false, 0)];
        var payout = CoUpPayout.Of(Stake, new RoundEnd(null, EndReason.NoCaptureDraw), captures, Board.Opening());
        Assert.Equal(Side.Red, payout.Gainer);
        Assert.Equal(6_500, payout.Amount);
        Assert.Equal(130, payout.Rake);

        var even = CoUpPayout.Of(Stake, new RoundEnd(null, EndReason.AgreedDraw), [], Board.Opening());
        Assert.Null(even.Gainer);
        Assert.Equal(0, even.Net(Side.Red));
    }

    [Theory]
    [InlineData(1_000L)]
    [InlineData(1_234L)]
    [InlineData(1_000_000L)]
    public void Every_round_conserves_money_and_stays_within_ten_stakes(long stake)
    {
        var random = new Random((int)stake);
        for (var i = 0; i < 2_000; i++)
        {
            var captures = Enumerable.Range(0, random.Next(16))
                .Select(n => new Capture(n + 1, random.Next(2) == 0 ? Side.Red : Side.Black, (PieceKind)random.Next(1, 7), false, 0))
                .ToList();
            var end = new RoundEnd(random.Next(3) == 0 ? null : random.Next(2) == 0 ? Side.Red : Side.Black,
                (EndReason)random.Next(1, 8));
            if ((end.Winner is null) != (end.Reason is EndReason.AgreedDraw or EndReason.NoCaptureDraw))
            {
                continue;
            }

            var payout = CoUpPayout.Of(stake, end, captures, Of("rGe0", "bGd9", "rXd5"));
            Assert.Equal(-payout.Rake, payout.Net(Side.Red) + payout.Net(Side.Black));
            Assert.InRange(payout.Amount, 0, 10 * stake);
            Assert.InRange(payout.Rake, 0, payout.Amount);
        }
    }
}
