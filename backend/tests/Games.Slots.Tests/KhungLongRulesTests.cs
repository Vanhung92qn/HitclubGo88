using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Khủng Long's rules: the board a cascade leaves, the eruption's shape, what a dinosaur eats, and the two promises the
/// filling makes to the rest of the game — a board that is fed feeds somebody, and a board that is not feeds nobody.
/// </summary>
public sealed class KhungLongRulesTests
{
    /// <summary>
    /// 🔴 The eruption clears exactly what the client works out for itself: two reels and two rows around the volcano but the
    /// four far corners, every cell whose name begins "F" spared, and its own cell always cleared
    /// (T468/SlotTableData9809.ts:30-46 getMatrixExplode). A board the server clears differently is one the animation and the
    /// next board disagree about.
    /// </summary>
    [Fact]
    public void An_eruption_clears_what_the_client_works_out_for_itself()
    {
        // A seven of seven, every cell plain food, with the volcano in the middle and three specials around it.
        var cells = new short[LastSize * LastSize];
        Array.Fill(cells, FoodOf(0, 1));
        var board = new KhungLongBoard(LastSize, cells, KhungLongBoard.FirstLevels);
        var middle = (3 * LastSize) + 3;
        cells[middle] = Erupting;
        cells[(2 * LastSize) + 2] = Rain;       // one reel and one row away: spared, it begins "F"
        cells[(1 * LastSize) + 3] = Volcano;    // two reels away, same row: spared
        cells[(3 * LastSize) + 5] = Erupting;   // two rows away: spared, and blows on its own
        cells[(5 * LastSize) + 3] = Prota;      // a dinosaur two reels away: cleared, dinosaurs run for it

        var blast = board.Blast(middle).Order().ToArray();
        var wanted = new List<int>();
        for (var reel = 1; reel <= 5; reel++)
        {
            for (var row = 1; row <= 5; row++)
            {
                var at = (reel * LastSize) + row;
                var corner = Math.Abs(reel - 3) == 2 && Math.Abs(row - 3) == 2;
                if (!corner && (at == middle || !Fiery(cells[at])))
                {
                    wanted.Add(at);
                }
            }
        }

        Assert.Equal(wanted.Order(), blast);
        Assert.Contains(middle, blast);
        Assert.Contains((5 * LastSize) + 3, blast);
        Assert.DoesNotContain((2 * LastSize) + 2, blast);
        Assert.DoesNotContain((1 * LastSize) + 3, blast);
        Assert.DoesNotContain((3 * LastSize) + 5, blast);
        Assert.DoesNotContain((1 * LastSize) + 1, blast);  // a far corner
        Assert.DoesNotContain((5 * LastSize) + 5, blast);
    }

    /// <summary>An eruption on the edge clears what is there and no cell that is not, and the board grows by a reel and a row.</summary>
    [Fact]
    public void An_eruption_grows_the_board_to_seven_and_no_further()
    {
        var board = Plain(FirstSize);
        board = board.With([.. board.Cells.Select((cell, at) => at == 0 ? Erupting : cell)]);
        Assert.All(board.Blast(0), at => Assert.InRange(at, 0, board.Count - 1));

        var blown = board.Blown();
        Assert.Equal(FirstSize + 1, blown.Size);
        Assert.DoesNotContain(Erupting, blown.Cells);

        var seven = Plain(LastSize);
        seven = seven.With([.. seven.Cells.Select((cell, at) => at == 0 ? Erupting : cell)]);
        Assert.Equal(LastSize, seven.Blown().Size);
    }

