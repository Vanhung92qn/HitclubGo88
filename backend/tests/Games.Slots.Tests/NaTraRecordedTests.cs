using Games.Slots.Cc30;
using Games.Slots.NaTra;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The five sessions the old server played for the client's tutorial (cc30-natra-9929/scripts/tutorial/TutorialData9929.json,
/// player bo_user1, 2021-10-11; docs/HOP-DONG-SLOT-CC30.md §5–§9), played again through <see cref="NaTraGame"/> with draws
/// scripted to land the same cells: every amount, coin and count must come out as the old server sent it. CI has no client
/// repository, so the recorded cells and numbers are copied here.
/// </summary>
public sealed class NaTraRecordedTests
{
    // Every session of the recording bets "55": bet level 5 (a coin of 2,500), extra level 5 (88 coins).
    private static readonly CoinBet Bet = NaTraGame.Ladder.Of("55")!.Value;
    private static readonly NaTraLevel Level = NaTraLevel.Of(5)!;
    private static readonly NaTraGame Game = new();

    [Fact]
    public void Session_0_pays_three_reels_of_the_ribbon_and_shows_the_scatter()
    {
        // mx ["55","2","2","66","2","33","2","2","2","66","66","A","55","2","44"], s0 ["11;8"]
        var matrix = Cells("55", "2", "2", "66", "2", "33", "2", "2", "2", "66", "66", "A", "55", "2", "44");
        var step = Play(new Draws().Base(matrix).Value(8).ToArray(), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = NaTraGame.ReadShown(step.Shown).Spin!;

        Assert.Equal(220_000, Bet.TotalBet);
        Assert.Equal([new WayWin(Ribbon, 3, 6, 10)], spin.Wins);  // pl ["2;150000.00;3;6;10"]
        Assert.Equal(150_000, step.Won);                          // wa, wat 150000
        Assert.Equal([new CellValue(11, 8)], spin.Scatters);     // s0 ["11;8"]
        Assert.Equal(20_000, Bet.Pay(spin.ScatterCoins));         // wsc 8, wsa 20000: shown, not paid
        Assert.Null(step.Pop);
        Assert.Null(step.Next);                                   // isF "T"
        Assert.Equal(OutcomeSource.Drawn, step.Source);
    }

    [Fact]
    public void Session_1_wins_nothing_with_a_wild_that_opens_no_pick()
    {
        var matrix = Cells("2", "44", "55", "33", "66", "33", "33", "K", "33", "33", "66", "55", "44", "33", "66");
        var step = Play(new Draws().Base(matrix).Chance(999_999).ToArray(), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = NaTraGame.ReadShown(step.Shown).Spin!;

        Assert.Empty(spin.Wins);
        Assert.Equal(1, spin.Wilds);
        Assert.Null(spin.Pick);
        Assert.Equal(0, step.Won);
        Assert.Null(step.Next);
    }

    [Fact]
    public void Session_2_opens_thien_kiep_and_pops_grand_with_the_whole_bonus()
    {
        // mx with the Wild at 11, s0 ["1;18","5;18","7;8"], bg 1; then seven picks revealing 1 4 3 4 2 7 4.
        var matrix = Cells("2", "A", "66", "55", "2", "A", "44", "A", "66", "33", "2", "K", "55", "33", "44");
        var draws = new Draws().Base(matrix).Value(18).Value(18).Value(8).Chance(0)
            .Symbol(Level.PickWinners, (short)JackpotTier.Grand)
            .Shuffle(Level.PickBoard, [1, 4, 3, 4, 2, 7, 4, 1, 1, 2, 2, 3, 3, 5, 6]);
        var step = Play(draws.ToArray(), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = NaTraGame.ReadShown(step.Shown).Spin!;

        Assert.Empty(spin.Wins);
        Assert.Equal(44, spin.ScatterCoins);                       // wsc 44, wsa 110000
        Assert.Equal(new PickBoard(JackpotTier.Grand, [1, 4, 3, 4, 2, 7, 4]).Reveals, spin.Pick!.Reveals);
        Assert.Equal(PlayCommand.MiniGame, step.Next);              // bRe 1, isF "F"

        short[] values = [1, 4, 3, 4, 2, 7, 4];
        var state = step.State;
        for (var pick = 0; pick < values.Length; pick++)
        {
            // The tutorial forced the picks in order: bMx fills from the first cell.
            var next = Play([], random => Game.Advance(state, PlayCommand.MiniGame, pick, random))!;
            var reveal = NaTraGame.ReadShown(next.Shown).Pick!;
            Assert.Equal(values[pick], reveal.Value);                               // bv
            Assert.Equal(values.Take(pick + 1).Concat(new short[14 - pick]), reveal.After.Cells);  // bMx
            Assert.Equal(14 - pick, reveal.After.PicksLeft);                       // bpRe 14 … 8
            Assert.Equal(pick >= 5 ? 100 : 0, reveal.After.BonusPercent);          // eba "5.0E8;…" once 7 is open
            Assert.Equal(0, next.Won);
            if (pick < values.Length - 1)
            {
                Assert.Null(next.Pop);
                Assert.Equal(PlayCommand.MiniGame, next.Next);
            }
            else
            {
                // jp ["9929_5_GRAND;1.00000132E9"]: the pool (500,001,320 in the recording) and 100% of the Grand seed on top.
                Assert.Equal(new JackpotPop(JackpotTier.Grand, 500_000_000), next.Pop);
                Assert.Null(next.Next);                                             // isF "T"
            }

            state = next.State;
        }

        Assert.Equal(500_000_000, NaTraGame.Pools.Seed(JackpotTier.Grand, Bet));
        Assert.Equal(
            [500_000_000L, 50_000_000L, 5_000_000L, 500_000L],                    // eba GRAND;MAJOR;MINOR;MINI at 100%
            JackpotTiers.All.Reverse().Select(tier => NaTraGame.Boost(Bet, tier, 100)));
    }

    [Fact]
    public void Session_3_plays_luyen_cong_to_a_full_board_worth_19920_coins()
    {
        var matrix = Cells("33", "A", "66", "44", "2", "A", "A", "44", "A", "55", "A", "2", "2", "A", "33");
        var spinDraws = new Draws().Base(matrix).Value(18).Value(168).Value(38).Value(68).Value(38).Value(168);
        var step = Play(spinDraws.ToArray(), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = NaTraGame.ReadShown(step.Shown).Spin!;
        Assert.Equal([new CellValue(1, 18), new CellValue(5, 168), new CellValue(6, 38), new CellValue(8, 68), new CellValue(10, 38), new CellValue(13, 168)], spin.Scatters);
        Assert.Equal(498, spin.ScatterCoins);                       // wsc 498, wsa 1245000
        Assert.True(spin.OpensOption);                              // fso [1, 2]
        Assert.Empty(spin.Wins);
        Assert.Equal(PlayCommand.FreeSpinOption, step.Next);

        var chosen = Play([], random => Game.Advance(step.State, PlayCommand.FreeSpinOption, 2, random))!;
        var opened = NaTraGame.ReadShown(chosen.Shown).After.TopUp!;
        Assert.Equal((6, 6), (opened.Left, opened.Total));          // fRe 6, fta 6
        Assert.Equal(PlayCommand.FreeSpin, chosen.Next);

        // Each spin: what lands on the empty cells (TDATA v3 … v8), then ssi and fRe as the frame told them.
        (int[] Greens, int[] Blues, string Ssi, int Left)[] spins =
        [
            ([], [], "498;0;0", 5),
            ([4], [9], "498;498;996", 4),
            ([], [], "498;498;996", 3),
            ([2, 14], [], "498;1494;996", 2),
            ([], [0, 7], "498;1494;6972", 1),
            ([3, 12], [11], "498;2490;16932", 0),
        ];
        var state = chosen.State;
        TopUpState board = opened;
        Cc30SlotStep last = chosen;
        foreach (var (greens, blues, ssi, left) in spins)
        {
            var draws = new Draws();
            for (var cell = 0; cell < 15; cell++)
            {
                if (!board.Holds(cell))
                {
                    var landing = greens.Contains(cell) ? TopUpLanding.Green : blues.Contains(cell) ? TopUpLanding.Blue : TopUpLanding.Nothing;
                    draws.Symbol(Level.TopUpCell, (short)landing);
                }
            }

            last = Play(draws.ToArray(), random => Game.Advance(state, PlayCommand.FreeSpin, 0, random))!;
            var topUp = NaTraGame.ReadShown(last.Shown).TopUp!;
            board = topUp.After;
            Assert.Equal(ssi, $"{board.PurpleCoins};{board.GreenCoins};{board.BlueCoins}");
            Assert.Equal(left, board.Left);
            state = last.State;
        }

        var final = NaTraGame.ReadShown(last.Shown);
        // s1 ["4;498","2;498","14;498","3;498","12;498"], s2 ["9;996","0;2988","7;2988","11;9960"]: in the order they landed.
        Assert.Equal([new CellValue(4, 498), new CellValue(2, 498), new CellValue(14, 498), new CellValue(3, 498), new CellValue(12, 498)], board.Greens);
        Assert.Equal([new CellValue(9, 996), new CellValue(0, 2988), new CellValue(7, 2988), new CellValue(11, 9960)], board.Blues);
        Assert.True(board.Full);
        Assert.Equal(19_920, final.TopUp!.WonCoins);
        Assert.Equal(49_800_000, last.Won);                          // wa = fa = bwa 49800000, paid on the last spin
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), last.Pop); // jp ["9929_5_GRAND;5.0000044E8"]: the pool as it stood
        Assert.Null(last.Next);                                       // isF "T"
        Assert.Equal(NaTraPhase.Finished, final.After.Phase);
    }

    [Fact]
    public void Session_4_plays_dai_chien_with_each_spirit_worth_the_scatters()
    {
        var matrix = Cells("2", "A", "7", "A", "55", "A", "8", "A", "66", "A", "2", "K", "55", "9", "A");
        var step = Play(new Draws().Base(matrix).Value(8).Value(18).Value(8).Value(18).Value(38).Value(18).ToArray(), random => Game.Spin(Bet, Cc30SlotLevers.None, random));
        var spin = NaTraGame.ReadShown(step.Shown).Spin!;
        Assert.Equal(108, spin.ScatterCoins);                       // wsc 108, wsa 270000
        Assert.Null(spin.Pick);                                     // a Wild, but the option opens: no pick
        Assert.Equal(PlayCommand.FreeSpinOption, step.Next);

        var chosen = Play([], random => Game.Advance(step.State, PlayCommand.FreeSpinOption, 1, random))!;
        Assert.Equal(new FreeGameState(108, 8, 8, 0, 0), NaTraGame.ReadShown(chosen.Shown).After.Free);   // ssi "108;0;0", fRe 8, fta 8

        // TDATA v3 … v10: mx, pl (as a set), wa, tsc, fa, fRe.
        (string[] Mx, WayWin[] Pl, long Wa, long Tsc, long Fa, int Left)[] spins =
        [
            (["2", "33", "44", "44", "55", "2", "66", "2", "66", "A1", "44", "44", "55", "2", "2"], [new(Ribbon, 5, 2, 50)], 520_000, 108, 520_000, 7),
            (["55", "44", "2", "44", "44", "55", "2", "33", "2", "33", "55", "44", "44", "33", "2"], [], 0, 108, 520_000, 6),
            (["66", "33", "2", "44", "33", "A1", "33", "A1", "55", "33", "2", "55", "55", "2", "2"], [new(GoldRing, 3, 1, 10), new(Ribbon, 5, 2, 50), new(GoldFat, 4, 4, 65)], 1_465_000, 324, 1_985_000, 5),
            (["2", "33", "66", "44", "55", "66", "33", "44", "2", "33", "33", "44", "44", "33", "55"], [], 0, 324, 1_985_000, 4),
            (["55", "33", "44", "44", "55", "66", "33", "55", "55", "55", "2", "44", "55", "2", "44"], [new(GoldWoman, 5, 2, 150)], 750_000, 324, 2_735_000, 3),
            (["2", "44", "66", "44", "66", "A1", "A1", "66", "66", "33", "44", "55", "33", "2", "44"], [new(GoldTower, 5, 2, 200), new(GoldRing, 3, 6, 10), new(Ribbon, 3, 1, 10)], 1_715_000, 540, 4_450_000, 2),
            (["2", "66", "2", "44", "55", "2", "55", "66", "33", "55", "2", "A1", "44", "2", "33"], [], 270_000, 648, 4_720_000, 1),
            (["44", "33", "33", "44", "A1", "33", "2", "33", "44", "55", "33", "A1", "44", "2", "55"], [new(GoldTower, 5, 2, 200), new(GoldFat, 4, 8, 65)], 2_840_000, 864, 7_560_000, 0),
        ];
        var state = chosen.State;
        Cc30SlotStep last = chosen;
        for (var at = 0; at < spins.Length; at++)
        {
            var (mx, pl, wa, tsc, fa, left) = spins[at];
            var cells = Cells(mx);
            var spirits = cells.Count(cell => cell == Spirit);
            var draws = new Draws().Free(cells);
            var lastSpin = at == spins.Length - 1;
            for (var spirit = 0; spirit < spirits; spirit++)
            {
                // The recording pops Grand on its last spin (jp ["9929_5_GRAND;500000440"]): the first Spirit pops, the draws stop.
                draws.Chance(lastSpin ? 0 : 999_999);
                if (lastSpin)
                {
                    break;
                }
            }

            last = Play(draws.ToArray(), random => Game.Advance(state, PlayCommand.FreeSpin, 0, random))!;
            var free = NaTraGame.ReadShown(last.Shown).Free!;
            Assert.Equal(pl.OrderBy(win => win.Symbol), free.Wins.OrderBy(win => win.Symbol));
            Assert.Equal(wa, last.Won);
            Assert.Equal(tsc, free.After.Credit);
            Assert.Equal(fa, Bet.Pay(free.After.WonCoins));
            Assert.Equal(left, free.After.Left);
            Assert.Equal(8, free.After.Total);                       // fta 8: never three Spirits at once
            Assert.Equal(lastSpin ? new JackpotPop(JackpotTier.Grand, 0) : null, last.Pop);
            Assert.Equal(lastSpin ? null : PlayCommand.FreeSpin, last.Next);
            state = last.State;
        }
    }

    private static short[] Cells(params string[] names) => [.. names.Select(name => NaTraSymbols.Parse(name) ?? throw new ArgumentException(name))];

    /// <summary>Plays with exactly these draws: one draw too many, or one left over, fails the test.</summary>
    private static T Play<T>(int[] draws, Func<IRandomSource, T> play)
    {
        var random = new Exactly(draws);
        var result = play(random);
        Assert.True(random.Spent, $"The rules took {random.Taken} of the {draws.Length} scripted draws.");
        return result;
    }

    private sealed class Exactly(int[] draws) : IRandomSource
    {
        public int Taken { get; private set; }

        public bool Spent => Taken == draws.Length;

        public int NextBelow(int exclusiveMax)
        {
            Assert.True(Taken < draws.Length, "The rules drew more than the script holds.");
            var draw = draws[Taken++];
            Assert.InRange(draw, 0, exclusiveMax - 1);
            return draw;
        }
    }

    /// <summary>The draws that make Na Tra's tables (level 5) yield the given outcomes, in the order the rules draw them.</summary>
    private sealed class Draws
    {
        private readonly List<int> _draws = [];

        public Draws Base(short[] matrix)
        {
            for (var at = 0; at < matrix.Length; at++)
            {
                Symbol(at / 3 is 0 or 4 ? Level.Edge : Level.Middle, matrix[at]);
            }

            return this;
        }

        public Draws Free(short[] matrix)
        {
            foreach (var cell in matrix)
            {
                Symbol(Level.Free, cell);
            }

            return this;
        }

        public Draws Value(short coins) => Symbol(Level.ScatterValues, coins);

        public Draws Chance(int draw)
        {
            _draws.Add(draw);
            return this;
        }

        public Draws Symbol(WeightedSymbols table, short symbol)
        {
            var at = 0;
            foreach (var (candidate, weight) in table.Weights)
            {
                if (candidate == symbol)
                {
                    _draws.Add(at);
                    return this;
                }

                at += weight;
            }

            throw new ArgumentException($"The table holds no {symbol}.", nameof(symbol));
        }

        /// <summary>The draws of a Fisher–Yates shuffle (from the last place down) that turn <paramref name="start"/> into <paramref name="target"/>.</summary>
        public Draws Shuffle(IReadOnlyList<short> start, short[] target)
        {
            var values = start.ToArray();
            for (var at = values.Length - 1; at > 0; at--)
            {
                var other = Array.IndexOf(values, target[at], 0, at + 1);
                Assert.True(other >= 0, "The target is a shuffle of the start.");
                _draws.Add(other);
                (values[at], values[other]) = (values[other], values[at]);
            }

            Assert.Equal(target, values);
            return this;
        }

        public int[] ToArray() => [.. _draws];
    }
}
