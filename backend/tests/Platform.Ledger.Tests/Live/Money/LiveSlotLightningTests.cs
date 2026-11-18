using System.Globalization;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// A C5 table whose SLOT names its lightning (live-core-15; the owner, 2026-11-18: Xóc Đĩa JP 329 pays a slot of three reels on one number X
/// as the upstream does — the bonus gate's winnings times X) on real PostgreSQL, through the runtime role, with 329's frames as captured on
/// 16/11 ('locked', 'waiting', 'result', 104, 'starting'; the slot from 'locked' on, the same to the result; the 100 history's rows carry it as
/// <c>minislot</c>). The feed records the round LOCKED at its first frame past betting — no bet from then on —, its result from the 104 (which
/// alone carries the pop flag) as '&lt;result&gt;|&lt;lightning&gt;' with the lightning of the slot seen at the lock, a history row's with its
/// minislot's; no slot seen, or one the rule cannot read: nothing recorded (the round voids and refunds). The rule is the tests' own copy of
/// 329's (the lane turns the option on on its own line): three reels on one number 2–9 name the bonus gate, any other readable slot none.
/// </summary>
public sealed class LiveSlotLightningTests(PostgresFixture fixture)
{
    private const int Game = 329;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_feed_locks_a_slot_tables_round_at_its_first_frame_past_betting_and_records_its_104_and_history_with_the_slots_lightning()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var upstream = await FakeLiveUpstream.StartAsync((socket, ready, ct) => Rounds(socket, ready, locked.Task, ct));
        var (feed, game) = Feed(db, upstream);
        using var stop = new CancellationTokenSource();
        var running = feed.ServeAsync(game, "token", stop.Token);

        try
        {
            // Round 862091 locked on its 'locked' frame, with its slot's lightning, before its result.
            await WaitAsync(db, "SELECT count(*) FROM game.live_round WHERE game_id = 329 AND session_id = 862091 AND locked_at IS NOT NULL", 1);
            Assert.Equal("1 1_red=3 -", await RoundAsync(db, 862091));
            locked.SetResult();
            await WaitAsync(db, "SELECT count(*) FROM game.live_round WHERE game_id = 329 AND phase = 2", 4);
            await Task.Delay(500, Ct); // the last frames read too
        }
        finally
        {
            locked.TrySetResult();
            await StopAsync(stop, running);
        }

