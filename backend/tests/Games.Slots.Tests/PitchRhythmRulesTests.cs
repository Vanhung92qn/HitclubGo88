using Games.Slots.Cc30;
using Games.Slots.PitchRhythm;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Nhịp Điệu Sân Cỏ's rules read against the server's own recorded frames
/// (subgames/ktek_slotv3_9710/_frompack/9710-Tutorials-VND.json, a free round of nine steps staked at <c>bId</c> "70") and
/// against what the rule pictures say (Sprites/_2/9710_Info_1.png … _Info_5.png). Every figure below is the recording's own:
/// the pay lines it sent, the Mascot levels in its <c>wFi</c>, its <c>mul</c>, its <c>iCa</c> and the jackpot it popped.
/// </summary>
public sealed class PitchRhythmRulesTests
{
    /// <summary>The bet the recording was staked at: bet level 7, whose coin is 5,000 and whose spin costs 100,000.</summary>
    private static readonly CoinBet Recorded = PitchRhythmGame.Ladder.At(7, 0)!.Value;

    [Fact]
    public void The_bet_of_the_recording_is_the_bet_the_ladder_names()
    {
        Assert.Equal("70", Recorded.Id);
        Assert.Equal(5_000, Recorded.Coin);
        Assert.Equal(100_000, Recorded.TotalBet);
        Assert.Equal(10, PitchRhythmGame.Ladder.Coins.Count);

        // Every pool's trial figure of GameConfig9710.ts is 10,000 coins of its own level, which is the seed.
        foreach (var bet in PitchRhythmGame.Ladder.All)
        {
            Assert.Equal(bet.Coin * 10_000, PitchRhythmGame.Pools.Seed(JackpotTier.Grand, bet));
        }
    }

    /// <summary>The recording's second step: one Scatter, Maple and Zayu landing, 20 lines of the two cheapest runs.</summary>
    [Fact]
    public void The_first_free_spin_of_the_recording_reads_as_the_server_sent_it()
    {
        var spin = PitchRhythmSpin.Read(
            Grid("K1,K1,K1,K1,Q,J,9,8,K2,K2,K2,K2,6,A,2,3,5,6,6,8"), [], MascotLevels.Start, free: true);

        Assert.Equal(1, spin.Scatters);
        Assert.Equal(new MascotLevels(1, 1, 0), spin.Levels);   // wFi "K1:1:3;K2:1:3;K3:0:1"
        Assert.Equal(3, spin.Multiplier);                        // mul 3
        Assert.Equal(3 * CoinsASpin, spin.CashCoins);            // iCa 300,000 = 3 total bets
        Assert.Equal(24, spin.LineCoins);
        Assert.Equal(20, spin.Wins.Count);
        Assert.Equal(360_000 + 300_000, Recorded.Pay(spin.WonCoins));   // wa 660,000
        Assert.False(spin.PopsJackpot);
    }

    /// <summary>The recording's fourth step: two Scatters, all three Mascots, Clutch's three sub wilds, a retrigger.</summary>
    [Fact]
    public void The_retriggering_free_spin_of_the_recording_reads_as_the_server_sent_it()
    {
        var spin = PitchRhythmSpin.Read(
            Grid("K1,K1,K1,K1,5,5,6,A,K2,K2,K2,K2,2,2,A,3,K3,K3,K3,K3"), [4, 6, 15], new MascotLevels(1, 1, 0), free: true);

        Assert.Equal("K1,K1,K1,K1,K,5,K,A,K2,K2,K2,K2,2,2,A,K,K3,K3,K3,K3", Names(spin.Matrix));
        Assert.Equal(2, spin.Scatters);
        Assert.True(spin.Retriggers);
        Assert.Equal(new MascotLevels(3, 3, 2), spin.Levels);    // wFi "K1:3:7;K2:3:7;K3:2:3"
        Assert.Equal(7, spin.Multiplier);
        Assert.Equal(7 * CoinsASpin, spin.CashCoins);            // iCa 700,000
        Assert.Equal(370, spin.LineCoins);
        Assert.Equal([1, 2, 5, 7, 10, 11, 13, 15, 17, 19], spin.Wins.Select(win => win.Line));
        Assert.Equal(13_650_000, Recorded.Pay(spin.WonCoins));   // wa 13,650,000
        Assert.False(spin.PopsJackpot);                          // Clutch is not at the top yet
    }

