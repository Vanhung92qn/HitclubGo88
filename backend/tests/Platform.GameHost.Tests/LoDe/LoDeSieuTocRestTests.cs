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
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Lô Đề Nhanh's REST calls (LoDeSieuTocRest; docs/HOP-DONG-LO-DE.md §2) answered over HTTP by the host's own pipeline, from
/// draws and tickets on real PostgreSQL: every answer compared WHOLE with the text the client must read — each name as its
/// code reads it, the amounts in coins, the sheets as the 28 October draw was published. Expected values come from the
/// contract, the rules and the database, never from the code under test. A body is compared once parsed and written again
/// with its letters unescaped (<see cref="Readable"/>): names, order and numbers as they came, the Vietnamese legible.
/// </summary>
public sealed class LoDeSieuTocRestTests(PostgresFixture fixture)
{
    private const short Lo2 = 1;
    private const short Xien2 = 3;
    private const short DeDacBiet = 9;
    private const short Truot4 = 11;

    private const string Sheet754 =
        """{"times":"202610280754","special":"74175","prize1":"18190","prize2":["62731","30468"],"prize3":["95839","63573","61608","11741","53427","95088"],"prize4":["4748","4683","0750","5861"],"prize5":["5728","8517","1385","6152","3575","1561"],"prize6":["001","997","249"],"prize7":["58","30","05","41"]}""";

    private const string Row754 =
        """{"times":"202610280754","special":"74175","prize1":"18190","prize2":"62731 - 30468","prize3":"95839 - 63573 - 61608 - 11741 - 53427 - 95088","prize4":"4748 - 4683 - 0750 - 5861","prize5":"5728 - 8517 - 1385 - 6152 - 3575 - 1561","prize6":"001 - 997 - 249","prize7":"58 - 30 - 05 - 41"}""";

