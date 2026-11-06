using Games.Slots.Cc30;
using Games.Slots.OngDo;
using static Games.Slots.OngDo.OngDoSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The three sessions the old server played for the client's tutorial (cc30-ongdo-9932/scripts/tutorial/TutorialData9932.json, player
/// bot_tutorial, 2022-01-10; docs/HOP-DONG-SLOT-CC30.md §18), played again through <see cref="OngDoGame"/>: the paid spins with draws
/// scripted to land the same cells and ribbon cells, the free spins read from the recorded cells. Every ribbon, coin, count and amount
/// must come out as the old server sent it. CI has no client repository, so the recorded frames are copied here.
/// </summary>
public sealed class OngDoRecordedTests
{
    private static readonly OngDoGame Game = new();

    [Fact]
    public void Session_0_slides_the_ribbon_and_pays_six_ways_of_the_red_envelope()
    {
        // bId "70": a coin of 5,000, 250,000 a spin. The level's ribbon before it: the client's trial ribbon of "70"
        // (DEFAULT_TRIAL_BONUSROLL, Config9932.ts:193), which bro shows slid one cell with Z100 entering.
        var bet = OngDoGame.Ladder.Of("70")!.Value;
        var carries = Carries((7, "Z100;F;T100;X200;Y500;Z200;U200"));
        string[] mx = ["5", "4", "4", "2", "4", "5", "4", "4", "4", "3", "5", "6", "7", "6", "8"];
        var step = Play(new OngDoDraws().Entering("Z100", free: false).Cells(mx, free: false), random => Game.Spin(bet, carries, Cc30SlotLevers.None, random));
        var shown = OngDoGame.ReadShown(step.Shown);

        Assert.Equal((5_000L, 250_000L), (bet.Coin, bet.TotalBet));
        Assert.Equal("F;T100;X200;Y500;Z200;U200;Z100", shown.Spin.Roll.ToString());       // bro
        Assert.Equal([new WayWin(RedEnvelope, 3, 6, 30)], shown.Spin.Wins);               // pl ["4;900000.00;3;6;30"]
        Assert.Empty(shown.Spin.Taken);                                                    // no ma
        Assert.Equal(900_000, step.Won);                                                   // wa, wat
        Assert.Null(step.Pop);
        Assert.Null(step.Next);                                                            // isF "T"
        Assert.Null(shown.NextRoll);
        Assert.Equal(OutcomeSource.Drawn, step.Source);
        Assert.Equal(new OngDoCarry(shown.Spin.Roll, null), OngDoGame.CarryOf(Carries((7, null), step), 7));
        // abro: the level played as bro, every other as it was — here, as a level never played starts.
        Assert.Equal("F;T100;X200;Y500;Z200;U200;Z100", shown.After.Rolls[6].ToString());
        Assert.All(shown.After.Rolls.Where((_, at) => at != 6), roll => Assert.Equal("X100;T100;T100;U100;U100;U100;U300", roll.ToString()));
    }

    [Fact]
    public void Session_1_takes_the_word_over_reel_5_for_100_coins()
    {
        // bId "80": a coin of 20,000, 1,000,000 a spin; the level's ribbon as session 0's abro left it.
        var bet = OngDoGame.Ladder.Of("80")!.Value;
        var carries = Carries((8, "T200;T100;X200;Y100;Z200;G;Z100"));
        string[] mx = ["5", "6", "7", "2", "5", "5", "4", "8", "C", "9", "5", "B", "A", "6", "8"];
        var step = Play(new OngDoDraws().Entering("T200", free: false).Cells(mx, free: false), random => Game.Spin(bet, carries, Cc30SlotLevers.None, random));
        var spin = OngDoGame.ReadShown(step.Shown).Spin;

        Assert.Equal("T100;X200;Y100;Z200;G;Z100;T200", spin.Roll.ToString());           // bro
        Assert.Empty(spin.Wins);
        Assert.Equal([new TakenCell(5, BonusCell.Parse("Z100"))], spin.Taken);
        Assert.Equal([0L, 0, 0, 0, 2_000_000], Ma(bet, spin));                             // ma "0.00;0.00;0.00;0.00;2000000.00"
        Assert.Equal(2_000_000, step.Won);                                                 // wa, wat
        Assert.Null(step.Next);
        Assert.Null(spin.Jackpot);
    }