    /// <summary>The recording's last step: all three Mascots at the top together, so the jackpot pops.</summary>
    [Fact]
    public void The_popping_free_spin_of_the_recording_reads_as_the_server_sent_it()
    {
        var spin = PitchRhythmSpin.Read(
            Grid("K1,K1,K1,K1,7,9,2,3,K2,K2,K2,K2,5,6,8,7,K3,K3,K3,K3"), [4, 5, 7, 13, 15], new MascotLevels(3, 3, 3), free: true);

        Assert.Equal(0, spin.Scatters);
        Assert.Equal(new MascotLevels(3, 3, 3), spin.Levels);
        Assert.True(spin.PopsJackpot);
        Assert.Equal(7, spin.Multiplier);
        Assert.Equal(1_166, spin.LineCoins);
        Assert.Equal(41_510_000, Recorded.Pay(spin.WonCoins));   // wa 41,510,000

        // A line of wilds is told under the code its first cell shows, as the frame spells it: "2;5;3500000.0000;K1;7.0".
        Assert.Equal(new PayLineWin(2, Maple, 5, 100), spin.Wins.Single(win => win.Line == 2));
        Assert.Equal(new PayLineWin(1, Card, 5, 15), spin.Wins.Single(win => win.Line == 1));
        Assert.Equal(new PayLineWin(9, Ace, 5, 8), spin.Wins.Single(win => win.Line == 9));
        Assert.Equal(new PayLineWin(3, Shirt, 3, 20), spin.Wins.Single(win => win.Line == 3));
    }

    /// <summary>A Mascot that did not land does nothing, however high it stands: the recording's third and sixth steps pay by the lines alone.</summary>
    [Fact]
    public void A_mascot_that_did_not_land_neither_multiplies_nor_pays()
    {
        var spin = PitchRhythmSpin.Read(
            Grid("3,Q,3,4,J,2,2,2,6,7,8,5,Q,J,8,7,4,9,9,6"), [], new MascotLevels(1, 1, 0), free: true);

        Assert.Equal(new MascotLevels(1, 1, 0), spin.Levels);    // wFi is carried on unchanged
        Assert.Equal(1, spin.Multiplier);
        Assert.Equal(0, spin.CashCoins);
        Assert.Equal(0, spin.WonCoins);
    }

    /// <summary>In the paid game a Mascot stands at its own spin's Scatter count: nothing is carried from spin to spin there (Info_2.png).</summary>
    [Fact]
    public void The_paid_game_reads_the_mascots_at_this_spins_scatters()
    {
        var withOne = PitchRhythmSpin.Read(Grid("K1,K1,K1,K1,Q,A,9,8,K2,K2,K2,K2,6,2,2,3,5,6,6,8"), [], new MascotLevels(3, 3, 3), free: false);
        Assert.Equal(new MascotLevels(1, 1, 0), withOne.Levels);
        Assert.Equal(3, withOne.Multiplier);
        Assert.Equal(3 * CoinsASpin, withOne.CashCoins);

        var withNone = PitchRhythmSpin.Read(Grid("K1,K1,K1,K1,Q,J,9,8,K2,K2,K2,K2,6,2,2,3,5,6,6,8"), [], new MascotLevels(3, 3, 3), free: false);
        Assert.Equal(MascotLevels.Start, withNone.Levels);
        Assert.Equal(2, withNone.Multiplier);
        Assert.Equal(1 * CoinsASpin, withNone.CashCoins);
        Assert.False(withNone.PopsJackpot);   // the paid game never pops: it never reaches the top
    }

    /// <summary>The scatter bar is the player's, by bet level, and the paid spin reads and writes it (Info_3.png).</summary>
    [Fact]
    public void The_scatter_bar_is_carried_by_bet_level_and_spent_on_a_mascot()
    {
        var game = new PitchRhythmGame();
        var bet = PitchRhythmGame.Ladder.At(3, 0)!.Value;
        var one = Grid("2,3,4,5,Q,A,9,8,7,6,5,4,3,2,J,Q,9,8,7,6");   // one Scatter, no Mascot

        var step = PitchRhythmGame.Opened(bet, PitchRhythmSpin.Read(one, [], MascotLevels.Start, free: false), bar: 0, forced: false, OutcomeSource.Drawn, new Xoshiro(2));
        Assert.Equal("{\"Bar\":1}", step.Carry);

        // The fifth point spends the bar at once: a Mascot Wild it did not draw fills its reel, and the one Scatter lifts it to level 1.
        var filled = PitchRhythmGame.Opened(bet, PitchRhythmSpin.Read(one, [], MascotLevels.Start, free: false), bar: 4, forced: false, OutcomeSource.Drawn, new Xoshiro(2));
        Assert.Equal("{\"Bar\":0}", filled.Carry);

        // The frame of that spin still says FIVE: the client lights the fifth ball and clears the bar itself before the next spin
        // stops (HOP-DONG-NHIP-DIEU-SAN-CO.md §4.7), so what it is told and what the player carries differ on this one spin.
        Assert.Equal(PitchRhythmSpin.BarFull, PitchRhythmGame.Read(filled.State).Bar);
        Assert.Equal(1, PitchRhythmGame.Read(step.State).Bar);
        var gifted = PitchRhythmGame.ReadShown(filled.Shown).Spin;
        Assert.Contains(Mascots, entry => gifted.Landed(entry.Mascot));
        Assert.Equal(1, gifted.Scatters);
        Assert.Equal(1, gifted.Levels.Of(Mascots.First(entry => gifted.Landed(entry.Mascot)).Mascot));

        // A level the player has not played starts empty, and a level they have starts where they left it.
        Assert.Equal(0, PitchRhythmGame.BarOf(Cc30SlotCarries.None, 3));
        Assert.Equal(4, PitchRhythmGame.BarOf(new Cc30SlotCarries(new Dictionary<int, string> { [3] = "{\"Bar\":4}" }), 3));
        Assert.Equal(0, PitchRhythmGame.BarOf(new Cc30SlotCarries(new Dictionary<int, string> { [3] = "{\"Bar\":4}" }), 4));
        Assert.Equal(PitchRhythmGame.Gid, game.GameId);
    }

