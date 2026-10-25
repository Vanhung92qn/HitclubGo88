using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Operations;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Operations;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's daily ranking in the database (docs/THIET-KE-P5.md §4.11, E9): net winnings — refund + payout − stake —
/// summed by player over the rounds settled in the window, above a session number and a bounded number of them a read
/// (review P5.6, N-4). Who ranks, and in which order, is the api's (MiniGameRankingTests).
/// </summary>
public sealed class TaiXiuRankingStoreTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_net_winnings_are_summed_by_player_over_the_settled_rounds_of_the_window_above_a_session_number_the_oldest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(100_000, Ct);
        var b = await world.PlayerAsync(100_000, Ct);
        var c = await world.PlayerAsync(100_000, Ct);
        var d = await world.PlayerAsync(100_000, Ct);
        var e = await world.PlayerAsync(100_000, Ct);

        // Tài wins 3,000 matched: a's net 2,000 + 5,940 − 5,000 = 2,940; c's 1,000 came last and is refunded whole (net 0);
        // b loses 3,000.
        var first = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 3_000)), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(c, Side.Tai, 1_000)), Ct);
        await SettleAsync(world, lease, first.Id);
        // d wins 1,000 matched: net 3,000 + 1,980 − 4,000 = 980; b loses 1,000 more.
        var second = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(second.Id, TaiXiuWorld.Bet(d, Side.Tai, 4_000), TaiXiuWorld.Bet(b, Side.Xiu, 1_000)), Ct);
        await SettleAsync(world, lease, second.Id);
        // A round refunded whole, e's only round: it paid nobody anything (E9) — not a round of the ranking, and e not a
        // player of it.
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(e, Side.Tai, 9_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        // A round nobody bet in.
        var empty = await world.OpenAsync(lease, Ct);
        await SettleAsync(world, lease, empty.Id);
        // Closed, not settled: c would win 1,960 here — it does not count yet.
        var third = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(third.Id, TaiXiuWorld.Bet(c, Side.Tai, 2_000), TaiXiuWorld.Bet(b, Side.Xiu, 2_000)), Ct);
        await world.MakeDueAsync(third.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, third.Id, Thirteen, Ct));

        var ranking = new TaiXiuRankingStore(db.App);
        var now = DateTimeOffset.UtcNow;
        Task<RankingDelta> ReadAsync(long afterSid, int maxRounds) => ranking.ReadNetWinningsAsync(now.AddHours(-1), now.AddHours(1), afterSid, maxRounds, Ct);

        // The three settled rounds: every player of theirs — the one who lost and the one refunded whole too.
        var day = await ReadAsync(0, 10);
        Assert.Equal(
            ById(Net(a, 2_940), Net(b, -4_000), Net(c, 0), Net(d, 980)),
            ById([.. day.Players]));
        Assert.Equal((empty.Sid, 3), (day.LastSid, day.Rounds));

        // Above the first round: the two after it.
        var sinceFirst = await ReadAsync(first.Sid, 10);
        Assert.Equal(ById(Net(b, -1_000), Net(d, 980)), ById([.. sinceFirst.Players]));
        Assert.Equal((empty.Sid, 2), (sinceFirst.LastSid, sinceFirst.Rounds));

        // A bounded number of rounds a read: the oldest ones, and the read says where it stopped.
        var oldest = await ReadAsync(0, 1);
        Assert.Equal(ById(Net(a, 2_940), Net(b, -3_000), Net(c, 0)), ById([.. oldest.Players]));
        Assert.Equal((first.Sid, 1), (oldest.LastSid, oldest.Rounds));
        var oldestTwo = await ReadAsync(0, 2);
        Assert.Equal(ById(Net(a, 2_940), Net(b, -4_000), Net(c, 0), Net(d, 980)), ById([.. oldestTwo.Players]));
        Assert.Equal((second.Sid, 2), (oldestTwo.LastSid, oldestTwo.Rounds));

        // A round without a bet has no player, and still moves the read on.
        var sinceSecond = await ReadAsync(second.Sid, 10);
        Assert.Empty(sinceSecond.Players);
        Assert.Equal((empty.Sid, 1), (sinceSecond.LastSid, sinceSecond.Rounds));

        // Nothing settled above the last round, and nothing in another window: the read stays where it was asked from.
        var sinceLast = await ReadAsync(empty.Sid, 10);
        Assert.Empty(sinceLast.Players);
        Assert.Equal((empty.Sid, 0), (sinceLast.LastSid, sinceLast.Rounds));
        var later = await ranking.ReadNetWinningsAsync(now.AddHours(1), now.AddHours(2), 0, 10, Ct);
        Assert.Empty(later.Players);
        Assert.Equal((0L, 0), (later.LastSid, later.Rounds));

        // The window holds its start and not its end, to the instant: from the second round's settlement to the empty
        // round's, the second round alone — the business day's last round counts, the next day's first does not.
        var secondSettledAt = (await world.Store.ReadRoundAsync(second.Id, Ct))!.SettledAt!.Value;
        var emptySettledAt = (await world.Store.ReadRoundAsync(empty.Id, Ct))!.SettledAt!.Value;
        Assert.True(secondSettledAt < emptySettledAt);
        var between = await ranking.ReadNetWinningsAsync(secondSettledAt, emptySettledAt, 0, 10, Ct);
        Assert.Equal(ById(Net(b, -1_000), Net(d, 980)), ById([.. between.Players]));
        Assert.Equal((second.Sid, 1), (between.LastSid, between.Rounds));
    }

    [Fact]
    public async Task A_test_account_is_in_no_ones_net_winnings_and_a_round_only_test_accounts_played_still_moves_the_read_on()
    {
        // Review P5.6, C-10: on production the end-to-end harness plays among real players; its players are marked as test
        // accounts before their first bet (TestAccountMark), and no ranking shows them.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var real = await world.PlayerAsync(100_000, Ct);
        var loser = await world.PlayerAsync(100_000, Ct);
        var test = await TestAccountAsync(world, 100_000);

        // The test account wins 3,000 matched against a real player, who loses them: its 2,940 are nobody's on the board.
        var first = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(first.Id, TaiXiuWorld.Bet(test, Side.Tai, 5_000), TaiXiuWorld.Bet(loser, Side.Xiu, 3_000)), Ct);
        await SettleAsync(world, lease, first.Id);
        // A real player wins 1,000 matched against the test account: net 3,000 + 1,980 − 4,000 = 980, as against anybody.
        var second = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(second.Id, TaiXiuWorld.Bet(real, Side.Tai, 4_000), TaiXiuWorld.Bet(test, Side.Xiu, 1_000)), Ct);
        await SettleAsync(world, lease, second.Id);
        // A round the test account alone bet in.
        var third = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(third.Id, TaiXiuWorld.Bet(test, Side.Tai, 2_000)), Ct);
        await SettleAsync(world, lease, third.Id);

        var ranking = new TaiXiuRankingStore(db.App);
        var now = DateTimeOffset.UtcNow;
        Task<RankingDelta> ReadAsync(long afterSid, int maxRounds) => ranking.ReadNetWinningsAsync(now.AddHours(-1), now.AddHours(1), afterSid, maxRounds, Ct);

        var day = await ReadAsync(0, 10);
        Assert.Equal(ById(Net(real, 980), Net(loser, -3_000)), ById([.. day.Players]));
        Assert.Equal((third.Sid, 3), (day.LastSid, day.Rounds));

        // The read is told how far it came by a round with nobody to rank in it — as by a round nobody bet in. Left out
        // of that count too, a hundred such rounds in a row would be read again at every read, and none after them ever.
        var sinceSecond = await ReadAsync(second.Sid, 10);
        Assert.Empty(sinceSecond.Players);
        Assert.Equal((third.Sid, 1), (sinceSecond.LastSid, sinceSecond.Rounds));
        var oldest = await ReadAsync(0, 1);
        Assert.Equal(ById(Net(loser, -3_000)), ById([.. oldest.Players]));
        Assert.Equal((first.Sid, 1), (oldest.LastSid, oldest.Rounds));

        // The mark is read with the rounds, each time: a player marked since — by the owner here; the command refuses one
        // that has bet (TestAccountMark: an api that had added its rounds already would go on showing it) — is left out of
        // every read from then on.
        await TestAccountMarkTests.RenameAsync(db, loser.Id, "e2e000000777");
        await using (var marking = db.Admin.CreateCommand($"UPDATE identity.player SET is_test_account = true WHERE id = {loser.Id}"))
        {
            Assert.Equal(1, await marking.ExecuteNonQueryAsync(Ct));
        }

        var afterTheMark = await ReadAsync(0, 10);
        Assert.Equal(ById(Net(real, 980)), ById([.. afterTheMark.Players]));
        Assert.Equal((third.Sid, 3), (afterTheMark.LastSid, afterTheMark.Rounds));
    }

    /// <summary>
    /// A player named as the harness names its own (the world's are user + id), marked as a test account before its first
    /// bet — by the worker's command, as the runtime role.
    /// </summary>
    [Fact]
    public async Task A_crowd_pool_is_in_no_ones_net_winnings()
    {
        // P7c: a crowd pool (kind 3) bets the house's money for the crowd of a side — what it wins or loses is the house's,
        // on no board.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var loser = await world.PlayerAsync(100_000, Ct);
        var pool = await world.PlayerAsync(100_000, Ct);
        await using (var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {pool.Id}"))
        {
            Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
        }

        // The pool wins 3,000 matched: 2,940 that would top the board; the real player's −3,000 is still his.
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(pool, Side.Tai, 5_000), TaiXiuWorld.Bet(loser, Side.Xiu, 3_000)), Ct);
        await SettleAsync(world, lease, round.Id);

        var now = DateTimeOffset.UtcNow;
        var day = await new TaiXiuRankingStore(db.App).ReadNetWinningsAsync(now.AddHours(-1), now.AddHours(1), 0, 10, Ct);

        Assert.Equal(ById(Net(loser, -3_000)), ById([.. day.Players]));
        Assert.Equal((round.Sid, 1), (day.LastSid, day.Rounds));
    }

    private static async Task<TestPlayer> TestAccountAsync(TaiXiuWorld world, long funds)
    {
        var player = await world.PlayerAsync(funds, Ct);
        var username = $"e2e{player.Id:D9}";
        await TestAccountMarkTests.RenameAsync(world.Db, player.Id, username);
        Assert.Equal(TestAccountMarkOutcome.Marked, (await new TestAccountMark(world.Db.App).MarkAsync(username, Ct)).Outcome);
        return player;
    }

    private static PlayerNet Net(TestPlayer player, long net) => new(player.Id, $"name{player.Id}", net);

    private static PlayerNet[] ById(params PlayerNet[] players) => [.. players.OrderBy(player => player.PlayerId)];

    private static async Task SettleAsync(TaiXiuWorld world, TaiXiuLease lease, long roundId)
    {
        await world.MakeDueAsync(roundId, Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
    }
}
