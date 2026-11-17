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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// Lô Đề's REST calls (LoDeClassicRest; docs/HOP-DONG-LO-DE.md §3) answered over HTTP by the host's own pipeline, from stations,
/// draws, tickets and kept sheets on real PostgreSQL, the host's clock set (<see cref="FakeTimeProvider"/>) to an afternoon of
/// Wednesday 28 October 2026 in Hồ Chí Minh City: every answer compared WHOLE with the text the client must read — each name as
/// its code reads it, the amounts in coins, the sheets as the state lottery published them. Expected values come from the
/// contract, the approved catalog (V132) and the published sheets, never from the code under test. A body is compared once
/// parsed and written again with its letters unescaped (<see cref="Readable"/>).
/// </summary>
public sealed class LoDeClassicRestTests(PostgresFixture fixture)
{
    // The South's (V132).
    private const short Lo2 = 1;
    private const short Da2 = 3;
    private const short DeDacBiet = 10;

    private const string PastCutoff = "*Đã hết thời gian chốt sổ hôm nay. Vé cược sẽ được tính cho ngày hôm sau";

    private const string Closed = "Đã hết thời gian chốt sổ của ngày này, vui lòng chọn ngày khác!";

    private const string NoPrize =
        """{"SPECIAL":"","PRIZE1":"","PRIZE2":"","PRIZE3":"","PRIZE4":"","PRIZE5":"","PRIZE6":"","PRIZE7":"","PRIZE8":""}""";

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
    public async Task The_remote_configuration_is_base64_of_the_three_domains_on_the_host_that_was_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/lode/config");
        request.Headers.Host = "game.example.vn";

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"sport_domain":"https://game.example.vn/lode","ws_sport_domain":"wss://game.example.vn/lode/ws","api_domain":"https://game.example.vn"}""",
            Encoding.UTF8.GetString(Convert.FromBase64String(await response.Content.ReadAsStringAsync(Ct))));
    }

    [Fact]
    public async Task The_player_is_answered_its_balance_and_the_days_the_pickers_open_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var clock = new FakeTimeProvider(Afternoon);
        await using var app = await StartAsync(db, identity, clock);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(123_000, Ct);

        Assert.Equal(
            $$$"""{"rows":{"balance":123000,"displayName":"name{{{player.Id}}}"}}""",
            Readable(await GetAsync(client, identity.TokenOf(player), "/lode/user")));
        using (var refused = await client.GetAsync("/lode/user", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("""{"msg":"Token Không được xác thực"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
        }

        // The first day on sale: today until the North's cutoff (18:00), the last of the day; tomorrow from then on.
        Assert.Equal("""{"rows":{"date":"28-10-2026"}}""", Readable(await GetAsync(client, null, "/lode/startdate")));
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 28, 11, 0, 0, TimeSpan.Zero));
        Assert.Equal("""{"rows":{"date":"29-10-2026"}}""", Readable(await GetAsync(client, null, "/lode/startdate")));

        // The newest day with a result: yesterday while none is kept.
        Assert.Equal("""{"rows":{"date":"27-10-2026"}}""", Readable(await GetAsync(client, null, "/lode/lastdate")));
        await new LoDeClassicStore(db.App).KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        Assert.Equal("""{"rows":{"date":"28-10-2026"}}""", Readable(await GetAsync(client, null, "/lode/lastdate")));
    }

    [Fact]
    public async Task The_stations_of_a_day_come_north_first_each_counting_down_to_its_region_s_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var clock = new FakeTimeProvider(Afternoon);
        await using var app = await StartAsync(db, new TokenIdentity(), clock);
        using var client = app.GetTestClient();

        // Wednesday: the North at 18:15, Đà Nẵng and Khánh Hòa at 17:15, Đồng Nai, Cần Thơ and Sóc Trăng at 16:15.
        Assert.Equal(
            """{"rows":[{"name":"Miền Bắc","code":"mienbac","region":"bac","second_left":"03:15:00"},{"name":"Đà Nẵng","code":"danang","region":"trung","second_left":"02:15:00"},{"name":"Khánh Hòa","code":"khanhhoa","region":"trung","second_left":"02:15:00"},{"name":"Đồng Nai","code":"dongnai","region":"nam","second_left":"01:15:00"},{"name":"Cần Thơ","code":"cantho","region":"nam","second_left":"01:15:00"},{"name":"Sóc Trăng","code":"soctrang","region":"nam","second_left":"01:15:00"}]}""",
            Readable(await GetAsync(client, null, "/lode/cities?date=28-10-2026")));

        // A Sunday's Central, its date as the client writes one (no leading zero); the count is to the region's next draw.
        Assert.Equal(
            """{"rows":[{"name":"Kon Tum","code":"kontum","region":"trung","second_left":"02:15:00"},{"name":"Huế","code":"hue","region":"trung","second_left":"02:15:00"},{"name":"Khánh Hòa","code":"khanhhoa","region":"trung","second_left":"02:15:00"}]}""",
            Readable(await GetAsync(client, null, "/lode/cities?date=1-11-2026&region=trung")));

        // The South drawn at 16:15: its count turns to tomorrow's (the client's clock shows 23:xx, Timer.ts:60-102).
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 28, 9, 30, 0, TimeSpan.Zero));
        Assert.Equal(
            """{"rows":[{"name":"Đồng Nai","code":"dongnai","region":"nam","second_left":"23:45:00"},{"name":"Cần Thơ","code":"cantho","region":"nam","second_left":"23:45:00"},{"name":"Sóc Trăng","code":"soctrang","region":"nam","second_left":"23:45:00"}]}""",
            Readable(await GetAsync(client, null, "/lode/cities?date=28-10-2026&region=nam")));

        foreach (var (path, words) in new[] { ("/lode/cities?date=32-10-2026", "Ngày không hợp lệ!"), ("/lode/cities?date=28-10-2026&region=tay", "Miền không hợp lệ!") })
        {
            using var refused = await client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal($$"""{"msg":"{{words}}"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
        }
    }

    [Fact]
    public async Task Each_region_s_catalog_is_what_the_client_s_pickers_index_the_south_s_de_with_its_head_and_tail_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        var south = await CatalogAsync(client, "nam");
        Assert.Equal(16, south.Guides);
        Assert.Equal(
            """
            {"rows":[{"type":"loto","name":"Bao Lô","children":[{"id":1,"code":"loto_2so","name":"Lô 2 Số","rate":98,"pay_number":18,"guide":"…"},{"id":2,"code":"loto_3so","name":"Lô 3 Số","rate":950,"pay_number":17,"guide":"…"}]},{"type":"loda","name":"Lô Đá","children":[{"id":3,"code":"loda_2so","name":"Đá 2","rate":36,"pay_number":1,"guide":"…"},{"id":4,"code":"loda_3so","name":"Đá 3","rate":240,"pay_number":1,"guide":"…"},{"id":5,"code":"loda_4so","name":"Đá 4","rate":1700,"pay_number":1,"guide":"…"}]},{"type":"lotruot","name":"Lô Trượt","children":[{"id":14,"code":"lotruot4","name":"Trượt Xiên 4","rate":2,"pay_number":1,"guide":"…"},{"id":15,"code":"lotruot8","name":"Trượt Xiên 8","rate":4.3,"pay_number":1,"guide":"…"},{"id":16,"code":"lotruot10","name":"Trượt Xiên 10","rate":6.4,"pay_number":1,"guide":"…"}]},{"type":"dauduoi","name":"Đầu Đuôi","children":[{"id":6,"code":"dauduoi_dau","name":"Đầu","rate":9.8,"pay_number":1,"guide":"…"},{"id":7,"code":"dauduoi_duoi","name":"Đuôi","rate":9.8,"pay_number":1,"guide":"…"}]},{"type":"de","name":"Đánh Đề","children":[{"id":8,"code":"de_dauduoi","name":"Đề Đầu Đuôi","rate":98,"pay_number":2,"guide":"…"},{"id":9,"code":"de_dau","name":"Đề Đầu","rate":98,"pay_number":1,"guide":"…"},{"id":10,"code":"de_dacbiet","name":"Đề Đặc Biệt","rate":98,"pay_number":1,"guide":"…"}]},{"type":"xiuchu","name":"Xỉu Chủ","children":[{"id":11,"code":"xiuchu_dau","name":"Xỉu Chủ Đầu","rate":950,"pay_number":1,"guide":"…"},{"id":12,"code":"xiuchu_duoi","name":"Xỉu Chủ Đuôi","rate":950,"pay_number":1,"guide":"…"},{"id":13,"code":"xiuchu_dauduoi","name":"Xỉu Chủ Đầu Đuôi","rate":950,"pay_number":2,"guide":"…"}]}]}
            """.Trim(),
            south.Json);

        // The North's and the Central's groups and their children by place (contract §3.4).
        Assert.Equal(
            "loto[loto_2so loto_3so] loxien[loxien_2so loxien_3so loxien_4so] lotruot[lotruot4 lotruot8 lotruot10] dauduoi[dauduoi_dau dauduoi_duoi] de[de_dau de_dacbiet] 3cang[3cang]",
            Shape((await CatalogAsync(client, "bac")).Json));
        Assert.Equal(
            "loto[loto_2so loto_3so] loda[loda_2so loda_3so loda_4so] lotruot[lotruot4 lotruot8 lotruot10] dauduoi[dauduoi_dau dauduoi_duoi] de[de_dau de_dacbiet] 3cang[3cang_dau 3cang_duoi 3cang_dauduoi]",
            Shape((await CatalogAsync(client, "trung")).Json));

        using var none = await client.GetAsync("/lode/categories/tay", Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Equal("""{"msg":"Miền không hợp lệ!"}""", Readable(await none.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task An_order_is_previewed_writing_nothing_then_sold_as_one_ticket_on_its_station_s_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var clock = new FakeTimeProvider(Afternoon);
        await using var app = await StartAsync(db, identity, clock);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);

        // Step 1: its day, its numbers joined with "-", its amounts, an hour to the cutoff — nothing written.
        Assert.Equal(
            (HttpStatusCode.OK, """{"rows":{"date":"28-10-2026","numbers":"55-59","amount_one":1000,"amount":1000,"remainingTime":3600,"note":""}}"""),
            await PostAsync(client, token, "/lode/order", Order("cantho", Da2, "\"55\",\"59\"", "1000", confirm: false)));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));

        // Step 2: sold, its money in the draw's escrow.
        Assert.Equal(
            (HttpStatusCode.OK, """{"success":true,"msg":"Đánh đề thành công"}"""),
            await PostAsync(client, token, "/lode/order", Order("cantho", Lo2, "\"55\",\"07\"", "36000")));
        Assert.Equal(64_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(36_000, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal("20:1", await world.TransactionsAsync(draw.Id));
        Assert.Equal("55,07", await db.ScalarAsync<string>($"SELECT array_to_string(numbers, ',') FROM game.lode_ticket WHERE draw_id = {draw.Id}"));

        // The cutoff come on the host's clock: the preview offers the station's next draw day, with the client's own words.
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 28, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(
            (HttpStatusCode.OK, $$$"""{"rows":{"date":"04-11-2026","numbers":"55","amount_one":1000,"amount":1000,"remainingTime":0,"note":"{{{PastCutoff}}}"}}"""),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000", confirm: false)));
    }

    [Fact]
    public async Task A_refused_order_is_answered_the_client_s_own_words_and_writes_nothing()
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
            await PostAsync(client, token, "/lode/order", Order("cantho", Lo2, "\"55\"", "18000")),
            await PostAsync(client, token, "/lode/order", Order("cantho", Da2, "\"55\"", "1000")),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "2000")),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "999", unit: "999")),
            await PostAsync(client, token, "/lode/order", Order("cantho", 99, "\"55\"", "1000")),
            await PostAsync(client, token, "/lode/order", Order("hanoi", DeDacBiet, "\"55\"", "1000")),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000", region: "bac")),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000", date: "4-11-2026")),
            await PostAsync(client, token, "/lode/order", "{\"amount\":1000"),
            await PostAsync(client, null, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000")),
        ];

        Assert.Equal(
            [
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Số dư trong tài khoản không đủ!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Bạn cần chọn 2 số!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Tổng tiền cược không khớp, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Tiền cược tối thiểu cho 1 con là 1,000"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Loại cược không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, $$"""{"success":false,"msg":"{{Closed}}"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Dữ liệu không hợp lệ!"}"""),
                (HttpStatusCode.Unauthorized, """{"success":false,"msg":"Token Không được xác thực"}"""),
            ],
            refused);

        // Past its cutoff on the database's clock: closed, whoever drives. With the game's switch closed: maintenance.
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.Equal(
            (HttpStatusCode.BadRequest, $$"""{"success":false,"msg":"{{Closed}}"}"""),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000")));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        Assert.Equal(
            (HttpStatusCode.BadRequest, """{"success":false,"msg":"Trò chơi đang bảo trì"}"""),
            await PostAsync(client, token, "/lode/order", Order("cantho", DeDacBiet, "\"55\"", "1000")));

        Assert.Equal(10_000, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
        Assert.Equal(string.Empty, await world.TransactionsAsync(draw.Id));
    }

    [Fact]
    public async Task The_results_tell_a_station_s_kept_sheet_its_prizes_joined_with_a_dash_the_eighth_south_of_the_north_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = new LoDeClassicStore(db.App);
        await using var app = await StartAsync(db, new TokenIdentity(), new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();

        Assert.Equal(
            """{"rows":{"result":{"special":"","prize1":"","prize2":"","prize3":"","prize4":"","prize5":"","prize6":"","prize7":""}}}""",
            Readable(await GetAsync(client, null, "/lode/results?date=28-10-2026&city=cantho")));

        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        await classic.KeepSheetAsync("mienbac", Region.North, Day, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);

        Assert.Equal(
            """{"rows":{"result":{"special":"155455","prize1":"71298","prize2":"81976","prize3":"02541-36560","prize4":"63510-35884-14690-59504-54504-43938-42228","prize5":"2295","prize6":"7001-1504-3205","prize7":"043","prize8":"59"}}}""",
            Readable(await GetAsync(client, null, "/lode/results?date=28-10-2026&city=cantho")));
        // The day as the history's detail sends it (its "/" turned into "-", BettingHistoryRow.ts:62), and the North's.
        Assert.Equal(
            """{"rows":{"result":{"special":"74175","prize1":"18190","prize2":"62731-30468","prize3":"95839-63573-61608-11741-53427-95088","prize4":"4748-4683-0750-5861","prize5":"5728-8517-1385-6152-3575-1561","prize6":"001-997-249","prize7":"58-30-05-41"}}}""",
            Readable(await GetAsync(client, null, "/lode/results?date=28-10-2026&city=mienbac")));
    }

    [Fact]
    public async Task The_history_tells_each_ticket_what_it_got_and_the_ranking_the_best_real_winners_with_their_station()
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
        var tester = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);
        foreach (var (who, drawId, number) in new[] { (player, canTho.Id, "55"), (player, canTho.Id, "11"), (player, dongNai.Id, "55"), (player, tayNinh.Id, "55"), (tester, canTho.Id, "55"), (tester, canTho.Id, "55"), (loser, canTho.Id, "11") })
        {
            Assert.True((await world.Store.SellAsync(LoDeWorld.Order(who, drawId, DeDacBiet, 1_000, 1_000, number) with { GameId = LoDeWorld.Classic }, Ct)).IsSold);
        }

        await db.ScalarAsync<int>($"UPDATE identity.player SET username = 'e2e' || lpad({tester.Id}::text, 9, '0'), is_test_account = true WHERE id = {tester.Id} RETURNING 1");
        foreach (var draw in new[] { canTho, dongNai })
        {
            await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
            Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        }

        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        Assert.True(await world.Store.WriteSheetAsync(lease, canTho.Id, CanTho, LoDeSheetSource.Sources, Ct));
        Assert.True(await world.Store.SettleAsync(lease, canTho.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, dongNai.Id, Ct));

        // Newest first: Tây Ninh's waiting, Đồng Nai's voided, Cần Thơ's lost, Cần Thơ's won.
        Assert.Equal(
            $$$"""
            {"rows":[{{{Row("29/10/2026", "tayninh", "Tây Ninh", "55", "[]", 0, NoPrize, 0)}}},{{{Row("28/10/2026", "dongnai", "Đồng Nai", "55", "[]", 0, NoPrize, 3)}}},{{{Row("28/10/2026", "cantho", "Cần Thơ", "11", "[]", -1000, NoPrize, 2)}}},{{{Row("28/10/2026", "cantho", "Cần Thơ", "55", "[\"55\"]", 97000, NoPrize.Replace("\"SPECIAL\":\"\"", "\"SPECIAL\":\"155455\"", StringComparison.Ordinal), 1)}}}],"attrs":{"last_page":1}}
            """.Trim(),
            Readable(await GetAsync(client, token, "/lode/history?from=28-10-2026&to=29-10-2026&page=1&limit=10")));
        var paged = JsonNode.Parse(await GetAsync(client, token, "/lode/history?from=28-10-2026&to=29-10-2026&page=2&limit=3"))!;
        Assert.Equal(2, paged["attrs"]!["last_page"]!.GetValue<int>());
        Assert.Equal(97_000, Assert.Single(paged["rows"]!.AsArray())!["amount_win"]!.GetValue<long>());

        // The settled day's real winners: the test account and the loser left out; its station's name.
        Assert.Equal(
            $$"""{"rows":[{"rank":1,"displayName":"{{await NameAsync(db, player)}}","amount":96000,"city_name":"Cần Thơ"}]}""",
            Readable(await GetAsync(client, token, "/lode/winner-list?from=2026-10-28&to=2026-10-28&brand=sun&limit=20")));
    }

    /// <summary>
    /// With the virtual top on (owner 2026-10-29: "Chưa có bảng xếp hạng ảo"), a day's ranking ranks its real winners among the
    /// crowd's racers, each on a station of that day: every one of a day gone by, today only those whose station's sheet is kept
    /// (at 15:00, Cần Thơ's), none of a day to come — a test account never, and nothing written for the crowd.
    /// </summary>
    [Fact]
    public async Task With_the_virtual_top_on_a_day_s_ranking_ranks_its_real_winners_among_racers_each_on_a_station_of_that_day()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var crowd = new List<TestPlayer>();
        for (var i = 0; i < 30; i++)
        {
            crowd.Add(await world.Players.PlayerAsync(0, Ct));
        }

        await db.ScalarAsync<int>($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', crowd.Select(player => player.Id))}) RETURNING 1");
        var identity = new TokenIdentity();
        // The crowd's names split for a reserve no bigger than the racers: every crowd name races, twenty at most a day.
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon), racingReserve: LoDeVirtualTop.Racers);
        using var client = app.GetTestClient();
        var stations = await classic.ReadStationsAsync(Ct);
        HashSet<string> NamesOn(DateOnly day) => [.. stations.Where(station => station.DrawsOn(day)).Select(station => station.Name)];

        // Today's real winner, on Cần Thơ: đề 55 at 2,000,000, 98 × back — a net of 194,000,000, among the racers' amounts.
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var canTho = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var winner = await world.Players.PlayerAsync(1_000_000_000, Ct);
        var token = identity.TokenOf(winner);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(winner, canTho.Id, DeDacBiet, 2_000_000, 2_000_000, "55") with { GameId = LoDeWorld.Classic }, Ct)).IsSold);
        await world.MakeDueAsync(canTho.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, canTho.Id, chooser: null, Ct));
        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        Assert.True(await world.Store.WriteSheetAsync(lease, canTho.Id, CanTho, LoDeSheetSource.Sources, Ct));
        Assert.True(await world.Store.SettleAsync(lease, canTho.Id, Ct));
        var winnerName = await NameAsync(db, winner);
        var crowdNames = new HashSet<string>();
        foreach (var player in crowd)
        {
            crowdNames.Add(await NameAsync(db, player));
        }

        var rows = await db.ScalarAsync<long>("SELECT count(*) FROM identity.player");

        // Yesterday: every racer, each on a station of its day, best first.
        var yesterday = await RankingAsync(client, token, Day.AddDays(-1));
        Assert.Equal(LoDeClassicRest.RankedPlayers, yesterday.Count);
        Assert.Equal(Enumerable.Range(1, yesterday.Count), yesterday.Select(row => row.Rank));
        Assert.Equal(yesterday.Select(row => row.Amount).OrderByDescending(amount => amount), yesterday.Select(row => row.Amount));
        Assert.All(yesterday, row =>
        {
            Assert.Contains(row.Name, crowdNames);
            Assert.Contains(row.City, NamesOn(Day.AddDays(-1)));
            Assert.Equal(0, row.Amount % LoDeVirtualTop.Unit);
        });

        // Today at 15:00, only Cần Thơ's sheet kept: its racers, and the real winner with its own amount among them.
        var today = await RankingAsync(client, token, Day);
        Assert.All(today, row => Assert.Equal("Cần Thơ", row.City));
        Assert.Contains((winnerName, 194_000_000L), today.Select(row => (row.Name, row.Amount)));
        Assert.True(today.Count > 1, "no racer won on Cần Thơ: the test shows nothing of the racers today");

        // Tomorrow: nobody yet.
        Assert.Empty(await RankingAsync(client, token, Day.AddDays(1)));

        // Display only: no row was written, no ticket is a crowd name's.
        Assert.Equal(rows, await db.ScalarAsync<long>("SELECT count(*) FROM identity.player"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket AS t JOIN identity.player AS p ON p.id = t.player_id WHERE p.kind = 3"));
    }

    /// <summary>A day's ranking as RankingPopup.ts:36-41 asks for it (YYYY-M-D, the same day twice): its rows.</summary>
    private static async Task<IReadOnlyList<(int Rank, string Name, long Amount, string City)>> RankingAsync(HttpClient client, string token, DateOnly day)
    {
        var date = $"{day.Year}-{day.Month}-{day.Day}";
        return [.. JsonNode.Parse(await GetAsync(client, token, $"/lode/winner-list?from={date}&to={date}&brand=sun&limit=20"))!["rows"]!.AsArray()
            .Select(row => (
                row!["rank"]!.GetValue<int>(),
                row["displayName"]!.GetValue<string>(),
                row["amount"]!.GetValue<long>(),
                row["city_name"]!.GetValue<string>()))];
    }

    [Fact]
    public async Task The_live_schedule_tells_each_station_of_today_waiting_running_from_its_draw_then_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 28, 9, 30, 0, TimeSpan.Zero));
        await using var app = await StartAsync(db, new TokenIdentity(), clock);
        using var client = app.GetTestClient();

        Assert.Equal(
            """{"rows":{"cities":[{"sessionId":"20261028-bac-mienbac","status":"WAITING"},{"sessionId":"20261028-trung-danang","status":"WAITING"},{"sessionId":"20261028-trung-khanhhoa","status":"WAITING"},{"sessionId":"20261028-nam-dongnai","status":"RUNNING"},{"sessionId":"20261028-nam-cantho","status":"RUNNING"},{"sessionId":"20261028-nam-soctrang","status":"RUNNING"}]}}""",
            Readable(await GetAsync(client, null, "/lode/live-schedule")));

        // 17:00: the South's reading window (45 minutes) over.
        clock.SetUtcNow(new DateTimeOffset(2026, 10, 28, 10, 0, 0, TimeSpan.Zero));
        var statuses = JsonNode.Parse(await GetAsync(client, null, "/lode/live-schedule"))!["rows"]!["cities"]!.AsArray()
            .Select(city => $"{city!["sessionId"]!.GetValue<string>().Split('-')[^1]}:{city["status"]!.GetValue<string>()}");
        Assert.Equal("mienbac:WAITING danang:WAITING khanhhoa:WAITING dongnai:DONE cantho:DONE soctrang:DONE", string.Join(' ', statuses));
    }

    /// <summary>One Đề Đặc Biệt ticket of a southern station, 1,000 a number, as BH:155-190 reads it.</summary>
    private static string Row(string date, string code, string name, string numbers, string numbersWin, long amountWin, string resultWin, int status) =>
        $$"""{"date":"{{date}}","city":{"code":"{{code}}","name":"{{name}}","region":3},"category":{"name":"Đề Đặc Biệt"},"numbers":"{{numbers}}","numbers_win":{{numbersWin}},"amount":1000,"amount_one":1000,"amount_win":{{amountWin}},"resultWin":{{resultWin}},"status":{{status}}}""";

    /// <summary>A region's catalog with each guide checked as the client reads it (two sentences, the rate's place) and replaced by "…".</summary>
    private static async Task<(string Json, int Guides)> CatalogAsync(HttpClient client, string region)
    {
        var catalog = JsonNode.Parse(await GetAsync(client, null, $"/lode/categories/{region}"))!;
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

    /// <summary>An order as LC:407-416 writes it: the amounts as strings, the day D-M-YYYY.</summary>
    private static string Order(string station, short category, string numbers, string amount, string region = "nam", string date = "28-10-2026", bool confirm = true, string unit = "1000") =>
        $$"""{"amount":"{{amount}}","city_code":"{{station}}","category_id":{{category}},"numbers":[{{numbers}}],"amount_one":"{{unit}}","date":"{{date}}","region":"{{region}}","confirm":{{(confirm ? "true" : "false")}}}""";

    /// <summary>A southern station's draw of <paramref name="day"/> (28 October by default), on sale since an hour ago, closing in five minutes.</summary>
    private static LoDeDrawPlan Plan(string station, DateOnly? day = null)
    {
        var now = DateTimeOffset.UtcNow;
        var of = day ?? Day;
        return new LoDeDrawPlan(station, LoDeClassicOptions.KeyOf(of), of, Region.South, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }

    private static Task<string> NameAsync(TestDatabase db, TestPlayer player) =>
        db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.Id}");

    /// <summary>The body parsed and written again with its letters unescaped: the same names, order and numbers.</summary>
    private static string Readable(string body) => JsonNode.Parse(body)!.ToJsonString(Unescaped);

    /// <summary>A GET as the client's sendGetHttpRequest(WithAuthorization) sends it: the raw token; the body of a 200.</summary>
    private static async Task<string> GetAsync(HttpClient client, string? token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", token);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A POST as sendPostHttpRequestWithAuthoriztion sends it: JSON, the raw token.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(HttpClient client, string? token, string path, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", token);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, Readable(await response.Content.ReadAsStringAsync(Ct)));
    }

    /// <summary>The calls on a host of their own: what Program.cs gives them, the host's clock <paramref name="clock"/>, no driver.</summary>
    /// <param name="racingReserve">When above 0, the virtual top is on and the crowd's names are split (Crowd:Uses) for that many names, 302's top racing twenty of them a day.</param>
    private static async Task<WebApplication> StartAsync(TestDatabase db, IIdentityService identity, TimeProvider clock, int racingReserve = 0)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services
            .AddMetrics()
            .AddSingleton(db.App)
            .AddSingleton(db.Ledger)
            .AddSingleton<ILedgerAccounts>(db.Ledger)
            .AddSingleton(identity)
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddSingleton(clock)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton<LoDeDrawStore>()
            .AddSingleton<LoDeHistoryStore>()
            .AddSingleton<LoDeClassicStore>()
            .AddSingleton<IGameSwitches>(new GameSwitchStore(db.App))
            .AddSingleton(LoDeClassicOptions.Production);
        if (racingReserve > 0)
        {
            // As LoDeClassicHosting registers them: the bots' options, the crowd names' split and 302's virtual top.
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [LoDeClassicBotOptions.VirtualTopEnabledKey] = "true",
                    [CrowdUses.ReserveKey] = racingReserve.ToString(CultureInfo.InvariantCulture),
                    [$"{CrowdUses.UsesKey}:{LoDeClassicOptions.GameId}:Racers:Size"] = LoDeVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
                })
                .Build();
            var uses = CrowdUses.From(configuration);
            builder.Services
                .AddSingleton(LoDeClassicBotOptions.FromConfiguration(configuration))
                .AddSingleton(uses)
                .AddSingleton(provider => new LoDeClassicVirtualTop(
                    provider.GetRequiredService<LoDeHistoryStore>(),
                    provider.GetRequiredService<LoDeClassicStore>(),
                    provider.GetRequiredService<DatabaseWork>(),
                    provider.GetRequiredService<BusinessCalendar>(),
                    uses));
        }

        var app = builder.Build();
        app.MapLoDeClassicRest();
        await app.StartAsync(Ct);
        return app;
    }

    /// <summary>Access tokens "tk_&lt;player&gt;", each a session of the player as TaiXiuWorld names it.</summary>
    private sealed class TokenIdentity : IIdentityService
    {
        private readonly ConcurrentDictionary<string, Session> _sessions = new();

        public string TokenOf(TestPlayer player)
        {
            var token = $"tk_{player.Id.ToString(CultureInfo.InvariantCulture)}";
            _sessions[token] = new Session(player.Id, player.LoginId, $"user{player.Id}", $"name{player.Id}");
            return token;
        }

        public Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken) =>
            Task.FromResult(_sessions.TryGetValue(accessToken, out var session) ? session : null);

        public Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
