using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Operations;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Operations;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Phiếu A F4: a settled round's names and what each won, as the lobby's ticker reads them (<see cref="TaiXiuRoundWinners"/>) — people
/// and bots by the books' own refund + payout − stake, the crowd's names by their shares; test accounts, the pools and closed players
/// nobody's; nothing for a round not settled yet or of another game.
/// </summary>
public sealed class TaiXiuRoundWinnersTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_settled_round_reads_every_name_and_its_net_the_crowds_by_their_shares_and_nobody_the_ranking_leaves_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var person = await world.PlayerAsync(100_000, Ct);
        var loser = await world.PlayerAsync(100_000, Ct);
        var bot = await world.PlayerAsync(100_000, Ct);
        await AsOwnerAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
        var test = await TestAccountAsync(world, 100_000);
        var closed = await world.PlayerAsync(100_000, Ct);
        var poolTai = await CrowdPlayerAsync(world, db);
        var poolXiu = await CrowdPlayerAsync(world, db);
        await PoolAsync(db, Side.Tai, poolTai.Id);
        await PoolAsync(db, Side.Xiu, poolXiu.Id);
        var one = await CrowdPlayerAsync(world, db);
        var two = await CrowdPlayerAsync(world, db);
        var three = await CrowdPlayerAsync(world, db);
        var pools = new CrowdPools(new CrowdPool(poolTai.Id, poolTai.LoginId), new CrowdPool(poolXiu.Id, poolXiu.LoginId));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var reader = new TaiXiuRoundWinners(db.App, TaiXiuClassicGame.GameId);

        // Tài 5,000 + 1,000 + 1,000 + 3,000 (the crowd's last) against Xỉu 6,000 + 2,500 (the crowd's): 1,500 back, from the crowd's
        // Tài chunk — its last share's 1,000 whole and 500 of the one before.
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(
            round.Id,
            TaiXiuWorld.Bet(person, Side.Tai, 5_000),
            TaiXiuWorld.Bet(test, Side.Tai, 1_000),
            TaiXiuWorld.Bet(closed, Side.Tai, 1_000),
            TaiXiuWorld.Bet(loser, Side.Xiu, 4_000),
            TaiXiuWorld.Bet(bot, Side.Xiu, 2_000)), Ct);
        var store = new TaiXiuClassicCrowdStore(db.App);
        var xiuChunk = await store.WriteChunkAsync(round.Id, pools, Side.Xiu, 1_000_000_000, _ => Shares((three.Id, 2_000), (one.Id, 500)), Now, Ct);
        await PlaceAsync(world, round.Id, poolXiu, Side.Xiu, xiuChunk!);
        var taiChunk = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares((one.Id, 2_000), (two.Id, 1_000)), Now, Ct);
        await PlaceAsync(world, round.Id, poolTai, Side.Tai, taiChunk!);

        // Not settled yet: nothing, closed or not.
        Assert.Empty(await reader.ReadAsync(round.Id, Ct));
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.Empty(await reader.ReadAsync(round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(1_500, await db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE request_id = '{taiChunk!.RequestId}'"));
        await AsOwnerAsync(db, $"UPDATE identity.player SET status = 3 WHERE id = {closed.Id}");

        // Tài won (13), rake 2%: the person 9,900 back on 5,000; the closed player's 980 nobody's, as the test account's.
        // The crowd: one 1,500 matched on Tài, 1,470 net, less its 500 on Xỉu — 970; two refunded whole, 0; three −2,000.
        Assert.Equal(
            ByName([Net(person, 4_900), Net(loser, -4_000), Net(bot, -2_000), Net(one, 970), Net(two, 0), Net(three, -2_000)]),
            ByName(await reader.ReadAsync(round.Id, Ct)));

        // A settled round nobody bet in; the round as another game's reader asks for it; a round that is not.
        var other = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(other.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, other.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, other.Id, Ct));
        Assert.Empty(await reader.ReadAsync(other.Id, Ct));
        Assert.Empty(await new TaiXiuRoundWinners(db.App, (short)(TaiXiuClassicGame.GameId + 1)).ReadAsync(round.Id, Ct));
        Assert.Empty(await reader.ReadAsync(long.MaxValue, Ct));
    }

    [Fact]
    public async Task An_md5_round_reads_its_people_by_what_its_settlement_paid_them()
    {
        // MD5 (2100; Phiếu A F4, MD5's part): the same reader under its game's id. Its settlement writes refund 0 and the whole return as the
        // payout: a winner's net is ⌊1.98 × stake⌋ − stake, a loser's −stake. Its test accounts nobody's, as Tài Xỉu 100's.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(new Dice(6, 6, 5)));
        var lease = await world.StartAsync(Ct);
        var a = await world.Family.PlayerAsync(100_000, Ct);
        var b = await world.Family.PlayerAsync(100_000, Ct);
        var c = await world.Family.PlayerAsync(100_000, Ct);
        var test = await TestAccountAsync(world.Family, 100_000);
        var round = await world.OpenAsync(lease, Ct);
        var reader = new TaiXiuRoundWinners(db.App, TaiXiuMd5World.GameId);
        Assert.Equal(
            4,
            (await world.Store.PostBetBatchAsync(
                TaiXiuMd5World.Batch(
                    round.Id,
                    TaiXiuMd5World.Bet(a, Side.Tai, 1_001),
                    TaiXiuMd5World.Bet(b, Side.Xiu, 2_003),
                    TaiXiuMd5World.Bet(c, Side.Tai, 3_333),
                    TaiXiuMd5World.Bet(test, Side.Tai, 5_000)),
                Ct)).Taken.Count);

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.Empty(await reader.ReadAsync(round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Tài (17): a 1,981 back on 1,001, c 6,599 on 3,333; b lost its 2,003.
        Assert.Equal(ByName([Net(a, 980), Net(b, -2_003), Net(c, 3_266)]), ByName(await reader.ReadAsync(round.Id, Ct)));
        Assert.Empty(await new TaiXiuRoundWinners(db.App, TaiXiuClassicGame.GameId).ReadAsync(round.Id, Ct));
    }

    private static TaiXiuRoundWinner Net(TestPlayer player, long net) => new($"name{player.Id}", net);

    private static TaiXiuRoundWinner[] ByName(IEnumerable<TaiXiuRoundWinner> winners) =>
        [.. winners.OrderBy(winner => winner.DisplayName.Length).ThenBy(winner => winner.DisplayName, StringComparer.Ordinal)];

    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static async Task<TestPlayer> TestAccountAsync(TaiXiuWorld world, long funds)
    {
        var player = await world.PlayerAsync(funds, Ct);
        var username = $"e2e{player.Id:D9}";
        await TestAccountMarkTests.RenameAsync(world.Db, player.Id, username);
        Assert.Equal(TestAccountMarkOutcome.Marked, (await new TestAccountMark(world.Db.App).MarkAsync(username, Ct)).Outcome);
        return player;
    }

    private static CrowdShares Shares(params (long Identity, long Amount)[] shares) =>
        new([.. shares.Select(s => s.Identity)], [.. shares.Select(s => s.Amount)]);

    // The chunk's bet, as the director places it: the pool's own, carrying the chunk's request id and amount.
    private static async Task PlaceAsync(TaiXiuWorld world, long roundId, TestPlayer pool, Side side, WrittenChunk chunk) =>
        Assert.Empty((await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(roundId, new BetRequest(chunk.RequestId, pool.LoginId, pool.Id, side, chunk.Amount)), Ct)).Refused);

    // A funded player with a live login, turned into a crowd player (kind 3) as the owner: a pool, or a name of the crowd.
    private static async Task<TestPlayer> CrowdPlayerAsync(TaiXiuWorld world, TestDatabase db)
    {
        var player = await world.PlayerAsync(10_000_000, Ct);
        await AsOwnerAsync(db, $"UPDATE identity.player SET kind = 3 WHERE id = {player.Id}");
        return player;
    }

    private static async Task PoolAsync(TestDatabase db, Side side, long player)
    {
        await using var command = db.App.CreateCommand(
            $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES ({TaiXiuClassicGame.GameId}, {(short)side}, {player})");
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