    [Fact]
    public void Session_2_opens_ten_free_spins_and_pops_hu_tai_with_four_words_in_one_spin()
    {
        var bet = OngDoGame.Ladder.Of("80")!.Value;
        var carries = Carries((8, "T100;X200;Y100;Z200;G;Z100;T200"));
        string[] mx = ["5", "8", "7", "C", "5", "9", "4", "A", "C", "9", "8", "B", "B", "6", "8"];
        var draws = new OngDoDraws().Entering("X100", free: false).Cells(mx, free: false).Roll("Z1000;Y400;Z500;G;Z400;T500;X400", free: true);
        var paid = Play(draws, random => Game.Spin(bet, carries, Cc30SlotLevers.None, random));
        var opened = OngDoGame.ReadShown(paid.Shown);

        Assert.Equal("X200;Y100;Z200;G;Z100;T200;X100", opened.Spin.Roll.ToString());     // bro
        Assert.Equal([new TakenCell(3, BonusCell.Parse("G"))], opened.Spin.Taken);         // the Scatter on reel 3 under An
        Assert.Equal(10, opened.Spin.FreeSpinsWon);                                         // fg 10
        Assert.Equal("Z1000;Y400;Z500;G;Z400;T500;X400", opened.NextRoll!.ToString());     // nxbro: the free game's fresh ribbon
        Assert.Equal(0, paid.Won);
        Assert.Equal(PlayCommand.FreeSpin, paid.Next);                                      // isF "F"
        // The level carries its ribbon as the paid spin left it, all through the free game (OD5). The recording's abro "80" at this
        // frame is another ribbon — invisible: the client reads bro at a frame that opens the free game (§18.3).
        Assert.Equal("X200;Y100;Z200;G;Z100;T200;X100", OngDoGame.CarryOf(Carries((8, null), paid), 8).Roll.ToString());

        // Each free spin as recorded: the cell entering, the cells, then bro, ma, the ways, wa, fRe, fa.
        (string Entering, string[] Mx, string Roll, long[] Ma, WayWin[] Ways, long Wa, int Left, long Fa)[] spins =
        [
            ("V1000", ["5", "A", "4", "4", "K", "9", "5", "4", "5", "9", "6", "B", "7", "6", "8"], "Y400;Z500;G;Z400;T500;X400;V1000",
                [10_000_000, 0, 0, 0, 0], [new(RedEnvelope, 3, 2, 30), new(Fan, 3, 2, 20)], 12_000_000, 9, 12_000_000),
            ("T500", ["5", "C", "4", "2", "B", "9", "5", "4", "5", "9", "K", "B", "7", "6", "8"], "Z500;G;Z400;T500;X400;V1000;T500",
                [0, 0, 0, 0, 0], [], 0, 8, 12_000_000),
            ("Y400", ["5", "6", "9", "2", "6", "K", "9", "K", "6", "9", "A", "B", "7", "6", "A"], "G;Z400;T500;X400;V1000;T500;Y400",
                [0, 0, 0, 20_000_000, 10_000_000], [new(Fan, 3, 1, 20), new(Apricot, 3, 4, 15), new(King, 4, 2, 20)], 32_400_000, 7, 44_400_000),
            ("H", ["5", "8", "9", "8", "6", "B", "9", "B", "A", "9", "7", "B", "7", "6", "6"], "Z400;T500;X400;V1000;T500;Y400;H",
                [0, 0, 20_000_000, 0, 0], [], 20_000_000, 6, 64_400_000),
            ("U500", ["5", "B", "2", "8", "5", "B", "9", "C", "B", "4", "3", "B", "7", "6", "5"], "T500;X400;V1000;T500;Y400;H;U500",
                [0, 0, 0, 0, 0], [new(Queen, 4, 1, 16)], 320_000, 5, 64_720_000),
            ("V1000", ["5", "C", "9", "8", "8", "4", "9", "5", "6", "4", "3", "7", "7", "6", "5"], "X400;V1000;T500;Y400;H;U500;V1000",
                [0, 0, 0, 0, 0], [], 0, 4, 64_720_000),
            // The recording's reel 1 shows the Wild here, which no reel 1 of the client holds (§18.2): read, it is the Wild.
            ("X500", ["5", "3", "K", "9", "3", "4", "9", "K", "7", "7", "3", "5", "7", "6", "5"], "V1000;T500;Y400;H;U500;V1000;X500",
                [0, 0, 0, 0, 0], [new(Inkstone, 4, 2, 80), new(RedEnvelope, 3, 1, 30), new(King, 3, 2, 10)], 4_200_000, 3, 68_920_000),
            ("T400", ["5", "7", "5", "9", "6", "C", "8", "6", "5", "2", "B", "5", "7", "3", "5"], "T500;Y400;H;U500;V1000;X500;T400",
                [0, 0, 0, 0, 0], [], 0, 2, 68_920_000),
            ("Z500", ["5", "5", "7", "A", "5", "9", "4", "A", "C", "9", "A", "B", "B", "6", "A"], "Y400;H;U500;V1000;X500;T400;Z500",
                [0, 10_000_000, 20_000_000, 10_000_000, 8_000_000], [], 48_000_000, 1, 116_920_000),
            ("Y400", ["5", "C", "7", "4", "5", "9", "B", "2", "C", "9", "6", "B", "7", "6", "8"], "H;U500;V1000;X500;T400;Z500;Y400",
                [0, 0, 0, 0, 0], [], 0, 0, 116_920_000),
        ];

        var state = paid.State;
        Cc30SlotStep last = paid;
        for (var at = 0; at < spins.Length; at++)
        {
            var (entering, recorded, roll, ma, ways, wa, left, fa) = spins[at];
            var session = OngDoGame.Read(state);
            var played = FreeGame.Play(session.Free!, BonusCell.Parse(entering), OngDoDraws.Matrix(recorded));
            var finishing = at == spins.Length - 1;

            // The last spin draws the level's paid ribbon after the free game (nxbro "H;T100;Z100;Y100;Y100;Z100;Z200").
            var script = finishing ? new OngDoDraws().Roll("H;T100;Z100;Y100;Y100;Z100;Z200", free: false) : new OngDoDraws();
            var step = Play(script, random => OngDoGame.Played(session, played, random));
            var shown = OngDoGame.ReadShown(step.Shown);
            var free = shown.After.Free!;

            Assert.Equal(roll, shown.Spin.Roll.ToString());                                  // bro
            Assert.Equal(ma, Ma(bet, shown.Spin));                                            // ma
            Assert.Equal(ways, shown.Spin.Wins);                                              // pl
            Assert.Equal(wa, step.Won);                                                       // wa
            Assert.Equal(left, free.Left);                                                    // fRe (none on the last)
            Assert.Equal(10, free.Total);                                                     // fta
            Assert.Equal(fa, bet.Pay(free.WonCoins));                                         // fa
            Assert.Equal(0, shown.Spin.Golds);                                                // no +2 in the recording
            if (at == 8)
            {
                // U500 V1000 X500 T400 taken at once: Cung, Hỷ, Phát, Tài — jp ["9932_8_GRAND;2.00002E9"]. The words still pay.
                Assert.Equal(JackpotTier.Grand, shown.Spin.Jackpot);
                Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
            }
            else
            {
                Assert.Null(step.Pop);
            }

            Assert.Equal(finishing ? null : PlayCommand.FreeSpin, step.Next);                  // isF "T" at the last
            if (finishing)
            {
                Assert.Equal("H;T100;Z100;Y100;Y100;Z100;Z200", shown.NextRoll!.ToString()); // nxbro: the level's fresh ribbon
                Assert.Equal(shown.NextRoll, shown.After.Rolls[7]);                           // abro "80"
                Assert.Equal(new OngDoCarry(shown.NextRoll, null), OngDoGame.CarryOf(Carries((8, null), step), 8));
            }
            else
            {
                Assert.Null(shown.NextRoll);
                Assert.Null(step.Carry);                                                      // the level's ribbon stands still
                Assert.Equal("X200;Y100;Z200;G;Z100;T200;X100", shown.After.Rolls[7].ToString());
            }

            state = step.State;
            last = step;
        }

        Assert.Equal(116_920_000, bet.Pay(OngDoGame.Read(last.State).Free!.WonCoins));          // fa of the last frame, wat less the pool
        Assert.Equal(2_000_000_000, OngDoGame.Pools.Seed(JackpotTier.Grand, bet));             // the GRAND of "80" back at its seed
        Assert.Equal(200_000_000, OngDoGame.Pools.Seed(JackpotTier.Major, bet));
        Assert.Equal((10_000L, 5_000L), (OngDoGame.Pools.Contribution(JackpotTier.Grand, bet), OngDoGame.Pools.Contribution(JackpotTier.Major, bet)));
    }

