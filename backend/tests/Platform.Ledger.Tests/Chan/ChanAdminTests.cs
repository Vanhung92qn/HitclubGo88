using System.Net;
using System.Text.Json.Nodes;
using Games.Chan;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Chắn's admin page on a real PostgreSQL (docs/THIET-KE-CHAN.md §15.5, step 11.3), as backoffice_app: the settings and the orders, the lab
/// gate on the levers (not on the brakes), the board and a round in full — every card of them, replayed — read through V323's definer
/// functions, which the runtime role may not call.
/// </summary>
public sealed class ChanAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Loopback;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_levers_wait_for_the_lab_the_brakes_never_and_an_order_replaces_the_pending_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ChanWorld.CreateAsync(db, Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var closed = new ChanAdmin(backoffice, SignUp(open: false));
        var opened = new ChanAdmin(backoffice, SignUp(open: true));
        var actor = await InsertAdminAsync(db);
        var player = await world.Players.PlayerAsync(ChanRounds.Funds, Ct);

        // Sign-up open: an order and a bias are levers (refused, audited); the bots' switch and the bias at 0 are not.
        Assert.Equal(ChanAdminResult.Disabled, (await opened.OrderAsync(player.Id, ChanOrderKind.HeavenWin, null, actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(ChanAdminResult.Disabled, (await opened.SetSettingsAsync(new ChanSettingsInput(50, 3, 2, 0, 0, true), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(ChanAdminResult.Ok, (await opened.SetSettingsAsync(new ChanSettingsInput(0, 3, 2, 0, 0, false), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.False(await world.Store.ReadBotsOnAsync(Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'chan.%.refused'"));

        // Sign-up closed: the orders go; a second replaces the first; an unknown player and a value out of bounds change nothing.
        var first = await closed.OrderAsync(player.Id, ChanOrderKind.HeavenWin, "thử", actor, "smokeadmin", Ip, Ct);
        var second = await closed.OrderAsync(player.Id, ChanOrderKind.NeverWin, null, actor, "smokeadmin", Ip, Ct);
        Assert.Equal((ChanAdminResult.Ok, ChanAdminResult.Ok), (first.Result, second.Result));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.chan_hand_order WHERE id = {first.Id}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.chan_hand_order WHERE id = {second.Id}"));
        Assert.Equal(ChanAdminResult.NoPlayer, (await closed.OrderAsync(999_999, ChanOrderKind.WinEarly, null, actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(ChanAdminResult.OutOfBounds, (await closed.SetSettingsAsync(new ChanSettingsInput(101, 3, 2, 0, 0, true), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(ChanAdminResult.Ok, (await closed.SetSettingsAsync(new ChanSettingsInput(30, 4, 2, 1, 0, true), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.True(await world.Store.ReadBotsOnAsync(Ct));

        // Cancelling is a brake: it goes with sign-up open, once.
        Assert.True(await opened.CancelOrderAsync(second.Id!.Value, actor, Ip, Ct));
        Assert.False(await opened.CancelOrderAsync(second.Id.Value, actor, Ip, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.chan_hand_order WHERE status = 1"));
    }

    [Fact]
    public async Task The_board_and_a_round_in_full_show_every_card_as_played_and_only_the_admin_reads_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ChanWorld.CreateAsync(db, Ct);
        var store = ChanLeverTests.Levered(db, () => true, 408_31);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new ChanAdmin(backoffice, SignUp(open: false));
        var actor = await InsertAdminAsync(db);

        // A heaven win ordered, played and settled.
        var (owner, other, table, won) = await ChanRounds.StartedAsync(world, 2, 1_000, new CryptoRandomSource());
        var order = await admin.OrderAsync(other.Id, ChanOrderKind.HeavenWin, null, actor, "smokeadmin", Ip, Ct);
        await ChanLeverTests.FlipAsync(store, table, owner, other, won);
        var winner = await ChanLeverTests.PlayOutAsync(world, store, table, won, new ChanLeverTests.Seeded(new Random(408_32)));

        // A round in play at another table, dealt.
        var (a, b, live, playing) = await ChanRounds.StartedAsync(world, 2, 2_000, new CryptoRandomSource());
        await ChanLeverTests.FlipAsync(store, live, a, b, playing);
        var dealt = (await store.ReadTableAsync(live, Ct))!.Round!.Round;

        var board = JsonNode.Parse(await admin.BoardAsync(DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        Assert.Equal(0, board["settings"]!["biasPercent"]!.GetValue<int>());
        Assert.True(board["settings"]!["bots"]!.GetValue<bool>());
        var shown = board["tables"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == live)!["round"]!;
        Assert.Equal(playing, shown["id"]!.GetValue<long>());
        Assert.Null(shown["deck"]);
        Assert.Null(shown["moves"]);
        var view = shown["view"]!;
        Assert.Equal(dealt.Stock.Select(card => card.Id), view["stock"]!.AsArray().Select(node => node!.GetValue<int>()));
        for (var place = 0; place < dealt.SeatCount; place++)
        {
            Assert.Equal(dealt.Seats[place].Hand.Select(card => card.Id).Order(), view["seats"]![place]!["hand"]!.AsArray().Select(node => node!.GetValue<int>()).Order());
        }

        var history = board["history"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == won)!;
        Assert.Equal((int)ChanLever.HeavenWin, history["lever"]!.GetValue<int>());
        Assert.Equal(winner, history["winner"]!.GetValue<int>());
        var ordered = board["orders"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == order.Id)!;
        Assert.True(ordered["won"]!.GetValue<bool>());
        Assert.Equal(1, board["day"]!["steered"]!.GetValue<int>());

        // The round in full: the hands dealt (the winner's twenty winning), every move, its call.
        var round = JsonNode.Parse((await admin.RoundAsync(won, Ct))!)!;
        var place2 = round["playerIds"]!.AsArray().Select(node => node!.GetValue<long>()).ToList().IndexOf(other.Id);
        Assert.Equal(HandShape.CardsToWin, round["dealt"]![place2]!.AsArray().Count);
        var types = round["lines"]!.AsArray().SelectMany(line => line!["events"]!.AsArray()).Select(e => e!["type"]!.GetValue<string>()).ToList();
        Assert.Contains("DealerFound", types);
        Assert.Contains("Won", types);
        Assert.Contains("Called", types);
        Assert.Null(await admin.RoundAsync(999_999, Ct));

        // The runtime role reads no board.
        await using var command = db.App.CreateCommand("SELECT game.chan_admin_table(408::smallint, now())");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct))).SqlState);
    }

    private static IConfiguration SignUp(bool open) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = open ? "true" : "false" }).Build();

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
