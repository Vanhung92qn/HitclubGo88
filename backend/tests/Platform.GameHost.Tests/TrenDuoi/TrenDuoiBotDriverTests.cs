using Games.TrenDuoi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.TrenDuoi.Bots;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.TrenDuoi;

namespace Platform.GameHost.Tests.TrenDuoi;

/// <summary>
/// Trên Dưới's bots on real PostgreSQL (docs/THIET-KE-TREN-DUOI.md §16), on the real clock with a quick pace: bots of the reserve
/// play whole sessions when the switch is on, each growing its jackpot by the stake's share with the books whole; nothing plays
/// with public sign-up open or the switch off; an admin's pop order is carried out by a bot that pops the jackpot; one driver
/// of a database plays while another waits for its lock.
/// </summary>
public sealed class TrenDuoiBotDriverTests(PostgresFixture fixture) : IAsyncDisposable
{
    private const long Funds = 50_000_000;
    private const long Stake = 1_000;
    private const long Seed = 20_000;
    private const long Contribution = 10;

    private static readonly IConfiguration SignUpClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private static readonly IConfiguration SignUpOpen = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" })
        .Build();

    /// <summary>A bot thinks 10 to 30 ms: the sessions of a test are over in a moment.</summary>
    private static readonly TrenDuoiBotTimings Quick = new(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(30), 6);

    /// <summary>The stake of 1,000 alone, a session at every tick whatever the hour.</summary>
    private static readonly IReadOnlyList<TrenDuoiBotPool> EveryTick = [new TrenDuoiBotPool(Stake, TimeSpan.FromMilliseconds(1))];

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private readonly List<NpgsqlDataSource> _lockSources = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bots_play_whole_sessions_when_on_each_growing_its_jackpot_and_the_books_stay_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        for (var i = 0; i < 4; i++)
        {
            await BotAsync(world);
        }

        var person = await world.Players.PlayerAsync(Funds, Ct);
        await SetBotsAsync(db, true);
        var books = await BooksAsync(db);
        await using var driver = Driver(world, SignUpClosed, EveryTick);

        var started = 0;
        for (var i = 0; i < 8; i++)
        {
            started += await driver.TickAsync(Ct);
            await driver.WhenIdleAsync();
        }

        Assert.InRange(started, 6, 8);
        Assert.Equal(started, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session WHERE status = 1"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session AS s JOIN identity.player AS p ON p.id = s.player_id WHERE p.kind <> 2"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_step WHERE steered"));
        Assert.Equal(Seed + (started * Contribution), await world.PoolAsync(Stake, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(short)Platform.Core.Ledger.AccountKind.TrenDuoiSessionEscrow}"));
        Assert.Equal(Funds, await world.MainAsync(person, Ct));
        Assert.Equal(books, await BooksAsync(db));
    }

    [Fact]
    public async Task Nothing_plays_with_public_sign_up_open_nor_with_the_bots_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await BotAsync(world);
        await SetBotsAsync(db, true);
        await db.ScalarAsync<long>($"SELECT game.admin_order_trenduoi_pop({Stake}, 'admin:tests')");

        await using (var lab = Driver(world, SignUpOpen, EveryTick))
        {
            Assert.Equal(0, await lab.TickAsync(Ct));
            Assert.False(lab.HoldsTheLock);
        }

        await SetBotsAsync(db, false);
        await using (var off = Driver(world, SignUpClosed, EveryTick))
        {
            Assert.Equal(0, await off.TickAsync(Ct));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_pop_order WHERE status = 1"));
    }

    [Fact]
    public async Task An_admins_pop_order_is_carried_out_by_a_bot_that_pops_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        await SetBotsAsync(db, true);
        var order = await db.ScalarAsync<long>($"SELECT game.admin_order_trenduoi_pop({Stake}, 'admin:tests')");
        var books = await BooksAsync(db);
        await using var driver = Driver(world, SignUpClosed, []);

        Assert.Equal(1, await driver.TickAsync(Ct));
        await driver.WhenIdleAsync();

        var session = await db.ScalarAsync<long>($"SELECT session_id FROM game.trenduoi_pop_order WHERE id = {order} AND status = 2");
        Assert.Equal(order, await world.RowAsync<long>(session, "pop_order"));
        Assert.Equal(Seed + Contribution, await world.RowAsync<long>(session, "jackpot_won"));
        Assert.Equal(2, await world.RowAsync<short>(session, "status"));
        Assert.Equal(Seed, await world.PoolAsync(Stake, Ct));
        Assert.True(await world.MainAsync(bot, Ct) > Funds - Stake + Seed);
        Assert.Equal(books, await BooksAsync(db));

        // Taken once: the next ticks start nothing more for it.
        Assert.Equal(0, await driver.TickAsync(Ct));
    }

    [Fact]
    public async Task One_driver_of_a_database_plays_while_another_waits_for_its_lock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await BotAsync(world);
        await BotAsync(world);
        await SetBotsAsync(db, true);
        await using var first = Driver(world, SignUpClosed, EveryTick);
        await using var second = Driver(world, SignUpClosed, EveryTick);

        Assert.Equal(1, await first.TickAsync(Ct));
        Assert.Equal(0, await second.TickAsync(Ct));
        Assert.True(first.HoldsTheLock);
        Assert.False(second.HoldsTheLock);
        await first.WhenIdleAsync();
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var source in _lockSources)
        {
            await source.DisposeAsync();
        }
    }

    private static async Task<TrenDuoiWorld> WorldAsync(TestDatabase db)
    {
        var lever = new TrenDuoiCardLever(db.App, new CryptoRandomSource(), labClosed: true, NullLogger<TrenDuoiCardLever>.Instance);
        return await TrenDuoiWorld.CreateAsync(db, Ct, lever: lever);
    }

    private static async Task<TestPlayer> BotAsync(TrenDuoiWorld world)
    {
        var bot = await world.Players.PlayerAsync(Funds, Ct);
        await using var kind = world.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
        return bot;
    }

    private static async Task SetBotsAsync(TestDatabase db, bool enabled)
    {
        await using var command = db.Admin.CreateCommand($"SELECT game.admin_set_trenduoi_bots({(enabled ? "true" : "false")}, 'admin:tests')");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<long> BooksAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account");

    /// <summary>A driver as the host builds it: the lock on a source of no pool, so letting a driver go lets its lock go.</summary>
    private TrenDuoiBotDriver Driver(TrenDuoiWorld world, IConfiguration configuration, IReadOnlyList<TrenDuoiBotPool> plan)
    {
        var lockSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(world.Db.AppConnectionString) { Pooling = false }.ConnectionString);
        _lockSources.Add(lockSource);
        return new TrenDuoiBotDriver(
            world.Store,
            new CardBotReserveStore(world.Db.App, TimeProvider.System),
            world.Db.App,
            lockSource,
            Calendar,
            TimeProvider.System,
            new CryptoRandomSource(),
            configuration,
            NullLogger<TrenDuoiBotDriver>.Instance,
            Quick,
            plan);
    }
}
