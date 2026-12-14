using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// The road of Tài Xỉu MD5's lobby tile (the lane's step M3e; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.10), on real PostgreSQL through the
/// runtime role: the dice totals its players saw of its SETTLED rounds alone, oldest first — never a round merely closed, whose dice the
/// window still shakes, nor one refunded, nor another game's —, and nothing while its switch is closed.
/// </summary>
public sealed class TaiXiuLobbyResultsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_md5_tiles_road_is_the_shown_totals_of_its_settled_rounds_alone_oldest_first_and_nothing_while_its_switch_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The draws of MD5's rounds in order: the one set by the admin (drawn 18), 15, the refunded one, the one left closed.
        var world = new TaiXiuMd5World(db, new StackedDraws(new Dice(6, 6, 6), new Dice(4, 5, 6), new Dice(6, 6, 5), new Dice(6, 5, 5)));
        var lease = await world.StartAsync(fund: 10_000_000, Ct);
        var road = new TaiXiuLobbyResults(db.App, TaiXiuMd5World.GameId);
        Assert.Equal(Array.Empty<int>(), await road.ReadAsync(10, Ct));

        // Tài Xỉu 100's settled round in the same database: another game's road.
        var classicLease = await world.Family.LeaseAsync("host-b", Ct);
        var classic = await world.Family.OpenAsync(classicLease, Ct);
        await world.Family.MakeDueAsync(classic.Id, Ct);
        Assert.True(await world.Family.Store.CloseAsync(classicLease, classic.Id, new Dice(1, 1, 2), Ct));
        Assert.True(await world.Family.Store.SettleAsync(classicLease, classic.Id, Ct));

        // Set by the admin: its players saw 1-2-3, and the road shows 6 — never the 18 it drew.
        var set = await world.OpenAsync(lease, Ct);
        await world.AdminAsync(
            $"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5World.GameId}, 1, 2, 3, 'admin:tester')", Ct);
        await world.CloseAsync(lease, set.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, set.Id, Ct));

        var fifteen = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, fifteen.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, fifteen.Id, Ct));

        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));

        // Closed, its dice laid, not settled: the window shakes them some seconds more, and the tile would show the result before the bowl
        // opens (the lead's rule for Tài Xỉu 100's row, 2026-12-14).
        var closed = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, closed.Id, Ct);
        Assert.Equal(
            (short)RoundStatus.Closed,
            await db.ScalarAsync<short>($"SELECT status FROM game.round WHERE id = {closed.Id} AND die1 IS NOT NULL"));

        Assert.Equal("6,15", string.Join(',', (await road.ReadAsync(10, Ct))!));
        Assert.Equal("15", string.Join(',', (await road.ReadAsync(1, Ct))!));

        // Its switch closed: no row at all, as Tài Xỉu 100's.
        await world.AdminAsync($"UPDATE game.game_switch SET open = false WHERE game_id = {TaiXiuMd5World.GameId}", Ct);
        Assert.Null(await road.ReadAsync(10, Ct));
    }
}
