using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.TayDu;
using static Games.Slots.TayDu.TayDuSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The three sessions the old server played for the client's tutorial (cc30-tayduthankhi2-9947/script/tutorial/TutorialData9947.json,
/// docs/HOP-DONG-SLOT-CC30-WAYS.md §3), played again through <see cref="TayDuGame"/>: each paid spin read from its thirty recorded cells,
/// each free spin from its recorded grid and the Wilds held before it, Tiệc Bàn Đào from the recorded reveals. Every row, line, coin and
/// amount must come out as the old server sent it. CI has no client repository, so the recorded cells are copied here.
/// </summary>
public sealed class TayDuRecordedTests
{
    // bId "50": a coin of 1,000, 100,000 a spin; "60": 5,000, 500,000.
    private static readonly CoinBet Fifty = TayDuGame.Ladder.Of("50")!.Value;

    private static readonly CoinBet Sixty = TayDuGame.Ladder.Of("60")!.Value;

    private static short[] Grid(string cells) => [.. cells.Split(',').Select(Parse)];

    // A recorded pl line, "<symbol>;<money>;<reels>;<ways>;<coins>", as the win it tells and its money.
    private static (WayWin Win, long Money) Line(string line)
    {
        var parts = line.Split(';');
        return (
            new WayWin(Parse(parts[0]), int.Parse(parts[2], CultureInfo.InvariantCulture), int.Parse(parts[3], CultureInfo.InvariantCulture), int.Parse(parts[4], CultureInfo.InvariantCulture)),
            (long)decimal.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    private static void Pays(TayDuSpin spin, CoinBet bet, params string[] lines) => Pays(spin.Wins, bet, lines);

    private static void Pays(IReadOnlyList<WayWin> wins, CoinBet bet, params string[] lines)
    {
        var told = lines.Select(Line).ToList();
        Assert.Equal(told.Select(line => line.Win).OrderBy(win => win.Symbol), wins.OrderBy(win => win.Symbol));
        Assert.All(told, line => Assert.Equal(line.Money, bet.Pay(line.Win.Coins)));
    }

    [Fact]
    public void The_bets_are_a_hundred_coins_and_the_pools_start_at_their_seeds()
    {
        Assert.Equal((5_000L, 500_000L, "60"), (Sixty.Coin, Sixty.TotalBet, Sixty.Id));
        Assert.Equal(["10", "20", "30", "40", "50", "60"], TayDuGame.Ladder.All.Select(bet => bet.Id));
        Assert.Equal([2_000L, 5_000, 10_000, 50_000, 100_000, 500_000], TayDuGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal([JackpotTier.Minor, JackpotTier.Major, JackpotTier.Grand], TayDuGame.Pools.Tiers);

        // trialJpl of session 1, frame 0: 9956_6_* at 12,500,000 · 50,000,000 · 250,000,000, +1,000 · +2,500 · +5,000 after its paid spin.
        Assert.Equal([12_500_000L, 50_000_000, 250_000_000], TayDuGame.Pools.Tiers.Select(tier => TayDuGame.Pools.Seed(tier, Sixty)));
        Assert.Equal([1_000L, 2_500, 5_000], TayDuGame.Pools.Tiers.Select(tier => TayDuGame.Pools.Contribution(tier, Sixty)));

        // And of "10" (session 0's trialJpl, the 25/100/500 bets): 50,000 · 200,000 · 1,000,000.
        var ten = TayDuGame.Ladder.Of("10")!.Value;
        Assert.Equal([50_000L, 200_000, 1_000_000], TayDuGame.Pools.Tiers.Select(tier => TayDuGame.Pools.Seed(tier, ten)));
    }

    [Fact]
    public void Session_0_a_spin_of_three_rows_pays_its_ways()
    {
        var spin = TayDuSpin.Read(Grid("2,3,2,5,6,6,5,4,5,4,6,4,5,6,4,6,6,6,5,6,4,Q,J,Q,2,J,Q,4,J,5"));
        Assert.Equal(3, spin.Rows);
        Assert.Equal(Grid("5,6,6,4,6,4,6,6,6,Q,J,Q,4,J,5"), spin.Matrix);
        Pays(spin, Fifty, "6;120000.00;3;6;20");

        var step = TayDuGame.Opened(Fifty, spin, null, OutcomeSource.Drawn, new Xoshiro(1));
        Assert.Equal((120_000L, (PlayCommand?)null, (JackpotPop?)null), (step.Won, step.Next, step.Pop));
    }

    [Fact]
    public void Session_1_three_bonus_open_tiec_ban_dao_and_its_sixth_peach_pops_the_grand_alone()
    {
        var spin = TayDuSpin.Read(Grid("2,4,2,5,R,3,Q,5,6,4,6,Q,6,2,7,7,R,7,5,6,2,Q,J,5,2,2,J,R,J,2"));
        Assert.Equal(3, spin.Rows);
        Assert.Equal(Grid("5,R,3,4,6,Q,7,R,7,Q,J,5,R,J,2"), spin.Matrix);
        Assert.Empty(spin.Wins);
        Assert.True(spin.OpensPeaches);
        Assert.False(spin.OpensFreeGame);

        // The recorded board: symV 1, 2, 2, 3, 1, 1 (GRAND, MAJOR, MAJOR, MINOR, GRAND, GRAND), picked cOp 1 … 6.
        var board = new PeachBoard(
            JackpotTier.Grand, [JackpotTier.Grand, JackpotTier.Major, JackpotTier.Major, JackpotTier.Minor, JackpotTier.Grand, JackpotTier.Grand]);
        Assert.True(PeachBanquet.Fits(board));
        var opened = TayDuGame.Opened(Sixty, spin, JackpotTier.Grand, OutcomeSource.Forced, new Xoshiro(2));
        Assert.Equal((0L, PlayCommand.MiniGame), (opened.Won, opened.Next));
        var session = TayDuGame.Read(opened.State) with { Peaches = PeachBanquet.Open(board) };
        Assert.Equal(TayDuPhase.Peaches, session.Phase);

        for (var pick = 1; pick <= 6; pick++)
        {
            var reveal = PeachBanquet.Pick(session.Peaches!, pick - 1)!;
            Assert.Equal(board.Reveals[pick - 1], reveal.Tier);
            var step = TayDuGame.Picked(session, reveal);
            Assert.Equal(0, step.Won);
            if (pick < 6)
            {
                Assert.Equal((PlayCommand?)PlayCommand.MiniGame, step.Next);
                Assert.Null(step.Pop);
            }
            else
            {
                // jp ["9956_6_GRAND;2.50005E8"], wat 250,005,000: the pool as it stood, nothing more.
                Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
                Assert.Null(step.Next);
            }

            session = TayDuGame.Read(step.State);
        }
    }

    [Fact]
    public void Session_2_six_rows_open_the_free_game_whose_weapon_doubles_its_win_at_its_end()
    {
        // Frame 0: Kim Đan at 10, 14 and 19 open the three rows; five lines, wa 12,250,000; fg 8.
        var spin = TayDuSpin.Read(Grid("7,5,2,7,Q,3,Q,4,6,4,K,J,3,2,K,7,2,7,4,K,2,Q,3,5,2,6,J,4,5,2"));
        Assert.Equal(6, spin.Rows);
        Assert.Equal(spin.Stopped, spin.Matrix);
        Pays(spin, Sixty, "5;800000.00;5;2;80", "Q;200000.00;4;4;10", "2;9000000.00;5;12;150", "3;1800000.00;4;4;90", "7;450000.00;4;6;15");
        Assert.Equal(12_250_000, Sixty.Pay(spin.WonCoins));
        Assert.True(spin.OpensFreeGame);
        Assert.False(spin.OpensPeaches);

        var step = TayDuGame.Opened(Sixty, spin, null, OutcomeSource.Drawn, new Xoshiro(3));
        Assert.Equal((12_250_000L, (PlayCommand?)PlayCommand.FreeSpin), (step.Won, step.Next));
        var session = TayDuGame.Read(step.State);
        Assert.Equal(TayDuFree.Starting, session.Free! with { Wilds = TayDuFree.Starting.Wilds });
        Assert.Equal([7], session.Free!.Wilds);

        // Frames 1-8: mx, pl, wa, fa (raw until the last), mul, the Wilds held (≤ one new a spin, reels 2-4).
        (string Grid, string[] Lines, long Wa, long Fa, int Mul)[] recorded =
        [
            ("3,J,3,3,J,4,7,K,6,6,2,5,3,2,Q", ["3;500000.00;3;2;50", "J;30000.00;3;1;6"], 530_000, 530_000, 1),
            ("2,Q,3,2,2,K,7,K,6,6,2,2,3,5,Q", ["3;250000.00;3;1;50", "Q;40000.00;3;1;8", "2;3600000.00;4;6;120"], 3_890_000, 4_420_000, 1),
            ("2,4,5,K,4,K,6,K,2,7,2,Q,3,J,4", ["4;600000.00;3;3;40", "2;2400000.00;4;4;120", "5;250000.00;3;2;25"], 3_250_000, 7_670_000, 1),
            ("5,4,Q,K,Q,K,7,K,2,5,2,Q,Q,2,4", ["Q;450000.00;5;3;30", "4;400000.00;3;2;40", "5;500000.00;4;2;50"], 1_350_000, 9_020_000, 1),
            ("7,2,J,K,2,K,7,K,2,6,2,2,Q,5,4", ["2;7200000.00;4;12;120", "J;60000.00;3;2;6", "7;200000.00;3;4;10"], 7_460_000, 16_480_000, 1),
            ("2,4,6,K,4,K,4,K,3,6,2,K,3,5,J", ["4;1800000.00;4;6;60", "6;500000.00;4;4;25", "2;2400000.00;4;4;120"], 4_700_000, 21_180_000, 1),
            ("2,5,6,K,Q,K,J,K,4,K,4,K,3,Q,J", ["6;500000.00;4;4;25", "2;2400000.00;4;4;120", "5;1000000.00;4;4;50"], 3_900_000, 25_080_000, 1),
            ("5,5,4,K,J,K,2,K,J,K,5,K,7,5,2", ["4;1200000.00;4;4;60", "5;4800000.00;5;12;80"], 6_000_000, 62_160_000, 2),
        ];
        var left = 8;
        foreach (var (cells, lines, wa, fa, mul) in recorded)
        {
            var held = session.Free!.Wilds;
            var grid = Grid(cells);
            var added = Enumerable.Range(0, grid.Length).Where(cell => grid[cell] == Wild).Except(held).ToList();
            Assert.True(added.Count <= 1 && added.All(cell => TayDuFreeSpin.WildCells.Contains(cell)), "One new Wild at most, on reels 2-4.");
            var free = TayDuFreeSpin.Read(grid, held, added.Count == 0 ? null : added[0]);
            Pays(free.Wins, Sixty, lines);
            Assert.Equal(wa, Sixty.Pay(free.WonCoins));

            step = TayDuGame.Played(session, free);
            session = TayDuGame.Read(step.State);
            left--;
            Assert.Equal(left, session.Free!.Left);
            Assert.Equal(mul, session.Free.Multiplier);
            if (left > 0)
            {
                // A spin in the middle moves no money; fa is the raw sum, wat the paid spin and it (12,780,000 … 37,330,000).
                Assert.Equal((0L, (PlayCommand?)PlayCommand.FreeSpin), (step.Won, step.Next));
                Assert.Equal(fa, Sixty.Pay(session.Free.RawCoins));
            }
            else
            {
                // The last: (25,080,000 + 6,000,000) × 2 = 62,160,000, paid at once; wat 74,410,000.
                Assert.Equal((62_160_000L, (PlayCommand?)null), (step.Won, step.Next));
                Assert.Equal(fa, Sixty.Pay(session.Free.WonCoins));
                Assert.Equal(74_410_000, Sixty.Pay(session.PaidCoins + session.Free.WonCoins));
            }
        }

        Assert.Equal([3, 5, 7, 9, 11], session.Free.Wilds);
    }
}
