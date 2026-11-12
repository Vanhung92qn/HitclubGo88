using System.Net;
using System.Text.Json.Nodes;
using Games.CoUp;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.CoUp;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// Cờ Úp's admin page on a real PostgreSQL (docs/THIET-KE-CO-UP.md §11.2, step D3), as backoffice_app: the board and a round in full, read
/// through V335's (version 2: V337's) definer functions — which the runtime role may not call — and played again with the pure rules: every piece where it
/// stands, the face-down ones as what they really are (Q18, the admin's page only).
/// </summary>
public sealed class CoUpAdminTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Loopback;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_and_a_round_in_full_show_every_piece_as_played_and_only_the_admin_reads_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new CoUpAdmin(backoffice, SignUp(open: false));

        // A round played two moves, then resigned and settled; another still played, two moves in.
        var ended = Arrangement.Shuffle(new CryptoRandomSource());
        var (endedTable, settled, red, black) = await world.PlayingAsync(lease, ended, cancellationToken: Ct);
        await world.PlayAsync(red, black, [CoUpWorld.M("h2", "e2"), CoUpWorld.M("h7", "e7")], Ct);
        Assert.True((await world.Store.ResignAsync(black.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));

        var truth = Arrangement.Shuffle(new CryptoRandomSource());
        var (table, live, liveRed, liveBlack) = await world.PlayingAsync(lease, truth, cancellationToken: Ct);
        await world.PlayAsync(liveRed, liveBlack, [CoUpWorld.M("b2", "e2"), CoUpWorld.M("b7", "e7")], Ct);

        var board = JsonNode.Parse(await admin.BoardAsync(DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        Assert.Equal(0, board["bias"]!["biasPercent"]!.GetValue<int>());
        Assert.False(board["bots"]!["enabled"]!.GetValue<bool>());
        var shown = board["tables"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == table)!["round"]!;
        Assert.Equal(live, shown["id"]!.GetValue<long>());
        Assert.Null(shown["moves"]);
        Assert.Null(shown["arrangement"]);
        var view = shown["view"]!;
        var letters = view["board"]!.GetValue<string>();
        var hidden = view["hidden"]!.GetValue<string>();
        Assert.Equal((90, 90), (letters.Length, hidden.Length));

        // The moved cannon-square piece stands face up as what it was; a piece never moved is face down, shown as what it really is.
        var e2 = Notation.Square("e2");
        Assert.Equal(('0', Letter(truth.KindAt(Notation.Square("b2")))), (hidden[e2], letters[e2]));
        var h2 = Notation.Square("h2");
        Assert.Equal(('1', Letter(truth.KindAt(h2))), (hidden[h2], letters[h2]));
        var a9 = Notation.Square("a9");
        Assert.Equal(('1', char.ToLowerInvariant(Letter(truth.KindAt(a9)))), (hidden[a9], letters[a9]));
        Assert.Equal((int)Side.Red, view["toMove"]!.GetValue<int>());
        Assert.Equal(2, shown["lines"]!.AsArray().Count);
        Assert.Equal(ArrangementLevers.Edge(truth, Side.Red), shown["edges"]!["redEdge"]!.GetValue<int>());

        // Version 2 (V337): a move says what moved — the face-down piece on the cannon's square moved as a cannon and came up as what it was.
        var first = shown["lines"]![0]!;
        Assert.True(first["flipped"]!.GetValue<bool>());
        Assert.Equal((int)PieceKind.Cannon, first["movedAs"]!.GetValue<int>());
        Assert.Equal((int)truth.KindAt(Notation.Square("b2")), first["kind"]!.GetValue<int>());
        Assert.Null(first["captured"]);

        // Each table's seated players as the page shows them; the round a table just ended, played again as the live one is.
        var liveTable = board["tables"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == table)!;
        var seated = liveTable["players"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == liveRed.Id)!;
        Assert.Equal(await world.BalanceAsync(liveRed, Ct), seated["wallet"]!.GetValue<long>());
        Assert.Equal(0, seated["coupRounds"]!.GetValue<int>());
        Assert.NotNull(seated["pnl"]);
        Assert.Equal(2, liveTable["players"]!.AsArray().Count);
        Assert.Null(liveTable["last"]);
        var endedAt = board["tables"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == endedTable)!;
        var last = endedAt["last"]!;
        Assert.Equal(settled, last["id"]!.GetValue<long>());
        Assert.Null(last["moves"]);
        Assert.Null(last["arrangement"]);
        Assert.Equal(2, last["lines"]!.AsArray().Count);
        Assert.Equal(ArrangementLevers.Edge(ended, Side.Red), last["edges"]!["redEdge"]!.GetValue<int>());
        var winnerSeat = endedAt["players"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == red.Id)!;
        Assert.Equal((1, 1), (winnerSeat["coupRounds"]!.GetValue<int>(), winnerSeat["coupWins"]!.GetValue<int>()));
        Assert.Equal(-10 * CoUpWorld.Stake, endedAt["players"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == black.Id)!["coupNet"]!.GetValue<long>());

        var history = board["history"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == settled)!;
        Assert.Equal((int)Side.Red, history["winner"]!.GetValue<int>());
        Assert.Empty(history["levers"]!.AsArray());
        Assert.Equal(1, board["day"]!["rounds"]!.GetValue<int>());
        var parts = board["players"]!.AsArray().ToDictionary(node => node!["playerId"]!.GetValue<long>(), node => node!["net"]!.GetValue<long>());
        Assert.Equal(-10 * CoUpWorld.Stake, parts[black.Id]);
        Assert.Equal(await world.HouseRakeAsync(), 10 * CoUpWorld.Stake - parts[red.Id]);

        // The business day: the round, Red's win by resignation, the rake as the house's, both players.
        var day = JsonNode.Parse(await admin.DayAsync(DateTimeOffset.UnixEpoch, Ct))!;
        Assert.Equal((1, 1, 0), (day["totals"]!["rounds"]!.GetValue<int>(), day["totals"]!["redWins"]!.GetValue<int>(), day["totals"]!["steered"]!.GetValue<int>()));
        var reason = Assert.Single(day["reasons"]!.AsArray())!;
        Assert.Equal(((int)EndReason.Resign, 1), (reason["reason"]!.GetValue<int>(), reason["count"]!.GetValue<int>()));
        Assert.Equal(await world.HouseRakeAsync(), day["money"]!["rake"]!.GetValue<long>());
        Assert.Equal(10 * CoUpWorld.Stake, day["money"]!["moved"]!.GetValue<long>());
        var dayRound = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal((settled, 2), (dayRound["id"]!.GetValue<long>(), dayRound["ply"]!.GetValue<int>()));
        Assert.Empty(dayRound["levers"]!.AsArray());
        Assert.Equal(2, day["players"]!.AsArray().Count);
        Assert.Equal(1, day["players"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == red.Id)!["wins"]!.GetValue<int>());
        Assert.Equal(0, JsonNode.Parse(await admin.DayAsync(DateTimeOffset.UtcNow.AddHours(1), Ct))!["totals"]!["rounds"]!.GetValue<int>());

        // The round in full: the opening, each move and the board after it.
        var round = JsonNode.Parse((await admin.RoundAsync(settled, Ct))!)!;
        Assert.Null(round["arrangement"]);
        Assert.Equal('1', round["opening"]!["hidden"]!.GetValue<string>()[h2]);
        var steps = round["steps"]!.AsArray();
        Assert.Equal(2, steps.Count);
        Assert.Equal(Letter(ended.KindAt(h2)), steps[0]!["view"]!["board"]!.GetValue<string>()[e2]);
        Assert.StartsWith("h2-e2", steps[0]!["notation"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(await admin.RoundAsync(999_999, Ct));

        // The runtime role reads no board.
        await using var command = db.App.CreateCommand("SELECT game.coup_admin_table(402::smallint, now())");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct))).SqlState);
        await using var dayCommand = db.App.CreateCommand("SELECT game.coup_admin_day(402::smallint, now())");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => dayCommand.ExecuteScalarAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task The_levers_wait_for_the_lab_the_brakes_never_and_an_order_replaces_the_pending_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var closed = new CoUpAdmin(backoffice, SignUp(open: false));
        var opened = new CoUpAdmin(backoffice, SignUp(open: true));
        var actor = await InsertAdminAsync(db);
        var (table, player, _) = await world.PairedAsync(cancellationToken: Ct);
        var exact = Arrangement.Standard().Encode();

        // Sign-up open: an order, a bias, a give percent and Siêu cao thủ are levers (refused, audited); the bias at 0 and the bots' switch are not.
        Assert.Equal(CoUpAdminResult.Disabled, (await opened.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Strong, player.Id, null, null, null), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Disabled, (await opened.SetBiasAsync(new CoUpBiasInput(50, 3, 2, 0, 0), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Disabled, (await opened.SetBotsAsync(Bots(give: 30), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Disabled, (await opened.SetBotsAsync(Bots(skill: 4), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Ok, (await opened.SetBiasAsync(new CoUpBiasInput(0, 3, 2, 1, 0), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Ok, (await opened.SetBotsAsync(Bots(), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.True((await world.Store.ReadBotSettingsAsync(Ct)).Enabled);
        Assert.Equal("admin:smokeadmin", await db.ScalarAsync<string>("SELECT changed_by FROM game.coup_bot_settings WHERE game_id = 402"));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'coup.%.refused'"));

        // Sign-up closed: the orders go and a second replaces the first; a table's exact order is each side's set or nothing; an unknown
        // player and a value out of bounds change nothing.
        var first = await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Strong, player.Id, null, null, "thử"), actor, "smokeadmin", Ip, Ct);
        var second = await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Weak, player.Id, null, null, null), actor, "smokeadmin", Ip, Ct);
        Assert.Equal((CoUpAdminResult.Ok, CoUpAdminResult.Ok), (first.Result, second.Result));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.coup_arrangement_order WHERE id = {first.Id}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.coup_arrangement_order WHERE id = {second.Id}"));
        var broken = "1" + exact[1..^1] + "1";
        Assert.Equal(CoUpAdminResult.OutOfBounds, (await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Exact, null, table, broken, null), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.OutOfBounds, (await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Exact, null, null, exact, null), actor, "smokeadmin", Ip, Ct)).Result);
        var table1 = await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Exact, null, table, exact, null), actor, "smokeadmin", Ip, Ct);
        var table2 = await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Exact, null, table, exact, null), actor, "smokeadmin", Ip, Ct);
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT status::bigint FROM game.coup_arrangement_order WHERE id = {table1.Id}"));
        Assert.Equal(exact, await db.ScalarAsync<string>($"SELECT arrangement FROM game.coup_arrangement_order WHERE id = {table2.Id}"));
        Assert.Equal(CoUpAdminResult.NotFound, (await closed.OrderAsync(new CoUpOrderInput(CoUpOrderKind.Strong, 999_999, null, null, null), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.OutOfBounds, (await closed.SetBiasAsync(new CoUpBiasInput(101, 3, 2, 0, 0), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.OutOfBounds, (await closed.SetBotsAsync(Bots(give: 101), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Ok, (await closed.SetBotsAsync(Bots(skill: 4, give: 25), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal(CoUpAdminResult.Ok, (await closed.SetBiasAsync(new CoUpBiasInput(40, 4, 2, 1, 0), actor, "smokeadmin", Ip, Ct)).Result);
        Assert.Equal("40 4 25", await db.ScalarAsync<string>(
            "SELECT b.bias_percent || ' ' || s.skill || ' ' || s.give_percent FROM game.coup_bias AS b JOIN game.coup_bot_settings AS s USING (game_id) WHERE b.game_id = 402"));

        // Cancelling is a brake: it goes with sign-up open, once.
        Assert.True(await opened.CancelOrderAsync(second.Id!.Value, actor, Ip, Ct));
        Assert.False(await opened.CancelOrderAsync(second.Id.Value, actor, Ip, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_arrangement_order WHERE status = 1"));
    }

    /// <summary>
    /// 🔴 The void order (Q22, a brake): the host that drives the tables voids the round once — each player's ten stakes back, one ledger
    /// transaction, however often it runs the orders — and closes the order; a round settled before the order ran is not refunded.
    /// </summary>
    [Fact]
    public async Task A_void_order_refunds_its_round_once_and_never_a_round_settled_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var opened = new CoUpAdmin(backoffice, SignUp(open: true));
        var actor = await InsertAdminAsync(db);

        var (_, round, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);
        var asked = await opened.VoidRoundAsync(round, "kẹt", actor, "smokeadmin", Ip, Ct);
        Assert.Equal(CoUpAdminResult.Ok, asked.Result);
        Assert.NotNull(asked.Id);
        Assert.Null((await opened.VoidRoundAsync(round, null, actor, "smokeadmin", Ip, Ct)).Id);

        Assert.Equal(1, await world.Store.RunVoidOrdersAsync(Ct));
        Assert.Equal(0, await world.Store.RunVoidOrdersAsync(Ct));
        Assert.Equal((short)CoUpRoundStatus.Voided, await world.StatusAsync(round));
        Assert.Equal((CoUpWorld.Funds, CoUpWorld.Funds, 0L), (await world.BalanceAsync(red, Ct), await world.BalanceAsync(black, Ct), (await world.EscrowAsync(round, Ct))!.Value));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CoUpRound} AND reference_id = {round} AND kind = {(short)TransactionKind.VoidRefund}"));
        Assert.Equal("2", await db.ScalarAsync<string>($"SELECT status::text FROM game.coup_void_order WHERE id = {asked.Id}"));
        Assert.Equal(CoUpAdminResult.NotLive, (await opened.VoidRoundAsync(round, null, actor, "smokeadmin", Ip, Ct)).Result);

        // A round settled between the ask and the run: the order closes undone, nothing refunded.
        var (_, settled, _, loser) = await world.PlayingAsync(lease, cancellationToken: Ct);
        var late = await opened.VoidRoundAsync(settled, null, actor, "smokeadmin", Ip, Ct);
        Assert.True((await world.Store.ResignAsync(loser.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));
        Assert.Equal(1, await world.Store.RunVoidOrdersAsync(Ct));
        Assert.Equal("3 settled before the void", await db.ScalarAsync<string>($"SELECT status || ' ' || reason FROM game.coup_void_order WHERE id = {late.Id}"));
        Assert.Equal((short)CoUpRoundStatus.Settled, await world.StatusAsync(settled));
        Assert.Equal(CoUpWorld.Funds - (10 * CoUpWorld.Stake), await world.BalanceAsync(loser, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CoUpRound} AND reference_id = {settled} AND kind = {(short)TransactionKind.VoidRefund}"));
        Assert.Contains(JsonNode.Parse(await opened.BoardAsync(DateTimeOffset.UnixEpoch, Ct))!["voids"]!.AsArray(), v => v!["id"]!.GetValue<long>() == late.Id);
    }

    private static CoUpBotsInput Bots(short skill = 2, short give = 0) => new(true, skill, 3000, 10000, 1, 5, 70, null, give);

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

    private static char Letter(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => 'P',
        PieceKind.Advisor => 'A',
        PieceKind.Elephant => 'E',
        PieceKind.Horse => 'H',
        PieceKind.Cannon => 'C',
        PieceKind.Chariot => 'R',
        _ => 'K',
    };
}
