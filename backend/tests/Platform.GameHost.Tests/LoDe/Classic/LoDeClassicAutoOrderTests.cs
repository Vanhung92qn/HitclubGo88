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
/// Nuôi số (docs/cong/go88/HOP-DONG-LO-DE.md §4) over HTTP on the host's own pipeline, against real PostgreSQL: one order of one region
/// buys the same numbers at several stations over several draw days, and every ticket is a ledger transaction of its own. The clock is
/// 15:00 of Wednesday 28 October 2026 in Hồ Chí Minh City, where the South draws at 16:15 and its sale ends at 16:00 — so 28 October is
/// a session of the Wednesday stations and 29 October one of the Thursday stations (V132).
/// </summary>
/// <remarks>
/// What these hold the money path to: the stake comes back out of <c>amount</c> whole or the order is refused; a ticket is written once
/// however often its key is asked for; a balance that runs out mid-order loses no money and is counted, not hidden; and a second press
/// is a second order, as the client means it.
/// </remarks>
public sealed class LoDeClassicAutoOrderTests(PostgresFixture fixture)
{
    /// <summary>Lô 2 Số, the sub-mode every region opens on (V132): one to ten numbers, 18 prizes a number.</summary>
    private const short Lo2 = 1;

    /// <summary>Lô Xiên 2 of the South (V132, renamed by V851): exactly two numbers, bought once for the pair.</summary>
    private const short Da2 = 3;

    // The stations' numbers (V851). Cần Thơ draws on Wednesdays, Tây Ninh on Thursdays.
    private const short CanThoId = 23;
    private const short TayNinhId = 25;
    private const short MienBacId = 1;

    /// <summary>What one ticket of three numbers of Lô 2 Số costs: 1,000 coins a number × 18 prizes × 3.</summary>
    private const long TicketCost = 54_000;

    /// <summary>15:00 in Hồ Chí Minh City on Wednesday 28 October 2026.</summary>
    private static readonly DateTimeOffset Afternoon = new(2026, 10, 28, 8, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_schedule_tells_every_station_by_its_day_and_an_empty_northern_blacklist()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);

        var schedule = JsonNode.Parse(await GetAsync(client, identity.TokenOf(player), "/lode/lotte/draw-schedule"))!;

        // The client indexes the list by Date.getDay(), so Sunday comes first (ABU:1); the North draws every day, so its blacklist is empty.
        Assert.Equal(
            "SUNDAY MONDAY TUESDAY WEDNESDAY THURSDAY FRIDAY SATURDAY",
            string.Join(' ', schedule["schedule"]!.AsObject().Select(day => day.Key)));
        Assert.Equal("[]", schedule["bac_bl"]!.ToJsonString());
        Assert.All(
            schedule["schedule"]!.AsObject(),
            day => Assert.Equal($"{MienBacId} Miền Bắc bac", Named(day.Value!.AsArray()[0]!)));

        // Wednesday and Thursday, read whole: the Centre then the South, each in the catalog's own order (V132).
        Assert.Equal(
            "1 Miền Bắc bac | 6 Đà Nẵng trung | 7 Khánh Hòa trung | 22 Đồng Nai nam | 23 Cần Thơ nam | 24 Sóc Trăng nam",
            string.Join(" | ", schedule["schedule"]!["WEDNESDAY"]!.AsArray().Select(row => Named(row!))));
        Assert.Equal(
            "1 Miền Bắc bac | 8 Bình Định trung | 9 Quảng Trị trung | 10 Quảng Bình trung | 25 Tây Ninh nam | 26 An Giang nam | 27 Bình Thuận nam",
            string.Join(" | ", schedule["schedule"]!["THURSDAY"]!.AsArray().Select(row => Named(row!))));

