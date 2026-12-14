using Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// What a player sees of a round with the crowd (P7c §6.2, §7), read from the database as every host reads it: the session
/// detail (1007) shows each landed chunk as its shares — the pool's own name never — with the round's real totals and
/// refunds; a chunk whose bet never landed shows nowhere; and the players count is the names the detail lists.
/// </summary>
public sealed class CrowdSessionDetailTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_rounds_detail_shows_each_landed_chunk_as_its_shares_with_the_rounds_own_totals_and_refunds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var taiPool = await CrowdPlayerAsync(world, db);
        var xiuPool = await CrowdPlayerAsync(world, db);
        await ExecuteAsync(db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        foreach (var identity in new long[] { 801, 802, 803, 804, 805 })
        {
            await ExecuteAsync(db,
                $"INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ({identity}, 3, 'crowd{identity}', 'crowdname{identity}', repeat('h', 20), '{InviteCode(identity)}', '{identity}')");
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var pools = new CrowdPools(new CrowdPool(taiPool.Id, taiPool.LoginId), new CrowdPool(xiuPool.Id, xiuPool.LoginId));
        var store = new TaiXiuClassicCrowdStore(db.App);
        var tai = await world.PlayerAsync(1_000_000, Ct);
        var xiu = await world.PlayerAsync(1_000_000, Ct);
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 300_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 200_000)), Ct)).Refused);

        var taiChunk = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((801, 50_000), (802, 20_000)), Now, Ct);
        await PlaceAsync(world, round.Id, taiPool, Side.Tai, taiChunk!);
        // Written, never placed (its bet lost, say): shown nowhere — not its names, not its money.
        await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((803, 30_000), (801, 10_000)), Now, Ct);
        var xiuChunk = await store.WriteChunkAsync(round.Id, pools, Side.Xiu, 1_000_000_000, _ => Shares((804, 100_000), (805, 100_000), (804, 50_000)), Now, Ct);
        await PlaceAsync(world, round.Id, xiuPool, Side.Xiu, xiuChunk!);

        // While betting: each pool shown as its names — Tài a person and 801, 802; Xỉu a person and 804, 805.
        var betting = await world.Store.ReadSideTotalsAsync(round.Id, Ct);
        Assert.Equal((370_000L, 3, 450_000L, 3), (betting.TaiStake, betting.TaiPlayers, betting.XiuStake, betting.XiuPlayers));
        Assert.Equal((1, 1), (betting.TaiCrowd, betting.XiuCrowd));

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var detail = await world.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct);

        // Xỉu 450,000 against Tài 370,000: 80,000 back from Xỉu's last bet — the chunk — from its last share back.
        Assert.Equal(
            [
                $"1 name{tai.Id} 300000 0",
                $"2 name{xiu.Id} 200000 0",
                "1 crowdname801 50000 0",
                "1 crowdname802 20000 0",
                "2 crowdname804 100000 0",
                "2 crowdname805 100000 30000",
                "2 crowdname804 50000 50000",
            ],
            detail!.Bets.Select(b => $"{(int)b.Side} {b.DisplayName} {b.Amount} {b.Refund}"));
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var rows = detail.Bets.Where(b => b.Side == side).ToList();
            Assert.Equal(await db.ScalarAsync<long>($"SELECT stake FROM game.round_side WHERE round_id = {round.Id} AND side = {(int)side}"), rows.Sum(b => b.Amount));
            Assert.Equal(await db.ScalarAsync<long>($"SELECT sum(refund)::bigint FROM game.bet WHERE round_id = {round.Id} AND side = {(int)side}"), rows.Sum(b => b.Refund));
        }

        // The players count of each side is the names its detail lists (the invariant a player can check).
        var final = await world.Store.ReadSideTotalsAsync(round.Id, Ct);
        Assert.Equal(detail.Bets.Where(b => b.Side == Side.Tai).Select(b => b.DisplayName).Distinct().Count(), final.TaiPlayers);
        Assert.Equal(detail.Bets.Where(b => b.Side == Side.Xiu).Select(b => b.DisplayName).Distinct().Count(), final.XiuPlayers);
    }

    [Fact]
    public async Task A_chunk_that_does_not_add_up_to_its_bet_leaves_the_round_unshown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var taiPool = await CrowdPlayerAsync(world, db);
        var xiuPool = await CrowdPlayerAsync(world, db);
        await ExecuteAsync(db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var pools = new CrowdPools(new CrowdPool(taiPool.Id, taiPool.LoginId), new CrowdPool(xiuPool.Id, xiuPool.LoginId));
        var chunk = await new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((taiPool.Id, 50_000)), Now, Ct);
        // A bet of another amount under the chunk's request id: what a bug in the director would do.
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, new BetRequest(chunk!.RequestId, taiPool.LoginId, taiPool.Id, Side.Tai, 60_000)), Ct)).Refused);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        await Assert.ThrowsAsync<CrowdDisplayException>(() => world.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct));
    }

    private static CrowdShares Shares(params (long Identity, long Amount)[] shares) =>
        new([.. shares.Select(s => s.Identity)], [.. shares.Select(s => s.Amount)]);

    private static async Task PlaceAsync(TaiXiuWorld world, long roundId, TestPlayer pool, Side side, WrittenChunk chunk) =>
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(roundId, new BetRequest(chunk.RequestId, pool.LoginId, pool.Id, side, chunk.Amount)), Ct)).Refused);

    private static async Task<TestPlayer> CrowdPlayerAsync(TaiXiuWorld world, TestDatabase db)
    {
        var player = await world.PlayerAsync(10_000_000, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 3 WHERE id = {player.Id}");
        return player;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0);
    }

    // An invite code of the allowed alphabet (no 0 or 1), unique per id.
    private static string InviteCode(long id) => "zz" + string.Concat(id.ToString("D3", System.Globalization.CultureInfo.InvariantCulture).Select(d => "abcdefghjk"[d - '0'])) + "mmm";
}
