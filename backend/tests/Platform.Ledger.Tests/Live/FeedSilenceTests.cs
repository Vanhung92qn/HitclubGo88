using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live feeds' silence watchdogs against a fake upstream (docs/THIET-KE-LIVE.md §4.7). A socket the upstream keeps open and
/// keeps sending frames to — answers to the keep-alive, viewer counts, rankings — none of them a frame the round mirror is built
/// from, is MUTED (prod, 2026-11-12: Sunwin's newest-socket rule; a C5 table after a reconnect): the feed must give it up within
/// its game-silence limit, and say why. A socket fed its rounds is kept. Real sockets (Kestrel on loopback); the feeds' clocks on
/// a fake time advanced a second at a time while the upstream streams in real time far faster — so a watchdog stamped by ANY frame
/// would stay fresh, which is what turns the muted tests red when the stamp is put back on every frame.
/// </summary>
public sealed class FeedSilenceTests
{
    /// <summary>
    /// How far a muted test advances the feeds' clocks at most: twice past the limit, so a connection given up for another
    /// reason (the any-frame silence, on a machine that stalled) still leaves room for the next one to be given up as muted.
    /// </summary>
    private static readonly TimeSpan MostMuted = TimeSpan.FromSeconds(400);

    /// <summary>How far a fed test advances them: past the limit and the watchdogs' ticks — a fed socket kept that long is kept.</summary>
    private static readonly TimeSpan MostFed = TimeSpan.FromSeconds(200);

    /// <summary>The real time one fake second is given: the upstream sends a frame every few milliseconds of it.</summary>
    private static readonly TimeSpan RealSecond = TimeSpan.FromMilliseconds(50);

    private static readonly DateTimeOffset Start = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    /// <summary>What both feeds say when they give up a muted socket.</summary>
    private const string MutedLine = "no game frame for";

    private static readonly LiveOptions.FeedGameOptions TaiXiu = new() { GameId = 305, Plugin = "TaiXiuLivestreamPlugin" };

    private static readonly IHttpClientFactory Clients =
        new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();

    [Fact]
    public async Task A_Sunwin_socket_still_answered_but_fed_no_game_frame_is_given_up_after_its_limit_and_the_next_one_waits_longer()
    {
        await using var upstream = await FakeUpstream.StartAsync(SunwinUpstream(feedsTheGame: false));
        var clock = new FakeTimeProvider(Start);
        var log = new HeardLog<SunwinFeedClient>(clock);
        var feed = new SunwinFeedClient(new CountedRounds(), SunwinProxy.From(null), new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance), clock, log);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(TaiXiu, Seeds(upstream), stop.Token);

        await upstream.WaitUntilReadyAsync(1);
        var gaveUp = await AdvanceUntilAsync(clock, MostMuted, () => log.Count(MutedLine) == 1 && upstream.Connections >= 2);
        // The next connection is muted too, as a table paused upstream for long would be: it is not given up at the first limit.
        await AdvanceUntilAsync(clock, GameSilence.FirstLimit + TimeSpan.FromSeconds(20), () => log.Count(MutedLine) > 1);
        await StopAsync(stop, running);

