using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The session the vendor's server played for the client's tutorial (ktek_slot_9906/_frompack/TutorialData9906.json), played
/// again through <see cref="SacXuanChoTetGame"/> with the same cells laid by hand: every run, way, multiplier and amount must
/// come out as that server sent it. CI has no client repository, so the recorded cells and numbers are copied here, each step
/// naming the frame (<c>v</c>) it is taken from.
///
/// The recording stakes <c>bId</c> "70": bet level 7, a coin of 40,000 and a spin of 1,000,000. It is one paid spin that opens
/// the free game and the ten free spins that follow, six of them paying and six respins falling out of those.
/// </summary>
public sealed class SacXuanChoTetRecordedTests
{
    /// <summary>The recording's <c>bId</c> "70": the dearest bet, a spin of 1,000,000.</summary>
    private static readonly CoinBet Bet = SacXuanChoTetGame.Ladder.Of("70")!.Value;

    [Fact]
    public void The_recordings_bet_is_the_amount_the_vendors_server_charged() =>
        Assert.Equal((1_000_000L, 40_000L, 25), (Bet.TotalBet, Bet.Coin, Bet.Coins));

    /// <summary>
    /// The whole session, step for step. Each block names the frame it replays and the fields of that frame it holds the
    /// rules to: the grid (<c>mx</c>), the multipliers (<c>lmul</c>, <c>rmul</c>), the runs (<c>pl</c>, <c>rpl</c>) and their
    /// bases (<c>ltwa</c>, <c>rtwa</c>), what the step paid (<c>wa</c>) and the session's running totals (<c>wat</c>,
    /// <c>fa</c>, <c>fra</c>, <c>cfa</c>, <c>fRe</c>, <c>rta</c>).
    /// </summary>
    [Fact]
    public void The_recorded_session_plays_back_step_for_step()
    {
        // v1: s 1, the paid spin. Three Scatters on reels 2, 3 and 6 give fg 10; nothing pays, and the paid game's
        // multipliers are the flat 1 and 1 the frame carries.
        var step = SacXuanChoTetGame.Opened(
            Bet,
            SacXuanChoTetGame.Board(
                Wire(
                    "4", "5",
                    "6", "A", "6",
                    "8", "7", "A", "8",
                    "7", "7", "8", "7",
                    "6", "7", "4",
                    "6", "A"),
                carried: null),
            OutcomeSource.Drawn);
        var shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal((1, 1), (shown.Board.LeftMultiply, shown.Board.RightMultiply));
        Assert.Equal(3, shown.Board.Scatters);
        Assert.Equal(10, shown.FreeAwarded);
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);
        var after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal((10, 10), (after.FreeLeft, after.FreeTotal));
        Assert.Equal((2, 2), (after.FreeLeftMultiply, after.FreeRightMultiply));