    [Fact]
    public void A_free_spin_drawn_is_the_spin_read_from_its_draws()
    {
        // Session 2's first free spin through Advance: the entering cell, then each reel's cells and chances, every reel open.
        var bet = OngDoGame.Ladder.Of("80")!.Value;
        var carries = Carries((8, "T100;X200;Y100;Z200;G;Z100;T200"));
        string[] paidMx = ["5", "8", "7", "C", "5", "9", "4", "A", "C", "9", "8", "B", "B", "6", "8"];
        var paid = Play(
            new OngDoDraws().Entering("X100", free: false).Cells(paidMx, free: false).Roll("Z1000;Y400;Z500;G;Z400;T500;X400", free: true),
            random => Game.Spin(bet, carries, Cc30SlotLevers.None, random));

        string[] mx = ["5", "A", "4", "4", "K", "9", "5", "4", "5", "9", "6", "B", "7", "6", "8"];
        var step = Play(new OngDoDraws().Entering("V1000", free: true).Cells(mx, free: true), random => Game.Advance(paid.State, PlayCommand.FreeSpin, 0, random)!);
        var spin = OngDoGame.ReadShown(step.Shown).Spin;

        Assert.Equal(OngDoDraws.Matrix(mx), spin.Matrix);
        Assert.Equal("Y400;Z500;G;Z400;T500;X400;V1000", spin.Roll.ToString());
        Assert.Equal(12_000_000, step.Won);
        Assert.Null(Game.Advance(paid.State, PlayCommand.NormalSpin, 0, new OngDoScript([])));
        Assert.Null(Game.Advance(paid.State, PlayCommand.FreeSpin, 1, new OngDoScript([])));
    }

    /// <summary>ma: what the cell taken over each reel pays, reel 1 first.</summary>
    internal static long[] Ma(CoinBet bet, OngDoSpin spin) => [.. Enumerable.Range(1, 5).Select(reel => bet.Pay(spin.CoinsOver(reel)))];

    /// <summary>A player's carries: each level's ribbon (null to leave the level out), and the carry of a step's level, if any.</summary>
    internal static Cc30SlotCarries Carries((int Level, string? Roll) level, Cc30SlotStep? step = null)
    {
        var carries = new Dictionary<int, string>();
        if (level.Roll is { } roll)
        {
            carries[level.Level] = OngDoGame.Write(new OngDoCarry(BonusRoll.Parse(roll), null));
        }

        if (step?.Carry is { } carry)
        {
            carries[level.Level] = carry;
        }

        return new Cc30SlotCarries(carries);
    }

    private static Cc30SlotStep Play(OngDoDraws draws, Func<IRandomSource, Cc30SlotStep> play)
    {
        var script = new OngDoScript(draws.ToArray());
        var step = play(script);
        Assert.True(script.Done, $"The rules drew {script.Taken} of the {draws.ToArray().Length} scripted draws.");
        return step;
    }
}
