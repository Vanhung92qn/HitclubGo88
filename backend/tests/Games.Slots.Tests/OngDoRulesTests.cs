using System.Text.Json;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using static Games.Slots.OngDo.OngDoSymbols;

namespace Games.Slots.Tests;

/// <summary>Ông Đồ's rules as approved (docs/THIET-KE-SLOT-CC30.md §16, OD1–OD9; wire docs/HOP-DONG-SLOT-CC30.md §18).</summary>
public sealed class OngDoRulesTests
{
    private static readonly OngDoGame Game = new();
    private static readonly CoinBet Top = OngDoGame.Ladder.Of("80")!.Value;

    [Fact]
    public void Eight_bets_of_fifty_coins_each_named_by_their_level_and_0()
    {
        long[] totals = [1_000, 5_000, 10_000, 25_000, 50_000, 100_000, 250_000, 1_000_000];
        Assert.Equal(totals, OngDoGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80"], OngDoGame.Ladder.All.Select(bet => bet.Id));
        Assert.All(OngDoGame.Ladder.All, bet => Assert.Equal((0, 50), (bet.ExtraLevel, bet.Coins)));
        Assert.Null(OngDoGame.Ladder.Of("11"));
        Assert.Null(OngDoGame.Ladder.Of("90"));
        Assert.Null(OngDoGame.Ladder.Of("00"));
        Assert.Null(OngDoGame.Ladder.At(1, 1));

        // Every seed and every share is a whole amount at every bet (the pools' accounts hold whole coins).
        foreach (var bet in OngDoGame.Ladder.All)
        {
            Assert.Equal(2_000 * bet.TotalBet, OngDoGame.Pools.Seed(JackpotTier.Grand, bet));
            Assert.Equal(200 * bet.TotalBet, OngDoGame.Pools.Seed(JackpotTier.Major, bet));
            Assert.Equal(bet.TotalBet, OngDoGame.Pools.Contribution(JackpotTier.Grand, bet) * 100);
            Assert.Equal(bet.TotalBet, OngDoGame.Pools.Contribution(JackpotTier.Major, bet) * 200);
        }

        Assert.Equal([JackpotTier.Major, JackpotTier.Grand], OngDoGame.Pools.Tiers);
    }

    [Theory]
    [InlineData("X200", Glyph.Wealth, 200)]
    [InlineData("T1000", Glyph.Greeting, 1000)]
    [InlineData("Z100", Glyph.Fortune, 100)]
    [InlineData("F", Glyph.Blessing, 0)]
    [InlineData("H", Glyph.Health, 0)]
    public void A_cell_reads_and_writes_as_the_client_names_it(string text, Glyph glyph, int credit)
    {
        var cell = BonusCell.Parse(text);
        Assert.Equal((glyph, credit), (cell.Glyph, cell.Credit));
        Assert.Equal(text, cell.ToString());
    }

    [Theory]
    [InlineData("X250")]
    [InlineData("X0")]
    [InlineData("X")]
    [InlineData("F100")]
    [InlineData("Q100")]
    [InlineData("")]
    public void A_cell_the_client_would_draw_no_frame_for_is_refused(string text) => Assert.Throws<FormatException>(() => BonusCell.Parse(text));

    [Fact]
    public void The_ribbon_slides_one_cell_a_spin()
    {
        var roll = BonusRoll.Parse("X100;T100;T100;U100;U100;U100;U300");
        Assert.Equal(BonusRoll.Starting, roll);
        Assert.Equal("T100;T100;U100;U100;U100;U300;G", roll.Slide(BonusCell.Parse("G")).ToString());
        Assert.Equal(BonusCell.Parse("T100"), roll.Over(1));
        Assert.Equal(BonusCell.Parse("U100"), roll.Over(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => roll.Over(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => roll.Over(6));
        Assert.Throws<FormatException>(() => BonusRoll.Parse("X100;T100;T100;U100;U100;U100"));
    }

    [Fact]
    public void A_paid_spin_takes_only_the_cells_over_reels_1_3_and_5()
    {
        // Scatters on every reel (no draw makes that on a paid spin; a reading must still lock reels 2 and 4).
        var roll = BonusRoll.Parse("X100;T100;U200;V300;X400;Y500;Z1000");
        var matrix = Cells("A", "2", "3", "A", "4", "5", "A", "6", "7", "A", "8", "9", "A", "B", "C");

        var paid = OngDoSpin.Read(matrix, roll, free: false);
        Assert.Equal([new TakenCell(1, BonusCell.Parse("T100")), new TakenCell(3, BonusCell.Parse("V300")), new TakenCell(5, BonusCell.Parse("Y500"))], paid.Taken);
        Assert.Equal(900, paid.CellCoins);
        Assert.Equal(0, paid.CoinsOver(2));
        Assert.Null(paid.Jackpot);

        var free = OngDoSpin.Read(matrix, roll, free: true);
        Assert.Equal(5, free.Taken.Count);
        Assert.Equal(100 + 200 + 300 + 400 + 500, free.CellCoins);
        Assert.Equal(JackpotTier.Grand, free.Jackpot);   // T U V X among them
    }

    [Fact]
    public void A_reel_takes_its_cell_once_however_many_scatters_it_shows()
    {
        var roll = BonusRoll.Parse("X100;T100;U200;V300;X400;Y500;Z1000");
        var matrix = Cells("2", "3", "4", "5", "6", "7", "A", "A", "A", "8", "9", "B", "C", "2", "3");
        var spin = OngDoSpin.Read(matrix, roll, free: false);

        Assert.Equal([new TakenCell(3, BonusCell.Parse("V300"))], spin.Taken);
        Assert.Equal(300, spin.CellCoins);
        Assert.Equal(300, spin.CoinsOver(3));
    }

    [Fact]
    public void Words_gather_a_jackpot_only_within_one_spin()
    {
        // Cung and Hỷ taken at the first free spin, Phát and Tài at the second: four words, two spins — no Hũ Tài.
        var game = new OngDoFreeGame(BonusRoll.Parse("Z400;Z400;T400;U400;V400;X400;Y400"), 10, 10, 0, 0, null);
        var first = FreeGame.Play(game, BonusCell.Parse("Z500"), Cells("A", "2", "3", "A", "4", "5", "6", "7", "8", "9", "B", "C", "2", "3", "4"));
        Assert.Equal([Glyph.Greeting, Glyph.Joy], first.Spin.Taken.Select(taken => taken.Cell.Glyph));
        Assert.Null(first.Spin.Jackpot);

        var second = FreeGame.Play(first.After, BonusCell.Parse("Z500"), Cells("2", "3", "4", "A", "5", "6", "A", "7", "8", "9", "B", "C", "2", "3", "4"));
        Assert.Equal([Glyph.Prosperity, Glyph.Wealth], second.Spin.Taken.Select(taken => taken.Cell.Glyph));
        Assert.Null(second.Spin.Jackpot);
        Assert.Equal(1_600, second.After.WonCoins);

        // The same four in one spin pop it.
        var once = FreeGame.Play(game, BonusCell.Parse("Z500"), Cells("A", "2", "3", "A", "4", "5", "A", "6", "7", "A", "8", "9", "B", "C", "2"));
        Assert.Equal(JackpotTier.Grand, once.Spin.Jackpot);
    }

    [Fact]
    public void Hu_loc_gathers_tan_tai_loc_even_on_a_paid_spin()
    {
        var roll = BonusRoll.Parse("X100;Y100;U200;X300;V400;Z500;T100");
        var spin = OngDoSpin.Read(Cells("A", "2", "3", "4", "5", "6", "A", "7", "8", "9", "B", "C", "A", "2", "3"), roll, free: false);
        Assert.Equal(JackpotTier.Major, spin.Jackpot);
        Assert.Equal(900, spin.CellCoins);
        Assert.Null(Glyphs.JackpotOf([Glyph.Advance, Glyph.Wealth]));
        Assert.Null(Glyphs.JackpotOf([Glyph.Greeting, Glyph.Joy, Glyph.Prosperity, Glyph.Advance, Glyph.Fortune]));
    }

    [Fact]
    public void Each_gold_opens_ten_free_spins_and_adds_two_in_the_free_game()
    {
        var roll = BonusRoll.Parse("X100;F;U200;H;V400;G;T100");
        var paid = OngDoSpin.Read(Cells("A", "2", "3", "4", "5", "6", "A", "7", "8", "9", "B", "C", "A", "2", "3"), roll, free: false);
        Assert.Equal((3, 30), (paid.Golds, paid.FreeSpinsWon));          // F, H and G over reels 1, 3, 5
        Assert.Equal(0, paid.CellCoins);

        var game = new OngDoFreeGame(BonusRoll.Parse("X400;Y400;F;U400;G;V400;Z400"), 3, 10, 7, 0, null);
        var played = FreeGame.Play(game, BonusCell.Parse("H"), Cells("A", "2", "3", "4", "5", "6", "A", "7", "8", "9", "B", "C", "A", "2", "3"));
        Assert.Equal("Y400;F;U400;G;V400;Z400;H", played.Spin.Roll.ToString());
        Assert.Equal(2, played.Spin.Golds);                               // F over reel 1, G over reel 3; Z400 over reel 5
        Assert.Equal((3 - 1 + 4, 10 + 4, 8), (played.After.Left, played.After.Total, played.After.Played));
        Assert.Equal(400, played.After.WonCoins);
    }

    [Fact]
    public void A_free_game_ends_with_a_fresh_paid_ribbon_and_the_level_carries_it_on()
    {
        var random = new Xoshiro(418);
        var carries = Cc30SlotCarries.None;
        for (var round = 0; round < 3; round++)
        {
            // An order opens a free game: at once, or — still waiting, as the store leaves it — at the level's next spin.
            var order = new Cc30SlotLevers(new Cc30SlotOrder(OngDoOrders.FreeGame, null), 0);
            var step = Game.Spin(Top, carries, order, random);
            carries = With(carries, 8, step.Carry!);
            if (step.Next is null)
            {
                Assert.True(step.OrderWaits);
                step = Game.Spin(Top, carries, order, random);
                carries = With(carries, 8, step.Carry!);
            }

            var paidRoll = OngDoGame.CarryOf(carries, 8).Roll;
            while (true)
            {
                step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
                if (step.Next is null)
                {
                    break;
                }

                Assert.Null(step.Carry);                                                  // the level's ribbon stands still
                Assert.Equal(paidRoll, OngDoGame.ReadShown(step.Shown).After.Rolls[7]);
            }

            var last = OngDoGame.ReadShown(step.Shown);
            carries = With(carries, 8, step.Carry!);
            Assert.Equal(last.NextRoll, OngDoGame.CarryOf(carries, 8).Roll);
            Assert.Equal(last.NextRoll, last.After.Rolls[7]);
            Assert.NotEqual(paidRoll, last.NextRoll);
        }
    }

    [Fact]
    public void Every_ribbon_moves_by_its_slide_alone_through_a_whole_session()
    {
        var random = new Xoshiro(9932);
        var carries = Cc30SlotCarries.None;
        var games = 0;
        for (var spin = 0; spin < 30_000 && games < 25; spin++)
        {
            var before = OngDoGame.CarryOf(carries, 3).Roll;
            var step = Game.Spin(OngDoGame.Ladder.Of("30")!.Value, carries, Cc30SlotLevers.None, random);
            var shown = OngDoGame.ReadShown(step.Shown);
            AssertSlid(before, shown.Spin.Roll);
            Assert.All(shown.After.Rolls.Where((_, at) => at != 2), roll => Assert.Equal(BonusRoll.Starting, roll));
            carries = With(carries, 3, step.Carry!);
            if (step.Next is null)
            {
                continue;
            }

            games++;
            var free = shown.NextRoll!;
            while (step.Next is not null)
            {
                step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
                var played = OngDoGame.ReadShown(step.Shown);
                AssertSlid(free, played.Spin.Roll);
                free = played.Spin.Roll;
            }

            carries = With(carries, 3, step.Carry!);
        }

        Assert.Equal(25, games);
    }

    [Fact]
    public void An_order_takes_a_gold_already_seen_at_once()
    {
        // Cell 4 is a gold: it slides over reel 3, whose Scatter takes it.
        var carries = With(Cc30SlotCarries.None, 8, OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("X100;T100;U100;V100;G;Y100;Z100"))));
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var step = Game.Spin(Top, carries, new Cc30SlotLevers(new Cc30SlotOrder(OngDoOrders.FreeGame, null), 0), new Xoshiro((ulong)seed));
            var shown = OngDoGame.ReadShown(step.Shown);
            AssertSlid(OngDoGame.CarryOf(carries, 8).Roll, shown.Spin.Roll);
            Assert.Contains(new TakenCell(3, BonusCell.Parse("G")), shown.Spin.Taken);
            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            Assert.Equal(OutcomeSource.Forced, step.Source);
            Assert.False(step.OrderWaits);                                                  // taken at once: the order is done
        }
    }

