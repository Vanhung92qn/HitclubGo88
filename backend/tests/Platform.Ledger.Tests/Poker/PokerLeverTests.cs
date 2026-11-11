using System.Net;
using System.Text.Json.Nodes;
using Games.Poker.Aof;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// Poker AOF's levers through the admin's page and the real store (docs/THIET-KE-POKER-AOF.md §11): a set hand dealt to its player once,
/// only while the lab is closed; a set winner's board; the auto-lose dial handing a showdown to the bot; the admin's gate; the board read
/// as backoffice_app with every hole.
/// </summary>
public sealed class PokerLeverTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Loopback;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IConfiguration SignUp(bool open) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = open ? "true" : "false" }).Build();

    [Fact]
    public async Task A_set_hand_is_dealt_to_its_player_once_and_only_while_the_lab_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var levers = new PokerTableStore(db.App, db.Ledger, GameId) { LeversOn = () => true };
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new PokerAofAdmin(backoffice, SignUp(open: false));
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(Ct);
        var on = await world.TableAsync(1, 2, Ct);
        var a = await world.SeatedAsync(on, 10_000, 1, Ct);
        await world.SeatedAsync(on, 10_000, 2, Ct);
        var off = await world.Store.TableForAsync(2, 2, Ct) ?? throw new InvalidOperationException("No table.");
        var c = await world.SeatedAsync(off, 100_000, 1, Ct);
        await world.SeatedAsync(off, 100_000, 2, Ct);

        var aces = new short[] { (short)Code("A♠"), (short)Code("A♥") };
        var first = await admin.OrderHoleAsync(new PokerHoleOrderInput(a.Id, 3, aces, "đôi A"), actor, "smokeadmin", Ip, Ct);
        var second = await admin.OrderHoleAsync(new PokerHoleOrderInput(c.Id, 3, aces, null), actor, "smokeadmin", Ip, Ct);
        Assert.Equal(PokerAofAdminResult.Ok, first.Result);
        Assert.Equal(PokerAofAdminResult.NoPlayer, (await admin.OrderHoleAsync(new PokerHoleOrderInput(999_999, 1, null, null), actor, "smokeadmin", Ip, Ct)).Result);

        // The levers on: the named aces dealt to their player, the order applied with the hand, logged, the hand steered.
        var hand = await levers.DealAsync(lease, on, new SeededSource(1), new SeededSource(2), Ct) ?? throw new InvalidOperationException("Not dealt.");
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.poker_hand_seat WHERE hand_id = {hand} AND player_id = {a.Id} AND hole = '{{{aces[0]},{aces[1]}}}'"));
        Assert.Equal($"2:{hand}", await db.ScalarAsync<string>($"SELECT status || ':' || hand_id FROM game.poker_hole_order WHERE id = {first.Id}"));
        Assert.Equal("1:true", await db.ScalarAsync<string>($"SELECT s.lever || ':' || h.steered FROM game.poker_steer AS s JOIN game.poker_hand AS h ON h.id = s.hand_id WHERE s.hand_id = {hand}"));

        // The levers off (the lab open): the plain draw; the order waits.
        var plain = await world.Store.DealAsync(lease, off, new SeededSource(1), new SeededSource(2), Ct) ?? throw new InvalidOperationException("Not dealt.");
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.poker_hole_order WHERE id = {second.Id}"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT steered FROM game.poker_hand WHERE id = {plain}"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.poker_steer WHERE hand_id = {plain}"));

        // Cancelled, it is gone; a second cancel finds nothing.
        Assert.True(await admin.CancelHoleAsync(second.Id!.Value, actor, Ip, Ct));
        Assert.False(await admin.CancelHoleAsync(second.Id!.Value, actor, Ip, Ct));
    }

    [Fact]
    public async Task A_set_winner_makes_its_board_and_the_auto_lose_dial_hands_a_showdown_to_the_bot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var levers = new PokerTableStore(db.App, db.Ledger, GameId) { LeversOn = () => true };
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new PokerAofAdmin(backoffice, SignUp(open: false));
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(Ct);

        // Aces against seven-deuce, both all in; the set winner is seven-deuce.
        var table = await world.TableAsync(1, 2, Ct);
        var aces = await world.SeatedAsync(table, 10_000, 1, Ct);
        var deuce = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, "A♠ A♥", "7♣ 2♦");
        Assert.True((await world.ActAsync(table, aces, Command(), AofMove.AllIn)).IsDone);
        var opened = new PokerAofAdmin(backoffice, SignUp(open: true));
        Assert.Equal(PokerAofAdminResult.Disabled, (await opened.OrderWinnerAsync(hand, deuce.Id, null, actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(PokerAofAdminResult.NoPlayer, (await admin.OrderWinnerAsync(hand, 999_999, null, actor, "smokeadmin", Ip, Ct)).Result);
        var order = await admin.OrderWinnerAsync(hand, deuce.Id, "thử", actor, "smokeadmin", Ip, Ct);
        Assert.Equal(PokerAofAdminResult.Ok, order.Result);
        Assert.True((await world.ActAsync(table, deuce, Command(), AofMove.AllIn)).IsDone);
        Assert.True(await levers.CloseAsync(lease, hand, new SeededSource(7), new SeededSource(8), Ct));
        Assert.True(await levers.SettleAsync(lease, hand, Ct));
        Assert.True(await db.ScalarAsync<long>($"SELECT net FROM game.poker_hand_seat WHERE hand_id = {hand} AND player_id = {deuce.Id}") > 0);
        Assert.Equal("2:true", await db.ScalarAsync<string>($"SELECT status || ':' || reached FROM game.poker_winner_order WHERE id = {order.Id}"));
        Assert.Equal("3:true", await db.ScalarAsync<string>($"SELECT s.lever || ':' || h.steered FROM game.poker_steer AS s JOIN game.poker_hand AS h ON h.id = s.hand_id WHERE s.hand_id = {hand}"));

        // A person's aces against a bot's seven-deuce, the dial at 100 %: the bot takes the showdown.
        await world.AsOwnerAsync("INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (426, false, 100, 'admin:smokeadmin')");
        var other = await world.Store.TableForAsync(2, 2, Ct) ?? throw new InvalidOperationException("No table.");
        var person = await world.SeatedAsync(other, 100_000, 1, Ct);
        var bot = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SitAsync(other, bot.Id, 2, machine: true, Ct)).Answer.IsDone);
        var against = await world.DealAsync(lease, other, 0, "A♣ A♦", "7♠ 2♥");
        Assert.True((await world.ActAsync(other, person, Command(), AofMove.AllIn)).IsDone);
        Assert.True((await world.ActAsync(other, bot, Command(), AofMove.AllIn)).IsDone);
        Assert.True(await levers.CloseAsync(lease, against, new SeededSource(9), new SeededSource(10), Ct));
        Assert.True(await levers.SettleAsync(lease, against, Ct));
        Assert.True(await db.ScalarAsync<long>($"SELECT net FROM game.poker_hand_seat WHERE hand_id = {against} AND player_id = {bot.Id}") > 0);
        Assert.Equal(4, await db.ScalarAsync<short>($"SELECT lever FROM game.poker_steer WHERE hand_id = {against}"));

        // The board, as backoffice_app: both hands in the history with their levers and every hole; the day counts them.
        var board = JsonNode.Parse(await admin.BoardAsync(DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        var history = board["history"]!.AsArray();
        Assert.Equal([against, hand], history.Select(h => (long)h!["id"]!));
        Assert.All(history, h => Assert.True((bool)h!["steered"]!));
        Assert.All(history, h => Assert.All(h!["seats"]!.AsArray(), s => Assert.Equal(2, s!["hole"]!.AsArray().Count)));
        Assert.Equal((2, 100), ((int)board["day"]!["hands"]!, (int)board["autoLosePercent"]!));
        Assert.True((bool)board["winnerOrders"]![0]!["reached"]!);
        Assert.Equal(2, board["tables"]!.AsArray().Count);

        // The business day, as backoffice_app (V314): both hands, by lever and by level; the four players; the people's and the bots' net
        // and the rake add up to nothing; a series bucket holds them.
        var day = JsonNode.Parse(await admin.DayAsync(DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        Assert.Equal((2, 2, 2), ((int)day["hands"]!, (int)day["showdowns"]!, (int)day["steered"]!));
        Assert.Equal((1, 1), ((int)day["levers"]!["3"]!, (int)day["levers"]!["4"]!));
        Assert.Equal([(1, 2), (2, 2)], day["levels"]!.AsArray().Select(l => ((int)l!["level"]!, (int)l["capacity"]!)));
        Assert.Equal(4, day["players"]!.AsArray().Count);
        Assert.True(day["players"]!.AsArray().Single(p => (long)p!["playerId"]! == bot.Id)!["machine"]!.GetValue<bool>());
        Assert.Equal(0, (long)day["peopleNet"]! + (long)day["botsNet"]! + (long)day["rake"]!);
        Assert.Equal(2, day["series"]!.AsArray().Sum(s => (int)s!["hands"]!));
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
