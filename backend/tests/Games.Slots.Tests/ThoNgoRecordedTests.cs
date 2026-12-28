using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The session the vendor's server played for the client's tutorial (ktek_slotv3_9697/_frompack/9697_TutorialData_VND.json):
/// a paid spin of 100,000 whose three Scatters open the free round, then eight free spins that fill four gift boxes, pop the
/// Lucky Box's jackpot and end on the maximum win. Played again through <see cref="ThoNgoGame"/> with the same cells laid by
/// hand: every line, box, sticky, hot bonus and amount must come out as that server sent it.
///
/// CI has no client repository, so the recorded frames are copied here, field for field, in the order the file holds them.
/// </summary>
public sealed class ThoNgoRecordedTests
{
    /// <summary>The recording's <c>bId</c> "70": bet level 7, a coin of 4,000 and a spin of 100,000.</summary>
    private static readonly CoinBet Bet = ThoNgoGame.Ladder.Of("70")!.Value;

    /// <summary>One recorded frame of a free spin, by the names the wire gives its fields.</summary>
    private sealed record Frame(
        string[] Mx0,
        string[] Mx,
        string[] Pl,
        long Wa,
        long Fa,
        int Fg,
        int FRe,
        int Fta,
        string[] CRPF,
        string[] LcRPF,
        string[] SPF,
        string[] ICLF,
        long ICA,
        string[] WrInfo,
        bool MW,
        long LmW,
        bool Jp);

    /// <summary>The paid spin's grid (frame 1, <c>mx</c>): three Scatters, and the rabbit threw nothing.</summary>
    private static readonly string[] PaidMatrix =
        ["3", "3", "4", "4", "4", "A", "5", "4", "7", "7", "A", "6", "3", "A", "7", "2", "4", "3", "3", "3"];

    /// <summary>The free round's Lucky Box (frames' <c>grp</c> "3"): reel 4 of the five.</summary>
    private const int LuckyReel = 3;