    /// <summary>The fall settles each reel's survivors at the bottom in the order they stood, and gathers the holes on top.</summary>
    [Fact]
    public void Everything_falls_to_the_bottom_of_its_own_reel()
    {
        var cells = new short[FirstSize * FirstSize];
        Array.Fill(cells, Empty);
        cells[0] = Rex;                 // reel 0, row 0
        cells[2] = FoodOf(1, 1);        // reel 0, row 2
        cells[FirstSize + 4] = Scatter; // reel 1, row 4, already at the bottom
        var fallen = new KhungLongBoard(FirstSize, cells, KhungLongBoard.FirstLevels).Fallen();

        Assert.Equal(Rex, fallen.At(0, 3));
        Assert.Equal(FoodOf(1, 1), fallen.At(0, 4));
        Assert.Equal(Empty, fallen.At(0, 2));
        Assert.Equal(Scatter, fallen.At(1, 4));
        Assert.Equal(FirstSize * FirstSize - 3, fallen.Holes().Count);
    }

    /// <summary>
    /// 🔴 A board that is not fed feeds nobody: this is what an operator's "pays nothing" order and the auto-lose both rest on,
    /// and what ends every cascade. Two thousand boards, each with its own draw.
    /// </summary>
    [Fact]
    public void A_board_that_is_not_fed_is_eaten_from_by_nobody()
    {
        for (var seed = 0; seed < 2_000; seed++)
        {
            var random = new Xoshiro((ulong)(80_900 + seed));
            var board = KhungLongFill.Opening(random, fed: false);
            Assert.DoesNotContain(Empty, board.Cells);
            var turn = KhungLongRound.Run(board, random);
            Assert.Empty(turn.Eaten);
            Assert.Equal(0, turn.Coins);
            Assert.Empty(turn.Moves);
        }
    }

    /// <summary>And a board that IS fed feeds somebody: the cascade's drawn length is a count of steps that eat.</summary>
    [Fact]
    public void A_board_that_is_fed_is_eaten_from()
    {
        for (var seed = 0; seed < 2_000; seed++)
        {
            var random = new Xoshiro((ulong)(81_900 + seed));
            var turn = KhungLongRound.Run(KhungLongFill.Opening(random, fed: true), random);
            Assert.NotEmpty(turn.Eaten);
            Assert.NotEmpty(turn.Moves);
        }
    }

    /// <summary>
    /// Every walk is a path of cells beside one another, starting where the dinosaur stands, ending on a cell it had not
    /// eaten — the steps back are written out, but the dinosaur does not finish on one.
    /// </summary>
    [Fact]
    public void A_walk_steps_from_cell_to_neighbouring_cell_and_ends_on_a_new_one()
    {
        var walks = 0;
        for (var seed = 0; seed < 600; seed++)
        {
            var random = new Xoshiro((ulong)(82_900 + seed));
            var board = KhungLongFill.Opening(random, fed: true);
            var turn = KhungLongRound.Run(board, random);
            var seen = new HashSet<int>();
            foreach (var move in turn.Moves.Where(move => move.Kind == KhungLongMoveKind.Walk))
            {
                walks++;
                Assert.NotEmpty(move.Path);
                for (var at = 1; at < move.Path.Count; at++)
                {
                    Assert.Contains(move.Path[at], board.Around(move.Path[at - 1]));
                }

                if (move.Path.Count > 1)
                {
                    Assert.DoesNotContain(move.Path[^1], move.Path.Take(move.Path.Count - 1));
                }

                seen.UnionWith(move.Path.Skip(1));
            }

            Assert.Equal(turn.Eaten.Order(), seen.Order());
        }

        Assert.InRange(walks, 600, int.MaxValue);
    }

