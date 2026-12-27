using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// Lô Đề's REST calls on the generation-B wire (LoDeClassicRest; docs/cong/go88/HOP-DONG-LO-DE.md §3) answered over HTTP by the host's
/// own pipeline, from stations, draws, tickets and kept sheets on real PostgreSQL, the host's clock set
/// (<see cref="FakeTimeProvider"/>) to 15:00 of Wednesday 28 October 2026 in Hồ Chí Minh City: every answer compared WHOLE with the
/// text the client must read — each name as its code reads it, the money in coins, the sheets as the state lottery published them.
/// Expected values come from the contract, the approved catalog (V132, V851) and the published sheets, never from the code under
/// test. A body is compared once parsed and written again with its letters unescaped (<see cref="Readable"/>).
/// </summary>
public sealed class LoDeClassicRestTests(PostgresFixture fixture)
{
    // The South's sub-modes (V132).
    private const short Lo2 = 1;
    private const short Da2 = 3;
    private const short DeDacBiet = 10;

    // The stations' numbers (V851).
    private const short MienBac = 1;
    private const short CanThoId = 23;
    private const short TayNinhId = 25;

    private const string Closed = "Đã hết thời gian chốt sổ của ngày này, vui lòng chọn ngày khác!";

    /// <summary>15:00 in Hồ Chí Minh City on Wednesday 28 October 2026: the South draws at 16:15, its sale ends at 16:00.</summary>
    private static readonly DateTimeOffset Afternoon = new(2026, 10, 28, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Day = new(2026, 10, 28);

    /// <summary>Cần Thơ's sheet of 28 October 2026 as published (special 155455).</summary>
    private static readonly PrizeSheet CanTho = new(
        SheetLayout.CentralAndSouth,
        ["155455", "71298", "81976", "02541", "36560", "63510", "35884", "14690", "59504", "54504", "43938", "42228", "2295", "7001", "1504", "3205", "043", "59"]);

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_player_is_the_token_of_the_url_and_is_answered_under_rows_without_its_rates()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(123_000, Ct);

        // No rates: the client uses the catalog's own rate and keeps the history at version 1 (§3.2).
        Assert.Equal(
            $$$"""{"rows":{"displayName":"name{{{player.Id}}}"}}""",
            Readable(await GetAsync(client, identity.TokenOf(player), "/lode/user")));

        foreach (var path in new[] { "/lode/user", "/lode/user?token=nobody" })
        {
            using var refused = await client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("""{"msg":"Token Không được xác thực"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
        }
    }

    [Fact]
    public async Task The_stations_of_a_day_come_north_first_each_with_its_number_and_its_region_s_cutoff()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        // Wednesday: the North (18:00), Đà Nẵng and Khánh Hòa (17:00), Đồng Nai, Cần Thơ and Sóc Trăng (16:00).
        Assert.Equal(
            """{"rows":[{"id":1,"name":"Miền Bắc","region":"bac","time_release":"18:00:00"},{"id":6,"name":"Đà Nẵng","region":"trung","time_release":"17:00:00"},{"id":7,"name":"Khánh Hòa","region":"trung","time_release":"17:00:00"},{"id":22,"name":"Đồng Nai","region":"nam","time_release":"16:00:00"},{"id":23,"name":"Cần Thơ","region":"nam","time_release":"16:00:00"},{"id":24,"name":"Sóc Trăng","region":"nam","time_release":"16:00:00"}]}""",
            Readable(await GetAsync(client, null, "/lode/lotte/cities?date=28-10-2026")));

        // A Sunday, its date as the client's calendar writes one (no leading zero, LC:1405-1418).
        Assert.Equal(
            "1 Miền Bắc | 15 Kon Tum | 3 Huế | 7 Khánh Hòa | 34 Tiền Giang | 35 Kiên Giang | 36 Đà Lạt",
            Named(await GetAsync(client, null, "/lode/lotte/cities?date=1-11-2026")));

        using var refused = await client.GetAsync("/lode/lotte/cities?date=32-10-2026", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("""{"msg":"Ngày không hợp lệ!"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task Every_station_is_in_all_provinces_with_the_number_and_the_region_the_statistics_picker_looks_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        var rows = JsonNode.Parse(await GetAsync(client, null, "/lode/lotte/all-provinces"))!["rows"]!.AsArray();

        Assert.Equal(36, rows.Count);
        Assert.Equal("1 Miền Bắc bac", $"{rows[0]!["id"]} {rows[0]!["name"]} {rows[0]!["region"]}");
        var daLat = Assert.Single(rows, row => row!["name"]!.GetValue<string>() == "Đà Lạt");
        Assert.Equal("36 nam", $"{daLat!["id"]} {daLat["region"]}");
        // North, then Centre, then South — each region whole, in the order the cities of a day come in.
        Assert.Equal(
            "b" + new string('t', 14) + new string('n', 21),
            string.Concat(rows.Select(row => row!["region"]!.GetValue<string>()[0])));
        // The picker looks a station's id and its region up by its NAME (LC:2050-2076): each name is its own.
        Assert.Equal(36, rows.Select(row => row!["name"]!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(36, rows.Select(row => row!["id"]!.GetValue<int>()).Distinct().Count());
        Assert.All(rows, row => Assert.Contains(row!["region"]!.GetValue<string>(), (string[])["bac", "trung", "nam"]));
    }

    [Fact]
    public async Task Each_region_s_catalog_is_what_the_client_s_pickers_look_up_by_type_and_code()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        var south = await CatalogAsync(client, "nam");
        Assert.Equal(16, south.Guides);
        Assert.Equal(
            """
            {"rows":[{"type":"loto","name":"Bao Lô","children":[{"id":1,"code":"loto_2so","name":"Lô 2 Số","rate":98,"pay_number":18,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":2,"code":"loto_3so","name":"Lô 3 Số","rate":950,"pay_number":17,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000}]},{"type":"loda","name":"Lô Đá","children":[{"id":3,"code":"da_2so","name":"Đá 2","rate":36,"pay_number":1,"guide":"…","max_number":2,"min_amount":1000,"max_amount":900000000},{"id":4,"code":"da_3so","name":"Đá 3","rate":240,"pay_number":1,"guide":"…","max_number":3,"min_amount":1000,"max_amount":900000000},{"id":5,"code":"da_4so","name":"Đá 4","rate":1700,"pay_number":1,"guide":"…","max_number":4,"min_amount":1000,"max_amount":900000000}]},{"type":"lotruot","name":"Lô Trượt","children":[{"id":14,"code":"lotruot4","name":"Trượt Xiên 4","rate":2,"pay_number":1,"guide":"…","max_number":4,"min_amount":1000,"max_amount":900000000},{"id":15,"code":"lotruot8","name":"Trượt Xiên 8","rate":4.3,"pay_number":1,"guide":"…","max_number":8,"min_amount":1000,"max_amount":900000000},{"id":16,"code":"lotruot10","name":"Trượt Xiên 10","rate":6.4,"pay_number":1,"guide":"…","max_number":10,"min_amount":1000,"max_amount":900000000}]},{"type":"dauduoi","name":"Đầu Đuôi","children":[{"id":6,"code":"dauduoi_dau","name":"Đầu","rate":9.8,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":7,"code":"dauduoi_duoi","name":"Đuôi","rate":9.8,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000}]},{"type":"de","name":"Đánh Đề","children":[{"id":8,"code":"de_dauduoi","name":"Đề Đầu Đuôi","rate":98,"pay_number":2,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":9,"code":"de_dau","name":"Đề Đầu","rate":98,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":10,"code":"de_dacbiet","name":"Đề Đặc Biệt","rate":98,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000}]},{"type":"xiuchu","name":"Xỉu Chủ","children":[{"id":11,"code":"xiuchu_dau","name":"Xỉu Chủ Đầu","rate":950,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":12,"code":"xiuchu_duoi","name":"Xỉu Chủ Đuôi","rate":950,"pay_number":1,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000},{"id":13,"code":"xiuchu_dauduoi","name":"Xỉu Chủ Đầu Đuôi","rate":950,"pay_number":2,"guide":"…","max_number":0,"min_amount":1000,"max_amount":900000000}]}]}
            """.Trim(),
            south.Json);

        // The groups and the children of each region, by place: the words LC:1441-1665 looks up, tab by tab.
        Assert.Equal(
            "loto[loto_2so loto_3so] loxien[loxien_2so loxien_3so loxien_4so] lotruot[lotruot4 lotruot8 lotruot10] dauduoi[dauduoi_dau dauduoi_duoi] de[de_dau de_dacbiet] 3cang[3cang]",
            Shape((await CatalogAsync(client, "bac")).Json));
        Assert.Equal(
            "loto[loto_2so loto_3so] loxien[loxien_2so loxien_3so loxien_4so] lotruot[lotruot4 lotruot8 lotruot10] dauduoi[dauduoi_dau dauduoi_duoi] de[de_dau de_dacbiet] 3cang[xiuchu_dau xiuchu_duoi xiuchu_dauduoi]",
            Shape((await CatalogAsync(client, "trung")).Json));

        using var none = await client.GetAsync("/lode/lotte/categories/tay", Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Equal("""{"msg":"Miền không hợp lệ!"}""", Readable(await none.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task An_order_is_previewed_writing_nothing_then_sold_as_one_ticket_on_its_station_s_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);

        // Step 1: everything checked, nothing written; the client reads nothing of the body but needs truthy JSON.
        Assert.Equal(
            (HttpStatusCode.OK, "{}"),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Da2, "\"55\",\"59\"", "1", confirm: false)));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));

        // Step 2: sold, its money in the draw's escrow. 1 K a number, Lô 2 Số over 18 prizes and two numbers: 36 K.
        Assert.Equal(
            (HttpStatusCode.OK, "{}"),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Lo2, "\"55\",\"07\"", "36")));
        Assert.Equal(64_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(36_000, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal("20:1", await world.TransactionsAsync(draw.Id));
        Assert.Equal("55,07", await db.ScalarAsync<string>($"SELECT array_to_string(numbers, ',') FROM game.lode_ticket WHERE draw_id = {draw.Id}"));

        // The K string is read as an exact decimal: 1.5 K a number over 18 prizes is 27,000 coins to the coin.
        Assert.Equal(
            (HttpStatusCode.OK, "{}"),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Lo2, "\"08\"", "27", unit: "1.5")));
        Assert.Equal(37_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_500L, await db.ScalarAsync<long>($"SELECT unit_stake FROM game.lode_ticket WHERE draw_id = {draw.Id} ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_refused_order_is_answered_its_own_words_at_both_steps_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var poor = await world.Players.PlayerAsync(10_000, Ct);
        var token = identity.TokenOf(poor);

        (HttpStatusCode, string)[] refused =
        [
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Da2, "\"55\"", "1")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "2")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "0.999", unit: "0.999")),
            // L2: a K string of more than three decimals is not a whole number of coins — refused, never rounded.
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1.0001", unit: "1.0001")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, 99, "\"55\"", "1")),
            await PostAsync(client, token, "/lode/lotte/order", Order(999, DeDacBiet, "\"55\"", "1")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1", region: "bac")),
            // Cần Thơ draws on Wednesdays: Thursday is no draw of its, and the Wednesday a week on is past the window on sale.
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1", date: "29-10-2026")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1", date: "4-11-2026")),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1", date: "27-10-2026")),
            await PostAsync(client, token, "/lode/lotte/order", "{\"amount\":\"1\""),
            await PostAsync(client, null, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")),
            // The first step refuses what the second would: nothing is held between them.
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, Da2, "\"55\"", "1", confirm: false)),
        ];

        Assert.Equal(
            [
                (HttpStatusCode.BadRequest, """{"msg":"Số dư trong tài khoản không đủ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Bạn cần chọn 2 số!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Tổng tiền cược không khớp, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Tiền cược tối thiểu cho 1 con là 1,000"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Số tiền cược phải là số xu nguyên, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Loại cược không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Đài này không xổ vào ngày đã chọn, vui lòng chọn ngày khác!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Chỉ nhận vé trong 6 ngày tới, vui lòng chọn ngày khác!"}"""),
                (HttpStatusCode.BadRequest, $$"""{"msg":"{{Closed}}"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Yêu cầu không hợp lệ, vui lòng thử lại"}"""),
                (HttpStatusCode.Unauthorized, """{"msg":"Token Không được xác thực"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Bạn cần chọn 2 số!"}"""),
            ],
            refused);

        // Past its cutoff on the database's clock: closed, whoever drives. With the game's switch closed: maintenance.
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.Equal(
            (HttpStatusCode.BadRequest, $$"""{"msg":"{{Closed}}"}"""),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        Assert.Equal(
            (HttpStatusCode.BadRequest, """{"msg":"Trò chơi đang bảo trì"}"""),
            await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")));

        Assert.Equal(10_000, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
        Assert.Equal(string.Empty, await world.TransactionsAsync(draw.Id));
    }

    /// <summary>
    /// The game's brake, on a draw that is still open and would otherwise sell (the lead, 2026-12-27): 302 has a week of draws open at a
    /// time, so "let the open ones run out" would mean selling for days after the admin closed the game. Both steps of the order are told
    /// the same thing, nothing reaches the books, and opening the game again sells as before — the pause takes nothing away from what was
    /// bought while it was open.
    /// </summary>
    [Fact]
    public async Task A_game_its_switch_has_paused_sells_nothing_on_a_draw_that_is_still_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var player = await world.Players.PlayerAsync(500_000, Ct);
        var token = identity.TokenOf(player);
        var switches = new GameSwitchStore(db.App);

        // Open, and the draw open with it: one ticket of Đề Đặc Biệt sells for 1 K.
        Assert.Equal((HttpStatusCode.OK, "{}"), await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")));
        Assert.Equal(499_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));

        // Paused. The draw is untouched — still open, still before its cutoff — and the answer is maintenance, not "the sale has ended".
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        Assert.Equal(
            (short)LoDeDrawStatus.Open,
            await db.ScalarAsync<short>($"SELECT status FROM game.lode_draw WHERE id = {draw.Id.ToString(CultureInfo.InvariantCulture)}"));
        Assert.Equal(
            [
                (HttpStatusCode.BadRequest, """{"msg":"Trò chơi đang bảo trì"}"""),
                // The step that only weighs the ticket is refused too: it must never answer "go on" to an order the next step will not take.
                (HttpStatusCode.BadRequest, """{"msg":"Trò chơi đang bảo trì"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Trò chơi đang bảo trì"}"""),
            ],
            new[]
            {
                await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")),
                await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1", confirm: false)),
                await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrderOf(CanThoId)),
            });

        // Nothing moved: the one ticket of before, its one transaction, the balance of before.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
        Assert.Equal("20:1", await world.TransactionsAsync(draw.Id));
        Assert.Equal(499_000, await world.BalanceAsync(player.Main, Ct));

        // Open again: the same order sells again, on the same draw.
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: true, "the tests", "over", Ct));
        Assert.Equal((HttpStatusCode.OK, "{}"), await PostAsync(client, token, "/lode/lotte/order", Order(CanThoId, DeDacBiet, "\"55\"", "1")));
        Assert.Equal(498_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
    }

    [Fact]
    public async Task The_results_tell_a_station_s_kept_sheet_under_its_number_and_nothing_while_none_is_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = new LoDeClassicStore(db.App);
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        // No sheet kept: result null, HTTP 200 — the client then says "Hiện chưa có kết quả!" (LC:905, 974).
        Assert.Equal(
            """{"rows":{"result":null}}""",
            Readable(await GetAsync(client, null, $"/lode/lotte/results?date=28-10-2026&city={CanThoId}")));

        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        await classic.KeepSheetAsync("mienbac", Region.North, Day, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);

        Assert.Equal(
            """{"rows":{"result":{"city_id":23,"special":"155455","prize1":"71298","prize2":"81976","prize3":"02541-36560","prize4":"63510-35884-14690-59504-54504-43938-42228","prize5":"2295","prize6":"7001-1504-3205","prize7":"043","prize8":"59"}}}""",
            Readable(await GetAsync(client, null, $"/lode/lotte/results?date=28-10-2026&city={CanThoId}")));
        // The North has no eighth prize: it comes empty, which the client reads as none (LC:914-915).
        Assert.Equal(
            """{"rows":{"result":{"city_id":1,"special":"74175","prize1":"18190","prize2":"62731-30468","prize3":"95839-63573-61608-11741-53427-95088","prize4":"4748-4683-0750-5861","prize5":"5728-8517-1385-6152-3575-1561","prize6":"001-997-249","prize7":"58-30-05-41","prize8":""}}}""",
            Readable(await GetAsync(client, null, $"/lode/lotte/results?date=28-10-2026&city={MienBac}")));

        using var refused = await client.GetAsync("/lode/lotte/results?date=28-10-2026&city=cantho", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("""{"msg":"Đài không hợp lệ!"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task The_statistics_of_a_station_come_without_rows_counting_the_lo_of_its_kept_sheets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        await new LoDeClassicStore(db.App).KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);

        // One sheet: 04 came three times (59504, 54504, 1504), fifteen others once, and the rest have been out one draw.
        Assert.Equal(
            """
            {"less":[{"number":"01","count":1,"change":1},{"number":"05","count":1,"change":1},{"number":"10","count":1,"change":1},{"number":"28","count":1,"change":1},{"number":"38","count":1,"change":1},{"number":"41","count":1,"change":1},{"number":"43","count":1,"change":1},{"number":"55","count":1,"change":1},{"number":"59","count":1,"change":1},{"number":"60","count":1,"change":1}],"more":[{"number":"04","count":3,"change":3},{"number":"01","count":1,"change":1},{"number":"05","count":1,"change":1},{"number":"10","count":1,"change":1},{"number":"28","count":1,"change":1},{"number":"38","count":1,"change":1},{"number":"41","count":1,"change":1},{"number":"43","count":1,"change":1},{"number":"55","count":1,"change":1},{"number":"59","count":1,"change":1}],"not":[{"number":"00","count":1,"change":0},{"number":"02","count":1,"change":0},{"number":"03","count":1,"change":0},{"number":"06","count":1,"change":0},{"number":"07","count":1,"change":0},{"number":"08","count":1,"change":0},{"number":"09","count":1,"change":0},{"number":"11","count":1,"change":0},{"number":"12","count":1,"change":0},{"number":"13","count":1,"change":0}]}
            """.Trim(),
            Readable(await GetAsync(client, null, $"/lode/lotte/stats?city_id={CanThoId}&size=50")));
    }

    [Fact]
    public async Task The_history_tells_each_ticket_its_draw_s_day_and_what_it_got_back_page_by_page()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var canTho = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var dongNai = await world.OpenAsync(lease, Plan("dongnai"), Ct);
        var tayNinh = await world.OpenAsync(lease, Plan("tayninh", Day.AddDays(1)), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);
        foreach (var (drawId, number) in new[] { (canTho.Id, "55"), (canTho.Id, "11"), (dongNai.Id, "55"), (tayNinh.Id, "55") })
        {
            Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, drawId, DeDacBiet, 1_000, 1_000, number), Ct)).IsSold);
        }

        foreach (var draw in new[] { canTho, dongNai })
        {
            await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
            Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        }

        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        Assert.True(await world.Store.WriteSheetAsync(lease, canTho.Id, CanTho, LoDeSheetSource.Sources, Ct));
        Assert.True(await world.Store.SettleAsync(lease, canTho.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, dongNai.Id, Ct));
        var tickets = await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id DESC) FROM game.lode_ticket");
        var id = tickets.Split(',');

        // Newest first: Tây Ninh's waiting, Đồng Nai's voided (its cost given back), Cần Thơ's lost, Cần Thơ's won.
        Assert.Equal(
            $$$"""
            {"rows":[{{{Row(id[0], "29-10-2026", "Tây Ninh", "55", 0, 0)}}},{{{Row(id[1], "28-10-2026", "Đồng Nai", "55", 1000, 3)}}},{{{Row(id[2], "28-10-2026", "Cần Thơ", "11", 0, 2)}}},{{{Row(id[3], "28-10-2026", "Cần Thơ", "55", 98000, 1)}}}],"attrs":{"last_page":1,"total":4}}
            """.Trim(),
            Readable(await GetAsync(client, token, "/lode/user/history?from=28-10-2026&to=29-10-2026&page=1&limit=10")));

        var paged = JsonNode.Parse(await GetAsync(client, token, "/lode/user/history?from=28-10-2026&to=29-10-2026&page=2&limit=3"))!;
        Assert.Equal(2, paged["attrs"]!["last_page"]!.GetValue<int>());
        Assert.Equal(4, paged["attrs"]!["total"]!.GetValue<int>());
        Assert.Equal(98_000, Assert.Single(paged["rows"]!.AsArray())!["amount_win"]!.GetValue<long>());

        using var refused = await client.GetAsync("/lode/user/history?from=28-10-2026&to=29-10-2026", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    /// <summary>One Đề Đặc Biệt ticket of a southern station, 1,000 a number, as TLL:34-56 reads it.</summary>
    private static string Row(string id, string date, string name, string numbers, long amountWin, int status) =>
        $$"""{"id":{{id}},"date":"{{date}}","city":{"name":"{{name}}"},"category":{"name":"Đề Đặc Biệt"},"numbers":"{{numbers}}","amount":1000,"amount_one":1000,"amount_win":{{amountWin}},"status":{{status}}}""";

    /// <summary>"id name" of each station of a cities answer, in order.</summary>
    private static string Named(string body) => string.Join(" | ", JsonNode.Parse(body)!["rows"]!.AsArray()
        .Select(row => $"{row!["id"]!.GetValue<int>()} {row["name"]!.GetValue<string>()}"));

    /// <summary>A region's catalog with each guide checked as the client reads it (two sentences, the rate's place) and replaced by "…".</summary>
    private static async Task<(string Json, int Guides)> CatalogAsync(HttpClient client, string region)
    {
        var catalog = JsonNode.Parse(await GetAsync(client, null, $"/lode/lotte/categories/{region}"))!;
        var guides = 0;
        foreach (var child in catalog["rows"]!.AsArray().SelectMany(group => group!["children"]!.AsArray()))
        {
            var guide = child!["guide"]!.GetValue<string>();
            Assert.Contains("{{ODDS}}", guide, StringComparison.Ordinal);
            Assert.True(guide.Split(". ").Length >= 2, guide);
            child["guide"] = "…";
            guides++;
        }

        return (catalog.ToJsonString(Unescaped), guides);
    }

    /// <summary>"type[child codes]" of each group, in order.</summary>
    private static string Shape(string catalog) => string.Join(' ', JsonNode.Parse(catalog)!["rows"]!.AsArray().Select(group =>
        $"{group!["type"]!.GetValue<string>()}[{string.Join(' ', group["children"]!.AsArray().Select(child => child!["code"]!.GetValue<string>()))}]"));

    /// <summary>An order as LRH:125-137 writes it: the amounts as strings of thousands of coins, the day DD-MM-YYYY.</summary>
    /// <summary>A Nuôi số order (§4) of one station on 28 October: Đề Đặc Biệt, one number, 1 K a session.</summary>
    private static string AutoOrderOf(short station) =>
        $$"""{"from_date":"28-10-2026","to_date":"28-10-2026","city_ids":[{{station}}],"category_id":{{DeDacBiet}},"numbers":["55"],"amount":"1","region":"nam"}""";

    private static string Order(short station, short category, string numbers, string amount, string region = "nam", string date = "28-10-2026", bool confirm = true, string unit = "1") =>
        $$"""{"amount":"{{amount}}","city_id":{{station}},"category_id":{{category}},"numbers":[{{numbers}}],"amount_one":"{{unit}}","date":"{{date}}","region":"{{region}}","confirm":{{(confirm ? "true" : "false")}}}""";

    /// <summary>A southern station's draw of <paramref name="day"/> (28 October by default), on sale since an hour ago, closing in five minutes.</summary>
    private static LoDeDrawPlan Plan(string station, DateOnly? day = null)
    {
        var now = DateTimeOffset.UtcNow;
        var of = day ?? Day;
        return new LoDeDrawPlan(station, LoDeClassicOptions.KeyOf(of), of, Region.South, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }

    /// <summary>The body parsed and written again with its letters unescaped: the same names, order and numbers.</summary>
    private static string Readable(string body) => JsonNode.Parse(body)!.ToJsonString(Unescaped);

    /// <summary>A GET as sendGetHttpRequest sends it: the token on the URL, no header (§2.2, §2.3); the body of a 200.</summary>
    private static async Task<string> GetAsync(HttpClient client, string? token, string path)
    {
        var url = token is null ? path : path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "token=" + token;
        using var response = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A POST as sendPostHttpRequest sends it: JSON, the token on the URL, no header.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(HttpClient client, string? token, string path, string json)
    {
        var url = token is null ? path : path + "?token=" + token;
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(url, content, Ct);
        return (response.StatusCode, Readable(await response.Content.ReadAsStringAsync(Ct)));
    }

    private static Task<WebApplication> StartAsync(TestDatabase db, IIdentityService identity, TimeProvider clock) =>
        LoDeClassicRestHost.StartAsync(db, identity, clock, Ct);
}