        Assert.Equal(
            "862087:1|1_red=3:t 862088:1|:t 862091:1|1_red=3:t 862092:4|:t",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(session_id || ':' || result_raw || ':' || (CASE WHEN locked_at IS NOT NULL AND lightning IS NOT NULL THEN 't' ELSE 'f' END), ' ' ORDER BY session_id)
                  FROM game.live_round WHERE game_id = 329 AND phase = 2
                """));

        // The history rows whose slot names no lightning that can be read, and the round whose lock this connection never saw: not recorded.
        // The slot rides the mirror as the 101 frames brought it.
        Assert.Equal(
            "862093:1",
            await db.ScalarAsync<string>(
                "SELECT coalesce(string_agg(session_id || ':' || phase, ' ' ORDER BY session_id), '') FROM game.live_round WHERE game_id = 329 AND session_id IN (862086, 862089, 862090, 862093)"));
        Assert.Equal("3,3,3,1_red 6,minorJP,minorJP,2_red", await db.ScalarAsync<string>(
            "SELECT string_agg(jackpot_raw, ' ' ORDER BY session_id) FROM game.live_round WHERE game_id = 329 AND session_id IN (862091, 862092)"));
    }

    [Fact]
    public async Task A_table_whose_results_carry_a_lightning_is_never_settled_without_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var mirror = new LiveRoundStore(db.App);

        // 435 (lightning, on main's line) — and every table a lane turns SlotLightning on for.
        Assert.Contains(435, LiveRoundStore.CarriesLightning);
        Assert.Equal(
            C5GameOptions.All.Where(table => table.HasLightning || table.SlotLightning is not null).Select(table => table.GameId).Order(),
            LiveRoundStore.CarriesLightning.Order());
        var plain = await Assert.ThrowsAsync<InvalidOperationException>(
            () => mirror.SettleAsync(435, 77, "19", null, null, null, false, DateTimeOffset.UtcNow, Ct));
        Assert.Contains("carry a lightning", plain.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 435"));

        // With its lightning it is recorded.
        Assert.Equal("19|straight:5=200", (await mirror.SettleWithLightningAsync(435, 77, "19", "straight:5=200", null, null, false, DateTimeOffset.UtcNow, Ct)).StoredResultRaw);
    }

    [Fact]
    public async Task A_round_recorded_plain_before_its_table_carried_a_lightning_is_not_contradicted_by_its_result_told_with_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var mirror = new LiveRoundStore(db.App);

        // 1 and 2: rounds of 329 recorded before live-core-15, plain (prod's last 100 at the deploy of 19/11). 3: one recorded as now.
        await using (var plain = db.Admin.CreateCommand(
            "INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at) VALUES (329, 1, 2, '3', now(), now()), (329, 2, 2, '1', now(), now())"))
        {
            Assert.Equal(2, await plain.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(LiveSettleResult.Settled, (await SettleAsync(3, "3", "")).Result);

        // The history backfill telling 1 again with no lightning: the same result, nothing contradicted.
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, "3"), await SettleAsync(1, "3", ""));
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, "3|"), await SettleAsync(3, "3", ""));

        // Still contradictions: a lightning the plain round was not settled on · another result · a row recorded with its lightning,
        // whose result is not the separator-holding string told.
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "1"), await SettleAsync(2, "1", "1_red=3"));
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "3"), await SettleAsync(1, "4", ""));
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "3|"), await SettleAsync(3, "3|", ""));

        Assert.Equal(
            "1:4|:3 2:1|1_red=3:1 3:3||:3|",
            await db.ScalarAsync<string>(
                "SELECT string_agg(session_id || ':' || incoming_raw || ':' || stored_raw, ' ' ORDER BY session_id, incoming_raw) FROM game.live_round_conflict WHERE game_id = 329"));
        Assert.Equal(
            "1:3:- 2:1:- 3:3|:",
            await db.ScalarAsync<string>(
                "SELECT string_agg(session_id || ':' || result_raw || ':' || coalesce(lightning, '-'), ' ' ORDER BY session_id) FROM game.live_round WHERE game_id = 329"));

        Task<LiveSettleOutcome> SettleAsync(long session, string result, string lightning) =>
            mirror.SettleWithLightningAsync(Game, session, result, lightning, null, null, false, DateTimeOffset.UtcNow, Ct);
    }

    /// <summary>Xóc Đĩa JP's own rule, as the table's row wires it (<c>XocDiaC5JackpotSlot.LightningOf</c>, the lane's).</summary>
    private static Func<string, string?> LightningOf { get; } = C5GameOptions.All.Single(options => options.GameId == Game).SlotLightning!;

    /// <summary>The slot of history row 862086, on which the rule the feed is given lies.</summary>
    private const string LiedOnSlot = "9,9,9,BAD";

    /// <summary>
    /// The rule the feed is given: the table's own, except on <see cref="LiedOnSlot"/>, where it answers a lightning out of its one form
    /// (<c>"BAD=9"</c>) — a lane's rule that is wrong. The feed never records it: it checks every answer (<c>LiveLightning.TryReadLightning</c>)
    /// before it keeps a result. The real rule refuses that slot of its own (no gate "BAD"), so it alone would never reach that check.
    /// </summary>
    private static string? FeedsLightningOf(string slot) => slot == LiedOnSlot ? "BAD=9" : LightningOf(slot);

    private static async Task Rounds(WebSocket socket, Action ready, Task locked, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's ask on open
        // The history: a slot whose rule's word is no lightning in its one form (never taken), a row with no minislot, a slot of one number
        // outside 2–9 (both not readable), a mixed slot (none), a slot of one number (its lightning).
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":100,"gameId":"lctp_xocdia_77785","tableId":"77785","roundNumber":862091,"roundId":"77785-91","state":"betting","history":[{"roundId":"77785-86","roundNumber":862086,"result":"3","minislot":["9","9","9","BAD"]},{"roundId":"77785-90","roundNumber":862090,"result":"2"},{"roundId":"77785-89","roundNumber":862089,"result":"1","minislot":["1","1","1","odd"]},{"roundId":"77785-88","roundNumber":862088,"result":"1","minislot":["6","4","grandJP","odd"]},{"roundId":"77785-87","roundNumber":862087,"result":"1","minislot":["3","3","3","1_red"]}]}""",
            cancellationToken);
        foreach (var frame in new[]
                 {
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-91","roundNumber":862091,"state":"betting","timer":30,"dealerName":"Rully","jackpotAmounts":{"grandJP":409169910,"minorJP":21222370}}""",
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-91","roundNumber":862091,"state":"locked","timer":0,"dealerName":"Rully","jackpot":["3","3","3","1_red"],"jackpotAmounts":{"grandJP":409536150,"minorJP":21379330}}""",
                 })
        {
            await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
        }

