using Games.Slots;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A bot's spin (docs/THIET-KE-MINI-SLOT.md §12) on real PostgreSQL through the RUNTIME role: its terms put their share in the
/// jackpot and pop it, out of what the house keeps; no player who is not a bot gets them, nor any spin while public sign-up
/// is open; terms outside the bet are refused; and the same request with other terms is a conflict, never the first spin.
/// </summary>
public sealed class SlotBotSpinTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bot_s_spin_puts_its_share_in_the_jackpot_out_of_the_house_s_part()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);

        // Not a pop: the operator's levers apply to a bot's spin as to any, so it lays a hand that pays nothing.
        await world.OrderAsync(bot, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        var taken = (await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: false), Ct)).Taken!;

        Assert.Equal(0, taken.Paid);
        Assert.Equal(Funds - 100, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(500_000 + 11, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(11L, await db.ScalarAsync<long>($"SELECT contribution FROM game.slot_spin WHERE id = {taken.SpinId}"));
        // The bet less the bot's share, less the seed the first spin brings.
        Assert.Equal(house + 100 - 11 - 500_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_bot_s_pop_pays_the_pool_and_its_share_leaves_the_seed_and_consumes_no_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        await world.OrderAsync(bot, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: false), Ct);
        var books = await world.BooksAsync();

        // An operator's order for the bot waits through its pop, and is its next spin's.
        await world.OrderAsync(bot, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);
        var balance = await world.Players.BalanceAsync(bot.Main, Ct);
        var popped = (await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: true), Ct)).Taken!;

        Assert.True(popped.Jackpot);
        Assert.Equal(500_011 + 11, popped.JackpotWon);
        Assert.Equal(balance - 100 + popped.Paid, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(500_000, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT outcome_from::bigint FROM game.slot_spin WHERE id = {popped.SpinId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {bot.Id} AND status = 1"));

        var queens = (await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: false), Ct)).Taken!;
        Assert.Equal(SlotWorld.QueensHand, queens.Symbols);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {bot.Id} AND status = 1"));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_player_who_is_no_bot_gets_no_bot_s_terms_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        foreach (var pop in new[] { false, true })
        {
            var result = await world.Store.SpinAsync(Order(await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 100, pop), Ct);
            Assert.Equal(SlotSpinRefusal.NotAllowed, result.Refusal);
        }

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

        var result = await store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: true), Ct);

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

        var result = await world.Store.SpinAsync(Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), contribution, pop: false), Ct);

        Assert.Equal(SlotSpinRefusal.InvalidBet, result.Refusal);
        await AssertNothingAsync(world, bot);
    }

    [Fact]
    public async Task The_same_request_with_other_terms_is_a_conflict_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        var order = Order(await world.SpinOrderAsync(bot, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), 11, pop: false);
        await world.Store.SpinAsync(order, Ct);
        var balance = await world.Players.BalanceAsync(bot.Main, Ct);
        var pool = await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Bot = new SlotBotTerms(12, false) }, Ct));
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Bot = new SlotBotTerms(11, true) }, Ct));
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Bot = null }, Ct));

        Assert.Equal(balance, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(pool, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
    }

    private static SlotSpinOrder Order(SlotSpinOrder order, long contribution, bool pop) => order with { Bot = new SlotBotTerms(contribution, pop) };

    private static async Task AssertNothingAsync(SlotWorld world, TestPlayer player)
    {
        Assert.Equal(Funds, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(0L, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
    }
}
