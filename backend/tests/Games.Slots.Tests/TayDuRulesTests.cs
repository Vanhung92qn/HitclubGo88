using Games.Slots.Cc30;
using Games.Slots.TayDu;
using static Games.Slots.TayDu.TayDuSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// Tây Du's rules as approved (docs/THIET-KE-SLOT-CC30-WAYS.md §4): the rows a spin opens as the client animates them, the free game's held
/// Wilds and its multiplier paid once at its end, Tiệc Bàn Đào's three alike, the operator's orders (TD9) and the auto-lose.
/// </summary>
public sealed class TayDuRulesTests
{
    private static readonly CoinBet Bet = TayDuGame.Ladder.Of("30")!.Value;

    private static readonly TayDuGame Game = new();

    /// <summary>
    /// The client's setupNormalStickyWild (SlotTable9947.ts:154-188) as written: reels 0…4, each from its bottom up, every "K" at or under the
    /// top row shown so far counted while the budget (rows − 3) lasts; a reel's count opens that many rows from the next reel on.
    /// </summary>
    private static List<(int Reel, int Row)> ClientCounts(IReadOnlyList<short> stopped, int rows)
    {
        var budget = rows - 3;
        var counted = new List<(int, int)>();
        var top = 3;
        for (var reel = 0; reel < 5; reel++)
        {
            var opened = 0;
            for (var row = 5; row >= 0; row--)
            {
                if (stopped[(reel * 6) + row] == Wild && counted.Count < budget && row >= top)
                {
                    counted.Add((reel, row));
                    opened++;
                }
            }

            top -= opened;
        }

        return counted;
    }

    [Fact]
    public void The_rows_a_spin_opens_are_the_ones_the_client_animates()
    {
        var random = new Xoshiro(41201);
        var seen = new int[7];
        for (var draw = 0; draw < 200_000; draw++)
        {
            var spin = draw % 3 == 0 ? TayDuSpin.DrawFreeGame(random) : TayDuSpin.Draw(random);
            seen[spin.Rows]++;

            // The client finds a Kim Đan for every row the server opened — the run from reel 2, one a reel — and so opens the same rows;
            // six rows are its "phá lò" (totalStickyWild 3), and the free game.
            var counted = ClientCounts(spin.Stopped, spin.Rows);
            Assert.Equal(spin.Rows - 3, counted.Count);
            Assert.Equal(Enumerable.Range(1, spin.Rows - 3), counted.Select(at => at.Reel));
            Assert.Equal(spin.Rows == 6, spin.OpensFreeGame);

            // One Kim Đan a reel at the most, on reels 2-4 only; one Bonus a reel, on reels 1, 3, 5 only.
            for (var reel = 0; reel < 5; reel++)
            {
                var cells = spin.Stopped.Skip(reel * 6).Take(6).ToList();
                Assert.True(cells.Count(cell => cell == Wild) <= (TayDuSpin.KimDanReels.Contains(reel) ? 1 : 0));
                Assert.True(cells.Count(cell => cell == Bonus) <= (TayDuSpin.BonusReels.Contains(reel) ? 1 : 0));
            }

            Assert.Equal(spin.Rows * 5, spin.Matrix.Count);
        }

        Assert.All(seen.Skip(3), count => Assert.True(count > 0, "Every row count shows."));
    }

    [Fact]
    public void A_kim_dan_shown_without_opening_a_row_still_stands_for_every_symbol()
    {
        // Reel 2 holds no Kim Đan; the one on reel 3 opens nothing (TD2) but stands for the ace: A A K A A, one way of five.
        var stopped = new short[30];
        Array.Fill(stopped, Jack);
        for (var reel = 0; reel < 5; reel++)
        {
            stopped[(reel * 6) + 5] = reel == 2 ? Wild : Ace;
        }

        stopped[(1 * 6) + 4] = Queen;
        var spin = TayDuSpin.Read(stopped);
        Assert.Equal(3, spin.Rows);
        Assert.Contains(new WayWin(Ace, 5, 1, 55), spin.Wins);
    }

    [Fact]
    public void A_bonus_counts_only_where_the_rows_show_it()
    {
        // Bonus at the top row of reels 1, 3, 5: hidden at three rows; the same cells with six rows open Tiệc Bàn Đào.
        var stopped = new short[30];
        Array.Fill(stopped, Jack);
        foreach (var reel in TayDuSpin.BonusReels)
        {
            stopped[reel * 6] = Bonus;
        }

        Assert.False(TayDuSpin.Read(stopped).OpensPeaches);
        stopped[(1 * 6) + 5] = Wild;
        stopped[(2 * 6) + 2] = Wild;
        stopped[(3 * 6) + 1] = Wild;
        stopped[(2 * 6) + 0] = Bonus;
        var opened = TayDuSpin.Read(stopped);
        Assert.Equal(6, opened.Rows);
        Assert.True(opened.OpensPeaches && opened.OpensFreeGame);
    }