    /// <summary>The eight free spins, frames 2 to 9 of the recording.</summary>
    private static readonly Frame[] FreeSpins =
    [
        new(
            ["2", "4", "9", "5", "3", "7", "2", "8", "2", "2", "7", "6", "4", "3", "2", "6", "5", "6", "8", "8"],
            ["2", "4", "9", "5", "3", "K4", "2", "8", "2", "2", "7", "K3-2", "4", "3", "2", "6", "5", "6", "8", "8"],
            ["5;3;80000.0000;2;1", "16;3;80000.0000;2;1"],
            160000, 160000, 0, 5, 6,
            ["0_", "1_", "2_", "3_", "4_"],
            [],
            [],
            [], 0,
            [],
            false, 0, false),
        new(
            ["3", "4", "9", "5", "9", "4", "9", "6", "2", "9", "4", "7", "8", "6", "7", "9", "2", "2", "3", "2"],
            ["3", "4", "K4", "5", "9", "4", "9", "6", "2", "9", "4", "7", "K1", "6", "7", "9", "K4", "2", "3", "2"],
            ["9;3;48000.0000;4;1", "12;3;48000.0000;4;1", "14;3;8000.0000;9;1"],
            154000, 314000, 0, 4, 6,
            ["0_", "1_K4", "2_K3", "3_", "4_"],
            ["1_K4", "2_K3"],
            [],
            ["12:50000.0000"], 50000,
            [],
            false, 0, false),
        new(
            ["8", "7", "4", "3", "9", "6", "2", "2", "8", "2", "7", "6", "5", "3", "9", "8", "3", "5", "5", "7"],
            ["8", "7", "4", "3", "9", "6", "2", "2", "K4", "2", "K2", "6", "5", "3", "K2", "8", "3", "5", "5", "7"],
            [],
            0, 314000, 0, 3, 6,
            ["0_K4", "1_K4", "2_K3", "3_K1", "4_K4"],
            ["0_K4", "3_K1", "4_K4"],
            ["10-1", "14-1"],
            [], 0,
            [],
            false, 0, false),
        new(
            ["8", "4", "5", "8", "6", "9", "8", "9", "9", "7", "K2", "7", "6", "5", "K2", "4", "5", "8", "2", "5"],
            ["8", "4", "5", "8", "6", "9", "8", "9", "9", "K4", "K2", "7", "K1", "5", "K2", "4", "5", "8", "2", "5"],
            ["21;4;40000.0000;8;1", "25;4;40000.0000;8;1"],
            130000, 444000, 0, 2, 6,
            ["0_K4", "1_K4", "2_K3;K4", "3_K1", "4_K4"],
            ["2_K4"],
            [],
            ["12:50000.0000"], 50000,
            [],
            false, 0, false),
        new(
            ["6", "5", "9", "5", "5", "9", "5", "6", "K-2", "K-2", "K-2", "K-2", "9", "8", "2", "5", "3", "4", "7", "9"],
            ["K1", "5", "9", "5", "5", "K1", "5", "6", "K-2", "K-2", "K-2", "K-2", "9", "8", "2", "5", "K4", "4", "7", "K4"],
            ["1;3;80000.0000;5;2", "2;3;80000.0000;5;2", "5;3;240000.0000;K1;2", "6;3;80000.0000;5;2", "8;3;80000.0000;5;2", "9;3;16000.0000;9;2", "10;3;80000.0000;5;2", "11;3;80000.0000;5;2", "12;3;80000.0000;5;2", "13;3;80000.0000;5;2", "16;3;240000.0000;K1;2", "17;3;80000.0000;5;2", "19;3;80000.0000;5;2", "20;3;16000.0000;9;2", "21;3;80000.0000;5;2", "22;3;240000.0000;K1;2", "23;3;80000.0000;5;2", "24;3;16000.0000;9;2", "25;3;80000.0000;5;2"],
            1908000, 2352000, 1, 2, 7,
            ["0_K4", "1_K4", "2_", "3_K1;K2;K1", "4_K4"],
            ["2_K4;K2", "3_K1;K2"],
            ["8-1"],
            ["0:50000.0000", "8:0.0000", "5:50000.0000"], 100000,
            ["2:K3;K4;K2;K4"],
            false, 0, false),
        new(
            ["2", "2", "5", "6", "3", "2", "2", "7", "K-2", "K-2", "K-2", "K-2", "6", "3", "2", "2", "5", "4", "7", "8"],
            ["2", "2", "5", "6", "K3-2", "2", "2", "7", "K-2", "K-2", "K-2", "K-2", "K1", "3", "2", "2", "5", "4", "7", "8"],
            ["1;4;1280000.0000;2;4", "2;3;160000.0000;2;2", "5;3;160000.0000;2;2", "6;4;640000.0000;2;2", "8;4;1280000.0000;2;4", "11;4;1280000.0000;2;4", "12;3;160000.0000;2;2", "13;3;160000.0000;2;2", "16;3;160000.0000;2;2", "17;4;640000.0000;2;2", "19;4;1280000.0000;2;4", "22;3;160000.0000;2;2", "23;4;640000.0000;2;2"],
            8050000, 10402000, 0, 1, 7,
            ["0_K4;K1", "1_K4;K1", "2_", "3_K1;K2;K1", "4_K4;K4;K4"],
            ["0_K1", "1_K1", "4_K4;K4"],
            [],
            ["8:0.0000", "12:50000.0000"], 50000,
            ["2:K3;K4;K2;K4"],
            false, 0, false),
        new(
            ["8", "4", "2", "3", "9", "6", "7", "5", "9", "8", "9", "3", "K-10", "K-10", "K-10", "K-10", "8", "7", "6", "8"],
            ["K3-2", "4", "2", "K3-2", "K3-2", "6", "7", "5", "9", "8", "9", "3", "K-10", "K-10", "K-10", "K-10", "8", "7", "K3-2", "8"],
            ["1;4;280000.0000;9;14", "11;5;1400000.0000;8;14"],
            1680000, 12082000, 1, 1, 8,
            ["0_K4;K1", "1_K4;K1;K3", "2_", "3_", "4_K4;K4;K4"],
            ["1_K3", "3_K1"],
            ["12-99"],
            ["12:0.0000"], 0,
            ["3:K1;K2;K1;K1"],
            false, 0, true),
        new(
            ["K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "2", "2", "2", "2", "K-10", "K-10", "K-10", "K-10", "K-2", "K-2", "K-2", "K-2"],
            ["K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "K-3", "K3-2", "K3-2", "K3-2", "K3-2", "K-10", "K-10", "K-10", "K-10", "K-2", "K-2", "K-2", "K-2"],
            ["1;5;48000000.0000;K;20", "2;5;48000000.0000;K;20", "3;5;48000000.0000;K;20", "4;5;48000000.0000;K;20", "5;5;48000000.0000;K;20", "6;5;48000000.0000;K;20", "7;5;48000000.0000;K;20", "8;5;48000000.0000;K;20", "9;5;48000000.0000;K;20", "10;5;48000000.0000;K;20", "11;5;48000000.0000;K;20", "12;5;48000000.0000;K;20", "13;5;48000000.0000;K;20", "14;5;48000000.0000;K;20", "15;5;48000000.0000;K;20", "16;5;48000000.0000;K;20", "17;5;48000000.0000;K;20", "18;5;48000000.0000;K;20", "19;5;48000000.0000;K;20", "20;5;48000000.0000;K;20", "21;5;48000000.0000;K;20", "22;5;48000000.0000;K;20", "23;5;48000000.0000;K;20", "24;5;48000000.0000;K;20", "25;5;48000000.0000;K;20"],
            1200100000, 1000000000, 3, 0, 11,
            ["0_", "1_", "2_", "3_", "4_"],
            ["0_K3;K3", "1_K3", "4_K3"],
            ["12-99"],
            ["0:50000.0000", "4:50000.0000", "12:0.0000", "16:0.0000"], 100000,
            ["0:K4;K1;K3;K3", "1:K4;K1;K3;K3", "3:K1;K2;K1;K1", "4:K4;K4;K4;K3"],
            true, 987918000, false),    ];

    [Fact]
    public void The_recordings_bet_is_the_seventh_level_of_the_ladder()
    {
        Assert.Equal((100_000L, 4_000L, 25), (Bet.TotalBet, Bet.Coin, Bet.Coins));
        Assert.Equal(50_000, Bet.TotalBet / 2);   // the hot bonus the recorded frames pay for one Thập Cẩm
    }

    [Fact]
    public void The_recorded_trial_jackpots_are_twelve_thousand_five_hundred_coins_of_each_level()
    {
        // trialJpl of every recorded frame: 9697_1_GRAND;500000 … 9697_a_GRAND;500000000, nine of them exactly on their seed
        // and 9697_7_GRAND on 50,001,000 — the seed and the 1 % that the one recorded 100,000 spin fed it.
        long[] seeds = [500_000, 1_000_000, 2_500_000, 5_000_000, 10_000_000, 25_000_000, 50_000_000, 100_000_000, 250_000_000, 500_000_000];
        for (var level = 1; level <= seeds.Length; level++)
        {
            var bet = ThoNgoGame.Ladder.At(level, 0)!.Value;
            Assert.Equal(seeds[level - 1], ThoNgoGame.Pools.Seed(JackpotTier.Grand, bet));
        }

        Assert.Equal(1_000, ThoNgoGame.Pools.Contribution(JackpotTier.Grand, Bet));
    }

    [Fact]
    public void The_recorded_trial_session_plays_out_spin_by_spin()
    {
        var paid = ThoNgoSpin.Read(
            Bet, ThoNgoBoard.Empty, free: false, luckyReel: -1, Paying(PaidMatrix), ScatterCells(PaidMatrix), [], []);
        Assert.Equal(PaidMatrix, Wire(paid.Matrix, paid.Slide.Multipliers));
        Assert.Equal(3, paid.Scatters);
        Assert.Empty(paid.Wins);                     // frame 1 carries no pl
        Assert.Equal(0, paid.WonMoney);              // and no wa: three Scatters pay nothing on their own
        Assert.True(paid.OpensFreeGame);

        var step = ThoNgoGame.Opened(Bet, ThoNgoBoard.Empty, paid, forced: false, OutcomeSource.Drawn, LuckyReel);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        var session = ThoNgoGame.Read(step.State);
        Assert.Equal((6, 6, LuckyReel), (session.FreeLeft, session.FreeTotal, session.LuckyReel));   // fg 6, fRe 6, fta 6, grp "3"

        for (var at = 0; at < FreeSpins.Length; at++)
        {
            var frame = FreeSpins[at];
            var spin = ThoNgoSpin.Read(
                Bet, session.Free, free: true, LuckyReel, Paying(frame.Mx0), [], Thrown(frame.Mx0, frame.Mx), []);
            var where = $"free spin {at + 1}";

            Assert.Equal(frame.Mx0, Wire(spin.Expanded, spin.Slide.Multipliers));
            Assert.Equal(frame.Mx, Wire(spin.Matrix, spin.Slide.Multipliers));
            Assert.Equal(frame.Pl, PayLines(spin));
            Assert.Equal(frame.CRPF, Boxes(spin.Slide.Boxes));
            Assert.Equal(frame.LcRPF, Collected(spin.Slide.Collected));
            Assert.Equal(frame.SPF, StickyList(spin));
            Assert.Equal(frame.ICLF, CashList(spin));
            Assert.Equal(frame.WrInfo, ColumnList(spin.Slide.Standing));
            Assert.Equal((where, frame.ICA), (where, spin.CashMoney));
            Assert.Equal((where, frame.Wa), (where, spin.WonMoney));
            Assert.Equal((where, frame.Fg), (where, spin.FreeSpinsGiven));
            Assert.Equal((where, frame.Jp), (where, spin.PopsJackpot));

            var played = ThoNgoGame.FreeSpun(session, spin);
            session = ThoNgoGame.Read(played.State);
            Assert.Equal((where, frame.Fa), (where, session.FreeWon));
            Assert.Equal((where, frame.FRe), (where, session.FreeLeft));
            Assert.Equal((where, frame.Fta), (where, session.FreeTotal));
            Assert.Equal((where, frame.MW), (where, session.Maxed));
            Assert.Equal((where, frame.Jp), (where, played.Pop is not null));
            if (frame.MW)
            {
                // lmW: the ceiling cut the last spin's 1,200,100,000 down to what was left of ten thousand total bets.
                Assert.Equal(frame.LmW, played.Won);
            }
            else
            {
                Assert.Equal(frame.Wa, played.Won);
            }
        }

        Assert.Equal(ThoNgoPhase.Finished, session.Phase);
        Assert.Equal(1_000_000_000, session.FreeWon);                                 // fa, the ceiling exactly
        Assert.Equal(ThoNgoSpin.MaxWinTotalBets * Bet.TotalBet, session.FreeWon);
    }

    [Fact]
    public void The_last_free_spin_is_cut_to_the_ceiling_and_the_jackpot_is_not_counted_against_it()
    {
        // wat 1,050,001,000 on the last frame: fa 1,000,000,000 and the jackpot's 50,001,000, which the ceiling never saw.
        Assert.Equal(1_050_001_000, 1_000_000_000 + 50_001_000);
        var frame = FreeSpins[^1];
        Assert.True(frame.MW);
        Assert.Equal(1_200_100_000, frame.Wa);
        Assert.Equal(987_918_000, frame.LmW);
        Assert.Equal(212_182_000, frame.Wa - frame.LmW);   // what the ceiling took off that spin
    }

    /// <summary>The paying symbols under a grid: what a WILD column, a held Khoai Môn or a Scatter stands on never shows, so any will do.</summary>
    private static short[] Paying(string[] wire)
    {
        var cells = new short[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            var symbol = Of(wire[cell]) ?? throw new InvalidOperationException($"The recording names a cell \"{wire[cell]}\".");
            cells[cell] = PaysAlone(symbol) ? symbol : Jack;
        }

        return cells;
    }

    /// <summary>Where the recorded grid shows a Scatter.</summary>
    private static int[] ScatterCells(string[] wire) =>
        [.. Enumerable.Range(0, Cells).Where(cell => wire[cell] == "A")];

    /// <summary>The mooncakes the rabbit threw: every cell where the recorded <c>mx</c> differs from its <c>mx0</c>.</summary>
    private static ThoNgoCake[] Thrown(string[] expanded, string[] matrix) =>
    [
        .. Enumerable.Range(0, Cells)
            .Where(cell => expanded[cell] != matrix[cell])
            .Select(cell => new ThoNgoCake(cell, Of(matrix[cell])!.Value, Carried: false)),
    ];

    /// <summary>A grid as the wire writes it: the symbol's name with the multiplier the cell carries after it ("K-3", "K3-2").</summary>
    private static string[] Wire(IReadOnlyList<short> cells, IReadOnlyList<int> multipliers)
    {
        var wire = new string[cells.Count];
        for (var cell = 0; cell < cells.Count; cell++)
        {
            var multiplier = MultiplierAt(cells[cell], ReelOf(cell), multipliers);
            wire[cell] = multiplier > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{NameOf(cells[cell])}-{multiplier}")
                : NameOf(cells[cell]);
        }

        return wire;
    }

    private static string[] PayLines(ThoNgoSpin spin) =>
    [
        .. spin.Wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{win.Line};{win.Run};{spin.Bet.Pay(win.PaidCoins):0.0000};{NameOf(win.Symbol)};{win.Multiplier}")),
    ];

    private static string[] CashList(ThoNgoSpin spin) =>
        [.. spin.Cash.Select(cash => string.Create(CultureInfo.InvariantCulture, $"{cash.Cell}:{cash.Money:0.0000}"))];

    private static string[] Boxes(IReadOnlyList<ThoNgoBox> boxes) =>
        [.. boxes.Select(box => $"{box.Reel}_{string.Join(';', box.Cakes.Select(NameOf))}")];

    private static string[] Collected(IReadOnlyList<ThoNgoCollected> collected) =>
        [.. collected.Select(entry => $"{entry.Reel}_{string.Join(';', entry.Taken.Select(NameOf))}")];

    private static string[] ColumnList(IReadOnlyList<ThoNgoColumn> columns) =>
        [.. columns.Select(column => $"{column.Reel}:{string.Join(';', column.Recipe.Select(NameOf))}")];

    /// <summary>
    /// The sticky list the wire carries: every Khoai Môn thrown this spin, which holds one more spin, and every WILD column
    /// with spins still to stand, told by its top cell — the Lucky Box's as 99 (the recorded "12-99").
    /// </summary>
    private static string[] StickyList(ThoNgoSpin spin)
    {
        var sticky = new List<(int Cell, int Left)>();
        foreach (var cake in spin.Thrown)
        {
            if (cake.Code == Taro)
            {
                sticky.Add((cake.Cell, 1));
            }
        }

        foreach (var column in spin.Slide.Standing)
        {
            if (column.Left >= 1)
            {
                sticky.Add((TopOf(column.Reel), column.Left));
            }
        }

        sticky.Sort((left, right) => left.Cell.CompareTo(right.Cell));
        return [.. sticky.Select(entry => $"{entry.Cell}-{entry.Left}")];
    }
}
