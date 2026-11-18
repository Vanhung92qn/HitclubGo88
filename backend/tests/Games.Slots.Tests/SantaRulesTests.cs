using Games.Slots.Cc30;
using Games.Slots.Santa;

namespace Games.Slots.Tests;

/// <summary>
/// Santa's rules beyond the recording (docs/THIET-KE-SLOT-CC30-CASCADE.md §3.3, §8): every step of real sessions as the client draws it, the
/// orders, the bought free game, the auto-lose, the soft cap.
/// </summary>
public sealed class SantaRulesTests
{
    private static readonly CoinBet Bet = SantaGame.Ladder.Of("40")!.Value;
    private static readonly CoinBet Buy = SantaGame.Ladder.Of("41")!.Value;

    /// <summary>
    /// Thousands of sessions as drawn, bought free games, and free games an order leads to the GRAND: every step is one the client draws as the
    /// recording does — a tumble takes the Elves (or, with none, the wins) away and fills from the top; a reel holds one Scatter and one Santa
    /// at the most, never both, and no Wild on reel 1; a spin's last step opens every cell of each Santa's reel down to him; it pays lines and
    /// gifts times the Elves; three Scatters open eight spins or add five; the GRAND pops once, on a sleigh's spin.
    /// </summary>
    [Fact]
    public void Every_step_of_real_sessions_is_one_the_client_draws()
    {
        var game = new SantaGame();
        var random = new Xoshiro(431);
        var seen = new Dictionary<string, int>();
        for (var at = 0; at < 6_000; at++)
        {
            var bet = at % 10 == 0 ? Buy : Bet;
            var levers = at % 50 == 5 ? new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.FreeGame, JackpotTier.Grand), 0) : Cc30SlotLevers.None;
            var step = game.Spin(bet, Cc30SlotCarries.None, levers, random);
            var shown = SantaGame.ReadShown(step.Shown);
            var session = SantaGame.Starting(bet, false);
            var pops = 0;
            while (true)
            {
                AssertDrawn(shown, session, step, bet, seen);
                pops += step.Pop is null ? 0 : 1;
                if (step.Next is not { } next)
                {
                    break;
                }

                session = shown.After;
                var previous = shown;
                step = game.Advance(step.State, next, 0, random)!;
                shown = SantaGame.ReadShown(step.Shown);
                if (next == PlayCommand.Respin)
                {
                    Assert.True(previous.Removes);
                    var fallen = shown.Before ?? shown.Grid;
                    var dropped = Tumble.Drop<SantaCell>([.. previous.Grid], SantaSymbols.Rows, SantaGame.TakenOf(previous.Grid), (reel, row) => fallen[(reel * SantaSymbols.Rows) + row]);
                    Assert.Equal(fallen, dropped);
                    Count(seen, previous.Taken.Count > 0 ? "tumble" : "elves");
                }
                else
                {
                    Assert.Equal(previous.After.Free!.Left - 1, shown.After.Free!.Left - (shown.After.Free.Total - previous.After.Free.Total));
                    session = SantaGame.Begun(session, shown.Sleigh.Count > 0);
                    Count(seen, shown.Sleigh.Count > 0 ? "sleigh" : "free spin");
                }
            }