    [Fact]
    public void A_free_game_holds_every_wild_adds_one_at_most_and_pays_once_at_its_end()
    {
        var random = new Xoshiro(41202);
        for (var game = 0; game < 2_000; game++)
        {
            var session = new TayDuSession(Bet.BetLevel, TayDuPhase.FreeGame, new short[30], 0, TayDuFree.Starting, null, null);
            long raw = 0;
            var multiplier = 1;
            for (var spin = 0; spin < TayDuFree.Spins; spin++)
            {
                var held = session.Free!.Wilds;
                var free = TayDuFreeSpin.Draw(held, random);
                Assert.Superset(held.ToHashSet(), free.Wilds.ToHashSet());
                Assert.Contains(TayDuFreeSpin.MiddleCell, free.Wilds);
                var added = free.Wilds.Except(held).ToList();
                Assert.True(added.Count <= 1 && added.All(cell => cell is >= 3 and <= 11));
                Assert.Equal(added.Count == 0 ? null : added[0], free.NewWild);
                raw += free.WonCoins;
                multiplier += free.Raise;

                var step = TayDuGame.Played(session, free);
                session = TayDuGame.Read(step.State);
                if (spin < TayDuFree.Spins - 1)
                {
                    Assert.Equal((0L, (PlayCommand?)PlayCommand.FreeSpin), (step.Won, step.Next));
                }
                else
                {
                    Assert.Equal((Bet.Pay(raw * multiplier), (PlayCommand?)null), (step.Won, step.Next));
                }
            }

            Assert.Equal((raw, multiplier), (session.Free!.RawCoins, session.Free.Multiplier));
            Assert.Equal(TayDuPhase.Finished, session.Phase);
        }
    }

    [Fact]
    public void Each_weapon_with_a_run_of_five_raises_the_multiplier_three_at_most_and_letters_never()
    {
        static TayDuFreeSpin Of(params short[] reels) => TayDuFreeSpin.Read([.. reels.SelectMany(symbol => new[] { symbol, Jack, Queen })], [], null);

        Assert.Equal(1, Of(Vajra, Vajra, Vajra, Vajra, Vajra).Raise);
        Assert.Equal(0, Of(Ace, Ace, Ace, Ace, Ace).Raise);
        Assert.Equal(0, Of(Vajra, Vajra, Vajra, Vajra, Ace).Raise);

        // Wilds on every cell of reels 2-4 make each weapon on reels 1 and 5 a run of five: three, as many as reel 1 holds — reel 1 has no
        // Wild, so a spin never has four, and the client's three skills always tell the raise whole.
        var cells = new short[15];
        Array.Fill(cells, Jack);
        (cells[0], cells[1], cells[2]) = (Vajra, Fan, Vase);
        (cells[12], cells[13], cells[14]) = (Vase, Vajra, Fan);
        var spin = TayDuFreeSpin.Read(cells, [.. Enumerable.Range(3, 9)], null);
        Assert.Equal(3, spin.Wins.Count(win => win.Reels == 5 && Weapons.Contains(win.Symbol)));
        Assert.Equal(TayDuFreeSpin.MostRaise, spin.Raise);
    }

    [Fact]
    public void Tiec_ban_dao_reveals_the_next_peach_wherever_the_player_picks_and_pops_its_third()
    {
        var random = new Xoshiro(41203);
        foreach (var tier in TayDuGame.Pools.Tiers)
        {
            for (var draw = 0; draw < 500; draw++)
            {
                var board = PeachBanquet.Draw(tier, random);
                Assert.True(PeachBanquet.Fits(board));
                var state = PeachBanquet.Open(board);
                var cells = Enumerable.Range(0, PeachBanquet.CellCount).OrderBy(_ => random.NextBelow(1000)).ToList();
                foreach (var cell in cells)
                {
                    var reveal = PeachBanquet.Pick(state, cell)!;
                    state = reveal.After;
                    if (reveal.Won)
                    {
                        Assert.Equal(tier, reveal.Tier);
                        break;
                    }
                }

                Assert.True(state.Won);
                Assert.Null(PeachBanquet.Pick(state, cells.First(cell => !state.Opened.Contains(cell))));
            }
        }

        var open = PeachBanquet.Open(PeachBanquet.Draw(JackpotTier.Minor, random));
        Assert.Null(PeachBanquet.Pick(open, -1));
        Assert.Null(PeachBanquet.Pick(open, 9));
        Assert.Null(PeachBanquet.Pick(PeachBanquet.Pick(open, 4)!.After, 4));
    }

