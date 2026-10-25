using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Protocol.Dual;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests.Dual;

/// <summary>
/// The Dual gateway (docs/HOP-DONG-DUAL.md §2.4, §3) without a socket: what it refuses at startup, the gid guard, and the
/// zone's watches as one game sees them. The socket's side — logins, kicks, the drain, watches left — is in
/// SocketProtocolTests.Dual.cs.
/// </summary>
public sealed class DualGatewayTests
{
    private const long LocThu = 16;
    private const long TuLinh = 14;

    private static readonly Session Player = new(PlayerId: 42, LoginId: 1, Username: "fakeuser", DisplayName: "fakeshow");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Each_request_is_declared_on_zone_ShakeDisk_as_its_game_declared_it()
    {
        var budget = new RequestBudget("bets", 10, TimeSpan.FromSeconds(1), PerPlayer: true);
        var game = new FakeGame(LocThu, ["BauCuaPlugin"], new DualCommand("BauCuaPlugin", 900, QueueClass.Ordered, budget, RequiresLogin: true, new Answers()));

        var declared = Assert.Single(Gateway(game).Declared);

        Assert.Equal(("ShakeDisk", "BauCuaPlugin", 900L, QueueClass.Ordered, budget, true), (declared.Zone, declared.Plugin, declared.Command, declared.Queue, declared.Budget, declared.RequiresLogin));
        // The table the session reads checks it as any other (ZoneCommands): an Ordered request with a budget is answered.
        Assert.Equal(1, new ZoneCommands(Gateway(game).Declared).Count);
    }

    [Fact]
    public void A_guarded_handler_answers_refusals_exactly_when_its_game_handler_does()
    {
        // The session asks "is it an IZoneCommandRefusal?" (SocketSession.ZonePluginAsync): the guard must not change the answer.
        var game = new FakeGame(
            LocThu,
            ["BauCuaPlugin"],
            new DualCommand("BauCuaPlugin", 900, QueueClass.Ordered, null, RequiresLogin: true, new Answers()),
            new DualCommand("BauCuaPlugin", 1950, QueueClass.Droppable, null, RequiresLogin: true, new Silent()));

        var declared = Gateway(game).Declared;

        Assert.IsAssignableFrom<IZoneCommandRefusal>(declared[0].Handler);
        Assert.False(declared[1].Handler is IZoneCommandRefusal);
    }

    [Fact]
    public void Two_games_of_one_gid_stop_the_host()
    {
        var error = Assert.Throws<ArgumentException>(() => Gateway(new FakeGame(LocThu, ["BauCuaPlugin"]), new FakeGame(LocThu, ["OtherPlugin"])));

        Assert.Contains("Two Dual games have gid 16", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_plugin_of_two_games_stops_the_host()
    {
        var error = Assert.Throws<ArgumentException>(() => Gateway(new FakeGame(LocThu, ["BauCuaPlugin"]), new FakeGame(TuLinh, ["ShakeDiskPlugin", "BauCuaPlugin"])));

        Assert.Contains("Plugin BauCuaPlugin is declared by Dual game 16 and by Dual game 14", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_request_on_a_plugin_its_game_does_not_declare_stops_the_host()
    {
        var game = new FakeGame(TuLinh, ["ShakeDiskPlugin"], new DualCommand("SD_HoangKimLongPlugin", 900, QueueClass.Ordered, null, true, new Answers()));

        var error = Assert.Throws<ArgumentException>(() => Gateway(game));

        Assert.Contains("declares cmd 900 on plugin SD_HoangKimLongPlugin, which it does not declare", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "BauCuaPlugin", "A Dual game's id is positive")]
    [InlineData(-16, "BauCuaPlugin", "A Dual game's id is positive")]
    [InlineData(16, "", "declares an empty plugin")]
    [InlineData(16, null, "declares no plugin")]
    public void A_game_without_an_id_or_a_plugin_stops_the_host(long gameId, string? plugin, string reason)
    {
        var error = Assert.Throws<ArgumentException>(() => Gateway(new FakeGame(gameId, plugin is null ? [] : [plugin])));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_without_a_gid_reaches_its_game()
    {
        // The client never sends one: SELF_BET is {cmd, eid, v} (BauCuaController.ts:977-981).
        var handler = new Answers();
        var command = Single(Gateway(new FakeGame(LocThu, ["BauCuaPlugin"], Bet(handler))));

        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 900, ["eid"] = 0, ["v"] = 1000 }), Ct);

        Assert.Equal(1, handler.Handled);
    }

    [Fact]
    public async Task A_request_naming_its_own_gid_reaches_its_game()
    {
        var handler = new Answers();
        var command = Single(Gateway(new FakeGame(LocThu, ["BauCuaPlugin"], Bet(handler))));

        // A long, as the codec decodes every integer (WireCodec).
        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 900, ["gid"] = 16L }), Ct);

