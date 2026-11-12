using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// When a Dealer round's betting opened, as the pages show it (live-core-2, asked by the 305 lane through the lead): kept from 1955's
/// startBettingTime and from each history row's <c>st</c> (1950's htr, TaiXiuLiveStreamController.ts:1206) — before, every row backfilled
/// at once showed our one clock — and read back with the table's newest round and its results.
/// </summary>
public sealed class SunwinHistoryTests(PostgresFixture fixture)
{
    private static readonly LiveOptions.FeedGameOptions TaiXiu = new() { GameId = 305, Plugin = "TaiXiuLivestreamPlugin" };

    private static readonly DateTimeOffset Opened = DateTimeOffset.FromUnixTimeMilliseconds(1_762_934_400_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_history_row_keeps_its_open_time_where_none_was_kept_and_never_over_one_the_round_had()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        // 1: seen open with its own time, settled live. 2: settled live, its open never heard. 3: first seen in a history.
        await store.OpenAsync(LiveWorld.GameId, 1, Opened.AddMinutes(-9), Opened.AddMinutes(-8), 60, false, null, Ct);
        await store.SettleAsync(LiveWorld.GameId, 1, "A", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await store.SettleAsync(LiveWorld.GameId, 2, "B", null, null, null, false, DateTimeOffset.UtcNow, Ct);

        await store.SettleFromHistoryAsync(LiveWorld.GameId, 1, Opened, "A", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await store.SettleFromHistoryAsync(LiveWorld.GameId, 2, Opened.AddMinutes(1), "B", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        Assert.Equal(LiveSettleResult.Settled, (await store.SettleFromHistoryAsync(LiveWorld.GameId, 3, Opened.AddMinutes(2), "A", null, null, null, false, DateTimeOffset.UtcNow, Ct)).Result);

        var results = await new LiveBetStore(db.App, db.Ledger, new LiveWorld.TestCatalog(new LiveWorld.TestRules(0)), TimeProvider.System)
            .ReadResultsAsync(LiveWorld.GameId, 10, Ct);
        Assert.Equal(
            [(3L, (DateTimeOffset?)Opened.AddMinutes(2)), (2L, Opened.AddMinutes(1)), (1L, Opened.AddMinutes(-9))],
            results.Select(r => (r.SessionId, r.OpensAt)));
    }

    [Fact]
    public async Task The_feed_keeps_each_history_rows_open_time_its_st()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var upstream = await FakeLiveUpstream.StartAsync(HistoryUpstream);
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
            for (var waited = TimeSpan.Zero; await RowsAsync(db) < 2; waited += TimeSpan.FromMilliseconds(100))
            {
                Assert.True(waited < TimeSpan.FromSeconds(20), "The feed wrote no history row in 20 s.");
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

        Assert.Equal(
            Opened.ToUnixTimeMilliseconds() + 60_000,
            await db.ScalarAsync<long>("SELECT (extract(epoch FROM bet_open_at) * 1000)::bigint FROM game.live_round WHERE game_id = 305 AND session_id = 12"));
        Assert.Equal(
            Opened.ToUnixTimeMilliseconds(),
            await db.ScalarAsync<long>("SELECT (extract(epoch FROM bet_open_at) * 1000)::bigint FROM game.live_round WHERE game_id = 305 AND session_id = 11"));
    }

    private static async Task<long> RowsAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT count(*) FROM game.live_round WHERE game_id = $1 AND phase = 2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = TaiXiu.GameId });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>A Sunwin Livestream upstream that answers the subscribe with a 1950 whose history holds two rounds, oldest first, each with its st.</summary>
    private static async Task HistoryUpstream(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the auth frame
        await FakeLiveUpstream.SendAsync(sending, socket, "[5,{\"cmd\":100}]", cancellationToken);
        var first = Opened.ToUnixTimeMilliseconds();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is { } frame)
        {
            if (frame.StartsWith("[7", StringComparison.Ordinal))
            {
                await FakeLiveUpstream.SendAsync(sending, socket, "[7,\"Livestream\",1]", cancellationToken);
            }
            else if (frame.StartsWith("[6", StringComparison.Ordinal))
            {
                await FakeLiveUpstream.SendAsync(
                    sending,
                    socket,
                    $$"""[5,{"cmd":1950,"htr":[{"sessionId":11,"resultRaw":"123","st":{{first}}},{"sessionId":12,"resultRaw":"456","st":{{first + 60_000}}}]}]""",
                    cancellationToken);
                ready();
            }
        }
    }
}
