using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Hit;

namespace Platform.Ledger.Tests.Live.Hit;

/// <summary>
/// How the HITCLUB feed sets up, keeps and gives up its connections (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2c), against a fake
/// upstream on loopback with the feed's clock on a fake time advanced a second at a time (as <see cref="FeedSilenceTests"/>). Each
/// is a failure seen on prod on 2026-12-14: Xóc Đĩa Live silent for 39 hours on two operators with nothing logged (a connect with no
/// deadline); a game under maintenance retried every two minutes forever; a dead token retried ~960 times an hour per game, each
/// retry a line or two of log.
/// </summary>
public sealed class HitFeedConnectionTests
{
    private const int Game = 2306;

    private static readonly DateTimeOffset Start = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);

    /// <summary>The real time one fake second is given.</summary>
    private static readonly TimeSpan RealSecond = TimeSpan.FromMilliseconds(50);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connect_that_never_completes_is_given_up_at_the_handshake_deadline_said_and_tried_again()
    {
        // A listener that takes the TCP connection and never answers the WebSocket upgrade: a proxy or a TLS handshake that hangs.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accepted = new ConcurrentQueue<TcpClient>();
        using var stopAccepting = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var accepting = Task.Run(async () =>
        {
            while (!stopAccepting.IsCancellationRequested)
            {
                accepted.Enqueue(await listener.AcceptTcpClientAsync(stopAccepting.Token));
            }
        }, Ct);
        var url = $"ws://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/ws";
        var clock = new FakeTimeProvider(Start);
        var log = new HitHeardLog<HitFeedClient>(clock);
        var feed = new HitFeedClient(new CountedRounds(), SunwinProxy.From(null), clock, log);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(HitGame.XocDia(Game, "https://hit.test"), new HitUpstream.ReplaceableSeeds(Game, url), stop.Token);
        try
        {
            await WaitRealAsync(() => !accepted.IsEmpty);
            var gaveUp = await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(90), () => log.Count("was not set up within 30 s") >= 1 && accepted.Count >= 2);

            Assert.True(gaveUp, $"{accepted.Count} connection(s), lines: {string.Join(" | ", log.Lines.Select(l => l.Line))}");
            var told = log.Times("was not set up within 30 s");
            Assert.True(told[0] - Start >= HitFeedClient.HandshakeDeadline, $"given up after {told[0] - Start}");
            Assert.Equal(LogLevel.Warning, log.Lines.First(l => l.Line.Contains("was not set up", StringComparison.Ordinal)).Level);
        }
        finally
        {
            await StopAsync(stop, running);
            await stopAccepting.CancelAsync();
            listener.Stop();
            await Task.WhenAny(accepting, Task.Delay(2_000, Ct));
            foreach (var client in accepted)
            {
                client.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_game_under_maintenance_yields_no_round_is_said_once_a_connection_and_its_wait_for_a_round_grows()
    {
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            // The gateway's answer to the subscribe, then its update ticks, each with the maintenance code (Hitclub's lobby reads it on
            // 14000 / 14005 / 14006 / 14007: T589/LobbyViewController.ts:1647-1660). The answer names a round in betting: never opened.
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":14000,"sid":77,"gS":2,"rmT":20000,"tFB":30000,"errC":10005,"htr":[]}]""", ct);
            while (socket.State == WebSocketState.Open)
            {
                await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":14007,"errC":10005}]""", ct);
                await Task.Delay(5, ct);
            }
        });
        var clock = new FakeTimeProvider(Start);
        var log = new HitHeardLog<HitFeedClient>(clock);
        var rounds = new CountedRounds();
        var feed = new HitFeedClient(rounds, SunwinProxy.From(null), clock, log);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(HitGame.XocDia(Game, "https://hit.test"), HitUpstream.Seeds(Game, upstream), stop.Token);
        try
        {
            await upstream.WaitUntilReadyAsync(1);
            var twice = await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(450), () => log.Count("still under maintenance") >= 2);

            Assert.True(twice, $"{upstream.Connections} connection(s), lines: {string.Join(" | ", log.Lines.Select(l => l.Line).Take(20))}");
            Assert.Equal(0, rounds.Opened);
            // Said once a connection, though thousands of its frames carried the code.
            Assert.InRange(log.Count("under maintenance (errC 10005"), 2, upstream.Connections);
            var given = log.Times("still under maintenance");
            Assert.True(given[0] - Start >= HitFeedClient.RoundSilenceLimit, $"the first given up after {given[0] - Start}");
            Assert.True(given[1] - given[0] >= 2 * HitFeedClient.RoundSilenceLimit, $"the second given up {given[1] - given[0]} after the first: the wait did not grow");
        }
        finally
        {
            await StopAsync(stop, running);
        }
    }

    [Fact]
    public async Task Connections_the_upstream_ends_in_seconds_say_a_dead_seed_once_wait_long_retry_on_a_fresh_seed_and_end_when_one_lives()
    {
        var dead = 1;
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            // The upstream takes the socket and tells its state and history (prod, 2026-12-14), then — the token dead — drops it.
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15000,"sid":55,"gS":1,"tFB":48000,"htr":[]}]""", ct);
            if (Volatile.Read(ref dead) == 1)
            {
                await Task.Delay(50, ct);
                socket.Abort();
                return;
            }

            for (var sid = 100L; socket.State == WebSocketState.Open; sid++)
            {
                await FakeLiveUpstream.SendAsync(sending, socket, $$"""[5,{"cmd":15005,"sid":{{sid}},"tFB":48000,"rmTSed":48000}]""", ct);
                await Task.Delay(20, ct);
            }
        });
        var clock = new FakeTimeProvider(Start);
        var log = new HitHeardLog<HitFeedClient>(clock);
        var feed = new HitFeedClient(new CountedRounds(), SunwinProxy.From(null), clock, log);
        var seeds = new HitUpstream.ReplaceableSeeds(Game, upstream.Url.ToString());
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(HitGame.TaiXiu(Game, "https://hit.test"), seeds, stop.Token);
        try
        {
            await upstream.WaitUntilReadyAsync(1);

            // Three short-lived connections in a row: the seed looks dead — one Warning, and since when is readable. The clock stands
            // still while a connection the feed has not seen end is open: under load its few real milliseconds would otherwise be over
            // ten fake seconds (a fake second is 50 real ms), a connection that "lived", and a fourth one before the mark.
            Assert.True(
                await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(40), () => log.Count("looks dead") == 1, () => upstream.Connections > log.Count("receive failed")),
                $"{upstream.Connections} connection(s), lines: {string.Join(" | ", log.Lines.Select(l => l.Line).Take(20))}");
            Assert.Equal(HitFeedClient.DeadSeedStreak, upstream.Connections);
            var deadSince = log.Times("looks dead")[0];
            Assert.Equal(deadSince, feed.SeedDeadSince(Game));
            Assert.Equal(HitFeedClient.DeadSeedStreak, log.Count("receive failed after ", LogLevel.Warning));

            // No retry for most of the long wait; then one — whose own lines are not Warnings.
            Assert.False(await AdvanceUntilAsync(clock, HitFeedClient.DeadSeedBackoff - TimeSpan.FromSeconds(10), () => upstream.Connections > HitFeedClient.DeadSeedStreak));
            Assert.True(await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(20), () => upstream.Connections > HitFeedClient.DeadSeedStreak));
            await Task.Delay(1_000, Ct); // the retry's drop, in real time
            Assert.Equal(HitFeedClient.DeadSeedStreak, log.Count("receive failed"));
            Assert.NotNull(feed.SeedDeadSince(Game));
            Assert.Equal(1, log.Count("looks dead"));

            // A fresh seed is tried at once, not at the end of the wait.
            var before = upstream.Connections;
            seeds.Refresh();
            Assert.True(await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(8), () => upstream.Connections > before), "a fresh seed waited for the long wait");

            // The token lives again: a connection past the short-lived limit ends the mark.
            Volatile.Write(ref dead, 0);
            seeds.Refresh();
            Assert.True(await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(30), () => log.Count("the seed is alive") == 1),
                $"lines: {string.Join(" | ", log.Lines.Select(l => l.Line).TakeLast(10))}");
            Assert.Null(feed.SeedDeadSince(Game));
            Assert.Equal(1, log.Count("looks dead"));
        }
        finally
        {
            await StopAsync(stop, running);
        }
    }

    [Fact]
    public void A_game_s_wait_for_a_round_doubles_for_each_connection_ended_under_maintenance_and_is_back_once_a_round_flows()
    {
        var memory = new HitFeedMemory();
        Assert.Equal(HitFeedClient.RoundSilenceLimit, memory.RoundSilenceLimit);

        memory.After(roundsFlowed: false, underMaintenance: true);
        Assert.Equal(2 * HitFeedClient.RoundSilenceLimit, memory.RoundSilenceLimit);
        memory.After(roundsFlowed: false, underMaintenance: false); // a drop for another reason: neither adds nor ends
        Assert.Equal(2 * HitFeedClient.RoundSilenceLimit, memory.RoundSilenceLimit);
        for (var i = 0; i < 10; i++)
        {
            memory.After(roundsFlowed: false, underMaintenance: true);
        }

        Assert.Equal(HitFeedClient.MostRoundSilenceLimit, memory.RoundSilenceLimit);
        memory.After(roundsFlowed: true, underMaintenance: true);
        Assert.Equal(HitFeedClient.RoundSilenceLimit, memory.RoundSilenceLimit);
    }

    [Fact]
    public void The_seed_looks_dead_on_the_third_short_lived_connection_in_a_row_and_not_after_one_that_lived()
    {
        var memory = new HitFeedMemory();
        Assert.Null(memory.Ended(shortLived: true, Start));
        Assert.Null(memory.Ended(shortLived: true, Start.AddSeconds(3)));
        Assert.Null(memory.Ended(shortLived: false, Start.AddSeconds(30)));
        Assert.Null(memory.Ended(shortLived: true, Start.AddSeconds(33)));
        Assert.Null(memory.Ended(shortLived: true, Start.AddSeconds(36)));
        Assert.Equal(Start.AddSeconds(39), memory.Ended(shortLived: true, Start.AddSeconds(39)));
        Assert.Equal(Start.AddSeconds(39), memory.Ended(shortLived: true, Start.AddSeconds(99))); // since when: the first
        Assert.True(memory.Alive());
        Assert.Null(memory.SeedDeadSince);
        Assert.False(memory.Alive());
    }

    /// <summary>
    /// Advances the feed's clock a second at a time, giving each fake second real time, until done or <paramref name="most"/> has passed;
    /// while <paramref name="hold"/> says so, the clock stands still (for at most 10 real seconds).
    /// </summary>
    private static async Task<bool> AdvanceUntilAsync(FakeTimeProvider clock, TimeSpan most, Func<bool> done, Func<bool>? hold = null)
    {
        var held = 0;
        for (var advanced = TimeSpan.Zero; advanced < most;)
        {
            if (done())
            {
                return true;
            }

            if (hold?.Invoke() == true)
            {
                Assert.True((held += 10) < 10_000, "the clock was held for 10 real seconds");
                await Task.Delay(10, Ct);
                continue;
            }

            clock.Advance(TimeSpan.FromSeconds(1));
            advanced += TimeSpan.FromSeconds(1);
            await Task.Delay(RealSecond, Ct);
        }

        return done();
    }

    private static async Task WaitRealAsync(Func<bool> done)
    {
        for (var waited = 0; !done(); waited += 10)
        {
            Assert.True(waited < 10_000, "not seen in 10 s");
            await Task.Delay(10, Ct);
        }
    }

    private static async Task StopAsync(CancellationTokenSource stop, Task running)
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

    /// <summary>A round mirror that only counts the rounds it was told of.</summary>
    private sealed class CountedRounds : ILiveRoundStore
    {
        private int _opened;

        public int Opened => Volatile.Read(ref _opened);

        public Task OpenAsync(
            int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet, bool isJackpot, string? dealerName,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _opened);
            return Task.CompletedTask;
        }

        public Task<LiveSettleOutcome> SettleAsync(
            int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult, string? jackpotRaw, bool isJackpot,
            DateTimeOffset resultAt, CancellationToken cancellationToken) =>
            Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
    }
}