        Assert.Equal(1, handler.Handled);
    }

    [Theory]
    [InlineData("14")]
    [InlineData("\"16\"")]
    [InlineData("16.5")]
    [InlineData("null")]
    [InlineData("[16]")]
    public async Task A_request_naming_another_gid_or_none_readable_is_dropped_before_its_game_sees_it(string gid)
    {
        var log = new Lines();
        var time = new FakeTimeProvider();
        var handler = new Answers();
        var command = Single(new DualGateway([new FakeGame(LocThu, ["BauCuaPlugin"], Bet(handler))], time, log));
        var body = new JsonObject { ["cmd"] = 900, ["gid"] = JsonNode.Parse(gid) };

        var closing = await command.Handler.HandleAsync(Request(body), Ct);
        await command.Handler.HandleAsync(Request(body.DeepClone().AsObject()), Ct);

        Assert.Null(closing);
        Assert.Equal(0, handler.Handled);
        // One line per window, the next counted into the line after it.
        var line = Assert.Single(log.Written);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal($"A Dual request to game 16's plugin named gid {gid}: dropped; 0 more dropped for it since the last line", line.Text);
        time.Advance(DualGateway.MisroutedLogWindow);
        await command.Handler.HandleAsync(Request(body.DeepClone().AsObject()), Ct);
        Assert.EndsWith("; 1 more dropped for it since the last line", log.Written[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refusal_naming_another_gid_is_dropped_too()
    {
        var handler = new Answers();
        var command = Single(Gateway(new FakeGame(LocThu, ["BauCuaPlugin"], Bet(handler))));

        var closing = ((IZoneCommandRefusal)command.Handler).Refuse(Request(new JsonObject { ["cmd"] = 900, ["gid"] = 14L }), Unserved.NotLoggedIn);

        Assert.Null(closing);
        Assert.Equal(0, handler.Refused);
    }

    [Fact]
    public async Task A_game_watches_and_leaves_any_of_its_own_plugins_from_a_request_on_another()
    {
        // server-58, request A: entering SD_Y leaves SD_X — one socket, one room — from SD_Y's own 1950.
        var zone = new FakeZone();
        var enter = new Enters("SD_PhongBachHoPlugin", leaving: "SD_HoangKimLongPlugin");
        var game = new FakeGame(TuLinh, ["SD_HoangKimLongPlugin", "SD_PhongBachHoPlugin"], new DualCommand("SD_PhongBachHoPlugin", 1950, QueueClass.Droppable, null, true, enter));
        zone.Watch(new FakeWatch("SD_HoangKimLongPlugin"));

        await Single(Gateway(game)).Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }, zone), Ct);

        Assert.Equal(["SD_PhongBachHoPlugin"], zone.Plugins);
    }

    [Theory]
    [InlineData("watch")]
    [InlineData("unwatch")]
    [InlineData("is-watching")]
    [InlineData("watching")]
    [InlineData("waiting")]
    public async Task A_game_touching_the_watch_of_another_games_plugin_throws(string touch)
    {
        var zone = new FakeZone();
        var game = new FakeGame(LocThu, ["BauCuaPlugin"], new DualCommand("BauCuaPlugin", 1950, QueueClass.Droppable, null, true, new Touches("SD_HoangKimLongPlugin", touch)));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Single(Gateway(game, new FakeGame(TuLinh, ["SD_HoangKimLongPlugin"]))).Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }, zone), Ct));

        Assert.Equal("Dual game 16 touched the watch of plugin SD_HoangKimLongPlugin, which is not its own.", error.Message);
        Assert.Empty(zone.Plugins);
    }

    [Fact]
    public async Task A_game_is_handed_one_view_of_a_zone_across_its_requests()
    {
        // A game keys what it keeps of a socket by the watches it is handed (TaiXiuNarrator._sockets).
        var seen = new Remembers();
        var command = Single(Gateway(new FakeGame(LocThu, ["BauCuaPlugin"], new DualCommand("BauCuaPlugin", 1950, QueueClass.Droppable, null, true, seen))));
        var zone = new FakeZone();
        var other = new FakeZone();

        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }, zone), Ct);
        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }, zone), Ct);
        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }, other), Ct);

        Assert.Same(seen.Views[0], seen.Views[1]);
        Assert.NotSame(seen.Views[0], seen.Views[2]);
        Assert.Equal(WebSocketMessageType.Text, seen.Views[0]!.PushCodec);
    }

    [Fact]
    public async Task A_request_on_a_zone_without_watches_is_handed_none()
    {
        var seen = new Remembers();
        var command = Single(Gateway(new FakeGame(LocThu, ["BauCuaPlugin"], new DualCommand("BauCuaPlugin", 1950, QueueClass.Droppable, null, true, seen))));

        await command.Handler.HandleAsync(Request(new JsonObject { ["cmd"] = 1950 }), Ct);

        Assert.Null(Assert.Single(seen.Views));
    }

    [Fact]
    public void A_frame_names_its_game_last_and_only_DualFrames_writes_that_name()
    {
        var frame = DualFrames.Extension(LocThu, new JsonObject { ["cmd"] = 904 });

        Assert.Equal("""[5,{"cmd":904,"gid":16}]""", frame.ToJsonString());
        Assert.Throws<ArgumentException>(() => DualFrames.Extension(LocThu, new JsonObject { ["cmd"] = 904, ["gid"] = 14 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DualFrames.Extension(0, new JsonObject { ["cmd"] = 904 }));
    }

    [Fact]
    public void An_error_frame_always_carries_its_text()
    {
        // Tứ Linh reads mgs.length unchecked (XocDiaTuLinhGameView.ts:1054-1064): a frame without it is a TypeError.
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","gid":16}]""", DualFrames.Error(LocThu, "x").ToJsonString());
        Assert.Throws<ArgumentException>(() => DualFrames.Error(LocThu, ""));
    }

    private static DualGateway Gateway(params IDualGame[] games) =>
        new(games, new FakeTimeProvider(), NullLogger<DualGateway>.Instance);

    private static ZoneCommand Single(DualGateway gateway) => Assert.Single(gateway.Declared);

    private static DualCommand Bet(IZoneCommandHandler handler) =>
        new("BauCuaPlugin", 900, QueueClass.Ordered, null, RequiresLogin: true, handler);

    private static ZoneRequest Request(JsonObject body, IZoneWatches? zone = null) =>
        new(Player, body, WebSocketMessageType.Text, null!, NullLogger.Instance, null, zone);

    private sealed class FakeGame(long gameId, IReadOnlyList<string> plugins, params DualCommand[] commands) : IDualGame
    {
        public long GameId => gameId;

        public IReadOnlyList<string> Plugins => plugins;

        public IReadOnlyList<DualCommand> Commands => commands;
    }

    /// <summary>Counts what reaches it; answers refusals.</summary>
    private sealed class Answers : IZoneCommandHandler, IZoneCommandRefusal
    {
        public int Handled { get; private set; }

        public int Refused { get; private set; }

        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            Handled++;
            return Task.FromResult<Closing?>(null);
        }

        public Closing? Refuse(ZoneRequest request, Unserved why)
        {
            Refused++;
            return null;
        }
    }

    private sealed class Silent : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);
    }

    /// <summary>A room's 1950 as Tứ Linh plays it: leaves the game's other room, then watches its own.</summary>
    private sealed class Enters(string plugin, string leaving) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            request.Watches!.Unwatch(leaving);
            request.Watches.Watch(new FakeWatch(plugin));
            return Task.FromResult<Closing?>(null);
        }
    }

    private sealed class Touches(string plugin, string touch) : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            var zone = request.Watches!;
            switch (touch)
            {
                case "watch":
                    zone.Watch(new FakeWatch(plugin));
                    break;
                case "unwatch":
                    zone.Unwatch(plugin);
                    break;
                case "is-watching":
                    zone.IsWatching(plugin);
                    break;
                case "watching":
                    zone.Watching(plugin);
                    break;
                default:
                    zone.Waiting(new FakeWatch(plugin));
                    break;
            }

            return Task.FromResult<Closing?>(null);
        }
    }

    private sealed class Remembers : IZoneCommandHandler
    {
        public List<IZoneWatches?> Views { get; } = [];

        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
        {
            Views.Add(request.Watches);
            return Task.FromResult<Closing?>(null);
        }
    }

    private sealed class FakeZone : IZoneWatches
    {
        private readonly Dictionary<string, IZoneWatch> _watches = [];

        public IReadOnlyList<string> Plugins => [.. _watches.Keys.Order(StringComparer.Ordinal)];

        public WebSocketMessageType PushCodec => WebSocketMessageType.Text;

        public void Watch(IZoneWatch watch) => _watches[watch.Plugin] = watch;

        public void Unwatch(string plugin) => _watches.Remove(plugin);

        public bool IsWatching(string plugin) => _watches.ContainsKey(plugin);

        public IZoneWatch? Watching(string plugin) => _watches.GetValueOrDefault(plugin);

        public bool Waiting(IZoneWatch watch) => true;
    }

    private sealed class FakeWatch(string plugin) : IZoneWatch
    {
        public string Plugin => plugin;

        public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken) => ValueTask.FromResult<Outgoing[]>([]);

        public void Queued()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class Lines : ILogger<DualGateway>
    {
        public List<(LogLevel Level, string Text)> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add((logLevel, formatter(state, exception)));
    }
}
