using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Protocol;
using Platform.Protocol.Dual;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Dual socket — /ws/dual, zone "ShakeDisk" (docs/HOP-DONG-DUAL.md) — through the realtime stack: the minigame zone's
/// ways in all, a kick told as the lobby is, and the watches a game takes and leaves. Client sources live under
/// Client/assets/; DS = dual/_restored_scripts/r000/DualSocket.ts, DRF = dual/_restored_scripts/r000/DualReconnectFlowHandler.ts.
/// </summary>
public sealed partial class SocketProtocolTests
{
    private const string DualPath = "/ws/dual";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_dual_login_is_answered_alone_in_the_frame_type_it_came_in(bool json)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync(DualPath);

        // DS:66-76: [1,"ShakeDisk",username,password,{info,signature,pid:4,subi:true,slom:false}].
        await SendAsync(socket, DualLogIn("sg_fake"), json);

        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());
        // No USER_INFO, no cmd 104: the next reply of the work loop is the LogOut's — Tứ Linh closes its game on a USER_INFO
        // carrying lr (docs/HOP-DONG-DUAL.md §1).
        await SendAsync(socket, Frame(2, "ShakeDisk"), json);
        Assert.Equal("""[2,true,0]""", (await ReceiveAsync(socket, json)).ToJsonString());
        // DS:40-42: the Dual socket pings with zone "Simms", answered by the read loop (DRF:61-74 reconnects after 3 s).
        await SendAsync(socket, Ping(8), json);
        Assert.Equal("""[6,8]""", (await ReceiveAsync(socket, json)).ToJsonString());
    }

    [Theory]
    [InlineData("sg_ended_replaced", false)]
    [InlineData("sg_ended_signed_out", true)]
    [InlineData("sg_ended_locked", false)]
    [InlineData("sg_nobody", true)]
    public async Task A_refused_dual_login_is_worded_as_the_minigame_zone_words_it(string signature, bool json)
    {
        await using var host = new FakeHost();
        using var minigame = await host.ConnectAsync("/ws/minigame");
        using var dual = await host.ConnectAsync(DualPath);

        await SendAsync(minigame, LogIn("MiniGame", signature), json);
        await SendAsync(dual, DualLogIn(signature), json);

        // DS:84-96: index 5 shown, then the game closed.
        var refused = (await ReceiveAsync(minigame, json)).ToJsonString(Unescaped);
        Assert.StartsWith("""[1,false,0,"","",""", refused, StringComparison.Ordinal);
        Assert.Equal(refused, (await ReceiveAsync(dual, json)).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_dual_login_never_writes_its_password_slot_to_any_line()
    {
        // R14 (docs/HOP-DONG-DUAL.md §2.1): the web client sends "" there (LoginPopup.ts:447-449), a client that does not
        // could send the real one. Authenticated by the signature alone, and never written: not on a login, not on a refusal.
        const string Password = "R14-mat-khau-khong-bao-gio-ghi-9x7Q";
        await using var host = new FakeHost();
        using (var socket = await host.ConnectAsync(DualPath))
        {
            await SendAsync(socket, DualLogIn("sg_ended_replaced", Password));
            Assert.False((await ReceiveAsync(socket))[1]!.GetValue<bool>());
            await SendAsync(socket, DualLogIn("sg_fake", Password));
            Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
        }

        // The session's own lines — the only code that reads the frame — are captured down to Debug (FakeHost): its last one
        // is there, so one that wrote the frame would be too.
        await host.Logs.WaitForAsync("Socket session ended");
        var lines = Enum.GetValues<LogLevel>().SelectMany(level => host.Logs.AtLevel(level)).ToList();
        Assert.DoesNotContain(lines, line => line.Contains(Password, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_device_kicks_the_dual_zone_with_reason_4_and_the_socket_closes_at_60_s(bool json)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync(DualPath);
        await SendAsync(socket, DualLogIn("sg_fake"), json);
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket, json)).ToJsonString());

        // Another device signed in (docs/THIET-KE-P4.md §4.5.3): the Dual zone is told as the lobby is — DS:98-101 hands R
        // to DRF:76-83, which shows "signed in elsewhere" for 4 and closes the games.
        host.Identity.Ended[1] = LoginEnd.Replaced;
        await host.Bus.DeliverAsync(new LoginsEnded([1], LoginEnd.Replaced));
        Assert.Equal("""[2,true,4]""", (await ReceiveAsync(socket, json)).ToJsonString());

        // Its remembered login is gone: the same LogIn reaches the database, refused with the reason.
        await SendAsync(socket, DualLogIn("sg_fake"), json);
        Assert.Equal("""[1,false,0,"","","Tài khoản đã đăng nhập trên thiết bị khác."]""", (await ReceiveAsync(socket, json)).ToJsonString(Unescaped));

        // No zone logged in: closed at 60 s, as any socket left so.
        await AdvanceInStepsAsync(host.Clock, TimeSpan.FromSeconds(59));
        await SendAsync(socket, Ping(2), json);
        Assert.Equal("""[6,2]""", (await ReceiveAsync(socket, json)).ToJsonString());
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "no login"), await ReceiveCloseAsync(socket));
    }

    // The lobby's codes and words (docs/THIET-KE-P4.md §4.5.2): 4 another device, 1 removed from the system, 0 otherwise.
    [Theory]
    [InlineData(LoginEnd.SignedOut, 0)]
    [InlineData(LoginEnd.RefreshTokenReplayed, 1)]
    [InlineData(LoginEnd.Locked, 1)]
    [InlineData(LoginEnd.Expired, 0)]
    public async Task A_kicked_dual_zone_is_told_the_logout_reason_the_lobby_is_told(LoginEnd end, int reason)
    {
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync(DualPath);
        await SendTextAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());

        host.Identity.Ended[1] = end;
        await host.Bus.DeliverAsync(new LoginsEnded([1], end));

        Assert.Equal($"[2,true,{reason}]", (await ReceiveTextAsync(socket)).ToJsonString());
    }

    [Fact]
    public async Task A_draining_host_closes_a_dual_socket_with_1012()
    {
        // L5 (docs/HOP-DONG-DUAL.md §3): the socket goes, the game's rounds stay with the lease — DualSocket reconnects to
        // the colour that takes over (DRF:61-74).
        await using var host = new FakeHost();
        using var socket = await host.ConnectAsync(DualPath);
        await SendAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveAsync(socket)).ToJsonString());

        var stopping = host.Services.GetRequiredService<SocketDrain>().StopAsync(Ct);

        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveCloseAfterAdvancingAsync(host.Clock, socket, TimeSpan.FromSeconds(12)));
        await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task Watch_then_unwatch_then_watch_leaves_one_watch_and_unwatch_leaves_only_its_plugin()
    {
        var game = new WatchingGame(77, "RoomA", "RoomB");
        await using var host = new FakeHost(commands: () => DualCommands(game));
        using var socket = await host.ConnectAsync(DualPath);
        await SendTextAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());

        Assert.Equal("RoomA", await SubscribeAsync(socket, "RoomA"));
        Assert.Equal("RoomA,RoomB", await SubscribeAsync(socket, "RoomB"));
        Assert.Equal("RoomB", await UnsubscribeAsync(socket, "RoomA"));
        Assert.Equal("RoomA,RoomB", await SubscribeAsync(socket, "RoomA"));

        // Each plugin watched once: the one left disposed, nothing more.
        Assert.Equal((Created: 3, Live: 2), (game.Created, game.Live));
    }

    [Fact]
    public async Task A_subscribe_sent_again_leaves_one_watch_and_a_leave_of_nothing_does_nothing()
    {
        // server-58, request B: 1950 again for the same room (turnOn, a reconnect) must not double the frames.
        var game = new WatchingGame(77, "RoomA");
        await using var host = new FakeHost(commands: () => DualCommands(game));
        using var socket = await host.ConnectAsync(DualPath);
        await SendTextAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());

        Assert.Equal("RoomA", await SubscribeAsync(socket, "RoomA"));
        Assert.Equal("RoomA", await SubscribeAsync(socket, "RoomA"));
        Assert.Equal((Created: 2, Live: 1), (game.Created, game.Live));
        Assert.Equal("", await UnsubscribeAsync(socket, "RoomA"));
        Assert.Equal("", await UnsubscribeAsync(socket, "RoomA"));

        Assert.Equal((Created: 2, Live: 0), (game.Created, game.Live));
    }

    [Fact]
    public async Task A_dual_zones_watches_are_all_disposed_when_it_logs_out_or_its_socket_ends()
    {
        var game = new WatchingGame(77, "RoomA", "RoomB");
        await using var host = new FakeHost(commands: () => DualCommands(game));
        using (var socket = await host.ConnectAsync(DualPath))
        {
            await SendTextAsync(socket, DualLogIn("sg_fake"));
            Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());
            await SubscribeAsync(socket, "RoomA");
            await SubscribeAsync(socket, "RoomB");
            await SendTextAsync(socket, Frame(2, "ShakeDisk"));
            Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(socket)).ToJsonString());
            Assert.Equal(0, game.Live);

            await SendTextAsync(socket, DualLogIn("sg_fake"));
            Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());
            await SubscribeAsync(socket, "RoomA");
            Assert.Equal(1, game.Live);
            socket.Abort();
        }

        // Released with the socket (SocketSession.Released): nothing left watching a socket that is gone.
        await WaitUntilAsync(() => game.Live == 0);
        Assert.Equal(3, game.Created);
    }

    [Fact]
    public async Task Two_games_on_one_socket_each_reach_it_through_their_own_watch_with_their_own_gid()
    {
        // DS:44-60: Lộc Thú and Tứ Linh side by side on one socket, one login.
        var locThu = new WatchingGame(16, "BauCuaPlugin");
        var tuLinh = new WatchingGame(14, "SD_HoangKimLongPlugin");
        await using var host = new FakeHost(commands: () => DualCommands(locThu, tuLinh));
        using var socket = await host.ConnectAsync(DualPath);
        await SendTextAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());

        var frames = new List<string>();
        foreach (var plugin in new[] { "BauCuaPlugin", "SD_HoangKimLongPlugin" })
        {
            // One game at a time: a push is queued behind the frames already read, so two requests in flight interleave.
            await SendTextAsync(socket, Frame(6, "ShakeDisk", plugin, new JsonObject { ["cmd"] = DualWire.Subscribe }));
            frames.Add((await ReceiveTextAsync(socket)).ToJsonString());
            frames.Add((await ReceiveTextAsync(socket)).ToJsonString());
        }

        // Each answer, then its game's push, each in its own gid; Lộc Thú's watch kept while Tứ Linh's is taken.
        Assert.Equal(
            [
                """[5,{"cmd":1950,"watching":"BauCuaPlugin","gid":16}]""",
                """[5,{"cmd":904,"plugin":"BauCuaPlugin","gid":16}]""",
                """[5,{"cmd":1950,"watching":"SD_HoangKimLongPlugin","gid":14}]""",
                """[5,{"cmd":904,"plugin":"SD_HoangKimLongPlugin","gid":14}]""",
            ],
            frames);
        Assert.Equal((1, 1), (locThu.Live, tuLinh.Live));
    }

    [Fact]
    public async Task A_dual_request_naming_another_gid_never_reaches_its_game()
    {
        var game = new WatchingGame(16, "BauCuaPlugin");
        await using var host = new FakeHost(commands: () => DualCommands(game));
        using var socket = await host.ConnectAsync(DualPath);
        await SendTextAsync(socket, DualLogIn("sg_fake"));
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(socket)).ToJsonString());

        await SendTextAsync(socket, Frame(6, "ShakeDisk", "BauCuaPlugin", new JsonObject { ["cmd"] = DualWire.Subscribe, ["gid"] = 14 }));
        // A plugin no game declares, and none: ignored as any request no game serves.
        await SendTextAsync(socket, Frame(6, "ShakeDisk", "", new JsonObject { ["cmd"] = DualWire.Unsubscribe }));
        await SendTextAsync(socket, Frame(6, "ShakeDisk", "SD_HoangKimLongPlugin", new JsonObject { ["cmd"] = DualWire.Subscribe }));

        // Nothing answered before the LogOut's answer: the work loop handles frames in order.
        await SendTextAsync(socket, Frame(2, "ShakeDisk"));
        Assert.Equal("""[2,true,0]""", (await ReceiveTextAsync(socket)).ToJsonString());
        Assert.Equal(0, game.Created);
    }

    /// <summary>The Dual LogIn as DualSocket sends it (DS:66-76): the password slot as the client fills it.</summary>
    private static JsonArray DualLogIn(string signature, string password = "") =>
        Frame(1, "ShakeDisk", "fakeuser", password, new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = signature,
            ["pid"] = 4,
            ["subi"] = true,
            ["slom"] = false,
        });

    private static ZoneCommands DualCommands(params IDualGame[] games) =>
        new(new DualGateway(games, TimeProvider.System, NullLogger<DualGateway>.Instance).Declared);

    /// <summary>A 1950, its answer (the plugins watched after it) and the push its watch makes, in JSON.</summary>
    private static async Task<string> SubscribeAsync(WebSocket socket, string plugin)
    {
        await SendTextAsync(socket, Frame(6, "ShakeDisk", plugin, new JsonObject { ["cmd"] = DualWire.Subscribe }));
        var watching = (await ReceiveTextAsync(socket))[1]!["watching"]!.GetValue<string>();
        Assert.Equal(904, (await ReceiveTextAsync(socket))[1]!["cmd"]!.GetValue<long>());
        return watching;
    }

    private static async Task<string> UnsubscribeAsync(WebSocket socket, string plugin)
    {
        await SendTextAsync(socket, Frame(6, "ShakeDisk", plugin, new JsonObject { ["cmd"] = DualWire.Unsubscribe }));
        return (await ReceiveTextAsync(socket))[1]!["watching"]!.GetValue<string>();
    }

    /// <summary>
    /// A Dual game that only watches: 1950 watches its plugin — one push, then nothing — and 1951 leaves it; each answers
    /// with the game's plugins the zone watches after it. Counts the watches it made and those disposed.
    /// </summary>
    private sealed class WatchingGame(long gameId, params string[] plugins) : IDualGame
    {
        private int _created;
        private int _disposed;

        public long GameId => gameId;

        public IReadOnlyList<string> Plugins => plugins;

        public IReadOnlyList<DualCommand> Commands =>
        [
            .. plugins.SelectMany(plugin => new[]
            {
                new DualCommand(plugin, DualWire.Subscribe, QueueClass.Droppable, null, RequiresLogin: true, new Enter(this, plugin)),
                new DualCommand(plugin, DualWire.Unsubscribe, QueueClass.Droppable, null, RequiresLogin: true, new Leave(this, plugin)),
            }),
        ];

        public int Created => Volatile.Read(ref _created);

        public int Live => Created - Volatile.Read(ref _disposed);

        private Closing? Answer(ZoneRequest request, long command) =>
            request.Reply(DualFrames.Extension(gameId, new JsonObject
            {
                ["cmd"] = command,
                ["watching"] = string.Join(',', plugins.Where(request.Watches!.IsWatching)),
            }));

        private sealed class Enter(WatchingGame game, string plugin) : IZoneCommandHandler
        {
            public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
            {
                var zone = request.Watches!;
                Interlocked.Increment(ref game._created);
                var watch = new Watch(game, plugin, Encode(zone.PushCodec, DualFrames.Extension(game.GameId, new JsonObject { ["cmd"] = 904, ["plugin"] = plugin })));
                zone.Watch(watch);
                var closing = game.Answer(request, DualWire.Subscribe);
                zone.Waiting(watch);
                return Task.FromResult(closing);
            }
        }

        private sealed class Leave(WatchingGame game, string plugin) : IZoneCommandHandler
        {
            public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
            {
                request.Watches!.Unwatch(plugin);
                return Task.FromResult(game.Answer(request, DualWire.Unsubscribe));
            }
        }

        private sealed class Watch(WatchingGame game, string plugin, Outgoing[] frames) : IZoneWatch
        {
            private Outgoing[] _pending = frames;
            private int _disposed;

            public string Plugin => plugin;

            public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken) =>
                ValueTask.FromResult(Volatile.Read(ref _disposed) == 1 ? [] : Interlocked.Exchange(ref _pending, []));

            public void Queued()
            {
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    Interlocked.Increment(ref game._disposed);
                }
            }
        }
    }
}
