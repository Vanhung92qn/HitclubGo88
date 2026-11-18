using Games.Slots.Cc30;
using Games.Slots.Momotaro;
using static Games.Slots.Momotaro.MomotaroSymbol;

namespace Games.Slots.Tests;

/// <summary>
/// Momotaro's rules (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.4 MO1–MO5, §9; the client's lines and paytable, docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.4):
/// the lines, the figures' skills, the Oni bar, the dog's respin, the Oni King's fight, and every order of the admin page.
/// </summary>
public sealed class MomotaroRulesTests
{
    private static readonly CoinBet Bet = MomotaroGame.Ladder.Of("90")!.Value;

    [Fact]
    public void The_bets_are_twenty_five_line_bets_of_40_to_40_000_keyed_one_to_nine_and_a()
    {
        Assert.Equal([1_000L, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000], MomotaroGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], MomotaroGame.Ladder.All.Select(bet => bet.Id));
        Assert.Equal(800_000, MomotaroGame.Pools.Seed(JackpotTier.Grand, MomotaroGame.Ladder.Of("10")!.Value));
        Assert.Equal(800_000_000, MomotaroGame.Pools.Seed(JackpotTier.Grand, MomotaroGame.Ladder.Of("a0")!.Value));
        Assert.Equal(5_000, MomotaroGame.Pools.Contribution(JackpotTier.Grand, Bet));
    }

    [Fact]
    public void The_twenty_five_lines_and_the_paytable_are_the_clients()
    {
        Assert.Equal(25, MomotaroSymbols.Lines.Count);
        Assert.Equal([1, 5, 9, 13, 17, 21], MomotaroSymbols.Lines.CellsOf(1));
        Assert.Equal([0, 4, 8, 12, 16, 20], MomotaroSymbols.Lines.CellsOf(2));
        Assert.Equal([1, 6, 11, 14, 17, 20], MomotaroSymbols.Lines.CellsOf(19));
        Assert.Equal([3, 6, 11, 14, 19, 22], MomotaroSymbols.Lines.CellsOf(25));
        Assert.Equal([25, 50, 80, 100], Pays(Peach));
        Assert.Equal([20, 40, 60, 80], Pays(Armor));
        Assert.Equal([10, 20, 40, 60], Pays(Flag));
        Assert.Equal([5, 15, 30, 40], Pays(Ace));
        Assert.Equal([5, 10, 20, 30], Pays(Jack));
        Assert.Equal([0, 0, 0, 200], Pays(Hero));
        Assert.Equal([0, 0, 0, 0], Pays(Oni));
    }

    [Fact]
    public void Wilds_stand_in_the_animals_and_the_oni_cut_and_a_line_adds_its_multipliers_and_the_kings_once()
    {
        // Row 1: 2, K4, K1, 2, R4, 2 — the slain Oni and the dog's Wild stand in, the Oni cuts at five; row 2: 3, R1, …: the dog cuts.
        var grid = Grid("9 2 3 9", "8 K4 R1 8", "7 K1 7 7", "6 2 3 6", "5 R4 5 5", "4 2 4 4");
        var multipliers = new Dictionary<int, int> { [5] = 5, [9] = 2 };
        var line = Assert.Single(MomotaroSymbols.LinesOf(grid, multipliers, 0), pay => pay.Line == 1);
        Assert.Equal(((int)Peach, 4, 50L * 7), (line.Symbol, line.Count, line.Value));
        Assert.DoesNotContain(MomotaroSymbols.LinesOf(grid, multipliers, 0), pay => pay.Line == 3);

        // The King's multiplier once on a combination it is in, the pheasants' beside it.
        var king = Grid("2 JP JP 9", "8 JP JP 8", "7 2 7 7", "6 9 6 6", "5 9 5 5", "4 9 4 4");
        var kingLine = Assert.Single(MomotaroSymbols.LinesOf(king, new Dictionary<int, int> { [9] = 5 }, 10), pay => pay.Line == 1);
        Assert.Equal((3, 25L * 15), (kingLine.Count, kingLine.Value));
        Assert.Equal(1, MomotaroSymbols.LineMultiplier(king, [12, 16, 20], new Dictionary<int, int>(), 10));
    }

    [Fact]
    public void Momotaro_turns_his_animals_wild_and_slashes_only_the_oni_of_his_cross()
    {
        var deeds = MomotaroSkills.Apply(Grid("R4 2 3 R1", "R4 K R4 9", "8 R4 7 6", "5 4 3 2", "9 8 R3 6", "5 4 R2 2"), new Fixed());
        Assert.Equal([4, 6, 9], deeds.Slashed.Order());
        Assert.Equal((OniSlain, Oni), (deeds.Grid[4], deeds.Grid[0]));
        Assert.Equal((DogWild, PheasantWild, MonkeyWild), (deeds.Grid[3], deeds.Grid[18], deeds.Grid[22]));
        Assert.True(deeds.HasDog);
    }

    [Fact]
    public void A_monkey_slays_the_oni_of_its_reach_or_else_turns_its_plain_cells()
    {
        // A plain monkey on reel 2 reaching right: an Oni there is slain and nothing turned.
        var slaying = MomotaroSkills.Apply(Grid("9 9 9 9", "8 8 8 8", "7 R2 7 7", "6 R4 6 6", "5 5 5 5", "4 4 4 4"), new Fixed());
        var monkey = Assert.Single(slaying.Monkeys);
        Assert.Equal([13], monkey.Done);
        Assert.Equal(1, slaying.Slain);
        Assert.Equal([8, 10, 12, 13, 14], monkey.Reach);
        Assert.Equal(Ace, slaying.Grid[12]);

        // No Oni: its plain cells turn — every one of them for its Wild (all round it).
        var turning = MomotaroSkills.Apply(Grid("9 9 9 9", "8 K 8 8", "7 R2 7 7", "6 3 6 6", "5 5 5 5", "4 4 4 4"), new Fixed());
        Assert.Equal(MonkeyWild, turning.Grid[9]);
        Assert.All(MomotaroSkills.MonkeyReach(9, MomotaroSide.Full).Where(cell => cell != 5), cell => Assert.Equal(Armor, turning.Grid[cell]));
        Assert.Equal(Hero, turning.Grid[5]);
    }

    [Fact]
    public void A_pheasant_raises_its_row_to_the_edge_and_its_wild_two_rows_slaying_the_oni_there()
    {
        var plain = MomotaroSkills.Apply(Grid("9 9 9 9", "8 R3 8 8", "7 7 7 7", "6 R4 6 6", "5 5 5 5", "4 4 4 4"), new Fixed());
        var pheasant = Assert.Single(plain.Pheasants);
        Assert.Equal([1], pheasant.Rows);
        Assert.Equal([new PheasantMark(9, 2), new PheasantMark(13, 1), new PheasantMark(17, 2), new PheasantMark(21, 2)], pheasant.Marks);
        Assert.Equal(OniSlain, plain.Grid[13]);
        Assert.False(plain.Multipliers.ContainsKey(13));

        // Its Wild: its own row from the next reel, the second row from its own.
        var wild = MomotaroSkills.Apply(Grid("9 9 9 9", "8 R3 8 K", "7 7 7 7", "6 6 6 6", "5 5 5 5", "4 4 4 4"), new Fixed());
        Assert.Equal([1, 2], Assert.Single(wild.Pheasants).Rows);
        Assert.Equal(5, wild.Multipliers[6]);
        Assert.Equal(5, wild.Multipliers[22]);
    }

    [Fact]
    public void Whoever_reaches_the_oni_king_strikes_it_and_a_pheasant_once_a_row()
    {
        // The King on reels 2-3 rows 1-2; Momotaro beside it, a monkey's Wild about it, the pheasant's Wild crossing both its rows.
        var grid = Grid("9 R3 9 9", "8 8 8 8", "7 JP JP 7", "6 JP JP K", "5 5 R2 5", "4 4 4 4");
        var deeds = MomotaroSkills.Apply(grid, new Fixed());
        Assert.Equal(
            ["K2:1", "K3:2", "K:1"],
            deeds.Attacks.Select(strike => $"{strike.Code}:{strike.Damage}").Order(StringComparer.Ordinal));
        Assert.Equal(4, deeds.Damage);
    }

    [Fact]
    public void The_kings_multiplier_follows_its_hearts_and_each_mark_adds_three_spins_once()
    {
        Assert.Equal([2, 2, 2, 2, 2, 5, 5, 5, 10, 10, 10], Enumerable.Range(0, 11).Reverse().Select(MomotaroGame.KingMultiplier));
        var free = Free(hearts: 7);
        var strike = Deeds(damage: 6);
        var step = MomotaroGame.FreeStep(Bet, PlayCommand.FreeSpin, free, strike, free.Free!.King);
        var shown = MomotaroGame.ReadShown(step.Shown);
        Assert.Equal((6, 10, 1), (shown.FreeSpinsWon, shown.KingMultiplier, shown.After.Free!.Hearts));
        Assert.Equal(3 - 1 + 6, shown.After.Free.Left);
        var again = MomotaroGame.FreeStep(Bet, PlayCommand.FreeSpin, shown.After with { Phase = MomotaroPhase.FreeGame }, Deeds(damage: 0), shown.After.Free.King);
        Assert.Equal(0, MomotaroGame.ReadShown(again.Shown).FreeSpinsWon);
    }

    [Fact]
    public void The_king_falling_pops_the_grand_and_ends_the_free_game_at_once()
    {
        var free = Free(hearts: 1);
        var step = MomotaroGame.FreeStep(Bet, PlayCommand.FreeSpin, free, Deeds(damage: 2), free.Free!.King);
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Null(step.Next);
        Assert.Equal(0, MomotaroGame.Read(step.State).Free!.Left);
    }

    /// <summary>The fall that crosses a mark of the hearts adds no spins: the game ends at once, and the frame tells no spins it never gives (fg, fta).</summary>
    [Fact]
    public void The_kings_fall_adds_no_spins_for_a_mark_its_blows_cross()
    {
        var free = Free(hearts: 3);
        free = free with { Free = free.Free! with { Marks = 1 } };
        var step = MomotaroGame.FreeStep(Bet, PlayCommand.FreeSpin, free, Deeds(damage: 3), free.Free!.King);
        var shown = MomotaroGame.ReadShown(step.Shown);
        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Equal((0, free.Free.Total, 0), (shown.FreeSpinsWon, shown.After.Free!.Total, shown.After.Free.Left));
    }

    [Fact]
    public void A_dog_of_a_free_spin_respins_it_spending_no_spin_the_king_standing()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(7);
        var free = Free(hearts: 8);
        var withDog = MomotaroGame.FreeStep(Bet, PlayCommand.FreeSpin, free, Deeds(damage: 0, dog: true), free.Free!.King);
        Assert.Equal(PlayCommand.Respin, withDog.Next);
        var held = MomotaroGame.Read(withDog.State);
        Assert.Null(game.Advance(withDog.State, PlayCommand.FreeSpin, 0, random));
        var respun = game.Advance(withDog.State, PlayCommand.Respin, 0, random)!;
        var after = MomotaroGame.Read(respun.State);
        Assert.Equal((held.Free!.Left, held.Free.King), (after.Free!.Left, after.Free.King));
        Assert.NotEqual(PlayCommand.Respin, respun.Next);
        Assert.Null(MomotaroGame.ReadShown(respun.Shown).KingBefore);
    }

    /// <summary>
    /// A respin keeps Momotaro, the Oni standing and the King where they are — the client turns those cells at once, without their fall (CHC:660)
    /// — and draws every other cell again, a dog's among them, with no dog (MO1): in the paid game and in the free game alike.
    /// </summary>
    [Fact]
    public void A_respin_holds_momotaro_the_oni_and_the_king_and_draws_every_other_cell_again_with_no_dog()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(13);
        var paidGrid = Grid("K 9 8 7", "2 8 7 6", "3 K1 6 5", "4 5 R4 6", "4 5 6 7", "5 6 7 8");
        var paid = new MomotaroSession(Bet.BetLevel, MomotaroPhase.Respin, 0, paidGrid, paidGrid, null, 1, 0, false);
        var freeGrid = Grid("2 9 8 7", "3 K 7 6", "4 JP JP 5", "5 JP JP 4", "6 K1 R4 3", "7 6 5 2");
        var free = Free(hearts: 8) with { Phase = MomotaroPhase.Respin, Matrix = freeGrid, Respins = 1 };
        var redrawn = 0;
        foreach (var (session, held) in new[] { (paid, new[] { 0, 14 }), (free, new[] { 5, 9, 10, 13, 14, 18 }) })
        {
            for (var at = 0; at < 60; at++)
            {
                var step = game.Advance(Write(session), PlayCommand.Respin, 0, random)!;
                var drawn = MomotaroGame.ReadShown(step.Shown).Deeds.Drawn;
                Assert.All(held, cell => Assert.Equal(session.Matrix[cell], drawn[cell]));
                Assert.DoesNotContain(drawn, MomotaroSymbols.IsDog);
                redrawn += Enumerable.Range(0, drawn.Count).Count(cell => !held.Contains(cell) && drawn[cell] != session.Matrix[cell]);
            }
        }

        // A respin that drew nothing again would hold the whole grid: it does not.
        Assert.True(redrawn > 1_000, $"{redrawn} cells drawn again");
    }

    [Fact]
    public void A_free_spin_jumps_the_king_off_its_soldiers_and_summons_only_below_six_hearts()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(8);
        for (var at = 0; at < 200; at++)
        {
            var hearts = at % 2 == 0 ? 8 : 4;
            var session = Free(hearts, played: 1, soldiers: [0, 23]);
            var step = game.Advance(Write(session), PlayCommand.FreeSpin, 0, random)!;
            var shown = MomotaroGame.ReadShown(step.Shown);
            var king = MomotaroGame.KingOf(shown.Deeds.Drawn)!;
            Assert.DoesNotContain(king.Cells, cell => cell is 0 or 23);
            Assert.Equal((Oni, Oni), (shown.Deeds.Drawn[0], shown.Deeds.Drawn[23]));
            var drawnOni = shown.Deeds.Drawn.Count(symbol => symbol == Oni);
            Assert.True(hearts < 6 ? drawnOni is 3 or 4 : drawnOni == 2, $"{hearts} hearts, {drawnOni} Oni");
        }
    }

    [Fact]
    public void A_free_game_order_fills_the_bar_with_the_oni_it_lacks_and_waits_until_it_is_full()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(9);
        var bar = 0;
        var spins = 0;
        Cc30SlotStep step;
        do
        {
            step = game.Spin(Bet, Carries(bar), Levers(MomotaroOrders.FreeGame), random);
            var shown = MomotaroGame.ReadShown(step.Shown);
            Assert.Equal(OutcomeSource.Forced, step.Source);
            Assert.False(shown.Deeds.HasDog);
            bar = MomotaroGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [9] = step.Carry! }), 9).Progress;
            spins++;
            Assert.Equal(bar != 0, step.OrderWaits);
        }
        while (step.OrderWaits);

        // 0 + 4 + 4 + 2: the third spin fills it and opens the free game; the bar back at 0.
        Assert.Equal((3, 0, PlayCommand.FreeSpin), (spins, bar, step.Next!.Value));
        Assert.Equal(MomotaroGame.FreeSpins, MomotaroGame.ReadShown(step.Shown).FreeSpinsWon);
    }

    [Fact]
    public void A_free_game_order_with_the_grand_fells_the_king_in_its_free_game()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(10);
        for (var at = 0; at < 50; at++)
        {
            var step = game.Spin(Bet, Carries(9), Levers(MomotaroOrders.FreeGame, JackpotTier.Grand), random);
            Assert.True(MomotaroGame.Read(step.State).Free!.Jackpot);
            var pops = 0;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                pops += step.Pop is null ? 0 : 1;
            }

            Assert.Equal(1, pops);
        }
    }

    [Fact]
    public void A_dog_order_respins_and_nothing_and_the_auto_lose_pay_slay_and_open_nothing()
    {
        var game = new MomotaroGame();
        var random = new Xoshiro(11);
        for (var at = 0; at < 200; at++)
        {
            var dog = game.Spin(Bet, Cc30SlotCarries.None, Levers(MomotaroOrders.Dog), random);
            Assert.Equal(PlayCommand.Respin, dog.Next);
            foreach (var (step, source) in new[]
            {
                (game.Spin(Bet, Cc30SlotCarries.None, Levers(MomotaroOrders.Nothing), random), OutcomeSource.Forced),
                (game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random), OutcomeSource.AutoLose),
            })
            {
                var shown = MomotaroGame.ReadShown(step.Shown);
                Assert.Equal((source, 0L, (PlayCommand?)null, (string?)null), (step.Source, step.Won, step.Next, step.Carry));
                Assert.Equal(0, shown.Deeds.Slain);
                Assert.False(shown.Deeds.HasDog);
            }
        }
    }

    [Fact]
    public void Each_order_fits_what_it_names_and_a_command_out_of_turn_is_none()
    {
        var game = new MomotaroGame();
        Assert.True(game.Fits(new Cc30SlotOrder(MomotaroOrders.FreeGame, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(MomotaroOrders.FreeGame, JackpotTier.Major), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(MomotaroOrders.Dog, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(MomotaroOrders.Dog, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(4, null), Bet));

        var random = new Xoshiro(12);
        var paid = game.Spin(Bet, Cc30SlotCarries.None, Levers(MomotaroOrders.Nothing), random);
        Assert.Null(game.Advance(paid.State, PlayCommand.Respin, 0, random));
        var dog = game.Spin(Bet, Cc30SlotCarries.None, Levers(MomotaroOrders.Dog), random);
        Assert.Null(game.Advance(dog.State, PlayCommand.FreeSpin, 0, random));
        Assert.Null(game.Advance(dog.State, PlayCommand.Respin, 1, random));
    }

    private static int[] Pays(MomotaroSymbol symbol) => [.. Enumerable.Range(3, 4).Select(count => MomotaroSymbols.PayOf(symbol, count))];

    private static Cc30SlotLevers Levers(short kind, JackpotTier? tier = null) => new(new Cc30SlotOrder(kind, tier), 0);

    private static Cc30SlotCarries Carries(int bar) => new(new Dictionary<int, string> { [9] = MomotaroGame.Write(new MomotaroCarry(bar)) });

    // A grid by its reels, each top to bottom.
    private static MomotaroSymbol[] Grid(params string[] reels) => [.. reels.SelectMany(reel => reel.Split(' ')).Select(MomotaroSymbols.Of)];

    // A free game at the start of a spin: the King at its start, so many hearts.
    private static MomotaroSession Free(int hearts, int played = 2, IReadOnlyList<int>? soldiers = null) =>
        new(9, MomotaroPhase.FreeGame, MomotaroGame.FullBar, Grid("2 9 8 7", "2 9 8 7", "3 JP JP 6", "3 JP JP 6", "4 5 6 7", "4 5 6 7"), Grid("2 3 4 5", "6 7 8 9", "2 3 4 5", "6 7 8 9", "2 3 4 5", "6 7 8 9"),
            new MomotaroFree(3, MomotaroGame.FreeSpins, played, MomotaroKing.Starting, hearts, 0, soldiers ?? [], 0, 0, 0, 0, false), 0, 0, false);

    // The deeds of a grid with the King at its start and nothing that pays, striking so hard (a dog on it if asked).
    private static MomotaroDeeds Deeds(int damage, bool dog = false)
    {
        var grid = Grid("2 9 8 7", "3 8 7 6", "4 JP JP 5", "5 JP JP 4", "6 5 4 3", "7 6 5 2");
        if (dog)
        {
            grid[0] = Dog;
        }

        return new MomotaroDeeds(grid, grid, [], [], [], new Dictionary<int, int>(), damage == 0 ? [] : [new KingStrike("K", damage)], 0);
    }

    private static string Write(MomotaroSession session) => System.Text.Json.JsonSerializer.Serialize(session);

    /// <summary>Every draw the same: a plain monkey reaches right and turns every plain cell to the armor; a pheasant reaches right, its Wild's second row below.</summary>
    private sealed class Fixed : IMomotaroChoices
    {
        public MomotaroSide MonkeySide(int cell) => MomotaroSide.Right;

        public MomotaroSymbol MonkeyKind(int cell) => Armor;

        public bool MonkeyTurns(int cell, int target) => true;

        public MomotaroSide PheasantSide(int cell) => MomotaroSide.Right;

        public int PheasantSecondRow(int cell, IReadOnlyList<int> rows) => rows.Max();
    }
}
