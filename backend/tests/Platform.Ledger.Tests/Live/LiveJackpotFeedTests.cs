using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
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

    /// <summary>
    /// A C5 jackpot table of two tiers (Xóc Đĩa JP 329): both running meters (GRAND and MINOR) and the four-cell slot kept while the round
    /// is open, each once; the result carries upstream's pop flag and keeps the slot; the MINOR meter is written once too (V433).
    /// </summary>
    [Fact]
    public async Task A_two_tier_C5_jackpot_keeps_both_meters_its_slot_and_its_pop_flag_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        var now = DateTimeOffset.UtcNow;

        await store.OpenAsync(329, 500, now, now.AddSeconds(30), 30, isJackpot: false, "Mai", Ct);
        await store.RecordJackpotAsync(329, 500, new LiveJackpotSighting(Amount: 625_005_250, MinorAmount: 12_345_000, Raw: "grandJP,grandJP,grandJP,3_red"), Ct);
        // Seen again with other numbers: the first stays (write-once).
        await store.RecordJackpotAsync(329, 500, new LiveJackpotSighting(Amount: 1, MinorAmount: 2, Raw: "minorJP,minorJP,minorJP,odd"), Ct);
        Assert.Equal("625005250 12345000 grandJP,grandJP,grandJP,3_red f", await C5JackpotAsync(db, 329, 500));

        // The result carries the pop flag (104's isJackpot) and keeps the slot the 101 frames wrote.
        await store.SettleWithLightningAsync(329, 500, "3", "", null, jackpotRaw: null, isJackpot: true, now.AddSeconds(40), Ct);
        Assert.Equal("625005250 12345000 grandJP,grandJP,grandJP,3_red t", await C5JackpotAsync(db, 329, 500));

        // The MINOR meter is written once too: the database refuses a later change (the V433 assertion).
        await store.OpenAsync(329, 501, now, now.AddSeconds(30), 30, isJackpot: false, "Mai", Ct);
        await store.RecordJackpotAsync(329, 501, new LiveJackpotSighting(MinorAmount: 7), Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db.App, 329, 501, "jackpot_amount_minor = 8"));
        Assert.Equal("GAM02", refused.SqlState);

        // Out of the JavaScript-safe range: no meter a client can show (rule 13).
        await store.OpenAsync(329, 502, now, now.AddSeconds(30), 30, isJackpot: false, "Mai", Ct);
        var tooMuch = await Assert.ThrowsAsync<PostgresException>(() =>
            store.RecordJackpotAsync(329, 502, new LiveJackpotSighting(MinorAmount: 9_007_199_254_740_992), Ct));
        Assert.Equal("ck_live_round_jackpot_amount_minor", tooMuch.ConstraintName);
    }

    /// <summary>
    /// The C5 feed keeps a jackpot table's running meter(s) and slot on the mirror from its 101 frames (docs/THIET-KE-LIVE.md §5.14): the
    /// <c>jackpotAmounts</c> meter(s) from the first betting frame, the <c>jackpot</c> slot when it rides a 'locked' frame.
    /// </summary>
    [Fact]
    public async Task The_C5_feed_keeps_a_jackpot_tables_meters_and_slot_from_its_frames()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var upstream = await FakeLiveUpstream.StartAsync(C5Round);
        var game = new C5GameOptions(
            329, "test", "77785", "xd_77785", upstream.Url.ToString(), "",
            "", "", "", false, new C5JackpotShape("grandJP", "minorJP", HasSlot: true));
        var feed = new C5FeedClient(
            new LiveRoundStore(db.App),
            SunwinProxy.From(null),
            new LiveConfigResolver(new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), NullLogger<LiveConfigResolver>.Instance),
            TimeProvider.System,
            NullLogger<C5FeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var running = feed.ServeAsync(game, "token", stop.Token);

        try
        {
            for (var waited = TimeSpan.Zero;
                 await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE jackpot_amount IS NOT NULL AND jackpot_raw IS NOT NULL") < 1;
                 waited += TimeSpan.FromMilliseconds(100))
            {
                Assert.True(waited < TimeSpan.FromSeconds(20), "The feed kept no jackpot in 20 s.");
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

        // Still open (no result): meters and slot in, the pop flag not yet.
        Assert.Equal("625005250 12345000 grandJP,grandJP,grandJP,3_red f", await C5JackpotAsync(db, 329, 870_001));
    }

    private static Task<string> C5JackpotAsync(TestDatabase db, int gameId, long sessionId) =>
        db.ScalarAsync<string>(
            $"""
            SELECT coalesce(jackpot_amount::text, '-') || ' ' || coalesce(jackpot_amount_minor::text, '-') || ' '
                   || coalesce(jackpot_raw, '-') || ' ' || (CASE WHEN is_jackpot THEN 't' ELSE 'f' END)
              FROM game.live_round WHERE game_id = {gameId} AND session_id = {sessionId}
            """);

    /// <summary>A C5 upstream that streams a betting 101 (the meters) then a 'locked' 101 (the meters and the four-cell slot), of one round.</summary>
    private static async Task C5Round(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's 211 ask on open
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":870001,"roundId":"r-870001","state":"betting","timer":30,"dealerName":"Mai","jackpotAmounts":{"grandJP":625005250,"minorJP":12345000}}""",
            cancellationToken);
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":870001,"roundId":"r-870001","state":"locked","jackpotAmounts":{"grandJP":625005250,"minorJP":12345000},"jackpot":["grandJP","grandJP","grandJP","3_red"]}""",
            cancellationToken);
        ready();
        // Keep the socket open until the feed closes it on the test's cancellation.
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    /// <summary>
    /// The C5 feed keeps a jackpot table's pool at the result (the C5 jackpot's steps B1, B2): its pop's 104 scalar <c>jackpotAmount</c> — the
    /// pool it froze at the lock — becomes <c>jackpot_amount_at_result</c>, written before the settle while the round is still open, so the pop
    /// pays it. A single-tier table's (Tài Xỉu JP 327's shape) and a two-tier one's (Xóc Đĩa JP 329) alike: the latter's is the pool of the
    /// tier that popped, never its GRAND meter (the open amount) nor a 101 meter (the popped tier's is back at its seed by 'starting').
    /// </summary>
    [Fact]
    public async Task The_C5_feed_keeps_a_jackpot_tables_pool_at_the_result_of_a_single_or_a_two_tier_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // A single-tier table (Tài Xỉu JP 327's shape): its 104 pool becomes the amount at result, the pop flag set.
        await RunC5PopAsync(db, 327, "sb_77782", new C5JackpotShape("jackpot", null, HasSlot: true), C5PopRound);
        Assert.Equal("88634800 t", await C5ResultPoolAsync(db, 327, 870_002));

        // A two-tier table (Xóc Đĩa JP 329), its frames as the live MINOR pop of 18/11 carried them: the amount at result is the MINOR's
        // pool of the 104 (45,473,620), the open amount stays the GRAND's meter of the first frame, the slot the 'locked' frame's.
        await RunC5PopAsync(db, 329, "lctp_xocdia_77785", new C5JackpotShape("grandJP", "minorJP", HasSlot: true), C5TwoTierPopRound);
        Assert.Equal("45473620 t", await C5ResultPoolAsync(db, 329, 862_022));
        Assert.Equal("382673580 45340420 minorJP,minorJP,minorJP,4_red t", await C5JackpotAsync(db, 329, 862_022));
    }

    private static Task<string> C5ResultPoolAsync(TestDatabase db, int gameId, long sessionId) =>
        db.ScalarAsync<string>(
            $"""
            SELECT coalesce(jackpot_amount_at_result::text, '-') || ' ' || (CASE WHEN is_jackpot THEN 't' ELSE 'f' END)
              FROM game.live_round WHERE game_id = {gameId} AND session_id = {sessionId}
            """);

    /// <summary>Serves one C5 pop round (<paramref name="round"/>'s frames) for a jackpot table of <paramref name="shape"/>, until its result is in.</summary>
    private static async Task RunC5PopAsync(
        TestDatabase db, short gameId, string gameIdWire, C5JackpotShape shape, Func<WebSocket, Action, CancellationToken, Task> round)
    {
        await using var upstream = await FakeLiveUpstream.StartAsync(round);
        // The table's own slot lightning, as its row in C5GameOptions.All has it (329 composes its results with it, live-core-15).
        var game = new C5GameOptions(
            gameId, "test", "77782", gameIdWire, upstream.Url.ToString(), "", "", "", "", false, shape,
            SlotLightning: C5GameOptions.All.Single(options => options.GameId == gameId).SlotLightning);
        var feed = new C5FeedClient(
            new LiveRoundStore(db.App),
            SunwinProxy.From(null),
            new LiveConfigResolver(new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), NullLogger<LiveConfigResolver>.Instance),
            TimeProvider.System,
            NullLogger<C5FeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var running = feed.ServeAsync(game, "token", stop.Token);
        try
        {
            for (var waited = TimeSpan.Zero;
                 await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_round WHERE game_id = {gameId} AND is_jackpot") < 1;
                 waited += TimeSpan.FromMilliseconds(100))
            {
                Assert.True(waited < TimeSpan.FromSeconds(20), "The feed settled no pop in 20 s.");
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
    }

    /// <summary>A C5 upstream that streams a betting 101 (meters), a 'locked' 101 (meters and slot), then a 104 result that POPS (its scalar jackpotAmount).</summary>
    private static async Task C5PopRound(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's ask on open
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":870002,"roundId":"r-870002","state":"betting","timer":30,"dealerName":"Mai","jackpotAmounts":{"grandJP":88411900,"minorJP":12345000,"jackpot":88411900}}""",
            cancellationToken);
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":870002,"roundId":"r-870002","state":"locked","jackpotAmounts":{"grandJP":88634800,"minorJP":12345000,"jackpot":88634800},"jackpot":["6","6"]}""",
            cancellationToken);
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":104,"roundNumber":870002,"roundId":"r-870002","result":"6,6,6","isJackpot":true,"jackpotAmount":88634800,"jackpotWinnerCount":94,"jackpot":["6","6"]}""",
            cancellationToken);
        ready();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    /// <summary>
    /// A C5 upstream that streams one round of Xóc Đĩa JP 329 as its live MINOR pop of 2026-11-18 (77785-179497315945377800, H:\game-live\capture,
    /// trimmed to the fields the feed reads): 101 betting (both meters), 'locked' (meters, slot), 'result', then the 104 — no slot there, its
    /// scalar jackpotAmount the MINOR's pool — and 'starting', where the MINOR meter is back at its seed.
    /// </summary>
    private static async Task C5TwoTierPopRound(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's ask on open
        foreach (var frame in new[]
        {
            """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-179497315945377800","roundNumber":862022,"state":"betting","timer":1,"dealerName":"Rully","jackpotAmounts":{"grandJP":382673580,"minorJP":45340420}}""",
            """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-179497315945377800","roundNumber":862022,"state":"locked","timer":0,"dealerName":"Rully","jackpot":["minorJP","minorJP","minorJP","4_red"],"jackpotAmounts":{"grandJP":382984380,"minorJP":45473620}}""",
            """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-179497315945377800","roundNumber":862022,"state":"result","dealerName":"Rully","result":"4","jackpot":["minorJP","minorJP","minorJP","4_red"],"jackpotAmounts":{"grandJP":382984380,"minorJP":45473620}}""",
            """{"code":104,"gameId":"lctp_xocdia_77785","roundId":"77785-179497315945377800","tableId":"77785","result":"4","isJackpot":true,"jackpotKey":"minorJP","jackpotAmount":45473620,"jackpotWinnerCount":47,"win":{},"win_options":["even","4_red"]}""",
            """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-179497315945377800","roundNumber":862022,"state":"starting","timer":0,"dealerName":"Rully","result":"4","jackpot":["minorJP","minorJP","minorJP","4_red"],"jackpotAmounts":{"grandJP":382984380,"minorJP":10000000}}""",
        })
        {
            await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
        }

        ready();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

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