    /// <summary>
    /// A Wild is one more of the eater's own food, it stays on the board while the step runs — another dinosaur may eat it
    /// too — and it is gone from the board the step leaves (the recorded frames, step 17: every "X" still shows the "K" at
    /// cell 21 that the fourth dinosaur ate, and only "mx1" has it as "E").
    /// </summary>
    [Fact]
    public void A_wild_feeds_every_dinosaur_that_reaches_it_and_is_gone_at_the_end()
    {
        // Reel 0: Rex, the Wild, Prota — one Wild between two dinosaurs of different colours, nothing else to eat.
        var cells = new short[FirstSize * FirstSize];
        Array.Fill(cells, FoodOf(2, 1));
        cells[0] = Rex;
        cells[1] = Wild;
        cells[2] = Prota;
        for (var reel = 1; reel < FirstSize; reel++)
        {
            for (var row = 0; row < FirstSize; row++)
            {
                cells[(reel * FirstSize) + row] = FoodOf(3, 1);
            }
        }

        cells[FirstSize] = Pisou;          // the third dinosaur, with its own food all around it
        cells[(2 * FirstSize) + 2] = Terou;
        var board = new KhungLongBoard(FirstSize, cells, KhungLongBoard.FirstLevels);
        var turn = KhungLongRound.Run(board, new Xoshiro(9_809));

        Assert.Equal(2, turn.Pays.Where(pay => pay.Symbol == FoodOf(0, 1) || pay.Symbol == FoodOf(1, 1)).Sum(pay => pay.Cells));
        Assert.Contains(1, turn.Eaten);
        // Gone from the board the step leaves: either a hole, or the dinosaur that ate it last standing where it was.
        Assert.DoesNotContain(Wild, turn.Board.Cells);
        // Every board inside the step still shows it: the second dinosaur has to find it there.
        Assert.Contains(turn.Moves.Where(move => move.Board.Count > 0), move => move.Board[1] == Wild);
    }

