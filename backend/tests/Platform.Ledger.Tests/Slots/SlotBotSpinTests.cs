using Games.Slots;
using Games.Slots.Avenger;
using Games.Slots.HaiTac;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai;
using Games.Slots.ThanTai.Classic;
using Games.Slots.ThuyCung;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A bot's spin (docs/THIET-KE-MINI-SLOT.md §12) on real PostgreSQL through the RUNTIME role: its terms put their share in the
/// jackpot out of what the house keeps, and it never pops (owner, 2026-11-05: "Không cho bot nổ luôn") — a draw that would pop
/// is drawn again, and an operator's order is never a bot's; no player who is not a bot gets its terms, nor any spin while
/// public sign-up is open; terms outside the bet are refused; and the same request with other terms is a conflict.
/// </summary>
public sealed class SlotBotSpinTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    /// <summary>9-10-J-Q-K of clubs: a straight flush with a J, Mini Poker's pop.</summary>
    private static readonly short[] PopHand = [33, 37, 41, 45, 49];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bot_s_spin_puts_its_share_in_the_jackpot_out_of_the_house_s_part()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);

        // The game's auto-lose is a bot's too: every spin pays nothing.
        await world.SetAutoLoseAsync(MiniPokerMachine.Gid, 10_000, Ct);
        var taken = (await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11), Ct)).Taken!;

        Assert.Equal(0, taken.Paid);
        Assert.Equal(Funds - 100, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(500_000 + 11, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(11L, await db.ScalarAsync<long>($"SELECT contribution FROM game.slot_spin WHERE id = {taken.SpinId}"));
        // The bet less the bot's share, less the seed the first spin brings.
        Assert.Equal(house + 100 - 11 - 500_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_bot_never_pops_a_draw_that_would_pop_is_drawn_again_and_no_order_is_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();

        // The rig draws the pop: a player's spin of it pops.
        var rigged = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new PopFirst(), SlotWorld.SignUpClosed);
        var popped = (await rigged.SpinAsync(await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), Ct)).Taken!;
        Assert.Equal(PopHand, popped.Symbols);
        Assert.True(popped.Jackpot);
        var pool = await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct);

        // A bot's spin of the same draw is drawn again: a hand of its own, no pop, its share in the jackpot.
        var drawnAgain = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new PopFirst(), SlotWorld.SignUpClosed);
        var spun = (await drawnAgain.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11), Ct)).Taken!;
        Assert.NotEqual(PopHand, spun.Symbols);
        Assert.False(spun.Jackpot);
        Assert.Equal(0L, spun.JackpotWon);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT outcome_from::bigint FROM game.slot_spin WHERE id = {spun.SpinId}"));
        Assert.Equal(pool + 11, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));

        // An order for the bot (written past the admin's function, which refuses a bot) is never its own: it waits.
        await world.OrderAsync(bot, MiniPokerMachine.Gid, null, Ct);
        for (var i = 0; i < 3; i++)
        {
            var next = (await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11), Ct)).Taken!;
            Assert.False(next.Jackpot);
            Assert.NotEqual(2L, await db.ScalarAsync<long>($"SELECT outcome_from::bigint FROM game.slot_spin WHERE id = {next.SpinId}"));
        }

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {bot.Id} AND status = 1"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin AS s JOIN identity.player AS p ON p.id = s.player_id WHERE p.kind = 2 AND s.jackpot_won > 0"));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_player_who_is_no_bot_gets_no_bot_s_terms_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var result = await world.Store.SpinAsync(Order(await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 100), Ct);
        Assert.Equal(SlotSpinRefusal.NotAllowed, result.Refusal);

        await AssertNothingAsync(world, player);
    }

    [Fact]
    public async Task With_public_sign_up_open_a_bot_s_terms_are_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var open = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, new CryptoRandomSource(), open);

        var result = await store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11), Ct);

        Assert.Equal(SlotSpinRefusal.NotAllowed, result.Refusal);
        await AssertNothingAsync(world, bot);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(101L)]
    public async Task A_share_outside_the_bet_is_refused_and_nothing_is_written(long contribution)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);

        var result = await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), contribution), Ct);

        Assert.Equal(SlotSpinRefusal.InvalidBet, result.Refusal);
        await AssertNothingAsync(world, bot);
    }

    [Fact]
    public async Task The_same_request_with_other_terms_is_a_conflict_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var order = Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11);
        await world.Store.SpinAsync(order, Ct);
        var balance = await world.Players.BalanceAsync(bot.Main, Ct);
        var pool = await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Bot = new SlotBotTerms(12) }, Ct));
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Bot = null }, Ct));

        Assert.Equal(balance, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(pool, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
    }

    /// <summary>
    /// A big slot's bot (docs/THIET-KE-SLOT-LON.md §19, BS3) keeps nothing between its spins: a draw that would award free spins is
    /// drawn again, as one that would pop is; a bonus round, which ends inside the spin and is the house's to pay, is its own.
    /// </summary>
    [Fact]
    public async Task A_bot_on_a_big_slot_keeps_no_free_spins_and_never_pops_a_bonus_round_is_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(ThanTaiClassicMachine.Gid, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var machine = SlotMachines.Of(ThanTaiClassicMachine.Gid)!;
        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];

        // Three grids laid in turn: three scatters (free spins), a pop, three bonus symbols. The first two are drawn again.
        var pop = machine.DrawJackpot(new CryptoRandomSource(), lines).ToArray();
        Assert.True(machine.Evaluate(FreeSpinGrid, 100, lines).FreeSpins > 0);
        Assert.True(machine.Evaluate(pop, 100, lines).Jackpot);
        var bonus = machine.Evaluate(BonusGrid, 100, lines);
        Assert.True(bonus is { OpensBonus: true, FreeSpins: 0, Jackpot: false });
        var rig = new LaidThenDrawn();
        rig.Lay(ThanTaiClassicMachine.Reel, FreeSpinGrid);
        rig.Lay(ThanTaiClassicMachine.Reel, pop);
        rig.Lay(ThanTaiClassicMachine.Reel, BonusGrid);
        var store = new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, rig, SlotWorld.SignUpClosed);

        var spun = (await store.SpinAsync(Order(await world.SpinOrderAsync(bot, ThanTaiClassicMachine.Gid, 100, lines, Ct), 11), Ct)).Taken!;

        Assert.Equal(0, rig.Left);
        Assert.Equal(BonusGrid, spun.Symbols);
        Assert.Equal((0, 0L, false), (spun.FreeSpinsWon, spun.JackpotWon, spun.Free));
        Assert.NotNull(spun.Bonus);
        Assert.True(spun.BonusWon > 0);
        Assert.Equal(Funds - 2_500 + spun.Paid, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(500_000 + 11, await world.PoolAsync(ThanTaiClassicMachine.Gid, 100, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_free_spin WHERE player_id = {bot.Id}"));
        Assert.Equal(books, await world.BooksAsync());
    }

    /// <summary>Every big slot takes a bot's spin of every line at each of its stakes: its share in the jackpot, nothing kept (BS1).</summary>
    [Theory]
    [InlineData(ThanTaiClassicMachine.Gid)]
    [InlineData(ThuyCungMachine.Gid)]
    [InlineData(AvengerMachine.Gid)]
    [InlineData(HaiTacMachine.Gid)]
    public async Task Every_big_slot_takes_a_bot_s_spin_of_every_line_at_each_stake(short game)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(game, Ct);
        var bot = await world.BotAsync(Funds * 100, Ct);
        var books = await world.BooksAsync();
        var machine = SlotMachines.Of(game)!;
        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];

        foreach (var stake in machine.Stakes)
        {
            var result = await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, game, stake, lines, Ct), stake), Ct);

            var taken = Assert.IsType<SlotSpinTaken>(result.Taken);
            Assert.Equal((stake * lines.Length, 0, false), (taken.TotalBet, taken.FreeSpinsWon, taken.Jackpot));
            Assert.Equal(5_000 * stake + stake, await world.PoolAsync(game, stake, Ct));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_free_spin WHERE player_id = {bot.Id}"));
        Assert.Equal(books, await world.BooksAsync());
    }

    private static SlotSpinOrder Order(SlotSpinOrder order, long contribution) => order with { Bot = new SlotBotTerms(contribution) };

    private static async Task AssertNothingAsync(SlotWorld world, TestPlayer player)
    {
        Assert.Equal(Funds, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(0L, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
    }

    /// <summary>Thần Tài, row by row as sbs runs: three scatters on the bottom row, no bonus symbol.</summary>
    private static readonly short[] FreeSpinGrid =
    [
        ThanTaiGrid.Scatter, ThanTaiGrid.Ace, ThanTaiGrid.Scatter, ThanTaiGrid.King, ThanTaiGrid.Scatter,
        ThanTaiGrid.Queen, ThanTaiGrid.Jack, ThanTaiGrid.Ace, ThanTaiGrid.Queen, ThanTaiGrid.King,
        ThanTaiGrid.King, ThanTaiGrid.Queen, ThanTaiGrid.Jack, ThanTaiGrid.Ace, ThanTaiGrid.Jack,
    ];

    /// <summary>Thần Tài: three bonus symbols on the bottom row, no scatter.</summary>
    private static readonly short[] BonusGrid =
    [
        ThanTaiGrid.LuckyCat, ThanTaiGrid.Ace, ThanTaiGrid.LuckyCat, ThanTaiGrid.King, ThanTaiGrid.LuckyCat,
        ThanTaiGrid.Queen, ThanTaiGrid.Jack, ThanTaiGrid.Ace, ThanTaiGrid.Queen, ThanTaiGrid.King,
        ThanTaiGrid.King, ThanTaiGrid.Queen, ThanTaiGrid.Jack, ThanTaiGrid.Ace, ThanTaiGrid.Jack,
    ];

    /// <summary>
    /// The draws of laid grids first, cell by cell as <see cref="LineGrid.Draw"/> takes them (row by row): each the place of its
    /// symbol in its reel's table; then the crypto's (a bonus round's picks). Tests only.
    /// </summary>
    private sealed class LaidThenDrawn : IRandomSource
    {
        private readonly Queue<int> _draws = new();
        private readonly CryptoRandomSource _rest = new();

        public int Left => _draws.Count;

        public void Lay(WeightedSymbols reel, IReadOnlyList<short> grid)
        {
            foreach (var symbol in grid)
            {
                var index = 0;
                foreach (var (each, weight) in reel.Weights)
                {
                    if (each == symbol)
                    {
                        break;
                    }

                    index += weight;
                }

                _draws.Enqueue(index);
            }
        }

        public int NextBelow(int exclusiveMax) => _draws.TryDequeue(out var draw) ? draw : _rest.NextBelow(exclusiveMax);
    }

    /// <summary>
    /// Deals the pop first: Mini Poker deals card i as deck[i + pick] of a partial shuffle (MiniPokerMachine.Draw), so these
    /// picks deal 33, 37, 41, 45, 49 from a fresh deck. Every draw after them is the crypto's. Tests only.
    /// </summary>
    private sealed class PopFirst : IRandomSource
    {
        private readonly Queue<int> _picks = new([33, 36, 39, 42, 45]);
        private readonly CryptoRandomSource _rest = new();

        public int NextBelow(int exclusiveMax) => _picks.TryDequeue(out var pick) ? pick : _rest.NextBelow(exclusiveMax);
    }
}
