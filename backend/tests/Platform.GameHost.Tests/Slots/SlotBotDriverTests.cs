using Games.Slots;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Slots.Bots;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The mini slots' bots on real PostgreSQL (docs/THIET-KE-MINI-SLOT.md §12), tick by tick on a clock of the test's: bots of the
/// reserve spin only the games whose bots are on, each spin putting the plan's share in its jackpot with the books unchanged;
/// nothing spins with public sign-up open; one driver of a database spins while another waits for its lock; a bot never pops,
/// an operator's order for it waiting untouched; and a pool the plan refuses stops no other.
/// </summary>
public sealed class SlotBotDriverTests(PostgresFixture fixture) : IAsyncDisposable
{
    private const long Funds = 50_000_000;

    private readonly List<NpgsqlDataSource> _lockSources = [];

    /// <summary>21:30 in Hồ Chí Minh City: the whole of the day's curve.</summary>
    private static readonly DateTimeOffset Peak = new(2026, 11, 5, 21, 30, 0, TimeSpan.FromHours(7));

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bots_spin_only_the_games_whose_bots_are_on_each_spin_growing_its_jackpot_by_the_plan()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        for (var i = 0; i < 4; i++)
        {
            await world.BotAsync(Funds, Ct);
        }

        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        await world.SetBotsAsync(KimCuongClassicMachine.Gid, enabled: false, Ct);
        var books = await world.BooksAsync();
        var clock = new FakeTimeProvider(Peak);
        await using var driver = Driver(world, clock, SlotWorld.SignUpClosed, seed: 7);

        // Fifteen minutes at the peak: some 22 spins at 100, 10 at 1,000 and 4 at 10,000.
        var spun = await TickAsync(driver, clock, 900);

        Assert.InRange(spun, 15, 70);
        Assert.Equal(spun, await world.SpinCountAsync());
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE game_id <> {MiniPokerMachine.Gid}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin AS s JOIN identity.player AS p ON p.id = s.player_id WHERE p.kind <> 2"));

        // Each stake's share is the plan's, and each jackpot holds what its spins left in it, to the coin.
        var peak = SlotBotPlan.PeakSecondsADay(Calendar.TimeZone);
        var machine = SlotMachines.Of(MiniPokerMachine.Gid)!;
        foreach (var stake in machine.Stakes)
        {
            var plan = SlotBotPlan.For(machine, stake, 5_000 * stake, peak);
            Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE stake = {stake} AND contribution <> {plan.Contribution}"));
            var left = await db.ScalarAsync<long>($"SELECT coalesce(sum(contribution + top_up - jackpot_won), 0)::bigint FROM game.slot_spin WHERE stake = {stake}");
            Assert.Equal(left, await world.PoolAsync(MiniPokerMachine.Gid, stake, Ct));
        }

        Assert.Equal(Funds, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    /// <summary>
    /// Bots run low are topped up from the coin issuance when the reserve is read (docs/THIET-KE-SLOT-LON.md §19.2, the owner's default
    /// A): to <see cref="SlotBotDriver.RefillTo"/>, once a bot a minute under a key of the slots' own, the books unchanged; then they
    /// spin a big slot on every line.
    /// </summary>
    [Fact]
    public async Task Bots_run_low_are_topped_up_from_the_coin_issuance_then_spin_a_big_slot_on_every_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.OpenAsync(ThanTaiClassicMachine.Gid, Ct);
        var bots = new List<Platform.Ledger.Tests.TaiXiu.TestPlayer>();
        for (var i = 0; i < 3; i++)
        {
            bots.Add(await world.BotAsync(1_000_000, Ct));
        }

        // Above the floor by more than two minutes of spins can take (40 × 250,000 at the most): at exactly the floor its first lost spin
        // would bring it under, and the next read would refill it as it should — a fourth refill, as the grids fall (a CSPRNG's).
        var rich = await world.BotAsync(SlotBotDriver.RefillFloor + 20_000_000, Ct);
        await world.SetBotsAsync(ThanTaiClassicMachine.Gid, enabled: true, Ct);
        var books = await world.BooksAsync();
        var issued = await db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.CoinIssuance}");
        var clock = new FakeTimeProvider(Peak);
        await using var driver = Driver(world, clock, SlotWorld.SignUpClosed, seed: 11, fund: new BotFund(db.Ledger, NullLogger<BotFund>.Instance));

        var spun = await TickAsync(driver, clock, 120);