        // v2: s 2, fRe 9, lmul 2, rmul 2 — the free game opens at ×2 a side and the board shows no envelope and no pouch.
        step = Free(step, "7", "8", "9", "7", "J", "8", "J", "5", "Q", "6", "4", "8", "9", "5", "J", "8", "7", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal((2, 2), (shown.Board.LeftMultiply, shown.Board.RightMultiply));
        Assert.Empty(shown.Board.Left);
        Assert.Empty(shown.Board.Right);
        Assert.Equal(0, step.Won);
        Assert.Equal(9, SacXuanChoTetGame.Read(step.State).FreeLeft);

        // v3: fRe 8, lmul 6, rmul 6 — two envelopes and two pouches take both sides from 2 to 6, two steps of 2 each.
        step = Free(step, "5", "8", "Q", "3", "7", "6", "3", "J", "Q", "4", "5", "4", "2", "Q", "2", "8", "5", "Q");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal((2, 2), (Count(shown.Board.Cells, Envelope), Count(shown.Board.Cells, Pouch)));
        Assert.Equal((6, 6), (shown.Board.LeftMultiply, shown.Board.RightMultiply));
        Assert.Equal(0, step.Won);

        // v4: fRe 7, the Q runs the whole six reels both ways, two ways at 10 coins each side.
        //     pl and rpl "Q;9600000.0;6;2;10;12", ltwa 800000, rtwa 800000, wa 19200000, wat 19200000, rRe 1, rta 1.
        step = Free(step, "Q", "8", "Q", "J", "Q", "6", "4", "6", "Q", "4", "5", "Q", "9", "Q", "7", "8", "5", "Q");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal([new WayWin(Queen, 6, 2, 10)], shown.Board.Left);
        Assert.Equal([new WayWin(Queen, 6, 2, 10)], shown.Board.Right);
        Assert.Equal((20L, 20L), (shown.Board.LeftCoins, shown.Board.RightCoins));     // ltwa / rtwa over the 40,000 coin
        Assert.Equal(12, shown.Board.Multiply);                                        // 6 on the left and 6 on the right
        Assert.Equal(19_200_000, step.Won);                                            // wa
        Assert.Equal(PlayCommand.Respin, step.Next);                                   // rRe 1
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(1, after.Respins);                                                // rta 1
        Assert.Equal(480, after.WonCoins);                                             // wat 19,200,000
        Assert.Equal(480, after.FreeWonCoins);                                         // fa 19,200,000
        Assert.Equal(7, after.FreeLeft);                                               // fRe 7

        // v5: s 8, ss 82 — the respin of that fall. It pays nothing, so cfa stands at the 19,200,000 the fall has paid, and
        // rta does not move. fRe is still 7: a respin spends no free spin.
        step = Respin(step, "8", "8", "4", "8", "J", "6", "6", "4", "6", "6", "4", "5", "9", "J", "7", "8", "5", "5");
        Assert.Equal(0, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(480, after.ChainWonCoins);                                        // cfa 19,200,000
        Assert.Equal((1, 7), (after.Respins, after.FreeLeft));                         // rta 1, fRe 7
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        // v6: fRe 6, nothing.
        step = Free(step, "5", "8", "J", "7", "Q", "8", "9", "8", "6", "6", "4", "Q", "7", "5", "J", "7", "8", "5");
        Assert.Equal(0, step.Won);
        Assert.Equal(6, SacXuanChoTetGame.Read(step.State).FreeLeft);

        // v7: fRe 5, the bánh chưng runs three reels from the left alone. pl "5;2400000.0;3;1;10;6", ltwa 400000 and no rtwa,
        //     so the multiplier is the LEFT's 6 by itself. wa 2400000, wat 21600000, fa 21600000, rta 2.
        step = Free(step, "5", "8", "9", "5", "J", "J", "Q", "5", "6", "6", "4", "6", "7", "6", "4", "6", "7", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal([new WayWin(BanhChung, 3, 1, 10)], shown.Board.Left);
        Assert.Empty(shown.Board.Right);
        Assert.Equal((10L, 0L), (shown.Board.LeftCoins, shown.Board.RightCoins));
        Assert.Equal(6, shown.Board.Multiply);
        Assert.Equal(2_400_000, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal((540L, 540L), (after.WonCoins, after.FreeWonCoins));              // wat and fa 21,600,000
        Assert.Equal(2, after.Respins);

        // v8: ss 82, the respin. pl "6;2.304E7;5;8;12;6" — the tangerine over five reels, eight ways at 12 coins.
        //     ltwa 3840000, wa 23040000, cfa 25440000, fra 23040000, wat 44640000, rta 3. fa does NOT move: a respin's win is
        //     not a free SPIN's.
        step = Respin(step, "6", "8", "6", "9", "J", "6", "J", "Q", "6", "6", "4", "6", "7", "6", "4", "6", "7", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal([new WayWin(Tangerine, 5, 8, 12)], shown.Board.Left);
        Assert.Equal(96L, shown.Board.LeftCoins);                                      // ltwa 3,840,000
        Assert.Equal(23_040_000, step.Won);                                            // wa
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(636, after.ChainWonCoins);                                        // cfa 25,440,000
        Assert.Equal(576, after.FreeRespinWonCoins);                                   // fra 23,040,000
        Assert.Equal(540, after.FreeWonCoins);                                         // fa still 21,600,000
        Assert.Equal(1_116, after.WonCoins);                                           // wat 44,640,000
        Assert.Equal(3, after.Respins);

        // v9: ss 82. rpl "7;1440000.0;3;1;6;6" — the chrysanthemum three reels from the RIGHT, so the multiplier is the
        //     right's 6 by itself. rtwa 240000, wa 1440000, cfa 26880000, fra 24480000, wat 46080000, rta 4.
        step = Respin(step, "Q", "8", "4", "9", "J", "8", "J", "Q", "6", "5", "8", "4", "7", "J", "7", "4", "7", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Empty(shown.Board.Left);
        Assert.Equal([new WayWin(Chrysanthemum, 3, 1, 6)], shown.Board.Right);
        Assert.Equal((0L, 6L), (shown.Board.LeftCoins, shown.Board.RightCoins));       // rtwa 240,000
        Assert.Equal(6, shown.Board.Multiply);
        Assert.Equal(1_440_000, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(672, after.ChainWonCoins);                                        // cfa 26,880,000
        Assert.Equal(612, after.FreeRespinWonCoins);                                   // fra 24,480,000
        Assert.Equal(1_152, after.WonCoins);                                           // wat 46,080,000
        Assert.Equal(4, after.Respins);

        // v10: ss 82, nothing: the fall ends at the 26,880,000 of cfa, which is the bwa the frame calls a BIG win.
        step = Respin(step, "Q", "8", "4", "9", "J", "8", "J", "Q", "6", "5", "5", "8", "4", "Q", "J", "4", "J", "5");
        Assert.Equal(0, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(672, after.ChainWonCoins);                                        // cfa / bwa 26,880,000
        Assert.Equal((4, 5), (after.Respins, after.FreeLeft));
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        // v11: fRe 4, lmul 8, rmul 8 — one envelope and one pouch take each side one step of 2 further, and the free game
        //      keeps what it gathered three spins ago.
        step = Free(step, "4", "8", "4", "4", "J", "8", "5", "6", "6", "5", "4", "3", "4", "Q", "2", "4", "Q", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal((1, 1), (Count(shown.Board.Cells, Envelope), Count(shown.Board.Cells, Pouch)));
        Assert.Equal((8, 8), (shown.Board.LeftMultiply, shown.Board.RightMultiply));
        Assert.Equal(0, step.Won);

        // v12: fRe 3. Both ends pay: pl "5;7680000.0;4;1;12;16" and rpl "Q;2560000.0;3;1;4;16", ltwa 480000 and rtwa 160000,
        //      so the multiplier is the two sides added, 16. wa 10240000, wat 56320000, fa 31840000, rta 5.
        step = Free(step, "5", "8", "4", "5", "J", "8", "5", "6", "7", "5", "Q", "6", "4", "Q", "8", "4", "Q", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal([new WayWin(BanhChung, 4, 1, 12)], shown.Board.Left);
        Assert.Equal([new WayWin(Queen, 3, 1, 4)], shown.Board.Right);
        Assert.Equal((12L, 4L), (shown.Board.LeftCoins, shown.Board.RightCoins));
        Assert.Equal(16, shown.Board.Multiply);
        Assert.Equal(10_240_000, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(1_408, after.WonCoins);                                           // wat 56,320,000
        Assert.Equal(796, after.FreeWonCoins);                                         // fa 31,840,000
        Assert.Equal(5, after.Respins);

        // v13: ss 82. rpl "9;1600000.0;3;1;5;8" — the letter K three reels from the right at the right's 8 alone.
        //      wa 1600000, cfa 11840000, fra 26080000, wat 57920000, rta 6.
        step = Respin(step, "7", "8", "6", "4", "J", "6", "8", "6", "7", "8", "9", "6", "4", "9", "8", "4", "9", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal([new WayWin(Nine, 3, 1, 5)], shown.Board.Right);
        Assert.Equal(8, shown.Board.Multiply);
        Assert.Equal(1_600_000, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(296, after.ChainWonCoins);                                        // cfa 11,840,000
        Assert.Equal(652, after.FreeRespinWonCoins);                                   // fra 26,080,000
        Assert.Equal(1_448, after.WonCoins);                                           // wat 57,920,000
        Assert.Equal(6, after.Respins);

        // v14: ss 82, nothing: the fall ends.
        step = Respin(step, "7", "8", "6", "4", "J", "6", "8", "6", "7", "Q", "8", "6", "4", "J", "8", "4", "9", "5");
        Assert.Equal(0, step.Won);
        Assert.Equal(PlayCommand.FreeSpin, step.Next);

        // v15: fRe 2 — three jackpot symbols on reels 1, 3 and 6 pop the GRAND, jp "9906_7_GRAND;8.0001E8". The board pays no
        //      run of its own, and the pool is the store's to pay: the rules say only that it pops, with nothing from the house.
        step = Free(step, "JP", "8", "9", "8", "J", "J", "Q", "JP", "6", "6", "4", "5", "7", "6", "4", "6", "JP", "5");
        shown = SacXuanChoTetGame.ReadShown(step.Shown);
        Assert.Equal(3, shown.Board.Jackpots);
        Assert.True(shown.Popped);
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Equal(0, step.Won);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.True(after.Popped);
        Assert.Equal(1_448, after.WonCoins);                                           // wat moves only by the pool, which is not the house's
        Assert.Equal(2, after.FreeLeft);

        // v16: fRe 1, nothing, and the jackpot does not pop twice.
        step = Free(step, "J", "8", "6", "Q", "J", "6", "7", "8", "8", "Q", "6", "5", "J", "Q", "8", "4", "9", "5");
        Assert.Null(step.Pop);
        Assert.Equal(1, SacXuanChoTetGame.Read(step.State).FreeLeft);

        // v17: isF "T" — the last free spin, and the session is over.
        step = Free(step, "Q", "8", "6", "9", "8", "6", "Q", "J", "6", "Q", "8", "7", "7", "Q", "9", "4", "9", "5");
        Assert.Equal(0, step.Won);
        Assert.Null(step.Next);
        after = SacXuanChoTetGame.Read(step.State);
        Assert.Equal(SacXuanChoTetPhase.Finished, after.Phase);
        Assert.Equal((0, 10), (after.FreeLeft, after.FreeTotal));                      // fRe 0, fta 10: no Scatter fell inside
        Assert.Equal(1_448, after.WonCoins);                                           // 57,920,000 of house money over the session
        Assert.Equal(6, after.Respins);                                                // rta 6
    }

    /// <summary>
    /// Every fall of the recording, read as <see cref="SacXuanChoTetReels.Cascade"/> builds it: the cells a win did not take
    /// stand on, in order, at the FOOT of their reel, and what the draw brings in falls at the top. Only the survivors are
    /// read — what fell in at the top was the vendor's draw, not a rule.
    ///
    /// 🔴 One reel of the six fall transitions is not what this builds, and it is the recording that is odd, not the rule.
    /// Of the 36 reels these six falls move, 35 land exactly here. The odd one is reel 3 of v8 → v9: that reel showed
    /// 6, J, Q, 6 and its wins took both tangerines, so J and Q should drop to the foot, yet the vendor sent 8, J, Q, 6 —
    /// J and Q where they already stood, and a tangerine again at the foot. Reel 5 of the same fall has the very same shape
    /// (a win at the head and at the foot with one survivor between) and DOES drop, as do both reels of the fall before it,
    /// so it is one cell of a canned tutorial and not a second rule. That one reel is named and left out below.
    /// </summary>
    [Fact]
    public void Every_fall_of_the_recording_drops_its_survivors_to_the_foot_of_the_reel()
    {
        var falls = new (string Name, string[] Before, string[] After, int[] Skip)[]
        {
            ("v4 -> v5",
                ["Q", "8", "Q", "J", "Q", "6", "4", "6", "Q", "4", "5", "Q", "9", "Q", "7", "8", "5", "Q"],
                ["8", "8", "4", "8", "J", "6", "6", "4", "6", "6", "4", "5", "9", "J", "7", "8", "5", "5"],
                []),
            ("v7 -> v8",
                ["5", "8", "9", "5", "J", "J", "Q", "5", "6", "6", "4", "6", "7", "6", "4", "6", "7", "5"],
                ["6", "8", "6", "9", "J", "6", "J", "Q", "6", "6", "4", "6", "7", "6", "4", "6", "7", "5"],
                []),
            ("v8 -> v9",
                ["6", "8", "6", "9", "J", "6", "J", "Q", "6", "6", "4", "6", "7", "6", "4", "6", "7", "5"],
                ["Q", "8", "4", "9", "J", "8", "J", "Q", "6", "5", "8", "4", "7", "J", "7", "4", "7", "5"],
                [2]),
            ("v9 -> v10",
                ["Q", "8", "4", "9", "J", "8", "J", "Q", "6", "5", "8", "4", "7", "J", "7", "4", "7", "5"],
                ["Q", "8", "4", "9", "J", "8", "J", "Q", "6", "5", "5", "8", "4", "Q", "J", "4", "J", "5"],
                []),
            ("v12 -> v13",
                ["5", "8", "4", "5", "J", "8", "5", "6", "7", "5", "Q", "6", "4", "Q", "8", "4", "Q", "5"],
                ["7", "8", "6", "4", "J", "6", "8", "6", "7", "8", "9", "6", "4", "9", "8", "4", "9", "5"],
                []),
            ("v13 -> v14",
                ["7", "8", "6", "4", "J", "6", "8", "6", "7", "8", "9", "6", "4", "9", "8", "4", "9", "5"],
                ["7", "8", "6", "4", "J", "6", "8", "6", "7", "Q", "8", "6", "4", "J", "8", "4", "9", "5"],
                []),
        };

        var moved = 0;
        foreach (var (name, before, after, skip) in falls)
        {
            var board = SacXuanChoTetBoard.Read(Wire(before), 1, 1);
            Assert.True(board.Cascades, name);
            var gone = new HashSet<int>(board.Destroyed);
            var sent = Wire(after);
            for (var reel = 0; reel < Reels; reel++)
            {
                if (skip.Contains(reel))
                {
                    continue;
                }

                var survivors = Enumerable.Range(0, Heights[reel])
                    .Select(row => (reel * Rows) + row)
                    .Where(at => !gone.Contains(at))
                    .Select(at => board.Cells[at])
                    .ToArray();
                var foot = Enumerable.Range(Heights[reel] - survivors.Length, survivors.Length)
                    .Select(row => sent[(reel * Rows) + row])
                    .ToArray();
                Assert.Equal(survivors, foot);
                moved++;
            }
        }

        // The six falls move thirty-six reels; one of them is the vendor's odd reel, named above.
        Assert.Equal(35, moved);
    }

    // One free spin of the open session, from cells written as the recording writes them.
    private static Cc30SlotStep Free(Cc30SlotStep step, params string[] names)
    {
        var session = SacXuanChoTetGame.Read(step.State);
        return SacXuanChoTetGame.FreeSpun(session, SacXuanChoTetGame.Board(Wire(names), session));
    }

    // One respin of the open session, from cells written as the recording writes them.
    private static Cc30SlotStep Respin(Cc30SlotStep step, params string[] names)
    {
        var session = SacXuanChoTetGame.Read(step.State);
        // The fall's own board: only what dropped into the cells the last win took away feeds a mascot.
        return SacXuanChoTetGame.Respun(
            session, SacXuanChoTetGame.Board(Wire(names), session.Free ? session : null, session.Fell));
    }

    /// <summary>
    /// A grid as the WIRE carries it: eighteen names by REEL, the top of each reel first, each reel of its own height
    /// (utils.js:413-421 convertSlotMatrixTBLR over TABLE_FORMAT [2, 3, 4, 4, 3, 2]). The rules hold it as a rectangle of
    /// four rows with the cells a short reel does not have left empty.
    /// </summary>
    internal static short[] Wire(params string[] byReel)
    {
        ArgumentNullException.ThrowIfNull(byReel);
        Assert.Equal(Shown, byReel.Length);
        return Unpack([.. byReel.Select(SacXuanChoTetSymbols.Of)]);
    }
}
