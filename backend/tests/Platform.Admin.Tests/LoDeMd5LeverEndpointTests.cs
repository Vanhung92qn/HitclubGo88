using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Games.LoDe;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Admin.Tests;

/// <summary>
/// Lô Đề Siêu Tốc MD5's admin page (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7.1) through the REAL endpoints the panel uses, over draws the
/// version's real store opens and settles: what the page sets for a stream's next draw is what that draw opens with, committed to by an md5
/// computed here from the contract's string.
/// </summary>
public sealed class LoDeMd5LeverEndpointTests(PostgresFixture fixture)
{
    private const short Game = 2303;
    private const string Stream = "5";
    private const string BoardPath = "/api/admin/games/2303/lode-md5?history=5";
    private const string ResultPath = "/api/admin/games/2303/lode-md5-result";

    private static readonly DrawStreamSchedule Schedule = new(300);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_result_set_through_the_page_is_the_sheet_the_streams_next_draw_opens_with_under_its_md5()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Portal(db, "hitclub");
        using var client = await admin.SignedInAsync(Ct);
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var store = new LoDeMd5Store(db.App);
        var lease = await world.LeaseAsync(Game, cancellationToken: Ct);
        var first = await PlanAsync();
        var opened = (await store.OpenAsync(lease, first, new Fixed(LoDeWorld.North28Oct2026), leversOn: true, Ct))!;
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        // On 28 October's sheet the special is 74175 and 75 came twice: Đề 75 pays 98 for 1, Lô 75 twice 98 × the stake.
        foreach (var order in new[]
        {
            Order(player, opened.Draw.Id, 9, 1_000, 2_000, "75", "10"),
            Order(player, opened.Draw.Id, 1, 1_000, 27_000, "75"),
        })
        {
            var sale = await world.Store.SellAsync(order, Ct);
            Assert.True(sale.IsSold, sale.Refusal?.ToString());
        }

