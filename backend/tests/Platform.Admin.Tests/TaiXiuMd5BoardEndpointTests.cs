using System.Net;
using System.Text.Json;
using Games.TaiXiu;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's Tài Xỉu MD5 board through the real admin host and real PostgreSQL (V770; the owner, 2026-12-17: the house pays MD5 out of
/// its capital, no fund): the live round's book — what Tài and Xỉu would return, its reserve and stakes, never its drawn dice — and what
/// the house won over the settled rounds of the business day and of the seven business days to today. A portal that does not serve the
/// game pages no board.
/// </summary>
public sealed class TaiXiuMd5BoardEndpointTests(PostgresFixture fixture)
{
    private const string Board = "/api/admin/games/2100/taixiu-md5";

    private static readonly Dice Fifteen = new(4, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_the_live_rounds_book_and_what_the_house_won_today_and_over_seven_days()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen, Fifteen, Fifteen));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var b = await world.Family.PlayerAsync(1_000_000, Ct);

        // Three days ago: Tài's 10,000 alone wins on 4-5-6 — the house paid 9,800 out of its capital.
        var older = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(older.Id, TaiXiuMd5World.Bet(a, Side.Tai, 10_000)), Ct);
        await world.CloseAsync(lease, older.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, older.Id, Ct));
        await world.CorruptAsync(
            $"""
            UPDATE game.round
               SET opens_at = opens_at - interval '3 days', closes_at = closes_at - interval '3 days',
                   closed_at = closed_at - interval '3 days', settled_at = settled_at - interval '3 days'
             WHERE id = {older.Id}
            """,
            Ct);

        // Today: Xỉu's 20,000 alone loses on 4-5-6 — the house took it.
        var today = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(today.Id, TaiXiuMd5World.Bet(b, Side.Xiu, 20_000)), Ct);
        await world.CloseAsync(lease, today.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, today.Id, Ct));

        // Live: Tài 30,000 against Xỉu 10,000 — Tài would return 59,400, Xỉu 19,800, a reserve of 19,400 above the 40,000 staked.
        var live = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(live.Id, TaiXiuMd5World.Bet(a, Side.Tai, 30_000), TaiXiuMd5World.Bet(b, Side.Xiu, 10_000)), Ct);
        var (_, _, md5) = await world.CommitmentAsync(live.Id, Ct);

        using var answer = await client.GetAsync(Board, Ct);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{(int)answer.StatusCode} {text}");
        using var board = JsonDocument.Parse(text);
        var root = board.RootElement;
        Assert.Equal(2100, root.GetProperty("gameId").GetInt32());

        var round = root.GetProperty("round");
        Assert.Equal(
            (live.Sid, 1, md5, 59_400L, 19_800L, 19_400L, 40_000L),
            (round.GetProperty("sid").GetInt64(), round.GetProperty("status").GetInt32(), round.GetProperty("md5").GetString(),
             round.GetProperty("returnTai").GetInt64(), round.GetProperty("returnXiu").GetInt64(), round.GetProperty("reserve").GetInt64(),
             round.GetProperty("staked").GetInt64()));
        // Nothing of the result: no dice, no key.
        Assert.Equal(
            "closesAt,md5,opensAt,reserve,returnTai,returnXiu,sid,staked,status",
            string.Join(',', round.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal)));

        Assert.Equal((1, 20_000L, 0L, 20_000L), Totals(root.GetProperty("day")));
        Assert.Equal((2, 30_000L, 19_800L, 10_200L), Totals(root.GetProperty("week")));
        // The house's net is what its capital moved for those rounds, to the coin.
        Assert.Equal(10_200L, await world.CapitalMovedByAsync(older.Id) + await world.CapitalMovedByAsync(today.Id));
    }

    [Fact]
    public async Task A_portal_that_does_not_serve_the_game_pages_no_board_and_no_other_game_has_one()
    {
        // Sunwin: its database holds 2100's rows (the migrations are one for all portals), its hosts do not serve the game.
        var sunwinDb = await fixture.CreateDatabaseAsync();
        await using (var sunwin = new AdminOverDatabase(sunwinDb, new FakeTimeProvider(DateTimeOffset.UtcNow)))
        {
            using var client = await sunwin.SignedInAsync(Ct);
            using var board = await client.GetAsync(Board, Ct);
            Assert.Equal(HttpStatusCode.NotFound, board.StatusCode);
            using var page = await client.GetAsync("/api/admin/games/2100/taixiu-board", Ct);
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        // Hitclub: no board for a game that is not MD5, served or not.
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var hitclub = await admin.SignedInAsync(Ct);
        foreach (var other in new[] { "/api/admin/games/100/taixiu-md5", "/api/admin/games/603/taixiu-md5", "/api/admin/games/99999/taixiu-md5" })
        {
            using var board = await hitclub.GetAsync(other, Ct);
            Assert.True(board.StatusCode == HttpStatusCode.NotFound, $"{other}: {(int)board.StatusCode}");
        }

        // The page's three reads (V970, V971), at the paths Tài Xỉu 100's page reads its own.
        foreach (var (path, status) in new[] { ("taixiu-board", HttpStatusCode.OK), ("taixiu-day", HttpStatusCode.OK), ("taixiu-round/1", HttpStatusCode.NotFound) })
        {
            using var page = await hitclub.GetAsync($"/api/admin/games/2100/{path}", Ct);
            Assert.True(page.StatusCode == status, $"{path}: {(int)page.StatusCode}");
        }
    }

    private static (int Rounds, long Staked, long Paid, long Net) Totals(JsonElement totals) =>
        (totals.GetProperty("rounds").GetInt32(), totals.GetProperty("staked").GetInt64(), totals.GetProperty("paid").GetInt64(), totals.GetProperty("net").GetInt64());

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>: its hosts serve 2100.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