        Assert.True(gaveUp, $"muted for {MostMuted.TotalSeconds} s, never given up ({upstream.Connections} connection(s))");
        var told = log.Lines.Where(l => l.Line.Contains(MutedLine, StringComparison.Ordinal)).ToList();
        Assert.True(told[0].At - Start >= GameSilence.FirstLimit, $"given up after {told[0].At - Start}, before the limit");
        Assert.True(told.Count == 1, $"the next muted connection was given up {told[^1].At - told[0].At} later: the limit did not grow");
    }

    [Fact]
    public async Task A_Sunwin_socket_fed_its_rounds_is_kept()
    {
        await using var upstream = await FakeUpstream.StartAsync(SunwinUpstream(feedsTheGame: true));
        var clock = new FakeTimeProvider(Start);
        var log = new HeardLog<SunwinFeedClient>(clock);
        var rounds = new CountedRounds();
        var feed = new SunwinFeedClient(rounds, SunwinProxy.From(null), new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance), clock, log);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(TaiXiu, Seeds(upstream), stop.Token);

        await upstream.WaitUntilReadyAsync(1);
        var gaveUp = await AdvanceUntilAsync(clock, MostFed, () => log.Has(MutedLine));
        await StopAsync(stop, running);

        Assert.False(gaveUp, "a socket fed its rounds was given up as muted");
        Assert.True(rounds.Opened > 0, "the fake upstream fed no round: the test saw nothing");
    }

    [Fact]
    public async Task A_C5_socket_still_sent_other_messages_but_no_game_frame_is_given_up_after_its_limit_and_the_next_one_waits_longer()
    {
        await using var upstream = await FakeUpstream.StartAsync(C5Upstream(feedsTheGame: false));
        var clock = new FakeTimeProvider(Start);
        var log = new HeardLog<C5FeedClient>(clock);
        var feed = new C5FeedClient(new CountedRounds(), SunwinProxy.From(null), new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance), clock, log);
        using var stop = new CancellationTokenSource();
        var running = ServeOverAndOverAsync(feed, Table(upstream), stop.Token);

        await upstream.WaitUntilReadyAsync(1);
        var gaveUp = await AdvanceUntilAsync(clock, MostMuted, () => log.Count(MutedLine) == 1 && upstream.Connections >= 2);
        // The next connection is muted too, as a table paused upstream for long would be: it is not given up at the first limit.
        await AdvanceUntilAsync(clock, GameSilence.FirstLimit + TimeSpan.FromSeconds(20), () => log.Count(MutedLine) > 1);
        await StopAsync(stop, running);

        Assert.True(gaveUp, $"muted for {MostMuted.TotalSeconds} s, never given up ({upstream.Connections} connection(s))");
        var told = log.Lines.Where(l => l.Line.Contains(MutedLine, StringComparison.Ordinal)).ToList();
        Assert.True(told[0].At - Start >= GameSilence.FirstLimit, $"given up after {told[0].At - Start}, before the limit");
        Assert.True(told.Count == 1, $"the next muted connection was given up {told[^1].At - told[0].At} later: the limit did not grow");
    }

    [Fact]
    public void The_game_silence_limit_doubles_for_each_connection_given_up_with_no_round_and_is_back_once_a_round_flows()
    {
        var silence = new GameSilence(0);
        Assert.Equal(TimeSpan.FromMinutes(3), silence.Limit);

        silence = silence.After(roundsFlowed: false, gaveUpAsMuted: true);
        Assert.Equal(TimeSpan.FromMinutes(6), silence.Limit);
        silence = silence.After(roundsFlowed: false, gaveUpAsMuted: false); // dropped for another reason: the streak stands
        Assert.Equal(TimeSpan.FromMinutes(6), silence.Limit);
        silence = silence.After(roundsFlowed: false, gaveUpAsMuted: true);
        Assert.Equal(TimeSpan.FromMinutes(12), silence.Limit);
        for (var given = 0; given < 40; given++)
        {
            silence = silence.After(roundsFlowed: false, gaveUpAsMuted: true);
        }

        Assert.Equal(GameSilence.MostLimit, silence.Limit);
        Assert.Equal(TimeSpan.FromMinutes(6), silence.After(roundsFlowed: true, gaveUpAsMuted: true).Limit); // rounds flowed, then went quiet
        Assert.Equal(GameSilence.FirstLimit, silence.After(roundsFlowed: true, gaveUpAsMuted: false).Limit);
    }

    [Fact]
    public async Task A_C5_socket_fed_its_rounds_is_kept()
    {
        await using var upstream = await FakeUpstream.StartAsync(C5Upstream(feedsTheGame: true));
        var clock = new FakeTimeProvider(Start);
        var log = new HeardLog<C5FeedClient>(clock);
        var rounds = new CountedRounds();
        var feed = new C5FeedClient(rounds, SunwinProxy.From(null), new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance), clock, log);
        using var stop = new CancellationTokenSource();
        var running = ServeOverAndOverAsync(feed, Table(upstream), stop.Token);

        await upstream.WaitUntilReadyAsync(1);
        var gaveUp = await AdvanceUntilAsync(clock, MostFed, () => log.Has(MutedLine));
        await StopAsync(stop, running);

        Assert.False(gaveUp, "a socket fed its rounds was given up as muted");
        Assert.True(rounds.Opened > 0, "the fake upstream fed no round: the test saw nothing");
    }

    /// <summary>
    /// A Sunwin Livestream upstream: it answers the auth with a profile frame, takes the subscribe, answers every keep-alive,
    /// and streams — fed, the game's rounds (1950 on the subscribe, then 1955 after 1955); muted, viewer counts (1967), an
    /// opcode-5 frame that is not one the mirror is built from.
    /// </summary>
    private static Func<WebSocket, Action, CancellationToken, Task> SunwinUpstream(bool feedsTheGame) => async (socket, ready, cancellationToken) =>
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await ReceiveTextAsync(socket, cancellationToken); // the auth frame
        await SendAsync(sending, socket, "[5,{\"cmd\":100}]", cancellationToken);
        var answering = Task.Run(
            async () =>
            {
                while (await ReceiveTextAsync(socket, cancellationToken) is { } frame)
                {
                    if (frame.StartsWith("[7", StringComparison.Ordinal))
                    {
                        await SendAsync(sending, socket, "[7,\"Livestream\",1]", cancellationToken);
                    }
                    else if (frame.StartsWith("[6", StringComparison.Ordinal))
                    {
                        if (feedsTheGame)
                        {
                            await SendAsync(sending, socket, "[5,{\"cmd\":1950}]", cancellationToken);
                        }

                        ready();
                    }
                }
            },
            cancellationToken);

        var session = 1L;
        while (socket.State == WebSocketState.Open && !answering.IsCompleted)
        {
            var frame = feedsTheGame ? $"[5,{{\"cmd\":1955,\"sid\":{session++}}}]" : "[5,{\"cmd\":1967,\"n\":42}]";
            await SendAsync(sending, socket, frame, cancellationToken);
            await Task.Delay(5, cancellationToken);
        }

        await answering;
    };

    /// <summary>
    /// A C5 table upstream: it takes the client's bet-history ask and streams — fed, round updates (101) of a round betting;
    /// muted, tip rankings (114), a message that is not one the mirror is built from.
    /// </summary>
    private static Func<WebSocket, Action, CancellationToken, Task> C5Upstream(bool feedsTheGame) => async (socket, ready, cancellationToken) =>
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await ReceiveTextAsync(socket, cancellationToken); // the 211 ask
        ready();
        var frame = feedsTheGame
            ? "{\"code\":101,\"roundNumber\":5,\"roundId\":\"77784-5\",\"state\":\"betting\",\"timer\":30}"
            : "{\"code\":114,\"ranking\":[]}";
        while (socket.State == WebSocketState.Open)
        {
            await SendAsync(sending, socket, frame, cancellationToken);
            await Task.Delay(5, cancellationToken);
        }
    };

    /// <summary>A C5 table's feed served again each time it gives a connection up — as its provider does, on a fresh token.</summary>
    private static async Task ServeOverAndOverAsync(C5FeedClient feed, C5GameOptions table, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await feed.ServeAsync(table, "agent", cancellationToken);
        }
    }

    /// <summary>Advances the feeds' clocks a second at a time, giving each fake second real time, until done or <paramref name="most"/> has passed.</summary>
    private static async Task<bool> AdvanceUntilAsync(FakeTimeProvider clock, TimeSpan most, Func<bool> done)
    {
        for (var advanced = TimeSpan.Zero; advanced < most; advanced += TimeSpan.FromSeconds(1))
        {
            if (done())
            {
                return true;
            }

            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(RealSecond, TestContext.Current.CancellationToken);
        }

        return done();
    }

    private static async Task StopAsync(CancellationTokenSource stop, Task running)
    {
        await stop.CancelAsync();
        try
        {
            await running.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (OperationCanceledException)
        {
            // The feed ends with its cancellation.
        }
    }

    private static StaticFeedSeedSource Seeds(FakeUpstream upstream) =>
        new(new Dictionary<int, FeedSeed> { [TaiXiu.GameId] = new("[1,\"Livestream\",\"user\",\"pass\",{}]", upstream.Url.ToString(), 1) });

    private static C5GameOptions Table(FakeUpstream upstream) =>
        new(327, "TaiXiuJP", "t1", "g1", upstream.Url.ToString(), "http://127.0.0.1:9/never", "s", "g", "p", VideoHasStreamName: false);

    private static async Task SendAsync(SemaphoreSlim sending, WebSocket socket, string text, CancellationToken cancellationToken)
    {
        await sending.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
        finally
        {
            sending.Release();
        }
    }

    /// <summary>The next whole text message, or null once the socket closes.</summary>
    private static async Task<string?> ReceiveTextAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, cancellationToken);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, received.Count);
            if (received.EndOfMessage)
            {
                return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }
        }
    }

    /// <summary>A WebSocket upstream on loopback: each connection served by the scenario, which says when the client is set up.</summary>
    private sealed class FakeUpstream : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly StrongBox<int> _connections;
        private readonly StrongBox<int> _ready;

        private FakeUpstream(WebApplication app, Uri url, StrongBox<int> connections, StrongBox<int> ready)
        {
            _app = app;
            Url = url;
            _connections = connections;
            _ready = ready;
        }

        public Uri Url { get; }

        public int Connections => Volatile.Read(ref _connections.Value);

        public static async Task<FakeUpstream> StartAsync(Func<WebSocket, Action, CancellationToken, Task> serve)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
            builder.Logging.ClearProviders();
            builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(2));
            var app = builder.Build();
            app.UseWebSockets();
            var connections = new StrongBox<int>();
            var ready = new StrongBox<int>();
            app.Map("/ws", async (HttpContext http) =>
            {
                if (!http.WebSockets.IsWebSocketRequest)
                {
                    http.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                using var socket = await http.WebSockets.AcceptWebSocketAsync();
                Interlocked.Increment(ref connections.Value);
                try
                {
                    await serve(socket, () => Interlocked.Increment(ref ready.Value), http.RequestAborted);
                }
                catch (Exception ended) when (ended is WebSocketException or OperationCanceledException or IOException)
                {
                    // The client went away, or the upstream is stopping.
                }
            });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
            return new FakeUpstream(app, new Uri($"ws{address["http".Length..]}/ws"), connections, ready);
        }

        /// <summary>Waits (real time) until <paramref name="count"/> connections have been set up by their clients.</summary>
        public async Task WaitUntilReadyAsync(int count)
        {
            for (var waited = 0; Volatile.Read(ref _ready.Value) < count; waited += 10)
            {
                if (waited > 10_000)
                {
                    throw new TimeoutException($"The feed set up {Volatile.Read(ref _ready.Value)} of {count} connection(s) in 10 s.");
                }

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    /// <summary>What a feed warned of, with the feed's own (fake) time it said it at.</summary>
    private sealed class HeardLog<T>(TimeProvider clock) : ILogger<T>
    {
        private readonly ConcurrentQueue<(DateTimeOffset At, string Line)> _lines = new();

        public IEnumerable<(DateTimeOffset At, string Line)> Lines => _lines;

        public bool Has(string text) => Count(text) > 0;

        public int Count(string text) => _lines.Count(l => l.Line.Contains(text, StringComparison.Ordinal));

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                _lines.Enqueue((clock.GetUtcNow(), formatter(state, exception)));
            }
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