    [Fact]
    public void An_order_lays_its_feature_and_its_tier_on_the_next_paid_spin()
    {
        var random = new Xoshiro(41204);
        Assert.False(Game.Fits(new Cc30SlotOrder(TayDuOrders.Peaches, null), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(TayDuOrders.Peaches, JackpotTier.Mini), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(TayDuOrders.FreeGame, JackpotTier.Grand), Bet));
        Assert.False(Game.Fits(new Cc30SlotOrder(4, null), Bet));
        Assert.True(Game.Fits(new Cc30SlotOrder(TayDuOrders.Nothing, null), Bet));

        foreach (var tier in TayDuGame.Pools.Tiers)
        {
            var step = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TayDuOrders.Peaches, tier), 0), random);
            Assert.Equal((OutcomeSource.Forced, (PlayCommand?)PlayCommand.MiniGame), (step.Source, step.Next));
            var popped = PlayOut(step, random).Single(played => played.Pop is not null).Pop!;
            Assert.Equal(new JackpotPop(tier, 0), popped);
        }

        for (var draw = 0; draw < 200; draw++)
        {
            var free = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TayDuOrders.FreeGame, null), 0), random);
            Assert.True(TayDuGame.ReadShown(free.Shown).Spin!.OpensFreeGame);
            Assert.Equal(TayDuFree.Spins, PlayOut(free, random).Count(step => TayDuGame.ReadShown(step.Shown).Command == PlayCommand.FreeSpin));

            var nothing = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TayDuOrders.Nothing, null), 0), random);
            Assert.True(TayDuGame.ReadShown(nothing.Shown).Spin!.IsBlank);
            Assert.Equal((0L, (PlayCommand?)null), (nothing.Won, nothing.Next));

            var lost = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal((OutcomeSource.AutoLose, 0L, (PlayCommand?)null), (lost.Source, lost.Won, lost.Next));
        }
    }

    [Fact]
    public void A_spin_that_opens_both_plays_tiec_ban_dao_then_the_free_game()
    {
        var random = new Xoshiro(41205);
        var stopped = new short[30];
        Array.Fill(stopped, Jack);
        stopped[(1 * 6) + 5] = Wild;
        stopped[(2 * 6) + 4] = Wild;
        stopped[(3 * 6) + 3] = Wild;
        foreach (var reel in TayDuSpin.BonusReels)
        {
            stopped[(reel * 6) + (reel == 2 ? 5 : 3)] = Bonus;
        }

        var spin = TayDuSpin.Read(stopped);
        Assert.True(spin.OpensPeaches && spin.OpensFreeGame);
        var steps = PlayOut(TayDuGame.Opened(Bet, spin, JackpotTier.Major, OutcomeSource.Forced, random), random);
        var commands = steps.Skip(1).Select(step => TayDuGame.ReadShown(step.Shown).Command).ToList();
        var picks = commands.TakeWhile(command => command == PlayCommand.MiniGame).Count();
        Assert.InRange(picks, 3, 7);
        Assert.Equal(Enumerable.Repeat(PlayCommand.FreeSpin, TayDuFree.Spins), commands.Skip(picks));
        Assert.Equal(JackpotTier.Major, steps[picks].Pop!.Tier);
    }

    [Fact]
    public void A_session_takes_only_the_command_and_the_peach_it_waits_for()
    {
        var random = new Xoshiro(41206);
        var opened = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TayDuOrders.Peaches, JackpotTier.Grand), 0), random);
        Assert.Null(Game.Advance(opened.State, PlayCommand.FreeSpin, 0, random));
        Assert.Null(Game.Advance(opened.State, PlayCommand.MiniGame, 0, random));      // cOp 1 … 9 only
        Assert.Null(Game.Advance(opened.State, PlayCommand.MiniGame, 10, random));
        var first = Game.Advance(opened.State, PlayCommand.MiniGame, 5, random)!;
        Assert.Null(Game.Advance(first.State, PlayCommand.MiniGame, 5, random));      // the same peach again

        var free = Game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(TayDuOrders.FreeGame, null), 0), random);
        if (TayDuGame.Read(free.State).Phase == TayDuPhase.FreeGame)
        {
            Assert.Null(Game.Advance(free.State, PlayCommand.MiniGame, 1, random));
            Assert.Null(Game.Advance(free.State, PlayCommand.FreeSpin, 1, random));
        }
    }

    [Fact]
    public void Twenty_thousand_sessions_end_and_pay_what_their_steps_say()
    {
        var random = new Xoshiro(41207);
        for (var session = 0; session < 20_000; session++)
        {
            var steps = PlayOut(Game.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random), random);
            var last = TayDuGame.Read(steps[^1].State);
            Assert.Equal(TayDuPhase.Finished, last.Phase);
            var free = last.Free?.WonCoins ?? 0;
            Assert.Equal(Bet.Pay(last.PaidCoins + free), steps.Sum(step => step.Won));
            Assert.True(steps.Count(step => step.Pop is not null) == (last.Peaches is null ? 0 : 1));
        }
    }

    // A session played to its end: every free spin, every peach (the next closed one, cOp = cell + 1).
    private static List<Cc30SlotStep> PlayOut(Cc30SlotStep step, IRandomSource random)
    {
        var steps = new List<Cc30SlotStep> { step };
        while (step.Next is { } next)
        {
            var argument = 0;
            if (next == PlayCommand.MiniGame)
            {
                var state = TayDuGame.Read(step.State).Peaches!;
                argument = Enumerable.Range(0, PeachBanquet.CellCount).First(cell => !state.Opened.Contains(cell)) + 1;
            }

            step = Game.Advance(step.State, next, argument, random)!;
            steps.Add(step);
            Assert.True(steps.Count < 40, "A session ends.");
        }

        return steps;
    }
}