    /// <summary>A paid spin whose two Scatters open the free round does not feed the bar: those Scatters went to the round.</summary>
    [Fact]
    public void The_spin_that_opens_the_free_round_leaves_the_bar_where_it_was()
    {
        var bet = PitchRhythmGame.Ladder.At(1, 0)!.Value;
        var two = PitchRhythmSpin.Read(Grid("2,3,4,5,Q,A,9,8,7,6,5,4,A,2,J,Q,9,8,7,6"), [], MascotLevels.Start, free: false);
        Assert.True(two.OpensFreeGame);

        var step = PitchRhythmGame.Opened(bet, two, bar: 3, forced: false, OutcomeSource.Drawn, new Xoshiro(3));
        Assert.Null(step.Carry);
        var session = PitchRhythmGame.Read(step.State);
        Assert.Equal(3, session.Bar);
        Assert.Equal(PitchRhythmSpin.FreeSpins, session.FreeLeft);
        Assert.Equal(PitchRhythmPhase.FreeGame, session.Phase);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
    }

    /// <summary>The grid an operator's page draws: the cells, what the lines lit, and where the sub wilds landed.</summary>
    [Fact]
    public void A_step_reads_its_grid_back()
    {
        var bet = PitchRhythmGame.Ladder.At(7, 0)!.Value;
        var spin = PitchRhythmSpin.Read(Grid("K1,K1,K1,K1,7,9,2,3,K2,K2,K2,K2,5,6,8,7,K3,K3,K3,K3"), [4, 5, 7, 13, 15], new MascotLevels(3, 3, 3), free: true);
        var state = PitchRhythmGame.FreeSpun(PitchRhythmRtpTests.Opened(bet, PitchRhythmSpin.DrawFreeGame(new Xoshiro(4)), forced: false), spin);

        var grid = new PitchRhythmGame().ReadGrid(state.Shown);
        Assert.NotNull(grid);
        Assert.Equal(Reels, grid.Reels);
        Assert.Equal(Rows, grid.Rows);
        Assert.True(grid.Free);
        Assert.Equal(spin.Matrix, grid.Cells);
        // The sub wilds are IN the cells, not a badge on them: Matrix carries SubWild where Clutch landed, so the grid marks
        // nothing. An operator's page draws a mark only for a sub-symbol a cell wears while keeping its own.
        Assert.Equal(PitchRhythmSymbols.SubWild, grid.Cells[4]);
        Assert.Empty(grid.Marks);
        Assert.Equal(Lines.Lit(spin.Wins), grid.Lit);
        Assert.All(grid.Lit, at => Assert.InRange(at, 0, Cells - 1));
    }

    /// <summary>The measure of the return plays the rules the game itself plays: the same seed draws the same money out of both.</summary>
    [Fact]
    public void The_game_itself_plays_what_this_measure_plays()
    {
        const int spins = 20_000;
        var game = new PitchRhythmGame();
        var bet = PitchRhythmRtpTests.Bet();
        var pools = PitchRhythmGame.Pools;

        var random = new Xoshiro(631_631);
        var carries = Cc30SlotCarries.None;
        var pool = pools.Seed(JackpotTier.Grand, bet);
        long paid = 0;
        var pops = 0;
        for (var at = 0; at < spins; at++)
        {
            pool = checked(pool + pools.Contribution(JackpotTier.Grand, bet));
            var step = game.Spin(bet, carries, Cc30SlotLevers.None, random);
            while (true)
            {
                paid = checked(paid + step.Won);
                if (step.Pop is not null)
                {
                    pops++;
                    paid = checked(paid + pool);
                    pool = pools.Seed(JackpotTier.Grand, bet);
                }

                if (step.Carry is { } carry)
                {
                    carries = new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = carry });
                }

                if (step.Next is not { } next)
                {
                    break;
                }

                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        var measured = PitchRhythmRtpTests.Measure(new Xoshiro(631_631), spins);
        Assert.Equal(measured.Pops, pops);
        Assert.Equal(measured.Rtp, (double)paid / (spins * (double)bet.TotalBet), 12);
        Assert.Equal(measured.Bar, PitchRhythmGame.BarOf(carries, bet.BetLevel));
    }

    private static short[] Grid(string names) =>
        [.. names.Split(',').Select(name => Of(name) ?? throw new ArgumentException($"No symbol named {name}.", nameof(names)))];

    private static string Names(IEnumerable<short> cells) => string.Join(',', cells.Select(NameOf));
}
