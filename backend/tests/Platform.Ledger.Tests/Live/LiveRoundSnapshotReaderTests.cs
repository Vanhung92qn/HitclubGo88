using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live monitor's read of the round mirror (docs/THIET-KE-LIVE.md §4.7 (a)), logged in as its own role (live_monitor_reader,
/// V355) on rounds the worker's own store wrote: the newest round is the tile's, the settled ones its history newest first and
/// capped, rounds whose result never came left out of it, the newest write the tile's freshness, each game on its own, and a game
/// with no round an empty tile.
/// </summary>
public sealed class LiveRoundSnapshotReaderTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 13, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_round_is_the_tile_its_settled_rounds_the_history_and_its_newest_write_the_freshness()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        await store.OpenAsync(305, 41, At, At.AddSeconds(35), 35, false, "Dealer A", Ct);
        await store.SettleAsync(305, 41, "345", null, null, null, false, At.AddSeconds(50), Ct);
        await store.OpenAsync(305, 42, At.AddSeconds(60), At.AddSeconds(95), 35, false, "Dealer A", Ct);
        await store.SettleAsync(305, 42, "111", null, null, null, false, At.AddSeconds(110), Ct);
        await store.OpenAsync(305, 43, At.AddSeconds(120), At.AddSeconds(155), 35, false, "Dealer B", Ct);
        await store.OpenAsync(306, 7, At, At.AddSeconds(20), 20, false, null, Ct);
        await store.SettleAsync(306, 7, "3", null, null, null, false, At.AddSeconds(30), Ct);

        await using var monitor = MonitorDataSource(db);
        var tiles = await new LiveRoundSnapshotReader(monitor).ReadAsync([305, 306, 323], Ct);

        var taiXiu = tiles[305];
        Assert.NotNull(taiXiu.Current);
        Assert.Equal(43L, taiXiu.Current.SessionId);
        Assert.Equal((short)1, taiXiu.Current.Phase);
        Assert.Equal("Dealer B", taiXiu.Current.DealerName);
        Assert.Equal(At.AddSeconds(155), taiXiu.Current.BetCloseAt);
        Assert.Equal(35, taiXiu.Current.TimeBet);
        Assert.Equal([42L, 41L], taiXiu.History.Select(round => round.SessionId));
        Assert.Equal(["111", "345"], taiXiu.History.Select(round => round.ResultRaw));
        Assert.Equal(At.AddSeconds(110), taiXiu.History[0].ResultAt);
        var newestWrite = await db.ScalarAsync<DateTime>("SELECT max(updated_at) FROM game.live_round WHERE game_id = 305");
        Assert.Equal(newestWrite, taiXiu.LastWriteAt?.UtcDateTime);

        var xocDia = tiles[306];
        Assert.NotNull(xocDia.Current);
        Assert.Equal(7L, xocDia.Current.SessionId);
        Assert.Equal((short)2, xocDia.Current.Phase);
        Assert.Equal("3", Assert.Single(xocDia.History).ResultRaw);

        var untouched = tiles[323];
        Assert.Null(untouched.Current);
        Assert.Empty(untouched.History);
        Assert.Null(untouched.LastWriteAt);
    }

    [Fact]
    public async Task The_history_is_the_newest_settled_rounds_capped_and_leaves_out_a_round_whose_result_never_came()
    {
        // More rounds than one read takes (RoundsRead), as a mirror holds on prod: the read must be the NEWEST slice.
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        const int Settled = 50;
        const long Stuck = 145;
        Assert.True(Settled > LiveRoundSnapshotReader.RoundsRead);
        for (long session = 100; session < 100 + Settled; session++)
        {
            var open = At.AddMinutes(session - 100);
            await store.OpenAsync(305, session, open, open.AddSeconds(35), 35, false, null, Ct);
            if (session != Stuck)
            {
                await store.SettleAsync(305, session, "123", null, null, null, false, open.AddSeconds(50), Ct);
            }
        }

        var newest = At.AddMinutes(Settled);
        await store.OpenAsync(305, 100 + Settled, newest, newest.AddSeconds(35), 35, false, null, Ct);

        await using var monitor = MonitorDataSource(db);
        var taiXiu = (await new LiveRoundSnapshotReader(monitor).ReadAsync([305], Ct))[305];

        Assert.Equal(100L + Settled, taiXiu.Current?.SessionId);
        Assert.Equal(LiveRoundSnapshotReader.HistoryKept, taiXiu.History.Count);
        var expected = Enumerable.Range(100, Settled).Select(i => (long)i).Where(s => s != Stuck).OrderByDescending(s => s).Take(LiveRoundSnapshotReader.HistoryKept);
        Assert.Equal(expected, taiXiu.History.Select(round => round.SessionId));
        Assert.DoesNotContain(Stuck, taiXiu.History.Select(round => round.SessionId));
    }

    // The monitor's own login, exactly as the dashboard will log in (docs/THIET-KE-LIVE.md §4.7 (a)).
    private static NpgsqlDataSource MonitorDataSource(TestDatabase db) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString)
        {
            Username = "live_monitor_reader",
            Password = PostgresFixture.LiveMonitorRolePassword,
            Pooling = false,
        }.ConnectionString);
}