        var board = await GetAsync(client, BoardPath);
        var draw = Assert.Single(board["live"]!.AsArray())!;
        Assert.Equal((first.DrawKey, 1, opened.Md5), ((string)draw["drawKey"]!, (int)draw["status"]!, (string)draw["md5"]!));
        Assert.Equal(LoDeWorld.North28Oct2026.Numbers, Numbers(draw["sheet"]!));
        Assert.Null(draw["commitKey"]);
        Assert.Null(draw["rows"]);
        Assert.Equal((2L, 29_000L), ((long)draw["tickets"]!, (long)draw["cost"]!));
        Assert.Equal((98 * 1_000L) + (2 * 98 * 1_000L), (long)draw["returned"]!);
        var number = draw["exposure"]!["numbers"]!.AsArray().Single(each => (string)each!["number"]! == "75")!;
        Assert.Equal((1_000L, 98_000L, 27_000L, 98_000L), ((long)number["staked"]!, (long)number["paysIfSpecial"]!, (long)number["loStaked"]!, (long)number["loPaysPerMatch"]!));
        var bettor = Assert.Single(draw["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 29_000L), ((long)bettor["playerId"]!, (long)bettor["cost"]!));
        Assert.Equal(player.Id, (long)Assert.Single(board["players"]!.AsArray())!["id"]!);
        var next = Schedule.Next(Calendar, Schedule.OpenAt(Calendar, first.OpensAt));
        Assert.Equal(next.Key, (string)Stream5(board)["next"]!["drawKey"]!);
        Assert.Equal(next.ClosesAt - Schedule.Period, (DateTimeOffset)Stream5(board)["next"]!["opensAt"]!);

        // The special's last two digits, then a whole sheet with some numbers left to the draw: the second replaces the first.
        var two = await SetAsync(client, admin.Csrf, new { stream = Stream, special = "68" });
        Assert.Matches("^[0-9]{3}68$", (string)two["special"]!);
        Assert.Null(two["numbers"]);
        var typed = LoDeWorld.North28Oct2026.Numbers.Select((each, at) => at is 0 or 5 or 26 ? "" : each).ToArray();
        var whole = await SetAsync(client, admin.Csrf, new { stream = Stream, special = "13579", numbers = typed, note = "thử" });
        var numbers = Numbers(whole["numbers"]!);
        Assert.Equal("13579", numbers[0]);
        Assert.Matches("^[0-9]{5}$", numbers[5]);
        Assert.Matches("^[0-9]{2}$", numbers[26]);
        Assert.Equal(typed[1..5].Concat(typed[6..26]), numbers[1..5].Concat(numbers[6..26]));
        board = await GetAsync(client, BoardPath);
        var pending = Assert.Single(board["pending"]!.AsArray())!;
        Assert.Equal((Stream, "13579", "admin:labadmin", "thử"), ((string)pending["stream"]!, (string)pending["special"]!, (string)pending["createdBy"]!, (string)pending["note"]!));
        // The draw on sale keeps its sheet and its md5.
        Assert.Equal((opened.Md5, "74175"), ((string)board["live"]![0]!["md5"]!, (string)board["live"]![0]!["sheet"]![0]!));
        Assert.Null((await GetAsync(client, $"/api/admin/games/2303/lode-md5-draw?stream=5&key={first.DrawKey}"))["origin"]);

        await SettleAsync(opened.Draw.Id);
        var laid = (await store.OpenAsync(lease, Following(first), new CryptoRandomSource(), leversOn: true, Ct))!;
        Assert.Equal(numbers, laid.Draw.Sheet!.Numbers);
        Assert.Equal(LoDeSheetSource.Set, laid.Draw.SheetFrom);
        board = await GetAsync(client, BoardPath);
        Assert.Empty(board["pending"]!.AsArray());
        Assert.Equal(numbers, Numbers(board["live"]![0]!["sheet"]!));
        var sets = board["sets"]!.AsArray();
        Assert.Equal(["2", "3"], sets.Select(set => set!["status"]!.ToJsonString()));
        Assert.Equal(laid.Draw.DrawKey, (string)sets[0]!["drawKey"]!);
        var recent = Assert.Single(board["recent"]!.AsArray())!;
        Assert.Equal((first.DrawKey, "74175", 29_000L, 294_000L), ((string)recent["drawKey"]!, (string)recent["special"]!, (long)recent["cost"]!, (long)recent["returned"]!));

        await SettleAsync(laid.Draw.Id);
        var ended = await GetAsync(client, $"/api/admin/games/2303/lode-md5-draw?stream=5&key={laid.Draw.DrawKey}");
        Assert.Equal((string)ended["md5"]!, Md5Hex((string)ended["origin"]!));
        Assert.StartsWith($"#{laid.Draw.DrawKey}{{{string.Join('-', numbers)}}}", (string)ended["origin"]!, StringComparison.Ordinal);
        Assert.Equal(("13579", "thử"), ((string)ended["set"]!["special"]!, (string)ended["set"]!["note"]!));
        var sold = await GetAsync(client, $"/api/admin/games/2303/lode-md5-draw?stream=5&key={first.DrawKey}");
        Assert.Equal([196_000L, 98_000L], sold["rows"]!.AsArray().Select(row => (long)row!["returned"]!));
        Assert.Equal(294_000L, (long)sold["returned"]!);

        // Cancelled: the next opening draws its own sheet.
        await SetAsync(client, admin.Csrf, new { stream = Stream, special = "00000" });
        Assert.True((bool)(await ClearAsync(client, admin.Csrf, Stream))["cleared"]!);
        Assert.False((bool)(await ClearAsync(client, admin.Csrf, Stream))["cleared"]!);
        var drawn = (await store.OpenAsync(lease, Following(first, 2), new Fixed(LoDeWorld.North28Oct2026), leversOn: true, Ct))!;
        Assert.Equal((LoDeSheetSource.Drawn, "74175"), (drawn.Draw.SheetFrom, drawn.Draw.Sheet!.Special));
        Assert.Equal(
            "lode.result.clear:1,lode.result.set:3",
            await db.ScalarAsync<string>(
                "SELECT string_agg(a.action || ':' || a.n, ',' ORDER BY a.action) FROM (SELECT action, count(*) AS n FROM audit.event WHERE target = 'game:2303' GROUP BY action) AS a"));

        // The family's board answers for this game too: the day's money.
        var day = first.BusinessDay.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("29000", (await GetAsync(client, $"/api/admin/games/2303/lode-board?from={day}&to={day}")).ToJsonString(), StringComparison.Ordinal);

        async Task SettleAsync(long drawId)
        {
            await world.MakeDueAsync(drawId, cancellationToken: Ct);
            Assert.True(await world.Store.CloseAsync(lease, drawId, chooser: null, Ct));
            Assert.True(await world.Store.SettleAsync(lease, drawId, Ct));
        }
    }

    [Fact]
    public async Task What_cannot_be_a_sheet_another_game_a_forged_write_an_open_sign_up_and_a_portal_without_the_game_are_refused()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Portal(db, "hitclub");
        using var client = await admin.SignedInAsync(Ct);
        var sheet = LoDeWorld.North28Oct2026.Numbers.Select((each, at) => at == 0 ? "" : each).ToArray();
        string[] With(int at, string number) => [.. sheet.Select((each, index) => index == at ? number : each)];
        foreach (var body in new object[]
        {
            new { special = "68" },
            new { stream = "2", special = "68" },
            new { stream = Stream },
            new { stream = Stream, special = "6" },
            new { stream = Stream, special = "123456" },
            new { stream = Stream, special = "6x" },
            new { stream = Stream, special = "68", numbers = sheet[..26] },
            new { stream = Stream, special = "68", numbers = With(0, "12368") },
            new { stream = Stream, special = "68", numbers = With(1, "1234") },
            new { stream = Stream, special = "68", numbers = With(26, "٣٤") },
            new { stream = Stream, special = "68", note = new string('x', 501) },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(client, admin.Csrf, HttpMethod.Post, ResultPath, body));
        }

        var set = new { stream = Stream, special = "68" };
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, csrf: null, HttpMethod.Post, ResultPath, set));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/302/lode-md5-result", set));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(client, admin.Csrf, HttpMethod.Get, "/api/admin/games/2303/lode-md5?history=4", null));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(client, admin.Csrf, HttpMethod.Get, "/api/admin/games/2303/lode-md5-draw?stream=5&key=1", null));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, admin.Csrf, HttpMethod.Get, "/api/admin/games/2303/lode-md5-draw?stream=5&key=20261216-0001", null));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_md5_result_set"));

        // With no draw open yet the next one is the one the clock is in: the host opens it as it comes.
        var board = await GetAsync(client, BoardPath);
        Assert.Equal(Schedule.OpenAt(Calendar, (DateTimeOffset)board["now"]!).Key, (string)Stream5(board)["next"]!["drawKey"]!);
        Assert.Equal(["1", "3", "5"], board["streams"]!.AsArray().Select(stream => (string)stream!["stream"]!));

        var open = await fixture.CreateDatabaseAsync();
        await using var signUpOpen = Portal(open, "hitclub", signUpOpen: true);
        using var there = await signUpOpen.SignedInAsync(Ct);
        Assert.Equal(HttpStatusCode.Conflict, await StatusAsync(there, signUpOpen.Csrf, HttpMethod.Post, ResultPath, set));
        Assert.Equal(0L, await open.ScalarAsync<long>("SELECT count(*) FROM game.lode_md5_result_set"));
        Assert.Equal(1L, await open.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lode.result.set.refused'"));

        var other = await fixture.CreateDatabaseAsync();
        await using var without = Portal(other, "hitclub", games: PortalGames.None);
        using var elsewhere = await without.SignedInAsync(Ct);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(elsewhere, without.Csrf, HttpMethod.Post, ResultPath, set));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(elsewhere, without.Csrf, HttpMethod.Get, BoardPath, null));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(elsewhere, without.Csrf, HttpMethod.Get, "/api/admin/games/2303/lode-board?from=2026-12-26&to=2026-12-26", null));
    }

    /// <summary>The stream's draw the clock is in — with a while of it left, so that the test ends within it.</summary>
    private static async Task<LoDeDrawPlan> PlanAsync()
    {
        var draw = Schedule.OpenAt(Calendar, TimeProvider.System.GetUtcNow());
        var left = draw.ClosesAt - TimeProvider.System.GetUtcNow();
        if (left < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(left + TimeSpan.FromMilliseconds(200), Ct);
            draw = Schedule.OpenAt(Calendar, TimeProvider.System.GetUtcNow());
        }

        return new LoDeDrawPlan(Stream, draw.Key, draw.Day, Region.North, draw.ClosesAt - Schedule.Period, draw.ClosesAt, draw.ClosesAt);
    }

    /// <summary>A draw later in the stream, open now: its key is the next one's, its times are the test's.</summary>
    private static LoDeDrawPlan Following(LoDeDrawPlan plan, int by = 1)
    {
        var draw = Schedule.OpenAt(Calendar, plan.OpensAt);
        for (var each = 0; each < by; each++)
        {
            draw = Schedule.Next(Calendar, draw);
        }

        var now = TimeProvider.System.GetUtcNow();
        return new LoDeDrawPlan(Stream, draw.Key, draw.Day, Region.North, now - TimeSpan.FromSeconds(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }

    private static LoDeTicketOrder Order(TestPlayer player, long drawId, short category, long unit, long total, params string[] numbers) =>
        new(Guid.NewGuid(), Game, drawId, player.Id, player.LoginId, category, numbers, unit, total);

    private static AdminOverDatabase Portal(TestDatabase db, string portal, bool signUpOpen = false, PortalGames? games = null) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?>
        {
            [Infrastructure.Hosting.Portal.ConfigurationKey] = portal,
            ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false",
        },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new Stamp(portal));
            if (games is not null)
            {
                services.AddSingleton(games);
            }
        });

    private static JsonNode Stream5(JsonNode board) => board["streams"]!.AsArray().Single(stream => (string)stream!["stream"]! == Stream)!;

    private static string[] Numbers(JsonNode sheet) => [.. sheet.AsArray().Select(number => (string)number!)];

    private static string Md5Hex(string text)
    {
        // The contract's commitment is an md5 (HOP-DONG-LO-DE.md §7): not a hash whose strength is relied on here.
#pragma warning disable CA5351 // Do Not Use Broken Cryptographic Algorithms
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
#pragma warning restore CA5351
    }

    private static async Task<JsonNode> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<JsonNode> SetAsync(HttpClient client, string? csrf, object body)
    {
        using var response = await SendAsync(client, csrf, HttpMethod.Post, ResultPath, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<JsonNode> ClearAsync(HttpClient client, string? csrf, string stream)
    {
        using var response = await SendAsync(client, csrf, HttpMethod.Delete, $"{ResultPath}?stream={stream}", body: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string? csrf, HttpMethod method, string path, object? body)
    {
        using var response = await SendAsync(client, csrf, method, path, body);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string? csrf, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }

    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }

    /// <summary>A source that draws one sheet: its digits, each as it is asked for.</summary>
    private sealed class Fixed(PrizeSheet sheet) : IRandomSource
    {
        private readonly string _digits = string.Concat(sheet.Numbers);
        private int _at;

        public int NextBelow(int exclusiveMax) => (_digits[_at++ % _digits.Length] - '0') % exclusiveMax;
    }
}