    private const string NoPrize =
        """{"SPECIAL":"","PRIZE1":"","PRIZE2":"","PRIZE3":"","PRIZE4":"","PRIZE5":"","PRIZE6":"","PRIZE7":""}""";

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_remote_configuration_is_base64_of_the_three_domains_on_the_host_that_was_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/lodesieutoc/config");
        request.Headers.Host = "game.example.vn";

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            """{"sport_domain":"https://game.example.vn/lodesieutoc","ws_sport_domain":"wss://game.example.vn/lodesieutoc/ws","api_domain":"https://game.example.vn"}""",
            Encoding.UTF8.GetString(Convert.FromBase64String(await response.Content.ReadAsStringAsync(Ct))));
    }

    [Fact]
    public async Task The_streams_and_the_catalog_are_what_the_client_s_pickers_index_six_groups_and_the_trượt_tickets_11_12_13()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();

        Assert.Equal(
            """{"rows":[{"id":60,"name":"1 phút"},{"id":180,"name":"3 phút"},{"id":300,"name":"5 phút"}]}""",
            Readable(await GetAsync(client, null, "/lodesieutoc/game-list")));

        // Every guide is two sentences at least, joined by ". ", with the rate's place (SC:841-847 reads the second unchecked).
        var catalog = JsonNode.Parse(await GetAsync(client, null, "/lodesieutoc/categories"))!;
        var guides = 0;
        foreach (var child in catalog["rows"]!.AsArray().SelectMany(group => group!["children"]!.AsArray()))
        {
            var guide = child!["guide"]!.GetValue<string>();
            Assert.Contains("{{ODDS}}", guide, StringComparison.Ordinal);
            Assert.True(guide.Split(". ").Length >= 2, guide);
            child["guide"] = "…";
            guides++;
        }

        Assert.Equal(13, guides);
        Assert.Equal(
            """
            {"rows":[{"type":"loto","name":"Bao Lô","children":[{"id":1,"code":"loto_2so","name":"Lô 2 Số","rate":98,"pay_number":27,"guide":"…"},{"id":2,"code":"loto_3so","name":"Lô 3 Số","rate":950,"pay_number":23,"guide":"…"}]},{"type":"loxien","name":"Lô Xiên","children":[{"id":3,"code":"loxien_2so","name":"Xiên 2","rate":17,"pay_number":1,"guide":"…"},{"id":4,"code":"loxien_3so","name":"Xiên 3","rate":75,"pay_number":1,"guide":"…"},{"id":5,"code":"loxien_4so","name":"Xiên 4","rate":350,"pay_number":1,"guide":"…"}]},{"type":"lotruot","name":"Lô Trượt","children":[{"id":11,"code":"lotruot4","name":"Trượt Xiên 4","rate":2.9,"pay_number":1,"guide":"…"},{"id":12,"code":"lotruot8","name":"Trượt Xiên 8","rate":9,"pay_number":1,"guide":"…"},{"id":13,"code":"lotruot10","name":"Trượt Xiên 10","rate":16,"pay_number":1,"guide":"…"}]},{"type":"dauduoi","name":"Đầu Đuôi","children":[{"id":6,"code":"dauduoi_dau","name":"Đầu","rate":9.8,"pay_number":1,"guide":"…"},{"id":7,"code":"dauduoi_duoi","name":"Đuôi","rate":9.8,"pay_number":1,"guide":"…"}]},{"type":"de","name":"Đánh Đề","children":[{"id":8,"code":"de_dau","name":"Đề Đầu","rate":98,"pay_number":1,"guide":"…"},{"id":9,"code":"de_dacbiet","name":"Đề Đặc Biệt","rate":98,"pay_number":1,"guide":"…"}]},{"type":"3cang","name":"3 Càng","children":[{"id":10,"code":"3cang","name":"3 Càng","rate":950,"pay_number":1,"guide":"…"}]}]}
            """.Trim(),
            catalog.ToJsonString(Unescaped));
    }

    [Fact]
    public async Task The_player_is_answered_its_balance_in_coins_and_a_refused_token_gets_401_with_the_words_302_renews_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var player = await world.Players.PlayerAsync(123_000, Ct);

        Assert.Equal(
            $$$"""{"rows":{"balance":123000,"displayName":"name{{{player.Id}}}"}}""",
            Readable(await GetAsync(client, identity.TokenOf(player), "/lodesieutoc/user")));

        foreach (var token in new string?[] { null, "tk_nobody" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/lodesieutoc/user");
            if (token is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", token);
            }

            using var refused = await client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("application/json; charset=utf-8", refused.Content.Headers.ContentType?.ToString());
            Assert.Equal("""{"msg":"Token Không được xác thực"}""", Readable(await refused.Content.ReadAsStringAsync(Ct)));
        }
    }

    [Fact]
    public async Task The_time_left_tells_the_open_draw_then_the_reveal_with_its_sheet_as_result_0()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60", TimeSpan.FromSeconds(40)), Ct);

        var open = JsonNode.Parse(await GetAsync(client, null, "/lodesieutoc/time-left/60"))!;
        Assert.InRange(open["rows"]!["timeleft"]!.GetValue<int>(), 38, 40);
        open["rows"]!["timeleft"] = 0;
        Assert.Equal(
            """{"rows":{"status":0,"timeleft":0,"current":"","next":"20261028-0754","last":[],"result":[]}}""",
            open.ToJsonString(Unescaped));

        // Closed with its reveal window 30 s long: the machine's turn.
        await world.MakeDueAsync(draw.Id, TimeSpan.FromSeconds(30), Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));
        var reveal = JsonNode.Parse(await GetAsync(client, null, "/lodesieutoc/time-left/60"))!;
        Assert.InRange(reveal["rows"]!["timeleft"]!.GetValue<int>(), 28, 30);
        reveal["rows"]!["timeleft"] = 0;
        var next = reveal["rows"]!["next"]!.GetValue<string>();
        Assert.True(DrawStreamSchedule.TryParseKey(next, out _, out _), next);
        Assert.Equal(
            $$$"""{"rows":{"status":1,"timeleft":0,"current":"20261028-0754","next":"{{{next}}}","last":["20261028-0754"],"result":[{{{Sheet754}}}]}}""",
            reveal.ToJsonString(Unescaped));

        // Another stream has no draw yet; a stream that is none is refused with words.
        Assert.Equal(0, JsonNode.Parse(await GetAsync(client, null, "/lodesieutoc/time-left/180"))!["rows"]!["status"]!.GetValue<int>());
        using var none = await client.GetAsync("/lodesieutoc/time-left/303", Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Equal("""{"msg":"Kỳ quay không hợp lệ, vui lòng thử lại!"}""", Readable(await none.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task An_order_is_sold_as_one_ticket_and_answered_the_exact_words_the_client_compares()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60"), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var token = identity.TokenOf(player);

        // As SC:158-164 sends it: the amounts as strings, the numbers with their leading zeros, the token in the body too.
        var (status, body) = await PostAsync(
            client, token, "/lodesieutoc/order/60",
            $$"""{"amount":"54000","category_id":1,"numbers":["75","07"],"amount_one":"1000","times":"20261028-0754","token":"{{token}}"}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"success":true,"msg":"Đánh đề thành công"}""", body);
        Assert.Equal(46_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(54_000, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal("20:1", await world.TransactionsAsync(draw.Id));
        Assert.Equal("75,07", await db.ScalarAsync<string>($"SELECT array_to_string(numbers, ',') FROM game.lode_ticket WHERE draw_id = {draw.Id}"));
    }

    /// <summary>Gate G7 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): a person the admin banned from the game buys no ticket — the page's msg is the ban's words.</summary>
    [Fact]
    public async Task An_order_of_a_person_banned_from_the_game_is_refused_with_the_words_and_sells_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var store = new FakeRestrictionStore();
        store.Ban(player.Id, LoDeSieuTocOptions.GameId);
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        var restrictions = new PlayerRestrictions(
            store, new DatabaseWork(null!, time, new DatabaseGate(RealtimeMetrics.Unread, time)), null!, time,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PlayerRestrictions>.Instance, []);
        await restrictions.ReadAsync(Ct);
        await using var app = await StartAsync(db, identity, restrictions: restrictions);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60"), Ct);

        var (status, body) = await PostAsync(
            client, identity.TokenOf(player), "/lodesieutoc/order/60",
            """{"amount":"54000","category_id":1,"numbers":["75","07"],"amount_one":"1000","times":"20261028-0754"}""");

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal($$"""{"success":false,"msg":"{{Platform.Core.Identity.IdentityMessages.GameBanned}}"}""", body);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lode_ticket WHERE draw_id = {draw.Id}"));
    }

    [Fact]
    public async Task A_refused_order_is_answered_the_client_s_own_words_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60"), Ct);
        var poor = await world.Players.PlayerAsync(10_000, Ct);
        var token = identity.TokenOf(poor);

        string Order(string amount, short category, string numbers, string unit = "1000", string times = "20261028-0754") =>
            $$"""{"amount":"{{amount}}","category_id":{{category}},"numbers":[{{numbers}}],"amount_one":"{{unit}}","times":"{{times}}"}""";

        (HttpStatusCode, string)[] refused =
        [
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("54000", Lo2, "\"75\",\"07\"")),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("1000", Xien2, "\"75\",\"07\",\"41\"")),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("27000", Lo2, "\"75\"", "999")),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("2000", DeDacBiet, "\"75\"")),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("1000", 99, "\"75\"")),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("1000", DeDacBiet, "\"75\"", times: "20261028-0755")),
            await PostAsync(client, token, "/lodesieutoc/order/60", "{\"amount\":54000"),
            await PostAsync(client, null, "/lodesieutoc/order/60", Order("1000", DeDacBiet, "\"75\"")),
        ];

        Assert.Equal(
            [
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Số dư trong tài khoản không đủ!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Bạn cần chọn 2 số!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Tiền cược tối thiểu cho 1 con là 1,000"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Tổng tiền cược không khớp, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Loại cược không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Kỳ quay đã đóng, vui lòng đặt kỳ tiếp theo!"}"""),
                (HttpStatusCode.BadRequest, """{"success":false,"msg":"Dữ liệu không hợp lệ!"}"""),
                (HttpStatusCode.Unauthorized, """{"success":false,"msg":"Token Không được xác thực"}"""),
            ],
            refused);

        // Past its close on the database's clock: closed, whoever drives. And with the game's switch closed: maintenance.
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.Equal(
            (HttpStatusCode.BadRequest, """{"success":false,"msg":"Kỳ quay đã đóng, vui lòng đặt kỳ tiếp theo!"}"""),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("1000", DeDacBiet, "\"75\"")));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeWorld.Nhanh, open: false, "the tests", "maintenance", Ct));
        Assert.Equal(
            (HttpStatusCode.BadRequest, """{"success":false,"msg":"Trò chơi đang bảo trì"}"""),
            await PostAsync(client, token, "/lodesieutoc/order/60", Order("1000", DeDacBiet, "\"75\"", times: "20261028-0755")));

        Assert.Equal(10_000, await world.BalanceAsync(poor.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket"));
        Assert.Equal(string.Empty, await world.TransactionsAsync(draw.Id));
    }

    [Fact]
    public async Task The_results_and_the_player_s_history_tell_what_each_ticket_got_from_its_sheet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var token = identity.TokenOf(player);

        // Draw 754, settled on the 28 October sheet: Lô 75+12 (75 twice: 196,000 back), Đề 99 (lost), Trượt 4 11-22-33-44 (none out: 2,900 back).
        var settled = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60"), Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(new TestPlayer(player.Id, player.LoginId, player.Main), settled.Id, Lo2, 1_000, 54_000, "75", "12"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, settled.Id, DeDacBiet, 2_000, 2_000, "99"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, settled.Id, Truot4, 1_000, 1_000, "11", "22", "33", "44"), Ct)).IsSold);
        await world.MakeDueAsync(settled.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        // Draw 755, open: its ticket is waiting.
        var open = await world.OpenAsync(lease, LoDeWorld.Plan(755, "60"), Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, open.Id, DeDacBiet, 1_000, 1_000, "07"), Ct)).IsSold);

        Assert.Equal(
            $$$"""{"rows":[{{{Row754}}}],"attrs":{"total":1,"per_page":3}}""",
            Readable(await GetAsync(client, token, "/lodesieutoc/results/60?&limit=3&page=1")));
        Assert.Equal(
            $$$"""{"rows":[{{{Row754}}}],"attrs":{"total":1,"per_page":1}}""",
            Readable(await GetAsync(client, token, "/lodesieutoc/results/60?type=20261028-0754")));
        Assert.Equal(
            """{"rows":[],"attrs":{"total":0,"per_page":1}}""",
            Readable(await GetAsync(client, token, "/lodesieutoc/results/60?type=20261028-0755")));

        Assert.Equal(
            $$$"""
            {"rows":[{"times":"202610280755","numbers":["07"],"numbers_win":[],"category_id":9,"category":{"name":"Đề Đặc Biệt"},"amount":1000,"amount_one":1000,"amount_win":0,"resultWin":{{{NoPrize}}},"status":0},{"times":"202610280754","numbers":["11","22","33","44"],"numbers_win":[],"category_id":11,"category":{"name":"Trượt Xiên 4"},"amount":1000,"amount_one":1000,"amount_win":1900,"resultWin":{{{NoPrize}}},"status":1},{"times":"202610280754","numbers":["99"],"numbers_win":[],"category_id":9,"category":{"name":"Đề Đặc Biệt"},"amount":2000,"amount_one":2000,"amount_win":-2000,"resultWin":{{{NoPrize}}},"status":2},{"times":"202610280754","numbers":["75","12"],"numbers_win":["75"],"category_id":1,"category":{"name":"Lô 2 Số"},"amount":54000,"amount_one":1000,"amount_win":142000,"resultWin":{"SPECIAL":"74175","PRIZE1":"","PRIZE2":"","PRIZE3":"","PRIZE4":"","PRIZE5":"3575","PRIZE6":"","PRIZE7":""},"status":1}],"attrs":{"last_page":1}}
            """.Trim(),
            Readable(await GetAsync(client, token, "/lodesieutoc/history/60?&page=1&size=5")));

        // Five a page: the second of two pages of one row each.
        Assert.Equal(
            """{"rows":[],"attrs":{"last_page":1}}""",
            Readable(await GetAsync(client, token, "/lodesieutoc/history/180?&page=1&size=5")));
        var second = JsonNode.Parse(await GetAsync(client, token, "/lodesieutoc/history/60?&page=2&size=2"))!;
        Assert.Equal(2, second["attrs"]!["last_page"]!.GetValue<int>());
        Assert.Equal("Lô 2 Số", second["rows"]![1]!["category"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_day_s_winners_are_the_real_players_who_made_money_best_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var app = await StartAsync(db, new TokenIdentity());
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var today = calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        var winner = await world.Players.PlayerAsync(1_000_000, Ct);
        var loser = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);
        // A test account is a harness's (V011: its username "e2e" and nine digits).
        await db.ScalarAsync<int>($"UPDATE identity.player SET username = 'e2e' || lpad({tester.Id}::text, 9, '0'), is_test_account = true WHERE id = {tester.Id} RETURNING 1");

        var plan = LoDeWorld.Plan(1, "60");
        var draw = await world.OpenAsync(lease, plan with { DrawKey = DrawStreamSchedule.KeyOf(today, 1), BusinessDay = today }, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(winner, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(loser, draw.Id, DeDacBiet, 1_000, 1_000, "76"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(tester, draw.Id, DeDacBiet, 5_000, 5_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));

        Assert.Equal(
            $$"""{"rows":[{"displayName":"{{await NameAsync(db, winner)}}","amount":97000}]}""",
            Readable(await GetAsync(client, null, "/lodesieutoc/winner-list")));
    }

    /// <summary>
    /// With the virtual top on (owner 2026-10-29: "Xếp hạng ảo", docs/THIET-KE-LO-DE.md §18), the ranking ranks the day's real
    /// winners among the crowd's racers by amount, ten rows: a real winner with its own amount, every other row a crowd name in
    /// whole thousands, a test account never — and nothing is written for the crowd: no ticket of theirs, no row more.
    /// </summary>
    [Fact]
    public async Task With_the_virtual_top_on_the_ranking_ranks_the_real_winners_among_the_crowds_racers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var crowd = new List<TestPlayer>();
        for (var i = 0; i < 30; i++)
        {
            crowd.Add(await world.Players.PlayerAsync(0, Ct));
        }

        await db.ScalarAsync<int>($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', crowd.Select(player => player.Id))}) RETURNING 1");
        // The crowd's names split for a reserve no bigger than the racers: every crowd name races today, twenty at most.
        await using var app = await StartAsync(db, new TokenIdentity(), racingReserve: LoDeVirtualTop.Racers);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var today = calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        var winner = await world.Players.PlayerAsync(1_000_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000_000, Ct);
        await db.ScalarAsync<int>($"UPDATE identity.player SET username = 'e2e' || lpad({tester.Id}::text, 9, '0'), is_test_account = true WHERE id = {tester.Id} RETURNING 1");
        var rows = await db.ScalarAsync<long>("SELECT count(*) FROM identity.player");

        // The winner: đề 75 at 2,000,000 a number on the 28 October sheet (special 74175), 98 × the stake back — a net of
        // 194,000,000, inside the racers' amounts on any day; the tester wins as much and is never ranked.
        var plan = LoDeWorld.Plan(1, "60");
        var draw = await world.OpenAsync(lease, plan with { DrawKey = DrawStreamSchedule.KeyOf(today, 1), BusinessDay = today }, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(winner, draw.Id, DeDacBiet, 2_000_000, 2_000_000, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(tester, draw.Id, DeDacBiet, 2_000_000, 2_000_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));

        var ranked = JsonNode.Parse(await GetAsync(client, null, "/lodesieutoc/winner-list"))!["rows"]!.AsArray()
            .Select(row => (Name: row!["displayName"]!.GetValue<string>(), Amount: row["amount"]!.GetValue<long>()))
            .ToList();

        var winnerName = await NameAsync(db, winner);
        var crowdNames = new HashSet<string>();
        foreach (var player in crowd)
        {
            crowdNames.Add(await NameAsync(db, player));
        }

        Assert.InRange(ranked.Count, 1, LoDeSieuTocRest.RankedPlayers);
        Assert.Equal(ranked.Select(row => row.Amount).OrderByDescending(amount => amount), ranked.Select(row => row.Amount));
        Assert.DoesNotContain(await NameAsync(db, tester), ranked.Select(row => row.Name));
        Assert.All(ranked.Where(row => row.Name != winnerName), row =>
        {
            Assert.Contains(row.Name, crowdNames);
            Assert.Equal(0, row.Amount % LoDeVirtualTop.Unit);
        });
        // The real winner keeps its own amount, ranked where its amount puts it among the racers of now.
        var racers = ranked.Where(row => row.Name != winnerName).Select(row => row.Amount).ToList();
        if (racers.Count(amount => amount > 194_000_000) < LoDeSieuTocRest.RankedPlayers)
        {
            Assert.Contains((winnerName, 194_000_000L), ranked);
        }

        // Past the day's first minutes, the racers fill the board.
        var day = calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        if (LoDeVirtualTop.DayShare(LoDeSieuTocOptions.GameId, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), DateTimeOffset.UtcNow, calendar.TimeZone) > 0.01)
        {
            Assert.Equal(LoDeSieuTocRest.RankedPlayers, ranked.Count);
        }

        // Display only: no row was written, no ticket is a crowd name's.
        Assert.Equal(rows, await db.ScalarAsync<long>("SELECT count(*) FROM identity.player"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_ticket AS t JOIN identity.player AS p ON p.id = t.player_id WHERE p.kind = 3"));
    }

    [Fact]
    public async Task The_statistics_count_the_revealed_draws_lô_by_lô()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity);
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000, Ct);
        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754, "60"), Ct);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));

        var rows = JsonNode.Parse(await GetAsync(client, identity.TokenOf(player), "/lodesieutoc/analytics/60?limit=100"))!["rows"]!;

        Assert.Equal(
            """[{"number":"41","existed":2,"change":2},{"number":"61","existed":2,"change":2},{"number":"75","existed":2,"change":2}]""",
            new JsonArray([.. rows["inc"]!.AsArray().Take(3).Select(item => item!.DeepClone())]).ToJsonString());
        Assert.Equal("""{"number":"00","longtimes":1}""", rows["longtimes"]![0]!.ToJsonString());
        Assert.Equal("""{"number":"01","existed":1,"change":1}""", rows["aba"]![0]!.ToJsonString());
        Assert.Equal(10, rows["longtimes"]!.AsArray().Count);
    }

    private static Task<string> NameAsync(TestDatabase db, TestPlayer player) =>
        db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.Id}");

    /// <summary>The body parsed and written again with its letters unescaped: the same names, order and numbers.</summary>
    private static string Readable(string body) => JsonNode.Parse(body)!.ToJsonString(Unescaped);

    /// <summary>A GET as the client's sendGetHttpRequest(WithAuthorization) sends it (LDSTGameHTTPManager.ts:13-82); the body of a 200.</summary>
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

    /// <summary>A POST as sendPostHttpRequestLodeWithAuthoriztion sends it (LDSTGameHTTPManager.ts:196-230): JSON, the raw token.</summary>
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

    /// <summary>
    /// The calls on a host of their own: what Program.cs gives them (the database, the ledger, the calendar, the clock, the
    /// database door, the family's stores, the switches), an identity that knows the tokens it handed out, no driver.
    /// </summary>
    /// <param name="racingReserve">When above 0, the virtual top is on and the crowd's names are split (Crowd:Uses) for that many names, 303's top racing twenty of them a day.</param>
    private static async Task<WebApplication> StartAsync(TestDatabase db, IIdentityService identity, int racingReserve = 0, PlayerRestrictions? restrictions = null)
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
            .AddSingleton(TimeProvider.System)
            .AddSingleton<RealtimeMetrics>()
            .AddSingleton<DatabaseGate>()
            .AddSingleton<DatabaseWork>()
            .AddSingleton<LoDeDrawStore>()
            .AddSingleton<LoDeHistoryStore>()
            .AddSingleton<IGameSwitches>(new GameSwitchStore(db.App))
            .AddSingleton(LoDeSieuTocOptions.Production);
        if (restrictions is not null)
        {
            builder.Services.AddSingleton(restrictions);
        }

        if (racingReserve > 0)
        {
            // As LoDeSieuTocHosting registers them: the bots' options, the crowd names' split and 303's virtual top.
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [LoDeSieuTocBotOptions.VirtualTopEnabledKey] = "true",
                    [CrowdUses.ReserveKey] = racingReserve.ToString(CultureInfo.InvariantCulture),
                    [$"{CrowdUses.UsesKey}:{LoDeSieuTocOptions.GameId}:Racers:Size"] = LoDeVirtualTop.Racers.ToString(CultureInfo.InvariantCulture),
                })
                .Build();
            var uses = CrowdUses.From(configuration);
            builder.Services
                .AddSingleton(LoDeSieuTocBotOptions.FromConfiguration(configuration))
                .AddSingleton(uses)
                .AddKeyedSingleton(LoDeSieuTocOptions.GameId, (provider, _) => new LoDeVirtualTop(
                    provider.GetRequiredService<LoDeHistoryStore>(),
                    provider.GetRequiredService<DatabaseWork>(),
                    LoDeSieuTocOptions.GameId,
                    provider.GetRequiredService<BusinessCalendar>(),
                    uses));
        }

        var app = builder.Build();
        app.MapLoDeSieuTocRest();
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