    /// <summary>Every symbol collected but the Scatter is one point on the flower bar.</summary>
    [Fact]
    public void The_bar_counts_everything_collected_but_the_scatter()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Xoshiro((ulong)(83_900 + seed));
            var board = KhungLongFill.Opening(random, fed: true);
            var wilds = board.Cells.Count(cell => cell == Wild);
            var turn = KhungLongRound.Run(board, random);
            // A point a mouthful, not a point a cell: a Wild is food to every colour, so the one cell it holds can be eaten
            // by as many as four dinosaurs and counts once for each (KhungLongRound.Walk). Everything else is eaten once.
            Assert.True(turn.Points >= turn.Eaten.Count - turn.Scatters);
            Assert.True(turn.Points <= turn.Eaten.Count - turn.Scatters + (wilds * (Colours - 1)));
            if (wilds == 0)
            {
                Assert.Equal(turn.Eaten.Count - turn.Scatters, turn.Points);
            }
        }
    }

    /// <summary>
    /// A paid spin starts a session from nothing: five reels of five, every food at level one, both bars empty. Nothing of
    /// one session reaches the next, which is why the version carries nothing.
    /// </summary>
    [Fact]
    public void A_paid_spin_starts_from_five_of_five_at_level_one()
    {
        var game = new KhungLongGame();
        var bet = Bet();
        for (var seed = 0; seed < 200; seed++)
        {
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, new Xoshiro((ulong)(84_900 + seed)));
            var shown = KhungLongGame.ReadShown(step.Shown);
            Assert.Equal(FirstSize, shown.Stage.Size);
            Assert.Equal(FirstSize * FirstSize, shown.Stage.Spun.Count);
            Assert.False(shown.Stage.Free);
            Assert.Null(step.Carry);
            Assert.Empty(shown.Stage.Rewards);
            // Twenty-five cells hold fewer mouthfuls than the thirty the bar wants, so one board can never fill it.
            Assert.True(shown.After.Bar < KhungLongOdds.BarFull);
            Assert.False(shown.After.RewardWaiting);
            Assert.Equal(4, Enumerable.Range(0, Colours).Count(colour => shown.Stage.Spun.Contains(DinosaurOf(colour))));
        }
    }

    /// <summary>An operator's "pays nothing" finishes on the paid spin itself; an ordered free round opens one.</summary>
    [Fact]
    public void An_order_is_filled_on_the_spin_it_is_laid_on()
    {
        var game = new KhungLongGame();
        var bet = Bet();
        for (var seed = 0; seed < 300; seed++)
        {
            var nothing = game.Spin(
                bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(KhungLongOrders.Nothing, null), 0), new Xoshiro((ulong)(85_900 + seed)));
            Assert.Equal(0, nothing.Won);
            Assert.Null(nothing.Next);
            Assert.False(nothing.OrderWaits);
            Assert.Equal(OutcomeSource.Forced, nothing.Source);
        }

        var opened = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Xoshiro((ulong)(86_900 + seed));
            var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(KhungLongOrders.FreeGame, null), 0), random);
            Assert.False(step.OrderWaits);
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                Assert.NotNull(step);
            }

            if (KhungLongGame.ReadShown(step.Shown).After.FreeTotal > 0)
            {
                opened++;
            }
        }

        // 🔴 Every one of them, not nearly all: the three Scatters are laid in meals, but a dinosaur of another colour can
        // reach one first and eat it, so the order itself is carried (KhungLongSession.Forced) and opens the round anyway.
        Assert.Equal(200, opened);
    }

    /// <summary>The grid an operator's page draws is the board the step was filled with, and the cells it cleared.</summary>
    [Fact]
    public void The_grid_read_back_is_the_board_the_step_was_filled_with()
    {
        var game = new KhungLongGame();
        var random = new Xoshiro(87_900);
        var step = game.Spin(Bet(), Cc30SlotCarries.None, Cc30SlotLevers.None, random);
        var shown = KhungLongGame.ReadShown(step.Shown);
        var grid = game.ReadGrid(step.Shown);

        Assert.NotNull(grid);
        Assert.Equal(shown.Stage.Size, grid.Reels);
        Assert.Equal(shown.Stage.Size, grid.Rows);
        Assert.Equal(shown.Stage.Spun, grid.Cells);
        Assert.Equal(shown.Stage.Eaten, grid.Lit);
        Assert.Empty(grid.Marks);
        Assert.DoesNotContain(Cc30SlotGrid.NoCell, grid.Cells);
    }

    /// <summary>This version runs no jackpot, pops nothing, and takes no line on the lobby's jackpot board.</summary>
    [Fact]
    public void It_runs_no_jackpot_at_all()
    {
        var game = new KhungLongGame();
        Assert.Empty(game.Jackpots.Tiers);
        Assert.All(game.Orders, order => Assert.Null(order.Tier));
        Assert.DoesNotContain(KhungLongGame.Gid, Cc30LobbyTilesGids());

        var random = new Xoshiro(88_900);
        var step = game.Spin(Bet(), Cc30SlotCarries.None, Cc30SlotLevers.None, random);
        while (true)
        {
            Assert.Null(step.Pop);
            if (step.Next is not { } next)
            {
                break;
            }

            step = game.Advance(step.State, next, 0, random)!;
        }

        static IEnumerable<short> Cc30LobbyTilesGids() => Cc30Slots.All.Where(slot => slot.Jackpots.Tiers.Count > 0).Select(slot => slot.GameId);
    }

    /// <summary>
    /// What the player buys, they get: a bought spin opens the free round on every draw, whatever its board did with the
    /// three Scatters laid in it. A hundred spins is far past the odds of a Scatter being eaten by the wrong mouth (about
    /// one spin in a hundred each) or of a board too crowded to take all three, which is why the round rides on
    /// <see cref="KhungLongSession.Forced"/> rather than on the Scatters landing.
    /// </summary>
    [Fact]
    public void A_bought_spin_always_opens_its_free_round()
    {
        var game = new KhungLongGame();
        var bet = Bought();
        var random = new Xoshiro(98_09_521);
        for (var at = 0; at < 100; at++)
        {
            var session = Play(game, bet, Cc30SlotLevers.None, random);
            Assert.True(session.FreeTotal >= KhungLongOdds.FreeSpins, $"A bought spin opened {session.FreeTotal} free spins.");
            Assert.Equal(0, session.FreeTotal % KhungLongOdds.FreeSpins);
            Assert.Equal(0, session.FreeLeft);
        }
    }

    /// <summary>
    /// 🔴 The auto-lose reaches a BOUGHT spin: an operator who sets the lever to a hundred per cent and watches the player
    /// walk past it with the buy button has a brake that does not hold. What it does to a bought spin is
    /// <see cref="KhungLongSession.Starved"/> — the round still opens, because those five spins are what the player paid
    /// <see cref="KhungLongGame.BuyPrice"/> spins for and taking them would be taking the purchase, but nothing in the
    /// session ever eats: no spin of it pays and none of them wins another.
    ///
    /// Two thousand bought sessions at the lever's maximum. Every one opens exactly five free spins and pays nothing at
    /// all, which is well under the <see cref="KhungLongGame.BuyCoins"/> coins it cost.
    /// </summary>
    [Fact]
    public void The_auto_lose_starves_a_bought_round_without_taking_it()
    {
        var game = new KhungLongGame();
        var bet = Bought();
        var random = new Xoshiro(98_09_522);
        var levers = new Cc30SlotLevers(null, PayRates.Scale);
        for (var at = 0; at < 2_000; at++)
        {
            var session = Play(game, bet, levers, random);
            Assert.True(session.Starved, $"Session {at} of a bought spin under a full auto-lose was not starved.");
            Assert.Equal(KhungLongOdds.FreeSpins, session.FreeTotal);
            Assert.Equal(0, session.FreeLeft);
            Assert.Equal(0, session.WonCoins);
            Assert.True(
                session.WonCoins < KhungLongGame.BuyCoins,
                $"Session {at} paid {session.WonCoins} coins of the {KhungLongGame.BuyCoins} it cost.");
        }
    }

    /// <summary>
    /// The flag is the SESSION's, so a player who closes the client in the middle of a starved round comes back to the same
    /// round: what the store keeps is <see cref="Cc30SlotStep.State"/>, and the flag is read back out of it at every step.
    /// </summary>
    [Fact]
    public void A_starved_round_is_still_starved_after_a_reconnect()
    {
        var game = new KhungLongGame();
        var random = new Xoshiro(98_09_523);
        var step = game.Spin(Bought(), Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
        var spins = 0;
        while (step.Next is { } next)
        {
            // Nothing of the step but its state survives the reconnect, which is all the next command is given.
            var state = step.State;
            Assert.True(KhungLongGame.Read(state).Starved, "The state the store keeps lost the starved flag.");
            step = game.Advance(state, next, 0, new Xoshiro((ulong)(98_09_524 + spins)))!;
            Assert.Equal(0, step.Won);
            spins++;
        }

        var session = KhungLongGame.Read(step.State);
        Assert.True(session.Starved);
        Assert.Equal(KhungLongOdds.FreeSpins, session.FreeTotal);
        Assert.Equal(0, session.WonCoins);
    }

    /// <summary>A plain spin under no lever at all is not starved: the flag is the auto-lose's mark on a bought spin, nothing else.</summary>
    [Fact]
    public void A_plain_spin_is_never_starved()
    {
        var game = new KhungLongGame();
        var random = new Xoshiro(98_09_525);
        for (var at = 0; at < 50; at++)
        {
            Assert.False(Play(game, Bet(), Cc30SlotLevers.None, random).Starved);
            Assert.False(Play(game, Bought(), Cc30SlotLevers.None, random).Starved);
        }
    }

    /// <summary>
    /// No order fits a bought bet, so the family leaves it waiting for a plain spin instead of spending it
    /// (<c>Cc30SlotSessionStore.ReadLeversAsync</c>), and a caller that went round that refusal is refused here.
    /// </summary>
    [Fact]
    public void No_order_fits_a_bought_bet()
    {
        var game = new KhungLongGame();
        foreach (var order in game.Orders)
        {
            Assert.True(game.Fits(order, Bet()), $"Order {order.Kind} does not fit a plain bet.");
            Assert.False(game.Fits(order, Bought()), $"Order {order.Kind} fits a bought bet.");
        }

        Assert.Throws<InvalidOperationException>(() => game.Spin(
            Bought(), Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(KhungLongOrders.Nothing, null), 0), new Xoshiro(1)));
    }

    /// <summary>A whole session played out, from the paid spin to the last command it asks for.</summary>
    private static KhungLongSession Play(KhungLongGame game, CoinBet bet, Cc30SlotLevers levers, IRandomSource random)
    {
        var step = game.Spin(bet, Cc30SlotCarries.None, levers, random);
        while (step.Next is { } next)
        {
            step = game.Advance(step.State, next, 0, random)
                ?? throw new InvalidOperationException($"A session of Khủng Long that would not take the {next} it asked for.");
        }

        return KhungLongGame.Read(step.State);
    }

    private static CoinBet Bought() => KhungLongGame.Ladder.At(7, KhungLongGame.BuyExtraLevel)!.Value;

    private static KhungLongBoard Plain(int size)
    {
        var cells = new short[size * size];
        Array.Fill(cells, FoodOf(0, 1));
        return new KhungLongBoard(size, cells, KhungLongBoard.FirstLevels);
    }

    private static CoinBet Bet() => KhungLongGame.Ladder.At(7, KhungLongGame.Ladder.FirstExtraKey)!.Value;

    /// <summary>
    /// 🔴 The board is a size larger on the step after N if and only if the CLIENT ran the eruption on step N. Both
    /// directions, on every step of every spin, with nothing allowed through.
    ///
    /// The client runs the eruption itself and only off a frame its own guard passes: an F33 on <c>mx1</c>, no <c>"E"</c>
    /// on it, no <c>payLines</c>, and <c>bcnt</c> under thirty (T461/GameDataStore9809.ts:62-67). Grow when it did not and
    /// the client keeps its five of five while the next <c>mx</c> brings thirty-six cells: T460/VerticalCascadeModule9809.ts:207
    /// reads <c>positions[t][s]</c> off the end inside a promise, and the board stands still for the rest of the session.
    /// Fail to grow when it DID and every later board is a reel out of step with the one on screen.
    ///
    /// This used to let half the eruptions through ("whole * 2 &gt;= blasts"), on the reading that a quiet step laid on for
    /// the volcano was quiet. It is not: old food FALLS next to a dinosaur as often as the filling puts it there. One plain
    /// spin in eighty and one bought round in 4.6 froze on that.
    /// </summary>
    [Fact]
    public void The_board_grows_exactly_when_the_client_ran_the_eruption()
    {
        var game = new KhungLongGame();
        var grew = 0;
        var showings = 0;
        foreach (var extra in new[] { KhungLongGame.Ladder.FirstExtraKey, KhungLongGame.BuyExtraLevel })
        {
            var bet = KhungLongGame.Ladder.At(7, extra)!.Value;
            for (var seed = 0; seed < 400; seed++)
            {
                var random = new Xoshiro((ulong)(88_900 + seed + (extra * 7_001)));
                var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
                var before = KhungLongGame.ReadShown(step.Shown);
                var at = 0;
                while (step.Next is { } next)
                {
                    step = game.Advance(step.State, next, 0, random)!;
                    var now = KhungLongGame.ReadShown(step.Shown);
                    at++;

                    // The guard, read off the frame step N sent and nothing else.
                    var ran = before.Stage.Final.Contains(Erupting)
                        && !before.Stage.Final.Contains(Empty)
                        && before.Stage.Pays.Count == 0
                        && before.After.Bar < KhungLongOdds.BarFull;
                    var grownNow = now.Stage.Size > before.Stage.Size;
                    var where = $"extra {extra}, seed {seed}, step {at}: bar {before.After.Bar}, "
                        + $"erupting {before.Stage.Final.Contains(Erupting)}, cleared {before.Stage.Final.Contains(Empty)}, "
                        + $"pays {before.Stage.Pays.Count}, size {before.Stage.Size} -> {now.Stage.Size}";

                    if (grownNow)
                    {
                        grew++;
                        Assert.True(ran, $"The board grew on a step the client did not erupt on - {where}.");
                    }

                    if (ran)
                    {
                        showings++;
                        Assert.Equal(before.After.Showed, ran);
                        if (before.Stage.Size < LastSize)
                        {
                            Assert.True(grownNow, $"The client erupted and the board did not grow - {where}.");
                        }
                    }

                    before = now;
                }
            }
        }

        // The measure puts a board that grows at 3.6 % of spins, and a bought round opens five free spins of its own, so 800
        // spins hold dozens: the counts are here to prove the loop looked at eruptions at all, not to pin the rate down.
        Assert.True(grew > 20, $"Only {grew} boards grew in 800 spins, and the measure says far more do.");
        Assert.True(showings >= grew, $"{showings} showings against {grew} growths: a growth with no showing got through.");
    }

    /// <summary>
    /// 🔴 A volcano holds the cascade open only while its quiet step is still possible. The bar gives its symbols once a
    /// spin; once given, a bar standing full again never comes down inside that cascade, so the client's <c>bcnt &lt; 30</c>
    /// can never come true and the volcano would wait for the brake - three hundred steps, measured at one plain spin in
    /// 33,000 and one bought round in 700. The cascade ends there instead.
    /// </summary>
    [Fact]
    public void A_volcano_that_can_never_be_shown_ends_the_cascade_instead_of_waiting_for_the_brake()
    {
        var game = new KhungLongGame();
        var longest = 0;
        var braked = 0;
        foreach (var extra in new[] { KhungLongGame.Ladder.FirstExtraKey, KhungLongGame.BuyExtraLevel })
        {
            var bet = KhungLongGame.Ladder.At(7, extra)!.Value;
            for (var seed = 0; seed < 600; seed++)
            {
                var random = new Xoshiro((ulong)(90_100 + seed + (extra * 3_301)));
                var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
                var respins = 0;
                while (step.Next is { } next)
                {
                    if (next == PlayCommand.Respin)
                    {
                        respins++;
                    }

                    step = game.Advance(step.State, next, 0, random)!;
                    var now = KhungLongGame.ReadShown(step.Shown);

                    // 🔴 The state the fix forbids: a volcano standing with the bar full on a spin that has already given
                    // its award, and the cascade asked to run on regardless.
                    var hopeless = now.Stage.Final.Contains(Erupting)
                        && now.After.Bar >= KhungLongOdds.BarFull
                        && now.After.Awarded;
                    if (hopeless)
                    {
                        Assert.False(
                            step.Next == PlayCommand.Respin && !now.Stage.Final.Contains(Empty),
                            $"extra {extra}, seed {seed}: the cascade runs on for a volcano whose bar can never come down "
                            + $"(bar {now.After.Bar}, respin {respins}).");
                    }
                }

                longest = Math.Max(longest, respins);
                if (respins >= KhungLongOdds.MostRespins)
                {
                    braked++;
                }
            }
        }

        Assert.Equal(0, braked);
        Assert.True(longest < KhungLongOdds.MostRespins, $"The longest cascade ran {longest} respins.");
    }

    /// <summary>
    /// 🔴 The new reel comes in on the LEFT and the new row on TOP, so a surviving cell moves to (reel + 1, row + 1) before
    /// it falls. The client does exactly that - T468/SlotTableData9809.ts:82-100 <c>convertNewMatrix</c> reads new (r, l)
    /// from old (r − grown, l − grown), and T468/SlotTableModule9809.ts:191-199 moves a volcano still waiting the same way -
    /// and growing the other way slides every surviving cell one reel across from where the player watched it fall.
    ///
    /// Measured against the recording as well: on the blast between steps 11 and 12 of 9809_Tutorial_VND.json, a reel added
    /// on the left puts 14 of the 17 surviving cells where the recording has them and a reel added on the right puts 1.
    /// </summary>
    [Fact]
    public void A_blast_adds_its_reel_on_the_left_and_its_row_on_the_top()
    {
        // A board whose every cell is its own index, so where each one lands is readable on its own.
        var size = 5;
        var cells = new short[size * size];
        for (var at = 0; at < cells.Length; at++)
        {
            cells[at] = FoodOf(at % Colours, 1);
        }

        var board = new KhungLongBoard(size, cells, KhungLongBoard.FirstLevels);
        var grown = board.Grown();

        Assert.Equal(size + 1, grown.Size);
        for (var reel = 0; reel < size; reel++)
        {
            for (var row = 0; row < size; row++)
            {
                Assert.Equal(board.At(reel, row), grown.At(reel + 1, row + 1));
            }
        }

        // The reel that came in and the row that came in are empty, every cell of them, for the fall to fill.
        for (var row = 0; row < grown.Size; row++)
        {
            Assert.Equal(Empty, grown.At(0, row));
        }

        for (var reel = 0; reel < grown.Size; reel++)
        {
            Assert.Equal(Empty, grown.At(reel, 0));
        }
    }

    /// <summary>
    /// The same thing said against the recording, and said through the real board: the 5×5 of REC step 11 is blown and let
    /// fall by <see cref="KhungLongBoard.Blown"/> and <see cref="KhungLongBoard.Fallen"/>, and what survives lands where REC
    /// step 12 opens with it — 14 of the 17 cells, the three that miss being the three dinosaurs, which move on their own
    /// during the fall. Growing the other way scores 1 of 17, so the number cannot be reached by the other reading.
    /// </summary>
    [Fact]
    public void The_cells_that_survive_the_recorded_blast_land_where_the_recording_has_them()
    {
        // REC step 11's mx1 and REC step 12's mx, by reel, read from
        // backend/tests/Platform.GameHost.Tests/Slots/9809_Tutorial_VND.json (/0/11 and /0/12: 25 cells, then 36).
        string[] before =
        [
            "3Q", "3Q", "4Q", "2Q", "5", /**/ "5Q", "4Q", "3Q", "3Q", "2", /**/ "5Q", "5Q", "5Q", "4Q", "4Q",
            "5Q", "3", "4", "5Q", "4Q", /**/ "4Q", "2Q", "5Q", "5Q", "F33-0",
        ];
        string[] after =
        [
            "2Q", "5Q", "5Q", "3Q", "4Q", "4Q", /**/ "5Q", "3Q", "3Q", "4Q", "2Q", "3", /**/ "M-3", "5Q", "4Q", "3Q", "3Q", "4",
            "4Q", "4Q", "4Q", "5Q", "5Q", "5Q", /**/ "5Q", "5Q", "3Q", "2Q", "5Q", "2", /**/ "2Q", "4Q", "5", "2Q", "4Q", "2Q",
        ];

        var board = new KhungLongBoard(5, [.. before.Select(Coded)], KhungLongBoard.FirstLevels);
        var landed = board.Blown().Fallen();
        Assert.Equal(6, landed.Size);

        var placed = 0;
        var kept = 0;
        for (var at = 0; at < landed.Cells.Count; at++)
        {
            if (landed.Cells[at] == Empty)
            {
                continue;
            }

            kept++;
            if (NameOf(landed.Cells[at]) == after[at])
            {
                placed++;
            }
        }

        Assert.Equal(17, kept);
        Assert.Equal(14, placed);
    }

    /// <summary>A cell of the client's grid, back as the symbol it names; the inverse of <see cref="NameOf"/>, tests only.</summary>
    private static short Coded(string name) => name switch
    {
        "E" => Empty,
        "K" => Wild,
        "A" => Scatter,
        "F1" => Rain,
        "F2" => Storm,
        "F3" => Volcano,
        "F4" => Hurricane,
        _ when name.StartsWith("F33", StringComparison.Ordinal) => Erupting,
        _ when name.StartsWith("M-", StringComparison.Ordinal) => MultiplierFor(int.Parse(name[2..], CultureInfo.InvariantCulture)),
        { Length: 1 } => (short)(Rex + (name[0] - '2')),
        { Length: 2 } => FoodOf(name[0] - '2', "OPQ".IndexOf(name[1], StringComparison.Ordinal) + 1),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a cell of Khủng Long."),
    };
}
