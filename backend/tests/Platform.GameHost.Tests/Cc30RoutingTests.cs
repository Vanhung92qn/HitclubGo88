using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The cc30 socket's routing (docs/THIET-KE-BACCARAT.md §3.1): a request goes to the game its <c>serviceId</c> names — a
/// chat request's game is its <c>chatServiceId</c>, or the socket's —, a socket plays the game of its first game request
/// only, a request under another token goes nowhere, and two games with one service id do not start.
/// </summary>
public sealed class Cc30RoutingTests
{
    private const string Token = "token-1";

    [Fact]
    public async Task A_request_goes_to_the_game_its_service_names_and_the_socket_keeps_that_game()
    {
        var (a, b) = (new FakeGame("3979"), new FakeGame("3971"));
        await using var socket = Socket(a, b);

        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3971", ["token"] = Token });
        await socket.SendAsync("glt", new JsonObject { ["serviceId"] = "3979", ["token"] = Token });
        await socket.SendAsync("client-betting-request", new JsonObject { ["serviceId"] = "3971", ["token"] = Token });

        Assert.Equal(["client-join-game-request", "client-betting-request"], b.Requests);
        Assert.Empty(a.Requests);
        Assert.Equal(1, b.Seats);
    }

    [Fact]
    public async Task A_chat_request_goes_to_its_chat_service_or_to_the_sockets_game()
    {
        var (a, b) = (new FakeGame("3979"), new FakeGame("3971"));
        await using var socket = Socket(a, b);

        // Unbound, and naming no game: two games, so none.
        await socket.SendAsync("get-chat-history", new JsonObject { ["serviceId"] = "chat-service", ["token"] = Token });
        await socket.SendAsync("get-chat-history", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3979", ["token"] = Token });
        await socket.SendAsync("chat-message", new JsonObject { ["serviceId"] = "chat-service", ["token"] = Token });
        await socket.SendAsync("chat-message", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3971", ["token"] = Token });

        Assert.Equal(["get-chat-history", "chat-message"], a.Requests);
        Assert.Empty(b.Requests);
    }

    [Fact]
    public async Task On_a_host_of_one_game_a_chat_naming_none_is_that_games()
    {
        var a = new FakeGame("3979");
        await using var socket = Socket(a);

        await socket.SendAsync("get-chat-history", new JsonObject { ["serviceId"] = "chat-service", ["token"] = Token });

        Assert.Equal(["get-chat-history"], a.Requests);
    }

    [Fact]
    public async Task A_request_under_another_token_or_of_no_game_goes_nowhere()
    {
        var a = new FakeGame("3979");
        await using var socket = Socket(a);

        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3979", ["token"] = "token-2" });
        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3979" });
        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "9999", ["token"] = Token });

        Assert.Empty(a.Requests);
        Assert.Equal(0, a.Seats);
    }

    [Fact]
    public async Task The_socket_is_seated_while_its_games_seat_is_and_releases_it_at_the_end()
    {
        var a = new FakeGame("3979");
        await using var socket = Socket(a);
        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3979", ["token"] = Token });

        socket.Session.Released();

        Assert.True(a.Released);
    }