        Assert.InRange(spun, 1, 40);
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'bot-refill:%:slot-%'"));
        Assert.Equal(issued - (3 * (SlotBotDriver.RefillTo - 1_000_000)), await db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.CoinIssuance}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'bot-refill:{rich.Id}:%'"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE game_id <> {ThanTaiClassicMachine.Gid} OR total_bet <> stake * 25 OR free_spins_won > 0 OR jackpot_won > 0"));
        foreach (var bot in bots)
        {
            Assert.InRange(await world.Players.BalanceAsync(bot.Main, Ct), SlotBotDriver.RefillFloor, SlotBotDriver.RefillTo * 2);
        }

        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task Bots_run_low_are_left_as_they_are_while_only_the_mini_slots_bots_are_on()
    {
        // The refill is for the big slots' bots, which give up their free spins (§19.2): with the mini slots' alone, as on prod before
        // them, the reserve is not touched — the deploy changes nothing until a big slot's bots are turned on.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        for (var i = 0; i < 3; i++)
        {
            await world.BotAsync(1_000_000, Ct);
        }

        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        var books = await world.BooksAsync();
        var clock = new FakeTimeProvider(Peak);
        await using var driver = Driver(world, clock, SlotWorld.SignUpClosed, seed: 1, EverySecond(), fund: new BotFund(db.Ledger, NullLogger<BotFund>.Instance));

        var spun = await TickAsync(driver, clock, 90);

        Assert.InRange(spun, 60, 90);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'bot-refill:%'"));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task Nothing_spins_with_public_sign_up_open_nor_for_a_game_whose_bots_are_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.BotAsync(Funds, Ct);
        var clock = new FakeTimeProvider(Peak);

        // Every spin at every tick, were it allowed.
        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        var open = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        await using (var lab = Driver(world, clock, open, seed: 1, EverySecond()))
        {
            Assert.Equal(0, await TickAsync(lab, clock, 60));
        }

        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: false, Ct);
        await using (var off = Driver(world, clock, SlotWorld.SignUpClosed, seed: 1, EverySecond()))
        {
            Assert.Equal(0, await TickAsync(off, clock, 60));
        }

        Assert.Equal(0L, await world.SpinCountAsync());
    }

    [Fact]
    public async Task One_driver_of_a_database_spins_the_other_waits_and_takes_over_when_it_lets_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        await world.BotAsync(Funds, Ct);
        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        var clock = new FakeTimeProvider(Peak);
        var first = Driver(world, clock, SlotWorld.SignUpClosed, seed: 1, EverySecond());
        await using var second = Driver(world, clock, SlotWorld.SignUpClosed, seed: 2, EverySecond());

        var spun = 0;
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(SlotBotDriver.Tick);
            spun += await first.TickAsync(Ct);
            spun += await second.TickAsync(Ct);
        }

        Assert.Equal(10, spun);
        Assert.True(first.HoldsTheLock);
        Assert.False(second.HoldsTheLock);

        // The first host stops and lets go: the second asks again within its period, and spins from then on.
        await first.DisposeAsync();
        var after = await TickAsync(second, clock, 16);
        Assert.InRange(after, 1, 16);
        Assert.True(second.HoldsTheLock);
        Assert.Equal(10L + after, await world.SpinCountAsync());
    }

    [Fact]
    public async Task A_bot_never_pops_and_an_operator_s_order_for_it_waits_untouched()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var bot = await world.BotAsync(Funds, Ct);
        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        await world.OrderAsync(bot, MiniPokerMachine.Gid, null, Ct);
        var books = await world.BooksAsync();
        var clock = new FakeTimeProvider(Peak);
        await using var driver = Driver(world, clock, SlotWorld.SignUpClosed, seed: 3, EverySecond());

        Assert.Equal(5, await TickAsync(driver, clock, 5));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE jackpot_won > 0 OR outcome_from = 2"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {bot.Id} AND status = 1"));
        Assert.Equal(500_000 + (5 * 11), await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        var paid = await db.ScalarAsync<long>("SELECT sum(won + jackpot_won - total_bet)::bigint FROM game.slot_spin");
        Assert.Equal(Funds + paid, await world.Players.BalanceAsync(bot.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_pool_the_plan_refuses_is_left_alone_and_the_others_are_spun_all_the_same()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        for (var i = 0; i < 4; i++)
        {
            await world.BotAsync(Funds, Ct);
        }

        // A seed too large for a 10,000 bet to grow by 3% a day: its plan would need more than the bet.
        await using (var seed = db.Admin.CreateCommand($"UPDATE game.slot_pool SET seed = 100000000 WHERE game_id = {MiniPokerMachine.Gid} AND stake = 10000"))
        {
            Assert.Equal(1, await seed.ExecuteNonQueryAsync(Ct));
        }

        await world.SetBotsAsync(MiniPokerMachine.Gid, enabled: true, Ct);
        var clock = new FakeTimeProvider(Peak);
        await using var driver = Driver(world, clock, SlotWorld.SignUpClosed, seed: 11);

        var spun = await TickAsync(driver, clock, 900);

        Assert.InRange(spun, 10, 70);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE stake = 10000"));
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE stake = 100") > 0);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var source in _lockSources)
        {
            await source.DisposeAsync();
        }
    }

    /// <summary>A plan of Mini Poker at 100 alone, a spin at every second of the peak.</summary>
    private static IReadOnlyList<SlotBotPool> EverySecond() =>
        [new SlotBotPool(MiniPokerMachine.Gid, 100, [0], 100, TimeSpan.FromSeconds(1), 11)];

    /// <summary>A driver as the host builds it: the lock on a source of no pool, so letting a driver go lets its lock go.</summary>
    private SlotBotDriver Driver(SlotWorld world, TimeProvider clock, IConfiguration configuration, int seed, IReadOnlyList<SlotBotPool>? plan = null, BotFund? fund = null)
    {
        var lockSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(world.Db.AppConnectionString) { Pooling = false }.ConnectionString);
        _lockSources.Add(lockSource);
        return new(
            world.Store,
            new CardBotReserveStore(world.Db.App, TimeProvider.System),
            world.Db.App,
            lockSource,
            Calendar,
            clock,
            new SeededRandom(seed),
            configuration,
            NullLogger<SlotBotDriver>.Instance,
            plan,
            fund);
    }

    private static async Task<int> TickAsync(SlotBotDriver driver, FakeTimeProvider clock, int ticks)
    {
        var spun = 0;
        for (var i = 0; i < ticks; i++)
        {
            clock.Advance(SlotBotDriver.Tick);
            spun += await driver.TickAsync(Ct);
        }

        return spun;
    }

    private sealed class SeededRandom(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}
