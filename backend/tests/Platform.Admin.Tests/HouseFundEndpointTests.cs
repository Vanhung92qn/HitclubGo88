using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Games.TaiXiu;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's house funds through the real admin host, the real worker and real PostgreSQL (V582; Tài Xỉu MD5 step M4, the portals'
/// lead's approval of its plan): a move asked through the page is written once, with its audit, under the admin's own key, and is carried
/// out by the worker alone; a move out takes what the fund holds and never what a live round holds in its escrow; a portal that does not
/// serve the game pages no fund and moves none.
/// </summary>
public sealed class HouseFundEndpointTests(PostgresFixture fixture)
{
    private const string Board = "/api/admin/games/2100/house-fund";
    private const string Moves = "/api/admin/games/2100/house-fund/moves";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_move_asked_through_the_page_is_written_once_with_its_audit_and_waits_for_the_worker()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = new TaiXiuMd5World(db);
        var key = Guid.NewGuid();
        var fill = new { requestId = key, amount = 1_000_000L, note = "  nạp quỹ  " };

        // A fresh code first, whatever the amount: nothing written meanwhile.
        await AnswersAsync(client, admin.Csrf, fill, HttpStatusCode.Forbidden, "step_up_required");
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));
        await admin.StepUpAsync(client, Ct);

        // Nothing written for a request the page should never send.
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 0L, note = "x" }, HttpStatusCode.BadRequest, "bad_amount");
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 9_007_199_254_740_992L, note = "x" }, HttpStatusCode.BadRequest, "bad_amount");
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = -9_007_199_254_740_992L, note = "x" }, HttpStatusCode.BadRequest, "bad_amount");
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 1L, note = "   " }, HttpStatusCode.BadRequest, "bad_note");
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 1L, note = new string('x', 501) }, HttpStatusCode.BadRequest, "bad_note");
        await AnswersAsync(client, admin.Csrf, new { requestId = Guid.Empty, amount = 1L, note = "x" }, HttpStatusCode.BadRequest, "bad_request");
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));

        // Written waiting, with its audit; the same request again is the same move, the key with another move a conflict.
        var id = await MoveAsync(client, admin.Csrf, fill);
        Assert.Equal(id, await MoveAsync(client, admin.Csrf, fill));
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 2_000_000L, note = "nạp quỹ" }, HttpStatusCode.Conflict, "request_conflict");
        await AnswersAsync(client, admin.Csrf, new { requestId = key, amount = 1_000_000L, note = "khác" }, HttpStatusCode.Conflict, "request_conflict");
        Assert.Equal(
            $"{id}|2100|1000000|admin:labadmin|nạp quỹ|0|{key}",
            await db.ScalarAsync<string>("SELECT string_agg(concat_ws('|', id, game_id, amount, requested_by, note, status, request_id), ';') FROM game.house_fund_move"));
        Assert.Equal(
            $"game:2100|{id}|{key}|1000000",
            await db.ScalarAsync<string>(
                "SELECT string_agg(concat_ws('|', target, detail->>'moveId', detail->>'requestId', detail->>'amount'), ';') FROM audit.event WHERE action = 'game.fund.move.request'"));
        Assert.Equal(0L, await world.FundAsync(Ct));

        // The worker carries it out; the page reads its answer back.
        Assert.Equal(1, await WorkerOf(world).PassAsync(Ct));
        using var board = await BoardAsync(client);
        Assert.Equal(1_000_000L, board.RootElement.GetProperty("fund").GetInt64());
        var move = board.RootElement.GetProperty("moves")[0];
        Assert.Equal((id, 1, 1_000_000L), (move.GetProperty("id").GetInt64(), move.GetProperty("status").GetInt32(), move.GetProperty("fundAfter").GetInt64()));
        Assert.Equal(JsonValueKind.Null, board.RootElement.GetProperty("round").ValueKind);

        // Sent again once answered: still the same move, nothing moves twice.
        Assert.Equal(id, await MoveAsync(client, admin.Csrf, fill));
        Assert.Equal(0, await WorkerOf(world).PassAsync(Ct));
        Assert.Equal(1_000_000L, await world.FundAsync(Ct));
    }

    /// <summary>
    /// The lead's five steps (condition 1 of the M4 plan, as the lead settled it): the reserve a live round holds is in that round's escrow,
    /// not in the fund — each bet batch moves what the reserve grew by from the fund to the escrow in its own transaction
    /// (TaiXiuMd5RoundStore.PostBetBatchAsync) — so a move out needs only the fund's balance, read under its lock by the worker
    /// (HouseFundStore.MoveAsync), and can never take what a live round's winners are owed.
    /// </summary>
    [Fact]
    public async Task A_move_out_takes_what_the_fund_holds_and_never_what_a_live_round_holds_in_its_escrow()
    {
        const long Fund = 1_000_000;
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        await admin.StepUpAsync(client, Ct);
        var world = new TaiXiuMd5World(db, new StackedDraws(new Dice(4, 5, 6)));
        var worker = WorkerOf(world);

        // 1. The fund filled through the page.
        await MoveAsync(client, admin.Csrf, new { requestId = Guid.NewGuid(), amount = Fund, note = "nạp" });
        Assert.Equal(1, await worker.PassAsync(Ct));
        Assert.Equal(Fund, await world.FundAsync(Ct));

        // 2. A live round whose Tài bet holds a reserve: it left the fund for the round's escrow.
        var lease = await world.StartAsync(fund: 0, Ct);
        var player = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(player, Side.Tai, 10_000)), Ct);
        var (_, _, reserve) = await world.BookAsync(round.Id, Ct);
        Assert.Equal(9_800L, reserve);
        Assert.Equal((Fund - reserve, (long?)(10_000 + reserve)), (await world.FundAsync(Ct), await world.EscrowAsync(round.Id, Ct)));

        // 3. All the fund had before the bet, out: refused, nothing moves.
        var whole = await MoveAsync(client, admin.Csrf, new { requestId = Guid.NewGuid(), amount = -Fund, note = "rút hết" });
        Assert.Equal(1, await worker.PassAsync(Ct));
        Assert.Equal(
            (2, HouseFundStore.NoteOf(HouseFundRefusal.ShortOfFunds)),
            await AnswerAsync(client, whole));
        Assert.Equal((Fund - reserve, (long?)(10_000 + reserve)), (await world.FundAsync(Ct), await world.EscrowAsync(round.Id, Ct)));

        // 4. What the fund holds now, out: done, the fund empty.
        var rest = await MoveAsync(client, admin.Csrf, new { requestId = Guid.NewGuid(), amount = -(Fund - reserve), note = "rút phần còn" });
        Assert.Equal(1, await worker.PassAsync(Ct));
        Assert.Equal((1, (string?)null), await AnswerAsync(client, rest));
        Assert.Equal(0L, await world.FundAsync(Ct));

        // 5. The heavy side wins: its winner is paid in full from the escrow, and the books reconcile.
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000L + 19_800L, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.FundAsync(Ct));
        var report = await world.ReconcileAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task A_move_whose_audit_cannot_be_written_is_not_written_either()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        await admin.StepUpAsync(client, Ct);
        var request = new { requestId = Guid.NewGuid(), amount = 5_000L, note = "nạp" };

        // The audit log refuses the move's row, as a fault between the two writes would.
        await using (var refuse = db.Admin.CreateCommand(
            """
            CREATE FUNCTION audit.test_refuse_fund_move() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.action = 'game.fund.move.request' THEN RAISE EXCEPTION 'audit refused'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER test_refuse_fund_move BEFORE INSERT ON audit.event FOR EACH ROW EXECUTE FUNCTION audit.test_refuse_fund_move();
            """))
        {
            await refuse.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            using var failed = await SendAsync(client, admin.Csrf, request);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            // The test server may hand the handler's exception to the caller instead of a 500: the request failed either way.
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));

        // The same request once the log takes it again: a first request, written once with its audit.
        await using (var allow = db.Admin.CreateCommand("DROP TRIGGER test_refuse_fund_move ON audit.event"))
        {
            await allow.ExecuteNonQueryAsync(Ct);
        }

        var id = await MoveAsync(client, admin.Csrf, request);
        Assert.Equal(
            $"1|{id}",
            await db.ScalarAsync<string>("SELECT count(*) || '|' || max(detail->>'moveId') FROM audit.event WHERE action = 'game.fund.move.request'"));
    }

    [Fact]
    public async Task A_portal_that_does_not_serve_the_game_pages_no_fund_and_moves_none()
    {
        // Sunwin: its database holds 2100's fund (the migrations are one for all portals), its hosts do not serve the game.
        var sunwinDb = await fixture.CreateDatabaseAsync();
        await using (var sunwin = new AdminOverDatabase(sunwinDb, new FakeTimeProvider(DateTimeOffset.UtcNow)))
        {
            using var client = await sunwin.SignedInAsync(Ct);
            await sunwin.StepUpAsync(client, Ct);
            using (var board = await client.GetAsync(Board, Ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, board.StatusCode);
            }

            await AnswersAsync(client, sunwin.Csrf, new { requestId = Guid.NewGuid(), amount = 5_000L, note = "nạp" }, HttpStatusCode.NotFound, "not_found");
            Assert.Equal(0L, await sunwinDb.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));
        }

        // Hitclub: a game its hosts do not serve, house-banked or not.
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var hitclub = await admin.SignedInAsync(Ct);
        await admin.StepUpAsync(hitclub, Ct);
        using (var board = await hitclub.GetAsync("/api/admin/games/100/house-fund", Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, board.StatusCode);
        }

        using (var move = await SendAsync(hitclub, admin.Csrf, new { requestId = Guid.NewGuid(), amount = 5_000L, note = "nạp" }, "/api/admin/games/100/house-fund/moves"))
        {
            Assert.Equal(HttpStatusCode.NotFound, move.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>: its hosts serve 2100.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static HouseFundMoveService WorkerOf(TaiXiuMd5World world) =>
        new(world.Funds, NullLogger<HouseFundMoveService>.Instance, TimeProvider.System);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string? csrf, object body, string path = Moves)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }

    /// <summary>A move asked and written (202): its id.</summary>
    private static async Task<long> MoveAsync(HttpClient client, string? csrf, object body)
    {
        using var answer = await SendAsync(client, csrf, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.Accepted, $"{(int)answer.StatusCode} {text}");
        using var json = JsonDocument.Parse(text);
        return json.RootElement.GetProperty("id").GetInt64();
    }

    private static async Task AnswersAsync(HttpClient client, string? csrf, object body, HttpStatusCode status, string error)
    {
        using var answer = await SendAsync(client, csrf, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == status, $"{(int)answer.StatusCode} {text}");
        using var json = JsonDocument.Parse(text);
        Assert.Equal(error, json.RootElement.GetProperty("error").GetString());
    }

    private static async Task<JsonDocument> BoardAsync(HttpClient client)
    {
        using var answer = await client.GetAsync(Board, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A move's status and answer, as the page reads them on the board.</summary>
    private static async Task<(int Status, string? Answer)> AnswerAsync(HttpClient client, long moveId)
    {
        using var board = await BoardAsync(client);
        var move = board.RootElement.GetProperty("moves").EnumerateArray().Single(m => m.GetProperty("id").GetInt64() == moveId);
        return (move.GetProperty("status").GetInt32(), move.GetProperty("answer").ValueKind == JsonValueKind.Null ? null : move.GetProperty("answer").GetString());
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