        await locked.WaitAsync(cancellationToken);
        foreach (var frame in new[]
                 {
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-91","roundNumber":862091,"state":"waiting","timer":0,"jackpot":["3","3","3","1_red"]}""",
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-91","roundNumber":862091,"state":"result","result":"1","jackpot":["3","3","3","1_red"]}""",
                     """{"code":104,"gameId":"lctp_xocdia_77785","roundId":"77785-91","tableId":"77785","result":"1","isJackpot":true,"win":{},"win_options":["odd","1_red"]}""",
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-91","roundNumber":862091,"state":"starting","timer":0,"result":"1","jackpot":["3","3","3","1_red"]}""",
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-92","roundNumber":862092,"state":"betting","timer":30,"dealerName":"Rully"}""",
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-92","roundNumber":862092,"state":"locked","timer":0,"jackpot":["6","minorJP","minorJP","2_red"]}""",
                     """{"code":104,"gameId":"lctp_xocdia_77785","roundId":"77785-92","tableId":"77785","result":"4","isJackpot":false,"win":{},"win_options":["even","4_red"]}""",
                     // 862093: this connection sees its betting, never its lock — its 104 has no lightning to go with.
                     """{"code":101,"gameId":"lctp_xocdia_77785","tableId":"77785","roundId":"77785-93","roundNumber":862093,"state":"betting","timer":30,"dealerName":"Rully"}""",
                     """{"code":104,"gameId":"lctp_xocdia_77785","roundId":"77785-93","tableId":"77785","result":"2","isJackpot":false,"win":{},"win_options":["even","2_red"]}""",
                 })
        {
            await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
        }

        ready();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    private static (C5FeedClient Feed, C5GameOptions Game) Feed(TestDatabase db, FakeLiveUpstream upstream) =>
        (new C5FeedClient(
             new LiveRoundStore(db.App),
             SunwinProxy.From(null),
             new LiveConfigResolver(new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), NullLogger<LiveConfigResolver>.Instance),
             TimeProvider.System,
             NullLogger<C5FeedClient>.Instance),
         new C5GameOptions(Game, "test", "77785", "xd_77785", upstream.Url.ToString(), "", "", "", "", false,
             new C5JackpotShape("grandJP", "minorJP", HasSlot: true), SlotLightning: FeedsLightningOf));

    private static Task<string> RoundAsync(TestDatabase db, long session) =>
        db.ScalarAsync<string>(
            string.Create(CultureInfo.InvariantCulture,
                $"SELECT phase || ' ' || coalesce(lightning, '-') || ' ' || coalesce(result_raw, '-') FROM game.live_round WHERE game_id = {Game} AND session_id = {session}"));

    private static async Task WaitAsync(TestDatabase db, string count, long least)
    {
        for (var waited = TimeSpan.Zero; await db.ScalarAsync<long>(count) < least; waited += TimeSpan.FromMilliseconds(100))
        {
            Assert.True(waited < TimeSpan.FromSeconds(20), $"Not seen in 20 s: {count}");
            await Task.Delay(100, Ct);
        }
    }

    private static async Task StopAsync(CancellationTokenSource stop, Task running)
    {
        await stop.CancelAsync();
        try
        {
            await running;
        }
        catch (OperationCanceledException)
        {
        }
    }
}