            Assert.InRange(pops, levers.Order is null ? 0 : 1, 1);
            Assert.True((bet != Buy && levers.Order is null) || SantaGame.Read(step.State).Free is not null);
        }

        // Every kind of step was seen: a walk that saw none of them would prove nothing.
        foreach (var kind in new[] { "tumble", "elves", "gifts", "multiplier", "free spin", "sleigh", "more spins", "pop" })
        {
            Assert.True(seen.GetValueOrDefault(kind) > 0, $"no {kind} in 6,000 sessions");
        }
    }

    [Fact]
    public void An_order_of_the_free_game_opens_it_with_the_grand_pops_it_and_nothing_ends_the_session_at_once()
    {
        var game = new SantaGame();
        var random = new Xoshiro(7);
        for (var at = 0; at < 100; at++)
        {
            var free = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.FreeGame, null), 0), random);
            var (_, freeEnd) = PlayOut(game, free, random);
            Assert.NotNull(SantaGame.Read(freeEnd.State).Free);
            Assert.Equal(OutcomeSource.Forced, free.Source);

            var grand = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.FreeGame, JackpotTier.Grand), 0), random);
            Assert.Equal(1, PlayOut(game, grand, random).Pops);

            var ordered = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.Nothing, null), 0), random);
            var lost = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.All([ordered, lost], step =>
            {
                Assert.Equal(0, step.Won);
                Assert.Null(step.Next);
            });
            Assert.Equal(OutcomeSource.AutoLose, lost.Source);
        }
    }

    [Fact]
    public void A_bought_free_game_always_opens_takes_no_auto_lose_and_only_the_grands_order()
    {
        var game = new SantaGame();
        var random = new Xoshiro(41);
        Assert.Equal(100 * Bet.TotalBet, Buy.TotalBet);
        for (var at = 0; at < 100; at++)
        {
            var bought = game.Spin(Buy, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
            Assert.Equal(OutcomeSource.Drawn, bought.Source);
            Assert.Equal(3, SantaGame.ReadShown(bought.Shown).Grid.Count(cell => cell.Symbol == SantaSymbols.Scatter));
            var (_, end) = PlayOut(game, bought, random);
            Assert.True(SantaGame.Read(end.State).Free!.Total >= SantaGame.FreeSpins);
        }

        Assert.True(game.Fits(new Cc30SlotOrder(SantaOrders.FreeGame, JackpotTier.Grand), Buy));
        Assert.False(game.Fits(new Cc30SlotOrder(SantaOrders.FreeGame, null), Buy));
        Assert.False(game.Fits(new Cc30SlotOrder(SantaOrders.Nothing, null), Buy));
        Assert.True(game.Fits(new Cc30SlotOrder(SantaOrders.FreeGame, null), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(SantaOrders.Nothing, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(SantaOrders.Nothing, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(3, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(SantaOrders.FreeGame, JackpotTier.Major), Bet));
    }

    [Fact]
    public void A_blank_the_odds_cannot_draw_is_tried_so_often_and_the_lever_lays_nothing()
    {
        // Every cell a snow globe (or, past reel 1, a Wild): every grid wins.
        IReadOnlyList<WeightedSymbols> reels = [new((SantaSymbols.Globe, 5)), .. Enumerable.Range(1, SantaSymbols.Reels - 1).Select(_ => new WeightedSymbols((SantaSymbols.Globe, 5), (SantaSymbols.Wild, 1)))];
        var game = new SantaGame(SantaOdds.Approved with { Paid = reels, Tries = 20 });
        var random = new Xoshiro(3);
        var lost = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
        var ordered = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.Nothing, null), 0), random);
        Assert.All([lost, ordered], step =>
        {
            Assert.Equal(OutcomeSource.Drawn, step.Source);
            Assert.True(step.Won > 0);
        });
        Assert.Equal((false, true), (lost.OrderWaits, ordered.OrderWaits));
    }

    [Fact]
    public void The_soft_cap_ends_a_spins_tumbles_soon()
    {
        var capped = Longest(new SantaGame(SantaOdds.Approved with { StepCap = 2 }));
        var free = Longest(new SantaGame());

        // From the cap a tumble's new cells are drawn again until the grid ends the spin; what was left may still win as it falls.
        Assert.InRange(capped, 2, 2 + 6);
        Assert.True(capped < free, $"{capped} tumbles capped, {free} not");
    }

    [Fact]
    public void A_spin_pays_at_most_its_ceiling_and_never_overflows_on_the_way()
    {
        // Four Santas (reels 2 to 5, bottom row) open sixteen gifts: fifteen reindeer ×5 and one gold coin of 160 coins — 160 × 5^15 coins —
        // and the spin's Elves add up to 50. No way wins: reel 2 shows nothing of reel 1.
        short[] reel1 = [SantaSymbols.Globe, SantaSymbols.Wreath, SantaSymbols.Cane, SantaSymbols.Gingerbread];
        short[] above = [SantaSymbols.Bauble, SantaSymbols.Ace, SantaSymbols.King];
        SantaCell[] grid =
        [
            .. reel1.Select(symbol => new SantaCell(symbol)),
            .. Enumerable.Range(1, 4).SelectMany(_ => above.Select(symbol => new SantaCell(symbol)).Append(new SantaCell(SantaSymbols.Santa))),
        ];
        Assert.Equal(16, SantaGame.GiftCells(grid).Count);
        SantaCell[] gifts = [new(SantaSymbols.Coin, 160), .. Enumerable.Repeat(new SantaCell(SantaSymbols.Multiplier, 5), 15)];
        var top = SantaGame.Ladder.Of("a0")!.Value;
        var session = SantaGame.Starting(top, false) with { SpinElf = 50 };

        var step = SantaGame.Played(top, session, PlayCommand.NormalSpin, grid, [], gifts, null);
        var shown = SantaGame.ReadShown(step.Shown);
        Assert.Equal((SantaGame.MostSpinCoins, SantaGame.MostSpinCoins), (shown.GiftCoins, shown.SpinCoins));
        Assert.Equal(top.Pay(SantaGame.MostSpinCoins), step.Won);
        Assert.True(step.Won <= (1L << 53) - 1);
    }

    [Fact]
    public void A_step_the_session_does_not_wait_for_is_none()
    {
        var game = new SantaGame();
        var random = new Xoshiro(9);
        var free = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.FreeGame, null), 0), random);
        var other = free.Next == PlayCommand.Respin ? PlayCommand.FreeSpin : PlayCommand.Respin;
        Assert.Null(game.Advance(free.State, other, 0, random));
        Assert.Null(game.Advance(free.State, free.Next!.Value, 1, random));
        Assert.Null(game.Advance(free.State, PlayCommand.MiniGame, 0, random));
    }

    private static void AssertDrawn(SantaShown shown, SantaSession before, Cc30SlotStep step, CoinBet bet, Dictionary<string, int> seen)
    {
        var grid = shown.Before ?? shown.Grid;
        for (var reel = 0; reel < SantaSymbols.Reels; reel++)
        {
            var cells = grid.Skip(reel * SantaSymbols.Rows).Take(SantaSymbols.Rows).ToList();
            var scatters = cells.Count(cell => cell.Symbol == SantaSymbols.Scatter);
            var santas = cells.Count(cell => cell.Symbol == SantaSymbols.Santa);
            Assert.True(scatters <= 1 && santas <= 1 && scatters + santas <= 1, $"reel {reel + 1}");
            Assert.True(scatters == 0 || SantaGame.ScatterReels.Contains(reel));
            Assert.True(reel > 0 || cells.All(cell => cell.Symbol != SantaSymbols.Wild));
        }

        Assert.Equal(bet.Pay(shown.WonCoins), step.Won);
        if (shown.Removes)
        {
            Assert.Null(shown.Before);
            Assert.Equal(PlayCommand.Respin, step.Next);
            Assert.True(shown.Taken.Count > 0 != shown.Elves.Count > 0);

            // Elves first (SA6): a grid holding an Elf is an Elf step — the client labels an Elf from its frame's eMP* alone.
            Assert.Equal(Enumerable.Range(0, SantaSymbols.Cells).Where(cell => shown.Grid[cell].Symbol == SantaSymbols.Elf), shown.Elves);
            return;
        }

        // The last step: gifts down to each Santa, nothing else changed, lines and gifts times the Elves.
        var gifts = SantaGame.GiftCells(grid);
        Assert.Equal(gifts.Order(), Enumerable.Range(0, SantaSymbols.Cells).Where(cell => SantaSymbols.IsGift(shown.Grid[cell].Symbol)));
        Assert.All(Enumerable.Range(0, SantaSymbols.Cells).Except(gifts), cell => Assert.Equal(grid[cell], shown.Grid[cell]));
        var times = Math.Max(1, before.Phase == SantaPhase.Free ? shown.After.Free!.Elf : before.SpinElf);
        Assert.Equal((before.SpinCoins + SantaGame.GiftCoinsOf(shown.Grid)) * times, shown.SpinCoins);
        Assert.Equal(shown.SpinCoins - before.SpinCoins, shown.WonCoins);
        Assert.Equal(step.Pop is not null, shown.Jackpot);
        if (shown.Jackpot)
        {
            Assert.True(before.Phase == SantaPhase.Free && before.Sleigh);
            Count(seen, "pop");
        }

        if (gifts.Count > 0)
        {
            Count(seen, "gifts");
        }

        if (shown.Grid.Any(cell => cell.Symbol == SantaSymbols.Multiplier))
        {
            Count(seen, "multiplier");
        }

        if (before.Phase == SantaPhase.Free && shown.After.Free!.Total > (before.Free?.Total ?? 0))
        {
            Count(seen, "more spins");
        }

        Assert.Equal(shown.After.Phase == SantaPhase.Free ? PlayCommand.FreeSpin : null, step.Next);
    }

    private static (int Pops, Cc30SlotStep End) PlayOut(SantaGame game, Cc30SlotStep step, IRandomSource random)
    {
        var pops = step.Pop is null ? 0 : 1;
        while (step.Next is { } next)
        {
            step = game.Advance(step.State, next, 0, random)!;
            pops += step.Pop is null ? 0 : 1;
        }

        return (pops, step);
    }

    // The longest run of tumbles of one spin over 2,000 paid sessions played out.
    private static int Longest(SantaGame game)
    {
        var random = new Xoshiro(5);
        var longest = 0;
        for (var at = 0; at < 2_000; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var tumbles = 0;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                tumbles = next == PlayCommand.Respin ? tumbles + 1 : 0;
                longest = Math.Max(longest, tumbles);
            }
        }

        return longest;
    }

    private static void Count(Dictionary<string, int> seen, string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;
}
