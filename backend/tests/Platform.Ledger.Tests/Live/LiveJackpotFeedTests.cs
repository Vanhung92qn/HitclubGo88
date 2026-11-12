using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The Sunwin feed keeps each round's jackpot (docs/THIET-KE-LIVE.md §5.14, live-core-4 step 1): 1955's amount (the one shared when Sunwin
/// pops, the owner's Q-J3), 1962's jackpot result before the round's result, 1956's amount and contribution. Each written once, while the
/// round is open; a result never clears what 1962 wrote; the database refuses any later change (V388), whoever asks.
/// </summary>
public sealed class LiveJackpotFeedTests(PostgresFixture fixture)
{
    private static readonly LiveOptions.FeedGameOptions TaiXiu = new() { GameId = 305, Plugin = "TaiXiuLivestreamPlugin" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_jackpot_is_kept_once_while_the_round_is_open_and_its_result_never_clears_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        var now = DateTimeOffset.UtcNow;

        // A round not seen open: nothing is created for it — the share-out pays only on the amount a round opened with.
        await store.RecordJackpotAsync(305, 7, new LiveJackpotSighting(Amount: 5), Ct);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round"));

        await store.OpenAsync(305, 7, now, now.AddSeconds(35), 35, isJackpot: false, "Juni", Ct);
        await store.RecordJackpotAsync(305, 7, new LiveJackpotSighting(Amount: 2_073_073_140), Ct);
        // 1955 seen again with another amount: the first is kept.
        await store.RecordJackpotAsync(305, 7, new LiveJackpotSighting(Amount: 1), Ct);
        await store.RecordJackpotAsync(305, 7, new LiveJackpotSighting(Raw: "3,4"), Ct);
        await store.RecordJackpotAsync(305, 7, new LiveJackpotSighting(AmountAtResult: 2_073_073_140, Accumulation: 869_890, Raw: "6,6"), Ct);
        Assert.Equal("2073073140 2073073140 869890 3,4 1", await JackpotAsync(db, 7));

        // The result, its jackpot string none (a history row's): the 1962 one stays.
        await store.SettleAsync(305, 7, "114", null, "SMALL,EVEN", jackpotRaw: null, isJackpot: false, now.AddSeconds(50), Ct);
        Assert.Equal("2073073140 2073073140 869890 3,4 2", await JackpotAsync(db, 7));

        // Once the result is in, a sighting changes nothing.
        await store.RecordJackpotAsync(305, 8, new LiveJackpotSighting(Amount: 9), Ct);
        await store.OpenAsync(305, 9, now, now.AddSeconds(35), 35, isJackpot: false, "Juni", Ct);
        await store.SettleAsync(305, 9, "222", null, null, jackpotRaw: "1,1", isJackpot: false, now.AddSeconds(50), Ct);
        await store.RecordJackpotAsync(305, 9, new LiveJackpotSighting(Amount: 3, AmountAtResult: 3, Accumulation: 3, Raw: "2,2"), Ct);
        Assert.Equal("- - - 1,1 2", await JackpotAsync(db, 9));
    }

    [Fact]
    public async Task Even_a_direct_update_of_the_runtime_role_cannot_rewrite_a_jackpot_once_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        var now = DateTimeOffset.UtcNow;
        await store.OpenAsync(306, 21, now, now.AddSeconds(30), 30, isJackpot: false, "Lucky", Ct);
        await store.RecordJackpotAsync(306, 21, new LiveJackpotSighting(Amount: 1_879_119_681, Raw: "5,3,2,1"), Ct);

        // Still open: written values stay; the ones not yet written may be.
        foreach (var change in new[] { "jackpot_amount = 1", "jackpot_raw = '5,5,5,5'", "jackpot_raw = NULL", "jackpot_amount = NULL" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db.App, 306, 21, change));
            Assert.Equal("GAM02", refused.SqlState);
        }

        await UpdateAsync(db.App, 306, 21, "jackpot_accumulation = 3951121");

        // With its result: nothing of the jackpot moves, not even a column never written.
        await store.SettleAsync(306, 21, "3", null, "ODD,RED_X3", "5,3,2,1", isJackpot: false, now.AddSeconds(46), Ct);
        foreach (var change in new[] { "jackpot_amount_at_result = 1879119681", "jackpot_accumulation = 1" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db.App, 306, 21, change));
            Assert.Equal("GAM02", refused.SqlState);
        }

        Assert.Equal("1879119681 - 3951121 5,3,2,1 2", await JackpotAsync(db, 21, 306));
        // A value past 2^53 - 1 is no amount a client can show (rule 13).
        await store.OpenAsync(306, 22, now, now.AddSeconds(30), 30, isJackpot: false, "Lucky", Ct);
        var tooMuch = await Assert.ThrowsAsync<PostgresException>(() =>
            store.RecordJackpotAsync(306, 22, new LiveJackpotSighting(Amount: 9_007_199_254_740_992), Ct));
        Assert.Equal("ck_live_round_jackpot_amount", tooMuch.ConstraintName);
    }

    [Fact]
    public async Task The_feed_keeps_1955s_amount_1962s_result_and_1956s_amount_and_contribution()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var upstream = await FakeLiveUpstream.StartAsync(RoundUpstream);
        var feed = new SunwinFeedClient(
            new LiveRoundStore(db.App),
            SunwinProxy.From(null),
            new LiveConfigResolver(new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), NullLogger<LiveConfigResolver>.Instance),
            TimeProvider.System,
            NullLogger<SunwinFeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var seeds = new StaticFeedSeedSource(new Dictionary<int, FeedSeed> { [TaiXiu.GameId] = new("[1,\"Livestream\",\"user\",\"pass\",{}]", upstream.Url.ToString(), 1) });
        var running = feed.RunAsync(TaiXiu, seeds, stop.Token);

        try
        {
            for (var waited = TimeSpan.Zero; await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE phase = 2") < 4; waited += TimeSpan.FromMilliseconds(100))
            {
                Assert.True(waited < TimeSpan.FromSeconds(20), "The feed settled no round in 20 s.");
                await Task.Delay(100, Ct);
            }
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            }
            catch (OperationCanceledException)
            {
                // The feed ends with its cancellation.
            }
        }

        // The frames as captured (13/11): 1955's amount, 1962's result, 1956's same amount and its contribution.
        Assert.Equal("2073073140 2073073140 869890 3,4 2", await JackpotAsync(db, 2_273_066));
        // A round whose 1955 never came: its result is kept, its jackpot amount is not — no amount at open, nothing to share.
        Assert.Equal("- - - 5,1 2", await JackpotAsync(db, 2_273_067));
        // A round whose 1956 never came, its result read back from a history row (which carries no jackpot): 1962 had kept it.
        Assert.Equal("2074725990 - - 2,3 2", await JackpotAsync(db, 2_273_068));
        // Values no client can count (a sentinel, a fault upstream) are not kept, and the round's result is all the same.
        Assert.Equal("- - - - 2", await JackpotAsync(db, 2_273_069));
    }

    [Fact]
    public async Task A_fake_round_carries_the_jackpot_it_is_given()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var feed = new LiveFakeFeed(new LiveRoundStore(db.App), TimeProvider.System);
        var sessionId = feed.NextSessionId();

        await feed.OpenAsync(305, sessionId, TimeSpan.FromSeconds(30), new LiveFakeJackpot(1_000_000_000, "3,3", Accumulation: 5_000), Ct);
        await feed.RevealAsync(305, sessionId, "333", new LiveFakeJackpot(1_000_000_000, "3,3", Accumulation: 5_000), Ct);

        Assert.Equal("1000000000 1000000000 5000 3,3 2", await JackpotAsync(db, sessionId));
    }

    private static async Task UpdateAsync(NpgsqlDataSource app, int gameId, long sessionId, string change)
    {
        await using var command = app.CreateCommand($"UPDATE game.live_round SET {change} WHERE game_id = {gameId} AND session_id = {sessionId}");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<string> JackpotAsync(TestDatabase db, long sessionId, int gameId = 305) =>
        db.ScalarAsync<string>(
            $"""
            SELECT coalesce(jackpot_amount::text, '-') || ' ' || coalesce(jackpot_amount_at_result::text, '-') || ' '
                   || coalesce(jackpot_accumulation::text, '-') || ' ' || coalesce(jackpot_raw, '-') || ' ' || phase
              FROM game.live_round WHERE game_id = {gameId} AND session_id = {sessionId}
            """);

    /// <summary>A Sunwin upstream that plays one whole round as captured (1955, 1962, 1956), then the result of a round it never opened.</summary>
    private static async Task RoundUpstream(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the auth frame
        await FakeLiveUpstream.SendAsync(sending, socket, "[5,{\"cmd\":100}]", cancellationToken);
        var opened = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is { } frame)
        {
            if (frame.StartsWith("[7", StringComparison.Ordinal))
            {
                await FakeLiveUpstream.SendAsync(sending, socket, "[7,\"Livestream\",1]", cancellationToken);
            }
            else if (frame.StartsWith("[6", StringComparison.Ordinal))
            {
                foreach (var round in new[]
                {
                    """[5,{"cmd":1950,"htr":[],"jackpotAmount":0,"jackpotResultRaw":"","isJackpot":false}]""",
                    $$"""[5,{"cmd":1955,"gid":305,"sessionId":2273066,"sid":2273066,"startBettingTime":{{opened}},"endBettingTime":{{opened + 35_000}},"timeBet":35,"jackpotAmount":2073073140,"jackpotAccumulation":0,"totalBetJackpotAmount":0,"isJackpot":false,"dealerName":"Juni"}]""",
                    """[5,{"cmd":1962,"gid":305,"sid":2273066,"jackpotResultRaw":"3,4"}]""",
                    """[5,{"cmd":1956,"gid":305,"sessionId":2273066,"resultRaw":"114","betTypeResult":"SMALL,EVEN","jackpotAmount":2073073140,"jackpotAccumulation":869890,"jackpotResultRaw":"3,4","isJackpot":false}]""",
                    """[5,{"cmd":1956,"gid":305,"sessionId":2273067,"resultRaw":"145","betTypeResult":"SMALL,EVEN","jackpotAmount":2073943030,"jackpotAccumulation":782960,"jackpotResultRaw":"5,1","isJackpot":false}]""",
                    $$"""[5,{"cmd":1955,"gid":305,"sessionId":2273068,"sid":2273068,"startBettingTime":{{opened}},"endBettingTime":{{opened + 35_000}},"timeBet":35,"jackpotAmount":2074725990,"isJackpot":false,"dealerName":"Juni"}]""",
                    """[5,{"cmd":1962,"gid":305,"sid":2273068,"jackpotResultRaw":"2,3"}]""",
                    $$"""[5,{"cmd":1950,"htr":[{"sessionId":2273068,"resultRaw":"136","st":{{opened}}}]}]""",
                    $$"""[5,{"cmd":1955,"gid":305,"sessionId":2273069,"sid":2273069,"startBettingTime":{{opened}},"endBettingTime":{{opened + 35_000}},"timeBet":35,"jackpotAmount":-1,"isJackpot":false,"dealerName":"Juni"}]""",
                    """[5,{"cmd":1956,"gid":305,"sessionId":2273069,"resultRaw":"222","betTypeResult":"SMALL,EVEN","jackpotAmount":9007199254740992,"jackpotAccumulation":-5,"jackpotResultRaw":"","isJackpot":false}]""",
                })
                {
                    await FakeLiveUpstream.SendAsync(sending, socket, round, cancellationToken);
                }

                ready();
            }
        }
    }
}
