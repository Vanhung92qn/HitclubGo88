using System.Net;
using System.Net.Http.Json;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Tài Xỉu MD5 (2100) through the REAL endpoints the panel uses for every Tài Xỉu — set result
/// (<c>/api/admin/games/{id}/result</c>, V037) and auto-lose (<c>/api/admin/games/{id}/auto-lose</c>, game.result_control) — and the
/// game's real store closing the round (M4 step 3; the portals' lead: through the endpoints, never a row written into the database).
/// </summary>
/// <remarks>
/// The owner, 2026-12-14, verbatim: "Set kết quả ván hiện tại chấp nhận khi chỉnh md5 không khớp . và auto cũng thế chấp nhận đánh đổi" —
/// a set result applies to the round running, whose md5 then does not match its result string; auto-lose the same: the trade-off is
/// accepted. A steered round shows the dice the lever chose and keeps the md5 it showed before the bets.
/// </remarks>
public sealed class TaiXiuMd5LeverEndpointTests(PostgresFixture fixture)
{
    private static readonly Dice Fifteen = new(4, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_result_set_through_the_page_closes_the_running_round_on_its_dice_and_its_md5_no_longer_matches()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var player = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (_, _, shownBeforeTheBets) = await world.CommitmentAsync(round.Id, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(player, Side.Tai, 10_000)), Ct);

        // Set while the round takes bets: Xỉu, against the Tài the round drew.
        using (var set = await PostAsync(client, admin.Csrf, "/api/admin/games/2100/result", new { die1 = 1, die2 = 2, die3 = 3, note = "md5" }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        await world.CloseAsync(lease, round.Id, Ct);
        var reveal = await world.Store.ReadRevealAsync(round.Id, Ct);
        Assert.NotNull(reveal);
        Assert.Equal((Fifteen, new Dice(1, 2, 3), true), (reveal.Drawn, reveal.Shown, reveal.Steered));
        Assert.Contains("{1-2-3}", reveal.ResultString, StringComparison.Ordinal);

        // The md5 stays the one shown before the bets — the drawn dice's — and no longer hashes the result string shown.
        var (drawn, _, kept) = await world.CommitmentAsync(round.Id, Ct);
        Assert.Equal((Fifteen, shownBeforeTheBets), (drawn, kept));
        Assert.NotEqual(kept, Md5Commitment.Md5Of(reveal.ResultString));
        Assert.Equal(
            $"2|{round.Id}",
            await db.ScalarAsync<string>("SELECT status || '|' || applied_round_id FROM game.taixiu_result_override WHERE game_id = 2100"));

        // Paid on the dice shown: the Tài bet loses, the escrow goes to the fund.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000L, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000_000L + 10_000L, await world.FundAsync(Ct));
        await AssertCleanAsync(world);
    }

    [Fact]
    public async Task Auto_lose_set_through_the_page_makes_the_real_players_heavier_side_lose_and_its_md5_no_longer_matches()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen));
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var heavy = await world.Family.PlayerAsync(100_000, Ct);
        var light = await world.Family.PlayerAsync(100_000, Ct);

        using (var set = await PostAsync(client, admin.Csrf, "/api/admin/games/2100/auto-lose", new { percent = 100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var round = await world.OpenAsync(lease, Ct);
        var (_, _, shownBeforeTheBets) = await world.CommitmentAsync(round.Id, Ct);
        await world.Store.PostBetBatchAsync(
            TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(heavy, Side.Tai, 10_000), TaiXiuMd5World.Bet(light, Side.Xiu, 2_000)),
            Ct);

        // The round drew Tài, the side the real players staked more on: auto-lose turns it.
        await world.CloseAsync(lease, round.Id, Ct);
        var reveal = await world.Store.ReadRevealAsync(round.Id, Ct);
        Assert.NotNull(reveal);
        Assert.Equal((Fifteen, Side.Xiu, true), (reveal.Drawn, reveal.Shown.Winner, reveal.Steered));
        var (_, _, kept) = await world.CommitmentAsync(round.Id, Ct);
        Assert.Equal(shownBeforeTheBets, kept);
        Assert.NotEqual(kept, Md5Commitment.Md5Of(reveal.ResultString));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal((90_000L, 98_000L + 3_960L), (await world.BalanceAsync(heavy.Main, Ct), await world.BalanceAsync(light.Main, Ct)));
        await AssertCleanAsync(world);
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate).</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }

    private static async Task AssertCleanAsync(TaiXiuMd5World world)
    {
        var report = await world.ReconcileAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