    [Fact]
    public void With_no_gold_to_take_an_order_sends_one_in_unseen_and_waits_for_the_spin_that_takes_it()
    {
        // Cells 2, 4 and 6 are words: nothing a Scatter of the next spin could take opens a free game.
        var before = BonusRoll.Parse("X100;G;T100;F;U100;H;V100");
        var carries = With(Cc30SlotCarries.None, 8, OngDoGame.Write(new OngDoCarry(before)));
        var random = new Xoshiro(4180);
        var order = new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Major);
        var first = Game.Spin(Top, carries, new Cc30SlotLevers(order, 0), random);
        var planted = OngDoGame.ReadShown(first.Shown);

        AssertSlid(before, planted.Spin.Roll);                                       // only the slide: the gold enters unseen at cell 6
        Assert.True(planted.Spin.Roll[6].IsGold);
        Assert.Equal(0, planted.Spin.Golds);
        Assert.Null(first.Next);
        Assert.Equal(OutcomeSource.Forced, first.Source);
        Assert.True(first.OrderWaits);                                                // not done: it waits, as any order, where the operator sees it
        carries = With(carries, 8, first.Carry!);

        // The next spin of the level, given the order still waiting — over a whole auto-lose, which an order goes before — takes the
        // gold over reel 5 and finishes the order; its free game pops Hũ Lộc.
        var second = Game.Spin(Top, carries, new Cc30SlotLevers(order, PayRates.Scale), random);
        var taken = OngDoGame.ReadShown(second.Shown);
        AssertSlid(planted.Spin.Roll, taken.Spin.Roll);
        Assert.Contains(taken.Spin.Taken, cell => cell.Reel == 5 && cell.Cell.IsGold);
        Assert.Equal(PlayCommand.FreeSpin, second.Next);
        Assert.Equal(OutcomeSource.Forced, second.Source);
        Assert.False(second.OrderWaits);
        Assert.Contains(JackpotTier.Major, PlayOut(second, random));

