using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// The Tài Xỉu crowd's chunks (P7c §5–§6.1): written once, before their bets, numbered per side; never past the round's loss
/// ceiling — counting what may still land on the side that grows and only what has landed on the other — even with two
/// hosts writing the same round at once; and a pool's last chunk takes the balancing refund before a person's bet placed
/// ahead of it.
/// </summary>
public sealed class TaiXiuCrowdStoreTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_chunk_is_written_once_numbered_per_side_with_a_request_id_of_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, round, pools, _, _) = await RoundWithPoolsAsync(db);
        var store = new TaiXiuClassicCrowdStore(db.App);

        var first = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((7, 50_000), (8, 20_000)), Now, Ct);
        var second = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((9, 10_000)), Now, Ct);
        var xiu = await store.WriteChunkAsync(round.Id, pools, Side.Xiu, 1_000_000_000, _ => Shares((10, 5_000)), Now, Ct);

        Assert.Equal((0, 70_000L), (first!.ChunkNo, first.Amount));
        Assert.Equal((1, 10_000L), (second!.ChunkNo, second.Amount));
        Assert.Equal((0, 5_000L), (xiu!.ChunkNo, xiu.Amount));
        Assert.Equal(3, new[] { first.RequestId, second.RequestId, xiu.RequestId }.Distinct().Count());
        Assert.Equal("{7,8}|{50000,20000}", await db.ScalarAsync<string>(
            $"SELECT identity_ids::text || '|' || amounts::text FROM game.crowd_chunk WHERE request_id = '{first.RequestId}'"));
        // The second chunk was decided on the first: what may land on Tài counts it.
        Assert.Equal(70_000, second.Standing.PoolTaiMost);
        Assert.Equal(1, second.Standing.NextTaiChunk);
    }

    [Fact]
    public async Task A_declined_chunk_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, round, pools, _, _) = await RoundWithPoolsAsync(db);

        Assert.Null(await new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => null, Now, Ct));

        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.crowd_chunk"));
    }

    /// <summary>
    /// The owner's loss ceiling (100,000 here): a chunk is refused when the side that grows — counted at the most it may hold,
    /// its chunks in flight included — would lean past it against what the other side holds for SURE (landed bets only).
    /// </summary>
    [Fact]
    public async Task No_chunk_takes_the_pools_past_the_loss_ceiling()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, round, pools, poolPlayers, _) = await RoundWithPoolsAsync(db);
        var store = new TaiXiuClassicCrowdStore(db.App);
        const long Cap = 100_000;

        var tai = await store.WriteChunkAsync(round.Id, pools, Side.Tai, Cap, _ => Shares((7, 70_000)), Now, Ct);
        // Tài may hold 70,000 (its bet not landed yet) against nothing for sure on Xỉu: 30,000 is left on Tài.
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.WriteChunkAsync(round.Id, pools, Side.Tai, Cap, _ => Shares((8, 40_000)), Now, Ct));
        Assert.Contains("loss ceiling", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.crowd_chunk"));

        // Xỉu, against Tài's SURE stake (none landed): its own 100,000 may go, as the Tài chunk may never land.
        var xiu = await store.WriteChunkAsync(round.Id, pools, Side.Xiu, Cap, s => Shares((9, s.Headroom(Side.Xiu, Cap))), Now, Ct);
        Assert.Equal(100_000, xiu!.Amount);

        // The Tài chunk lands: Xỉu, at 100,000 may-hold against 70,000 sure, has 70,000 more room; Tài, at 70,000 against
        // nothing sure on Xỉu (its chunk has not landed), 30,000.
        await PlaceAsync(world, round.Id, poolPlayers.Tai, Side.Tai, tai!);
        var standing = (await store.WriteChunkAsync(round.Id, pools, Side.Xiu, Cap, s => Shares((10, s.Headroom(Side.Xiu, Cap))), Now, Ct))!.Standing;
        Assert.Equal((70_000L, 0L, 70_000L, 100_000L), (standing.PoolTaiSure, standing.PoolXiuSure, standing.PoolTaiMost, standing.PoolXiuMost));
        Assert.Equal(30_000, standing.Headroom(Side.Tai, Cap));
        Assert.Equal(70_000, standing.Headroom(Side.Xiu, Cap));
        Assert.Equal(170_000, await db.ScalarAsync<long>("SELECT sum(a)::bigint FROM game.crowd_chunk, unnest(amounts) AS a WHERE side = 2"));
    }

    /// <summary>
    /// Two hosts writing the same round at once (a lease changing hands): the round's crowd lock makes the second decide on
    /// the first's chunk, so between them they never pass the ceiling.
    /// </summary>
    [Fact]
    public async Task Two_writers_of_one_round_take_turns_and_hold_the_ceiling_between_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, round, pools, _, _) = await RoundWithPoolsAsync(db);
        const long Cap = 100_000;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = Task.Run(() => new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Tai, Cap, s =>
        {
            entered.SetResult();
            release.Task.Wait(Ct);
            return Shares((7, s.Headroom(Side.Tai, Cap)));
        }, Now, Ct), Ct);
        await entered.Task.WaitAsync(Ct);

        CrowdStanding? seen = null;
        var second = Task.Run(() => new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Tai, Cap, s =>
        {
            seen = s;
            return s.Headroom(Side.Tai, Cap) > 0 ? Shares((8, s.Headroom(Side.Tai, Cap))) : null;
        }, Now, Ct), Ct);
        // The second waits on the first's lock: it has decided nothing yet.
        await Task.Delay(300, Ct);
        Assert.Null(seen);
        release.SetResult();

        Assert.Equal(100_000, (await first)!.Amount);
        Assert.Null(await second);
        Assert.Equal((100_000L, 1), (seen!.PoolTaiMost, seen.NextTaiChunk));
        Assert.Equal(100_000, await db.ScalarAsync<long>("SELECT sum(a)::bigint FROM game.crowd_chunk, unnest(amounts) AS a"));
    }

    /// <summary>
    /// Why a side's last chunk lands just before the close (§5): balancing refunds the heavier side from its LAST bet, so the
    /// pool's last chunk is refunded before a person's bet placed ahead of it — the person is matched in full.
    /// </summary>
    [Fact]
    public async Task Balancing_refunds_a_pools_last_chunk_before_a_persons_bet_placed_ahead_of_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, round, pools, poolPlayers, lease) = await RoundWithPoolsAsync(db);
        var store = new TaiXiuClassicCrowdStore(db.App);
        var person = await world.PlayerAsync(1_000_000, Ct);
        var other = await world.PlayerAsync(1_000_000, Ct);

        var early = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((7, 150_000), (8, 50_000)), Now, Ct);
        await PlaceAsync(world, round.Id, poolPlayers.Tai, Side.Tai, early!);
        var personBet = TaiXiuWorld.Bet(person, Side.Tai, 300_000);
        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, personBet, TaiXiuWorld.Bet(other, Side.Xiu, 550_000)), Ct)).Refused);
        var last = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((9, 150_000), (10, 100_000)), Now, Ct);
        await PlaceAsync(world, round.Id, poolPlayers.Tai, Side.Tai, last!);
        await world.MakeDueAsync(round.Id, Ct);

        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));

        // Tài 750,000 against Xỉu 550,000: 200,000 back, all of it from the pool's last chunk — the person, who bet before
        // it, is matched in full, and so is the pool's early chunk.
        async Task<long> RefundAsync(Guid request) => await db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE request_id = '{request}'");
        Assert.Equal(200_000, await RefundAsync(last!.RequestId));
        Assert.Equal(0, await RefundAsync(personBet.RequestId));
        Assert.Equal(0, await RefundAsync(early!.RequestId));
    }

    [Fact]
    public async Task The_pools_identities_and_shown_names_are_read_as_the_director_needs_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var store = new TaiXiuClassicCrowdStore(db.App);
        var tai = await CrowdPlayerAsync(world, db);
        Assert.Null(await store.ReadPoolsAsync(TaiXiuClassicGame.GameId, Ct)); // no pool yet
        await PoolAsync(db, Side.Tai, tai.Id);
        Assert.Null(await store.ReadPoolsAsync(TaiXiuClassicGame.GameId, Ct)); // one side only
        var xiu = await CrowdPlayerAsync(world, db);
        await PoolAsync(db, Side.Xiu, xiu.Id);
        var identity = await CrowdPlayerAsync(world, db);
        await world.PlayerAsync(1_000, Ct); // a person: no identity

        var pools = await store.ReadPoolsAsync(TaiXiuClassicGame.GameId, Ct);
        Assert.Equal(new CrowdPools(new CrowdPool(tai.Id, tai.LoginId), new CrowdPool(xiu.Id, xiu.LoginId)), pools);
        Assert.Equal([identity.Id], (await store.ReadIdentitiesAsync(Ct)).Select(i => i.Id));

        // A pool whose login was signed out has no live login: no pools to bet with.
        await world.RevokeAsync(xiu.LoginId, Ct);
        Assert.Null(await store.ReadPoolsAsync(TaiXiuClassicGame.GameId, Ct));

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await store.WriteChunkAsync(round.Id, pools!, Side.Tai, 1_000_000_000, _ => Shares((7, 1_000), (8, 1_000), (7, 1_000)), Now, Ct);
        await store.WriteChunkAsync(round.Id, pools!, Side.Xiu, 1_000_000_000, _ => Shares((9, 1_000)), Now, Ct);
        var (shownTai, shownXiu) = await store.ReadShownAsync(round.Id, Ct);
        Assert.Equal([7L, 8L], shownTai.Order());
        Assert.Equal([9L], shownXiu.Order());
    }

    private static CrowdShares Shares(params (long Identity, long Amount)[] shares) =>
        new([.. shares.Select(s => s.Identity)], [.. shares.Select(s => s.Amount)]);

    // The chunk's bet, as the director places it: the pool's own, carrying the chunk's request id and amount.
    private static async Task PlaceAsync(TaiXiuWorld world, long roundId, TestPlayer pool, Side side, WrittenChunk chunk) =>
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(roundId, new BetRequest(chunk.RequestId, pool.LoginId, pool.Id, side, chunk.Amount)), Ct)).Refused);

    private static async Task<(TaiXiuWorld World, RoundRecord Round, CrowdPools Pools, (TestPlayer Tai, TestPlayer Xiu) Players, TaiXiuLease Lease)> RoundWithPoolsAsync(TestDatabase db)
    {
        var world = new TaiXiuWorld(db);
        var tai = await CrowdPlayerAsync(world, db);
        var xiu = await CrowdPlayerAsync(world, db);
        await PoolAsync(db, Side.Tai, tai.Id);
        await PoolAsync(db, Side.Xiu, xiu.Id);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        return (world, round, new CrowdPools(new CrowdPool(tai.Id, tai.LoginId), new CrowdPool(xiu.Id, xiu.LoginId)), (tai, xiu), lease);
    }

    // A funded player with a live login, turned into a crowd player (kind 3) as the owner.
    private static async Task<TestPlayer> CrowdPlayerAsync(TaiXiuWorld world, TestDatabase db)
    {
        var player = await world.PlayerAsync(10_000_000, Ct);
        await using var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {player.Id}");
        Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
        return player;
    }

    private static async Task PoolAsync(TestDatabase db, Side side, long player)
    {
        await using var command = db.App.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, {(short)side}, {player})");
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
