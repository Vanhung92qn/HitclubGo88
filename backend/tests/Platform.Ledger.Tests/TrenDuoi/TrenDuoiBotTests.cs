using Games.TrenDuoi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.TrenDuoi;

/// <summary>
/// Trên Dưới's bots on real PostgreSQL (docs/THIET-KE-TREN-DUOI.md §16): a bot's session opened for the admin's pop order takes it
/// in its own transaction and collects three aces, the jackpot paid to the bot and seeded again; the order is a bot's only, only
/// while sign-up is closed, taken once; the order a session was opened for never changes; the admin's switch and orders are
/// audited, their brakes never refused; and the board and the span of days keep the bots apart from the people.
/// </summary>
public sealed class TrenDuoiBotTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 1_000;
    private const long Seed = 20_000;
    private const long Contribution = 10;
    private const int NineOfSpades = 32;
    private const int TenOfSpades = 36;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<TrenDuoiWorld> WorldAsync(TestDatabase db, bool labClosed = true)
    {
        var lever = new TrenDuoiCardLever(db.App, new CryptoRandomSource(), labClosed, NullLogger<TrenDuoiCardLever>.Instance);
        return await TrenDuoiWorld.CreateAsync(db, Ct, lever: lever);
    }

    private static async Task<TestPlayer> BotAsync(TrenDuoiWorld world)
    {
        var bot = await world.Players.PlayerAsync(Funds, Ct);
        await using var kind = world.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
        return bot;
    }

    private static Task<long> OrderAsync(TestDatabase db, long stake) => db.ScalarAsync<long>($"SELECT game.admin_order_trenduoi_pop({stake}, 'admin:tests')");

    private static TrenDuoiAdmin Admin(TestDatabase db, string open = "false") => new(
        NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString)),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = open }).Build(),
        BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId),
        TimeProvider.System);

    private static async Task<long> ActorAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('botadmin', 'botadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForTrenDuoiTestsOnly==', decode(repeat('00', 32), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task A_bots_session_opened_for_an_order_takes_it_collects_three_aces_and_pops_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        var order = await OrderAsync(db, Stake);
        var watch = Guid.NewGuid();
        world.Cards.Next(NineOfSpades, TenOfSpades);

        var opened = (await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, watch, Ct, order)).Session!;

        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.trenduoi_pop_order WHERE id = {order}"));
        Assert.Equal(opened.SessionId, await db.ScalarAsync<long>($"SELECT session_id FROM game.trenduoi_pop_order WHERE id = {order}"));
        Assert.Equal(order, await world.RowAsync<long>(opened.SessionId, "pop_order"));
        Assert.Equal(Seed + Contribution, await world.PoolAsync(Stake, Ct));

        // Up from the nine shows an ace (won, 2,350), then down from each ace shows another (a tie): the third pops.
        var first = (await world.GuessAsync(opened.SessionId, bot.Id, watch, BotPop.Collecting(new Card(NineOfSpades)), Ct)).Step!;
        Assert.True(new Card(first.Card).IsAce);
        Assert.Equal(2_350, first.Credit);
        var second = (await world.GuessAsync(opened.SessionId, bot.Id, watch, Direction.Down, Ct)).Step!;
        Assert.Null(second.Jackpot);
        var third = (await world.GuessAsync(opened.SessionId, bot.Id, watch, Direction.Down, Ct)).Step!;
        Assert.Equal(Seed + Contribution, third.Jackpot);
        Assert.Equal(2_350, third.Credit);
        Assert.Equal(Seed, await world.PoolAsync(Stake, Ct));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.trenduoi_step WHERE session_id = {opened.SessionId} AND steered"));

        Assert.Equal(2_350, (await world.StopAsync(opened.SessionId, bot.Id, watch, Ct)).Paid);
        Assert.Equal(Funds - Stake + Seed + Contribution + 2_350, await world.MainAsync(bot, Ct));
    }

    [Fact]
    public async Task Without_an_order_a_bots_guess_shows_the_stored_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        await OrderAsync(db, Stake);
        var watch = Guid.NewGuid();
        world.Cards.Next(NineOfSpades, TenOfSpades);
        var opened = (await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, watch, Ct)).Session!;

        var step = (await world.GuessAsync(opened.SessionId, bot.Id, watch, Direction.Up, Ct)).Step!;

        Assert.Equal(TenOfSpades, step.Card);
        Assert.False(await db.ScalarAsync<bool>($"SELECT steered FROM game.trenduoi_step WHERE session_id = {opened.SessionId} AND step = 1"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_pop_order WHERE status = 1"));
    }

    [Fact]
    public async Task An_order_is_refused_to_a_player_who_is_no_bot_and_while_sign_up_is_open_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var person = await world.Players.PlayerAsync(Funds, Ct);
        var order = await OrderAsync(db, Stake);

        var refused = await world.Store.OpenAsync(person.Id, person.LoginId, Stake, Guid.NewGuid(), Ct, order);

        Assert.Equal(TrenDuoiOpenRefusal.NotAllowed, refused.Refusal);
        Assert.Equal(Funds, await world.MainAsync(person, Ct));

        var open = await WorldAsync(db, labClosed: false);
        var bot = await BotAsync(open);
        Assert.Equal(TrenDuoiOpenRefusal.NotAllowed, (await open.Store.OpenAsync(bot.Id, bot.LoginId, Stake, Guid.NewGuid(), Ct, order)).Refusal);
        Assert.Equal(Funds, await open.MainAsync(bot, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.trenduoi_pop_order WHERE id = {order}"));
    }

    [Fact]
    public async Task An_order_is_taken_once_never_for_another_stake_and_never_once_cancelled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var first = await BotAsync(world);
        var second = await BotAsync(world);
        var order = await OrderAsync(db, Stake);
        Assert.Equal(order, await OrderAsync(db, Stake));

        Assert.Equal(TrenDuoiOpenRefusal.PopOrderGone, (await world.Store.OpenAsync(first.Id, first.LoginId, 10_000, Guid.NewGuid(), Ct, order)).Refusal);
        Assert.NotNull((await world.Store.OpenAsync(first.Id, first.LoginId, Stake, Guid.NewGuid(), Ct, order)).Session);
        Assert.Equal(TrenDuoiOpenRefusal.PopOrderGone, (await world.Store.OpenAsync(second.Id, second.LoginId, Stake, Guid.NewGuid(), Ct, order)).Refusal);

        var cancelled = await OrderAsync(db, 10_000);
        Assert.True(await db.ScalarAsync<bool>("SELECT game.admin_cancel_trenduoi_pop(10000)"));
        Assert.Equal(TrenDuoiOpenRefusal.PopOrderGone, (await world.Store.OpenAsync(second.Id, second.LoginId, 10_000, Guid.NewGuid(), Ct, cancelled)).Refusal);

        Assert.Equal(Funds, await world.MainAsync(second, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
    }

    [Fact]
    public async Task The_order_a_session_was_opened_for_never_changes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        var opened = (await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, Guid.NewGuid(), Ct)).Session!;
        var order = await OrderAsync(db, Stake);

        var app = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync($"UPDATE game.trenduoi_session SET pop_order = {order} WHERE id = {opened.SessionId}"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, app.SqlState);

        await using var owner = db.Admin.CreateCommand($"UPDATE game.trenduoi_session SET pop_order = {order} WHERE id = {opened.SessionId}");
        var guard = await Assert.ThrowsAsync<PostgresException>(() => owner.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, guard.SqlState);
    }

    [Fact]
    public async Task The_database_ties_an_order_to_the_one_session_that_took_it_and_to_a_bot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        var other = await BotAsync(world);
        var person = await world.Players.PlayerAsync(Funds, Ct);
        var order = await OrderAsync(db, Stake);
        var taken = (await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, Guid.NewGuid(), Ct, order)).Session!;

        // Taken is taken: the runtime role cannot make it pending again, and a cancelled order stays cancelled.
        var back = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync($"UPDATE game.trenduoi_pop_order SET status = 1, session_id = NULL, done_at = NULL WHERE id = {order}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, back.SqlState);
        var cancelled = await OrderAsync(db, 10_000);
        Assert.True(await db.ScalarAsync<bool>("SELECT game.admin_cancel_trenduoi_pop(10000)"));
        var revived = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync($"UPDATE game.trenduoi_pop_order SET status = 1, done_at = NULL WHERE id = {cancelled}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, revived.SqlState);

        // Even as the owner, another session cannot point at the order: it names the session that took it.
        var stolen = await Assert.ThrowsAsync<PostgresException>(() => InsertSessionAsync(db, other, order));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, stolen.SqlState);

        // Nor can a person's session carry an order, whatever the order says.
        var forPerson = await OrderAsync(db, 50_000);
        var id = await db.ScalarAsync<long>("SELECT nextval('game.trenduoi_session_id_seq')");
        await using (var take = db.Admin.CreateCommand($"UPDATE game.trenduoi_pop_order SET status = 2, session_id = {id}, done_at = now() WHERE id = {forPerson}"))
        {
            Assert.Equal(1, await take.ExecuteNonQueryAsync(Ct));
        }

        var notABot = await Assert.ThrowsAsync<PostgresException>(() => InsertSessionAsync(db, person, forPerson, id, 50_000));
        Assert.Equal(PostgresErrorCodes.CheckViolation, notABot.SqlState);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(taken.SessionId, await db.ScalarAsync<long>($"SELECT session_id FROM game.trenduoi_pop_order WHERE id = {order}"));
    }

    [Fact]
    public async Task Cancelling_an_order_a_bot_took_is_told_it_is_gone_and_the_pop_goes_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await BotAsync(world);
        var actor = await ActorAsync(db);
        var admin = Admin(db);
        Assert.Equal(TrenDuoiAdminResult.Ok, await admin.OrderPopAsync(Stake, actor, "tests", null, Ct));
        var order = await db.ScalarAsync<long>("SELECT id FROM game.trenduoi_pop_order WHERE status = 1");
        Assert.NotNull((await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, Guid.NewGuid(), Ct, order)).Session);

        Assert.Equal(TrenDuoiAdminResult.Gone, await admin.CancelPopAsync(Stake, actor, null, Ct));

        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.trenduoi_pop_order WHERE id = {order}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.pop.cancel'"));
    }

    /// <summary>A session row inserted as the owner, past the store: only the database's own checks stand in its way.</summary>
    private static async Task InsertSessionAsync(TestDatabase db, TestPlayer player, long order, long? id = null, long stake = Stake)
    {
        await using var insert = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.trenduoi_session (id, game_id, player_id, login_id, stake, credit, current_card, next_card, auto_dir, aces, watch_token, deadline_at, business_day, pop_order)
            VALUES ({(id is { } given ? given.ToString(System.Globalization.CultureInfo.InvariantCulture) : "nextval('game.trenduoi_session_id_seq')")}, 206, {player.Id}, {player.LoginId}, {stake}, {stake},
                    32, 32, 1, 0, gen_random_uuid(), now() + interval '2 minutes', current_date, {order})
            """);
        await insert.ExecuteNonQueryAsync(Ct);
    }

    [Fact]
    public async Task The_bots_are_turned_on_only_with_sign_up_closed_turned_off_always_and_each_call_is_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var actor = await ActorAsync(db);

        Assert.Equal(TrenDuoiAdminResult.Disabled, await Admin(db, open: "true").SetBotsAsync(true, actor, "tests", null, Ct));
        Assert.False(await db.ScalarAsync<bool>("SELECT enabled FROM game.trenduoi_bots"));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db).SetBotsAsync(true, actor, "tests", null, Ct));
        Assert.True(await db.ScalarAsync<bool>("SELECT enabled FROM game.trenduoi_bots"));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db, open: "true").SetBotsAsync(false, actor, "tests", null, Ct));
        Assert.False(await db.ScalarAsync<bool>("SELECT enabled FROM game.trenduoi_bots"));

        Assert.Equal(TrenDuoiAdminResult.Disabled, await Admin(db, open: "true").OrderPopAsync(Stake, actor, "tests", null, Ct));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db).OrderPopAsync(Stake, actor, "tests", null, Ct));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db).OrderPopAsync(Stake, actor, "tests", null, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_pop_order WHERE status = 1"));
        Assert.Equal(TrenDuoiAdminResult.Ok, await Admin(db, open: "true").CancelPopAsync(Stake, actor, null, Ct));
        Assert.Equal(3, await db.ScalarAsync<short>("SELECT status FROM game.trenduoi_pop_order"));

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.bots.set.refused'"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.bots.set'"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.pop.order'"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'trenduoi.pop.cancel'"));
    }

    [Fact]
    public async Task The_board_and_the_span_of_days_keep_the_bots_apart_from_the_people()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var (person, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var bot = await BotAsync(world);
        world.Cards.Next(NineOfSpades, TenOfSpades);
        Assert.NotNull((await world.Store.OpenAsync(bot.Id, bot.LoginId, Stake, Guid.NewGuid(), Ct)).Session);
        await OrderAsync(db, 10_000);
        var admin = Admin(db);

        var board = System.Text.Json.Nodes.JsonNode.Parse(await admin.BoardAsync(Ct))!;
        Assert.Equal(person.Id, Assert.Single(board["sessions"]!.AsArray())!["playerId"]!.GetValue<long>());
        Assert.Equal(1, board["bots"]!["open"]!.GetValue<int>());
        Assert.Equal(1, board["bots"]!["sessions"]!.GetValue<int>());
        Assert.Equal(1, board["day"]!["sessions"]!.GetValue<int>());
        Assert.False(board["botsOn"]!.GetValue<bool>());
        var pools = board["pools"]!.AsArray();
        Assert.Equal(Contribution, pools[0]!["botContributedToday"]!.GetValue<long>());
        Assert.NotNull(pools[1]!["popOrder"]);
        Assert.Null(pools[0]!["popOrder"]);

        // The person stops with 2,350: the day's span counts that session, and not the bot's still open.
        await world.GuessAsync(session.SessionId, person.Id, watch, Direction.Up, Ct);
        Assert.Equal(2_350, (await world.StopAsync(session.SessionId, person.Id, watch, Ct)).Paid);
        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        var span = System.Text.Json.Nodes.JsonNode.Parse(await admin.PeriodAsync(today.AddDays(-1), today, Ct))!;
        Assert.Equal(1, span["totals"]!["sessions"]!.GetValue<int>());
        Assert.Equal(Stake, span["totals"]!["staked"]!.GetValue<long>());
        Assert.Equal(2_350, span["totals"]!["returned"]!.GetValue<long>());
        Assert.Equal(2, span["days"]!.AsArray().Count);
        Assert.Equal(person.Id, Assert.Single(span["players"]!.AsArray())!["playerId"]!.GetValue<long>());
    }
}