        // Cancelled instead, the order is gone and the gold is a cell as any other: the next spin is drawn, nothing owed.
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var drawn = Game.Spin(Top, carries, new Cc30SlotLevers(null, 0), new Xoshiro((ulong)seed));
            AssertSlid(planted.Spin.Roll, OngDoGame.ReadShown(drawn.Shown).Spin.Roll);
            Assert.Equal((OutcomeSource.Drawn, false), (drawn.Source, drawn.OrderWaits));
        }
    }

    [Fact]
    public void An_ordered_jackpot_drawn_before_its_spin_pops_once_and_the_rest_of_its_plan_goes()
    {
        // The plan pops Hũ Lộc at free spin 3 (one word still to enter at spin 2); Tấn, Tài and Lộc already lie in cells 2 to 4, which
        // the first free spin slides over reels 1 to 3 — and the draw lands Scatters there.
        var plan = new JackpotPlan(JackpotTier.Major, 3, [1, 2, 4], [new PlannedCell(2, BonusCell.Word(Glyph.Fortune, 500))]);
        var roll = new BonusRoll([
            BonusCell.Word(Glyph.Joy, 400), BonusCell.Word(Glyph.Greeting, 400), BonusCell.Word(Glyph.Advance, 400),
            BonusCell.Word(Glyph.Wealth, 400), BonusCell.Word(Glyph.Fortune, 400), BonusCell.Word(Glyph.Joy, 500), BonusCell.Word(Glyph.Greeting, 500)]);
        var game = new OngDoFreeGame(roll, 10, 10, 0, 0, plan);
        var popped = FreeGame.Play(game, BonusCell.Word(Glyph.Joy, 400), ScattersOn(1, 2, 3));

        Assert.Equal(JackpotTier.Major, popped.Spin.Jackpot);
        Assert.Null(popped.After.Plan);                                                // the order wanted it once: popped, nothing left of it

        // What follows is drawn: no Scatter forced, no word sent in, the free game played to its end.
        var random = new Xoshiro(418);
        var after = popped.After;
        while (after.Left > 0)
        {
            after = FreeGame.Spin(after, random).After;
            Assert.Null(after.Plan);
        }

        // Another jackpot drawn first leaves the plan as it was: it still pops its own.
        var grand = new BonusRoll([
            BonusCell.Word(Glyph.Joy, 400), BonusCell.Word(Glyph.Joy, 400), BonusCell.Word(Glyph.Greeting, 400),
            BonusCell.Word(Glyph.Joy, 400), BonusCell.Word(Glyph.Prosperity, 400), BonusCell.Word(Glyph.Wealth, 500), BonusCell.Word(Glyph.Joy, 500)]);
        var other = FreeGame.Play(game with { Roll = grand }, BonusCell.Word(Glyph.Joy, 400), ScattersOn(1, 2, 3, 4));
        Assert.Equal(JackpotTier.Grand, other.Spin.Jackpot);
        Assert.Equal(plan, other.After.Plan);
    }

    [Theory]
    [InlineData(JackpotTier.Grand)]
    [InlineData(JackpotTier.Major)]
    public void A_jackpot_order_pops_in_its_free_game_changing_no_cell_the_player_saw(JackpotTier tier)
    {
        var carries = With(Cc30SlotCarries.None, 8, OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("X100;T100;F;V100;X100;Y100;Z100"))));
        for (var seed = 1; seed <= 200; seed++)
        {
            var random = new Xoshiro((ulong)(seed * 31));
            var step = Game.Spin(Top, carries, new Cc30SlotLevers(new Cc30SlotOrder(OngDoOrders.FreeGame, tier), 0), random);
            var opened = OngDoGame.ReadShown(step.Shown);
            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            var plan = opened.After.Free!.Plan!;
            Assert.InRange(plan.Spin, 1, FreeGame.PlanWithin);
            Assert.Equal(Glyphs.WordsOf(tier).Count, plan.Reels.Count);

            var free = opened.NextRoll!;
            var pops = new List<(int Spin, JackpotTier Tier)>();
            var spin = 0;
            while (step.Next is not null)
            {
                step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
                var played = OngDoGame.ReadShown(step.Shown);
                spin++;
                AssertSlid(free, played.Spin.Roll);                                     // the words entered as cells nobody had seen
                free = played.Spin.Roll;
                if (step.Pop is { } pop)
                {
                    pops.Add((spin, pop.Tier));
                }
            }

            Assert.Contains((plan.Spin, tier), pops);
        }
    }

    [Fact]
    public void Nothing_and_the_auto_lose_pay_nothing_and_take_nothing()
    {
        var carries = With(Cc30SlotCarries.None, 8, OngDoGame.Write(new OngDoCarry(BonusRoll.Parse("X100;G;F;H;G;F;H"))));
        for (var seed = 1; seed <= 50; seed++)
        {
            var random = new Xoshiro((ulong)seed);
            var nothing = Game.Spin(Top, carries, new Cc30SlotLevers(new Cc30SlotOrder(OngDoOrders.Nothing, null), 0), random);
            var lost = Game.Spin(Top, carries, new Cc30SlotLevers(null, PayRates.Scale), random);
            foreach (var (step, source) in new[] { (nothing, OutcomeSource.Forced), (lost, OutcomeSource.AutoLose) })
            {
                var spin = OngDoGame.ReadShown(step.Shown).Spin;
                Assert.True(spin.IsBlank);
                Assert.Equal((0L, (PlayCommand?)null, source), (step.Won, step.Next, step.Source));
                AssertSlid(OngDoGame.CarryOf(carries, 8).Roll, spin.Roll);
            }
        }
    }

    [Fact]
    public void An_order_fits_by_its_kind_and_tier()
    {
        Assert.True(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, null), Top));
        Assert.True(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Major), Top));
        Assert.True(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Grand), Top));
        Assert.False(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Mini), Top));
        Assert.False(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Minor), Top));
        Assert.True(Game.Fits(new Cc30SlotOrder(OngDoOrders.Nothing, null), Top));
        Assert.False(Game.Fits(new Cc30SlotOrder(OngDoOrders.Nothing, JackpotTier.Major), Top));
        Assert.False(Game.Fits(new Cc30SlotOrder(3, null), Top));
        Assert.False(Game.Fits(new Cc30SlotOrder(OngDoOrders.FreeGame, null), new CoinBet(8, 1, 20_000, 50)));
        Assert.Throws<InvalidOperationException>(() =>
            Game.Spin(Top, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(OngDoOrders.FreeGame, JackpotTier.Mini), 0), new Xoshiro(1)));
    }

    [Fact]
    public void The_draws_keep_the_reels_of_the_client()
    {
        var random = new Xoshiro(7);
        var scatters = new int[6];
        for (var draw = 0; draw < 200_000; draw++)
        {
            var free = draw % 2 == 1;
            var cells = OngDoSpin.DrawCells(free, null, random);
            for (var reel = 1; reel <= 5; reel++)
            {
                var column = cells.Skip((reel - 1) * 3).Take(3).ToArray();
                Assert.True(column.Count(cell => cell == Scatter) <= 1);
                Assert.True(free || reel is 1 or 3 or 5 || !column.Contains(Scatter));
                Assert.True(reel is 2 or 3 or 4 || !column.Contains(Wild));
                scatters[reel] += !free && column.Contains(Scatter) ? 1 : 0;
            }
        }

        Assert.Equal(0, scatters[2] + scatters[4]);
        Assert.InRange(scatters[1], 1_000, 1_300);                                              // 100,000 paid draws at 1.149%
        Assert.InRange(scatters[3], 1_000, 1_300);
        Assert.InRange(scatters[5], 1_000, 1_300);
    }

    [Fact]
    public void Steps_read_back_as_they_were_written()
    {
        var random = new Xoshiro(11);
        var carries = Cc30SlotCarries.None;
        for (var spin = 0; spin < 3_000; spin++)
        {
            var step = Game.Spin(Top, carries, Cc30SlotLevers.None, random);
            Assert.Equal(step.State, JsonSerializer.Serialize(OngDoGame.Read(step.State), ShownJson));
            Assert.Equal(step.Shown, JsonSerializer.Serialize(OngDoGame.ReadShown(step.Shown), ShownJson));
            Assert.Equal(step.Carry, OngDoGame.Write(OngDoGame.CarryOf(With(Cc30SlotCarries.None, 8, step.Carry!), 8)));
            carries = With(carries, 8, step.Carry!);
            while (step.Next is not null)
            {
                step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
                Assert.Equal(step.Shown, JsonSerializer.Serialize(OngDoGame.ReadShown(step.Shown), ShownJson));
            }

            carries = step.Carry is { } carry ? With(carries, 8, carry) : carries;
        }
    }

    private static readonly JsonSerializerOptions ShownJson = new() { IgnoreReadOnlyProperties = true };

    /// <summary>Plays a free game out with these draws: the jackpots it popped.</summary>
    private static List<JackpotTier> PlayOut(Cc30SlotStep step, IRandomSource random)
    {
        var popped = new List<JackpotTier>();
        while (step.Next is not null)
        {
            step = Game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
            if (step.Pop is { } pop)
            {
                popped.Add(pop.Tier);
            }
        }

        return popped;
    }

    /// <summary>The ribbon <paramref name="after"/> is <paramref name="before"/> slid one cell: whatever entered, nothing seen changed.</summary>
    // A free spin's cells with a Scatter on these reels (top row), and elsewhere one symbol a reel, none twice: no way pays.
    private static short[] ScattersOn(params int[] reels)
    {
        short[] filler = [OngDoSymbols.Seal, OngDoSymbols.Inkstone, OngDoSymbols.RedEnvelope, OngDoSymbols.Fan, OngDoSymbols.Apricot];
        var cells = new short[15];
        for (var reel = 1; reel <= 5; reel++)
        {
            for (var row = 0; row < 3; row++)
            {
                cells[((reel - 1) * 3) + row] = row == 0 && reels.Contains(reel) ? OngDoSymbols.Scatter : filler[reel - 1];
            }
        }

        return cells;
    }

    private static void AssertSlid(BonusRoll before, BonusRoll after) =>
        Assert.Equal(before.Cells.Skip(1), after.Cells.Take(BonusRoll.Length - 1));

    private static Cc30SlotCarries With(Cc30SlotCarries carries, int level, string carry)
    {
        var all = carries.BetLevels.ToDictionary(at => at, at => carries.Of(at)!);
        all[level] = carry;
        return new Cc30SlotCarries(all);
    }

    private static short[] Cells(params string[] mx) => OngDoDraws.Matrix(mx);
}