        using var refused = await client.GetAsync("/lode/lotte/draw-schedule", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task An_order_buys_one_ticket_a_station_and_day_and_counts_them_as_the_page_counts_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        await world.OpenAsync(lease, Plan("tayninh", new DateOnly(2026, 10, 29)), Ct);
        var player = await world.Players.PlayerAsync(500_000, Ct);
        var token = identity.TokenOf(player);

        // Three numbers over the two days: Cần Thơ draws on the Wednesday alone, Tây Ninh on the Thursday alone, so two sessions.
        // The page would have called that six "vé" (three numbers × two sessions) and this says the same (NS:749-752).
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":6,"succeeded_tickets":6,"failed":0}"""),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder("28-10-2026", "29-10-2026", $"{CanThoId},{TayNinhId}", Lo2, "\"55\",\"66\",\"77\"", "54")));

        // Two rows in the books, one a (station, day), each the whole set of numbers and each its own key.
        Assert.Equal(
            "cantho 2026-10-28 55,66,77 1000 54000 | tayninh 2026-10-29 55,66,77 1000 54000",
            await TicketsAsync(db, player.Id));
        Assert.Equal(2, await KeysAsync(db, player.Id));
        Assert.Equal(500_000 - (2 * TicketCost), await world.BalanceAsync(player.Main, Ct));

        // A second press is a second order (§4, SO-LUAT §24): the same body again buys the same two sessions again.
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":6,"succeeded_tickets":6,"failed":0}"""),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder("28-10-2026", "29-10-2026", $"{CanThoId},{TayNinhId}", Lo2, "\"55\",\"66\",\"77\"", "54")));
        Assert.Equal(4, await KeysAsync(db, player.Id));
        Assert.Equal(500_000 - (4 * TicketCost), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_ticket_whose_outcome_was_not_known_is_bought_once_when_its_own_key_is_asked_for_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var wednesday = await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        var thursday = await world.OpenAsync(lease, Plan("tayninh", new DateOnly(2026, 10, 29)), Ct);
        var player = await world.Players.PlayerAsync(500_000, Ct);

        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":6,"succeeded_tickets":6,"failed":0}"""),
            await PostAsync(client, identity.TokenOf(player), "/lode/lotte/auto-order", AutoOrder("28-10-2026", "29-10-2026", $"{CanThoId},{TayNinhId}", Lo2, "\"55\",\"66\",\"77\"", "54")));
        var after = await world.BalanceAsync(player.Main, Ct);

        // The first ticket stands; the second is asked for AGAIN under the key the order gave it, as a sale whose outcome was not known
        // is (CLAUDE.md rule 10, the lead's condition (a) of 2026-12-27). The key finds the work the first attempt left.
        var keys = await RequestIdsAsync(db, player.Id);
        Assert.Equal(2, keys.Count);
        foreach (var (drawId, key) in new[] { (wednesday.Id, keys[0]), (thursday.Id, keys[1]) })
        {
            var again = new LoDeTicketOrder(key, LoDeWorld.Classic, drawId, player.Id, player.LoginId, Lo2, ["55", "66", "77"], 1_000, TicketCost);
            Assert.True((await world.Store.SellAsync(again, Ct)).IsSold);
        }

        Assert.Equal(2, await KeysAsync(db, player.Id));
        Assert.Equal(after, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_balance_that_runs_out_mid_order_buys_what_it_can_and_the_rest_is_counted_failed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        await world.OpenAsync(lease, Plan("tayninh", new DateOnly(2026, 10, 29)), Ct);

        // Enough for one of the two tickets and no more.
        var player = await world.Players.PlayerAsync(TicketCost + 1, Ct);

        // HTTP 200 with the failure counted, not a refusal of the whole order (§4): the first ticket stands.
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":6,"succeeded_tickets":3,"failed":3}"""),
            await PostAsync(client, identity.TokenOf(player), "/lode/lotte/auto-order", AutoOrder("28-10-2026", "29-10-2026", $"{CanThoId},{TayNinhId}", Lo2, "\"55\",\"66\",\"77\"", "54")));

        Assert.Equal("cantho 2026-10-28 55,66,77 1000 54000", await TicketsAsync(db, player.Id));
        Assert.Equal(1, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_station_whose_cutoff_has_gone_by_today_is_no_session_of_the_order_at_all()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();

        // 16:30 in Hồ Chí Minh City: the South's sale of today ended at 16:00, tomorrow's is open.
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(new DateTimeOffset(2026, 10, 28, 9, 30, 0, TimeSpan.Zero)));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        await world.OpenAsync(lease, Plan("tayninh", new DateOnly(2026, 10, 29)), Ct);
        var player = await world.Players.PlayerAsync(500_000, Ct);

        // Cần Thơ's Wednesday is gone, so the order is Tây Ninh's Thursday alone: three "vé", not six. The page counts the same
        // way (ABU:12-24), so what it showed and what this answers agree.
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":3,"succeeded_tickets":3,"failed":0}"""),
            await PostAsync(client, identity.TokenOf(player), "/lode/lotte/auto-order", AutoOrder("28-10-2026", "29-10-2026", $"{CanThoId},{TayNinhId}", Lo2, "\"55\",\"66\",\"77\"", "54")));

        Assert.Equal("tayninh 2026-10-29 55,66,77 1000 54000", await TicketsAsync(db, player.Id));
    }

    [Fact]
    public async Task A_whole_order_that_is_wrong_is_refused_its_own_words_and_buys_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        var player = await world.Players.PlayerAsync(5_000_000, Ct);
        var token = identity.TokenOf(player);
        var days = ("28-10-2026", "28-10-2026");
        var at = CanThoId.ToString(CultureInfo.InvariantCulture);

        (HttpStatusCode, string)[] refused =
        [
            // 54 K over three numbers of Lô 2 Số is 1 K a number; 55 K is not a whole stake and is never rounded to fit.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Lo2, "\"55\",\"66\",\"77\"", "55")),
            // A fraction of a coin (L2).
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Lo2, "\"55\"", "18.0001")),
            // Under the least stake a number may carry.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Lo2, "\"55\"", "17.982")),
            // Lô Xiên 2 takes exactly two numbers.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Da2, "\"55\"", "1")),
            // Past the window on sale, and before today.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, "4-11-2026", at, Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder("27-10-2026", days.Item2, at, Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder("29-10-2026", "28-10-2026", at, Lo2, "\"55\"", "18")),
            // A station of another region, and one that is not a station.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, MienBacId.ToString(CultureInfo.InvariantCulture), Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, "999", Lo2, "\"55\"", "18")),
            // A sub-mode the region does not sell, no station at all, and the same station twice.
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, 99, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, string.Empty, Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, $"{at},{at}", Lo2, "\"55\"", "18")),
            await PostAsync(client, token, "/lode/lotte/auto-order", "{\"from_date\":\"28-10-2026\""),
            await PostAsync(client, null, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Lo2, "\"55\"", "18")),
        ];

        Assert.Equal(
            [
                (HttpStatusCode.BadRequest, """{"msg":"Tiền cược mỗi kỳ không chia đều cho số con đã ghi, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Số tiền cược phải là số xu nguyên, vui lòng đặt lại!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Tiền cược tối thiểu cho 1 con là 1,000"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Bạn cần chọn 2 số!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Chỉ nhận vé trong 6 ngày tới, vui lòng chọn ngày khác!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Ngày không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Ngày không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Đài không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Loại cược không hợp lệ!"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Yêu cầu không hợp lệ, vui lòng thử lại"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Yêu cầu không hợp lệ, vui lòng thử lại"}"""),
                (HttpStatusCode.BadRequest, """{"msg":"Yêu cầu không hợp lệ, vui lòng thử lại"}"""),
                (HttpStatusCode.Unauthorized, """{"msg":"Token Không được xác thực"}"""),
            ],
            refused);

        Assert.Equal(0, await KeysAsync(db, player.Id));
        Assert.Equal(5_000_000, await world.BalanceAsync(player.Main, Ct));

        // A day no station of the order draws on is not a refusal: there is simply nothing to buy, and the client says so itself.
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":0,"succeeded_tickets":0,"failed":0}"""),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder("29-10-2026", "29-10-2026", at, Lo2, "\"55\"", "18")));
        Assert.Equal(0, await KeysAsync(db, player.Id));

        // The game's switch closed: the brake shuts the door, on a draw that is open and would otherwise have sold (CLAUDE.md rule 16).
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        Assert.Equal(
            (HttpStatusCode.BadRequest, """{"msg":"Trò chơi đang bảo trì"}"""),
            await PostAsync(client, token, "/lode/lotte/auto-order", AutoOrder(days.Item1, days.Item2, at, Lo2, "\"55\"", "18")));
        Assert.Equal(0, await KeysAsync(db, player.Id));
        Assert.Equal(5_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>A sub-mode of a fixed count is one "vé" a session however many numbers it names (NS:749-752).</summary>
    [Fact]
    public async Task A_sub_mode_of_a_fixed_count_is_one_ticket_a_session_whatever_its_numbers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var identity = new TokenIdentity();
        await using var app = await StartAsync(db, identity, new FakeTimeProvider(Afternoon));
        using var client = app.GetTestClient();
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        await world.OpenAsync(lease, Plan("cantho", new DateOnly(2026, 10, 28)), Ct);
        var player = await world.Players.PlayerAsync(500_000, Ct);

        // Lô Xiên 2: two numbers, one payment for the pair, so one session's money is the stake × its pay count alone.
        Assert.Equal(
            (HttpStatusCode.OK, """{"total_tickets":1,"succeeded_tickets":1,"failed":0}"""),
            await PostAsync(client, identity.TokenOf(player), "/lode/lotte/auto-order", AutoOrder("28-10-2026", "28-10-2026", CanThoId.ToString(CultureInfo.InvariantCulture), Da2, "\"55\",\"66\"", "1")));

        Assert.Equal("cantho 2026-10-28 55,66 1000 1000", await TicketsAsync(db, player.Id));
    }

    /// <summary>One order of one region as NS:884-894 writes it: the money of ONE session, a string of thousands of coins.</summary>
    private static string AutoOrder(string from, string to, string cityIds, short category, string numbers, string amount, string region = "nam") =>
        $$"""{"from_date":"{{from}}","to_date":"{{to}}","city_ids":[{{cityIds}}],"category_id":{{category}},"numbers":[{{numbers}}],"amount":"{{amount}}","region":"{{region}}"}""";

    private static string Named(JsonNode row) =>
        $"{row["id"]!.GetValue<short>().ToString(CultureInfo.InvariantCulture)} {row["name"]!.GetValue<string>()} {row["region"]!.GetValue<string>()}";

    /// <summary>A station's draw of <paramref name="day"/>, on sale since an hour ago and closing in five minutes.</summary>
    private static LoDeDrawPlan Plan(string station, DateOnly day)
    {
        var now = DateTimeOffset.UtcNow;
        return new LoDeDrawPlan(
            station, LoDeClassicOptions.KeyOf(day), day, Region.South, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }

    /// <summary>The player's tickets as the books hold them, oldest first: the station, the draw day, the numbers, the stake and the cost.</summary>
    private static Task<string> TicketsAsync(TestDatabase db, long playerId) => db.ScalarAsync<string>(
        $"""
         SELECT coalesce(string_agg(d.stream || ' ' || d.business_day || ' ' || array_to_string(t.numbers, ',')
                                    || ' ' || t.unit_stake || ' ' || t.cost, ' | ' ORDER BY t.id), '')
         FROM game.lode_ticket AS t JOIN game.lode_draw AS d ON d.id = t.draw_id
         WHERE t.player_id = {playerId.ToString(CultureInfo.InvariantCulture)}
         """);

    private static async Task<int> KeysAsync(TestDatabase db, long playerId) => int.Parse(
        await db.ScalarAsync<string>(
            $"SELECT count(DISTINCT request_id)::text FROM game.lode_ticket WHERE player_id = {playerId.ToString(CultureInfo.InvariantCulture)}"),
        CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<Guid>> RequestIdsAsync(TestDatabase db, long playerId)
    {
        var written = await db.ScalarAsync<string>(
            $"SELECT coalesce(string_agg(request_id::text, ' ' ORDER BY id), '') FROM game.lode_ticket WHERE player_id = {playerId.ToString(CultureInfo.InvariantCulture)}");
        return written.Length == 0 ? [] : [.. written.Split(' ').Select(Guid.Parse)];
    }

    private static string Readable(string body) => JsonNode.Parse(body)!.ToJsonString(Unescaped);

    private static async Task<string> GetAsync(HttpClient client, string? token, string path)
    {
        var url = token is null ? path : path + "?token=" + token;
        using var response = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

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