    /// <summary>
    /// Gate G4 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): a player the admin banned from a game is refused at the socket's first
    /// request of it — the game's own refusal, no seat made — and that socket may still play a game it is not banned from.
    /// </summary>
    [Fact]
    public async Task A_first_request_of_a_game_the_player_is_banned_from_is_refused_by_that_game_and_makes_no_seat()
    {
        var (a, b) = (new FakeGame("3979", 407), new FakeGame("3971", 420));
        var store = new FakeRestrictionStore();
        store.Ban(7, 420);
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56));
        var restrictions = new Platform.GameHost.Realtime.PlayerRestrictions(
            store, new Platform.GameHost.Realtime.DatabaseWork(null!, time, new Platform.GameHost.Realtime.DatabaseGate(Platform.GameHost.Realtime.RealtimeMetrics.Unread, time)),
            null!, time, NullLogger<Platform.GameHost.Realtime.PlayerRestrictions>.Instance, []);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await using var socket = Socket(time, restrictions, a, b);

        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3971", ["token"] = Token });
        await socket.SendAsync("client-betting-request", new JsonObject { ["serviceId"] = "3971", ["token"] = Token });

        Assert.Equal([IdentityMessages.GameBanned, IdentityMessages.GameBanned], b.Refusals);
        Assert.Equal((0, 0), (b.Seats, b.Requests.Count));

        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3979", ["token"] = Token });
        Assert.Equal(1, a.Seats);
        Assert.Equal(["client-join-game-request"], a.Requests);
    }

    /// <summary>
    /// Part B2 after review (Q5): a game that refuses its stakes itself (ICc30Game.Stakes) seats a player the admin banned from it — the
    /// session or round already entered goes on — and refuses only those requests, each as it comes: a ban that arrives after the seat is
    /// made is asked at the next stake. The book leaves its socket be, while it ends the socket of a game that declares none (its bets
    /// settle alone).
    /// </summary>
    [Fact]
    public async Task A_game_that_declares_its_stakes_seats_a_banned_player_refuses_only_them_and_its_socket_stays()
    {
        var slot = new FakeGame("9929", 421, stakes: new HashSet<string>(StringComparer.Ordinal) { "ng" });
        var store = new FakeRestrictionStore();
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56));
        var sockets = new Cc30Sockets(time, NullLogger<Cc30Sockets>.Instance);
        var restrictions = new Platform.GameHost.Realtime.PlayerRestrictions(
            store, new Platform.GameHost.Realtime.DatabaseWork(null!, time, new Platform.GameHost.Realtime.DatabaseGate(Platform.GameHost.Realtime.RealtimeMetrics.Unread, time)),
            null!, time, NullLogger<Platform.GameHost.Realtime.PlayerRestrictions>.Instance, [sockets]);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await using var socket = Socket(time, restrictions, slot);
        using var listed = sockets.Join(socket.Session);

        // Seated and spinning before the ban.
        await socket.SendAsync("jg", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });
        await socket.SendAsync("ng", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });

        // Banned: the book leaves the socket be; the session's next steps are served, a new paid spin is refused.
        store.Ban(7, 421);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await socket.SendAsync("mg", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });
        await socket.SendAsync("ng", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });
        await socket.SendAsync("glt", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });

        Assert.Equal(["jg", "ng", "mg", "glt"], slot.Requests);
        Assert.Equal([IdentityMessages.GameBanned], slot.Refusals);
        Assert.Equal(1, slot.Seats);
        Assert.Equal(1, sockets.Count);

        // A first request after the ban, on another socket: the seat is made all the same — the person comes back to what it entered.
        await using var again = Socket(time, restrictions, slot);
        await again.SendAsync("jg", new JsonObject { ["sId"] = "9929", ["tkn"] = Token });
        Assert.Equal(2, slot.Seats);
        Assert.Equal("jg", slot.Requests[^1]);
    }

    /// <summary>The book still ends the socket of a game that declares no stakes — a round game, whose bets settle without the player.</summary>
    [Fact]
    public async Task The_book_ends_a_banned_players_socket_at_a_game_that_declares_no_stakes()
    {
        var round = new FakeGame("3971", 420);
        var store = new FakeRestrictionStore();
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56));
        var sockets = new Cc30Sockets(time, NullLogger<Cc30Sockets>.Instance);
        var restrictions = new Platform.GameHost.Realtime.PlayerRestrictions(
            store, new Platform.GameHost.Realtime.DatabaseWork(null!, time, new Platform.GameHost.Realtime.DatabaseGate(Platform.GameHost.Realtime.RealtimeMetrics.Unread, time)),
            null!, time, NullLogger<Platform.GameHost.Realtime.PlayerRestrictions>.Instance, [sockets]);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await using var socket = Socket(time, restrictions, round);
        using var listed = sockets.Join(socket.Session);
        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3971", ["token"] = Token });

        store.Ban(7, 420);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);

        // Told as the game tells a closed game (then closed): the book's ending, the only refusal here.
        Assert.Equal([IdentityMessages.GameBanned], round.Refusals);
    }

    /// <summary>
    /// Part B3, gate C2: a line of chat (an emotion too) of a person whose chat the admin closed in the socket's game is refused by that game,
    /// never handed to its seat; its other requests go on, and a chat ban of another game closes nothing.
    /// </summary>
    [Fact]
    public async Task A_line_of_chat_of_a_person_whose_chat_is_closed_is_refused_and_never_reaches_the_seat()
    {
        var sicbo = new FakeGame("3979", 407);
        var store = new FakeRestrictionStore();
        store.Mute(7, 407);
        store.Mute(7, 420);
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56));
        var restrictions = new Platform.GameHost.Realtime.PlayerRestrictions(
            store, new Platform.GameHost.Realtime.DatabaseWork(null!, time, new Platform.GameHost.Realtime.DatabaseGate(Platform.GameHost.Realtime.RealtimeMetrics.Unread, time)),
            null!, time, NullLogger<Platform.GameHost.Realtime.PlayerRestrictions>.Instance, []);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await using var socket = Socket(time, restrictions, sicbo);

        await socket.SendAsync("client-join-game-request", new JsonObject { ["serviceId"] = "3979", ["token"] = Token });
        await socket.SendAsync("chat-message", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3979", ["token"] = Token, ["content"] = "xin chào" });
        await socket.SendAsync("chat-message", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3979", ["token"] = Token, ["content"] = "Emotion_3" });
        await socket.SendAsync("get-chat-history", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3979", ["token"] = Token });

        Assert.Equal([IdentityMessages.ChatBanned, IdentityMessages.ChatBanned], sicbo.ChatRefusals);
        Assert.Equal(["client-join-game-request", "get-chat-history"], sicbo.Requests);

        // Unmuted in this game (muted in another): the line reaches the seat.
        store.Unmute(7, 407);
        await restrictions.ReadAsync(TestContext.Current.CancellationToken);
        await socket.SendAsync("chat-message", new JsonObject { ["serviceId"] = "chat-service", ["chatServiceId"] = "3979", ["token"] = Token, ["content"] = "đã mở" });
        Assert.Equal("chat-message", sicbo.Requests[^1]);
        Assert.Equal(2, sicbo.ChatRefusals.Count);
    }

    [Fact]
    public void Two_games_with_one_service_or_none_at_all_do_not_start()
    {
        Assert.Throws<InvalidOperationException>(() => Cc30Hosting.Games([new FakeGame("3979"), new FakeGame("3979")]));
        Assert.Throws<InvalidOperationException>(() => Cc30Hosting.Games([]));
        Assert.Equal(["3979", "3971"], Cc30Hosting.Games([new FakeGame("3979"), new FakeGame("3971")]).All.Select(g => g.ServiceId));
    }

    private static Harness Socket(params ICc30Game[] games) => Socket(new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56)), null, games);

    private static Harness Socket(FakeTimeProvider time, Platform.GameHost.Realtime.PlayerRestrictions? restrictions, params ICc30Game[] games)
    {
        var log = new FenceLogger();
        var session = new Cc30Session(
            new Cc30Connection(null!, "socket-1", time, NullLogger.Instance),
            new Session(7, 1, "player7", "Player 7"),
            Token,
            new Cc30Services(null!, null!, new Cc30Clock(time), time, null!, restrictions),
            games,
            log);
        return new Harness(session, log);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly FenceLogger _log;
        private readonly Task _loop;
        private int _sent;

        public Harness(Cc30Session session, FenceLogger log)
        {
            Session = session;
            _log = log;
            _loop = session.RunAsync(_stop.Token);
        }

        public Cc30Session Session { get; }

        /// <summary>
        /// Queues a request and waits until the socket's loop has handled it: a second request, which names no token, goes behind it, and
        /// the loop takes them in order, so its being dropped says the first is done. A fixed wait failed on a busy machine.
        /// </summary>
        public async Task SendAsync(string eventName, JsonObject data)
        {
            Assert.Null(Session.OnRequest(new Cc30Request("m", eventName, data, JsonValue.Create(1))));
            var fence = "fence-" + ++_sent;
            var passed = _log.Expect(fence);
            Assert.Null(Session.OnRequest(new Cc30Request("f", fence, new JsonObject(), JsonValue.Create(1))));
            await passed.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _loop;
            _stop.Dispose();
        }
    }

    /// <summary>The session's log, which names the event of every request it drops: how a test learns that its fence came through.</summary>
    private sealed class FenceLogger : ILogger
    {
        private readonly Lock _lock = new();
        private (string Fence, TaskCompletionSource Passed)? _expected;

        public Task Expect(string fence)
        {
            var passed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_lock)
            {
                _expected = (fence, passed);
            }

            return passed.Task;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            lock (_lock)
            {
                if (_expected is var (fence, passed) && line.Contains(" " + fence + " ", StringComparison.Ordinal))
                {
                    passed.TrySetResult();
                }
            }
        }
    }

    private sealed class FakeGame(string serviceId, short gameId = 9_999, IReadOnlySet<string>? stakes = null) : ICc30Game
    {
        public List<string> Requests { get; } = [];

        public short GameId => gameId;

        public IReadOnlySet<string>? Stakes => stakes;

        /// <summary>The words of each refusal of a banned player (gate G4).</summary>
        public List<string> Refusals { get; } = [];

        /// <summary>The words of each line of chat refused for a chat ban (gate C2).</summary>
        public List<string> ChatRefusals { get; } = [];

        public void RefuseChat(Cc30Session socket, string? commandId, string words) => ChatRefusals.Add(words);

        public void RefuseBanned(Cc30Session socket, string? commandId, string words) => Refusals.Add(words);

        public int Seats { get; private set; }

        public bool Released { get; private set; }

        public string ServiceId => serviceId;

        public ICc30Seat Seat(Cc30Session socket)
        {
            Seats++;
            return new FakeSeat(this);
        }

        public void Offer(PlayerBalances balances)
        {
        }

        private sealed class FakeSeat(FakeGame game) : ICc30Seat
        {
            public bool Seated => game.Requests.Count > 0;

            public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop)
            {
                lock (game.Requests)
                {
                    game.Requests.Add(eventName);
                }

                return Task.CompletedTask;
            }

            public void Released() => game.Released = true;
        }
    }
}
