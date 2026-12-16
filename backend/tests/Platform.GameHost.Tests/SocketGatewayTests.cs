using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby and minigame sockets end to end — real game host pipeline, real database, real WebSocket frames — in BOTH
/// codecs: what the client needs to show a logged-in lobby (docs/HOP-DONG-DANG-NHAP.md), and what it must never get.
/// </summary>
public sealed partial class SocketGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<bool> BothCodecs => new() { false, true };

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_lobby_login_answers_true_then_pushes_the_ledger_balance_and_the_news(bool json)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket001", "socketshow1");
        await using var lobby = await host.ConnectAsync(json ? "cardgame-json" : "cardgame", player.Tokens.WsToken, json);

        await lobby.SendAsync(LogIn("Simms", player.Tokens.Signature));

        Assert.Equal("""[1,true]""", (await lobby.ReceiveAsync()).ToJsonString());
        var userInfo = await lobby.ReceiveAsync();
        Assert.Equal(
            $$"""[5,{"cmd":100,"As":{"gold":{{Grant}},"safe":0},"id":{{player.PlayerId}},"dn":"socketshow1","uid":"{{player.PlayerId}}","ph":"","em":"","a":"{{Avatars.UrlFor(player.PlayerId)}}","vba":0}]""",
            userInfo.ToJsonString());
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", (await lobby.ReceiveAsync()).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Ping_refresh_money_logout_and_a_new_login_on_the_same_socket_work_as_the_client_expects(bool json)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket002", "socketshow2");
        await using var lobby = await host.ConnectAsync(json ? "cardgame-json" : "cardgame", player.Tokens.WsToken, json);
        await lobby.LogInAndDrainAsync(player.Tokens.Signature);

        await lobby.SendAsync(Frame(7, "Simms", 2, 0));
        Assert.Equal("""[6,2]""", (await lobby.ReceiveAsync()).ToJsonString());

        await lobby.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 310 }));
        Assert.Equal($$$"""[5,{"cmd":310,"As":{"gold":{{{Grant}}},"safe":0}}]""", (await lobby.ReceiveAsync()).ToJsonString());

        // A tab coming back: LogOut then LogIn on the SAME socket (GamePlayManager.ts:284-287) — the socket stays open.
        await lobby.SendAsync(Frame(2, "Simms"));
        Assert.Equal("""[2,true,0]""", (await lobby.ReceiveAsync()).ToJsonString());
        var resumed = (await host.Identity.ResumeAsync(player.Tokens.RefreshToken, Ct)).Value!;
        await lobby.SendAsync(LogIn("Simms", resumed.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await lobby.ReceiveAsync()).ToJsonString());
        Assert.Equal(100, (await lobby.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(104, (await lobby.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task The_minigame_socket_logs_in_idempotently_ignores_subscriptions_it_does_not_serve_and_answers_pings_in_zone_simms(bool json)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket003", "socketshow3");
        await using var mini = await host.ConnectAsync(json ? "minigame-json" : "minigame", player.Tokens.WsToken, json);

        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());
        // Re-sent without a LogOut at every lobby (re)login (MiniGameNodeController.ts:831).
        await mini.SendAsync(LogIn("MiniGame", player.Tokens.Signature));
        Assert.Equal("""[1,true]""", (await mini.ReceiveAsync()).ToJsonString());

        // The minigame socket pings with zone "Simms" (MiniGameNetworkHandler.ts:103-114).
        await mini.SendAsync(Frame(7, "Simms", 5, 0));
        Assert.Equal("""[6,5]""", (await mini.ReceiveAsync()).ToJsonString());
        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));
        // The work loop answers in order, so the LogOut's answer coming NEXT proves the subscription produced nothing (a
        // pong would prove nothing: the read loop answers it ahead of the work loop). Tài Xỉu's is served: its tests.
        await mini.SendAsync(Frame(2, "MiniGame"));
        Assert.Equal("""[2,true,0]""", (await mini.ReceiveAsync()).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task The_table_list_is_answered_empty_and_a_quick_play_without_a_table_as_the_client_expects(bool json)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("lobby001", "lobbyshow1");
        await using var lobby = await host.ConnectAsync(json ? "cardgame-json" : "cardgame", player.Tokens.WsToken, json);
        await lobby.LogInAndDrainAsync(player.Tokens.Signature);

        // V1, server side (docs/THIET-KE-P4.md §4.6): the list answered, so the client stops asking (C13); quick play
        // answered without a room, so its overlay comes down (C14).
        await lobby.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 300, ["gid"] = 1, ["aid"] = 1 }));
        Assert.Equal("""[5,{"cmd":300,"rs":[]}]""", (await lobby.ReceiveAsync()).ToJsonString());
        await lobby.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 307, ["gid"] = 1, ["aid"] = 1 }));
        Assert.Equal("""[5,{"cmd":307,"mgs":"Chưa có bàn chơi cho game này."}]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_ledger_transfer_reaches_both_tabs_of_the_player_as_cmd_310_through_the_outbox_and_the_bus_within_a_second()
    {
        await using var host = await HostAsync();
        await host.StartBusAsync();
        var player = await host.SignUpAsync("pushed001", "pushedshow1");
        await using var binaryTab = await host.ConnectAsync("cardgame", player.Tokens.WsToken, json: false);
        await using var jsonTab = await host.ConnectAsync("cardgame-json", player.Tokens.WsToken, json: true);
        await binaryTab.LogInAndDrainAsync(player.Tokens.Signature);
        await jsonTab.LogInAndDrainAsync(player.Tokens.Signature);
        await using var consumer = await host.StartLedgerConsumerAsync();
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        var safe = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player.PlayerId, Ct);

        // V15, server side: the ledger commits; the worker's consumer reads it again and publishes; the bus carries it to
        // the game host; each tab is pushed cmd 310 in its own codec.
        var started = Stopwatch.GetTimestamp();
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("transfer:pushed001:to-safe"), TransactionKind.Transfer, [new Posting(main, -1_000), new Posting(safe, 1_000)]),
            Ct);

        var pushed = $$$"""[5,{"cmd":310,"As":{"gold":{{{Grant - 1_000}}},"safe":1000}}]""";
        Assert.Equal(pushed, (await binaryTab.ReceiveAsync()).ToJsonString());
        Assert.Equal(pushed, (await jsonTab.ReceiveAsync()).ToJsonString());
        var took = Stopwatch.GetElapsedTime(started);
        Assert.True(took <= TimeSpan.FromSeconds(1), $"Both tabs were told {took} after the transfer began: V15 allows 1 s.");
    }

    [Fact]
    public async Task A_second_sign_in_elsewhere_kicks_the_first_logins_lobby_socket_with_reason_4_through_the_bus()
    {
        await using var host = await HostAsync();
        await host.StartBusAsync();
        var first = await host.SignUpAsync("kicked001", "kickedshow1");
        await using var lobby = await host.ConnectAsync("cardgame", first.Tokens.WsToken, json: false);
        await lobby.LogInAndDrainAsync(first.Tokens.Signature);

        var second = await host.Identity.SignInAsync("kicked001", "secret123", IdentityHarnessClient, Ct);

        // V3, server side: NOTIFY by the identity's bus, LISTEN in the game host's, the database asked, the socket told.
        Assert.True(second.Succeeded, second.Error?.Message);
        Assert.Equal("""[2,true,4]""", (await lobby.ReceiveAsync()).ToJsonString());
        await lobby.SendAsync(LogIn("Simms", first.Tokens.Signature));
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.LoggedInElsewhere}"]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_player_locked_by_an_administrator_without_any_event_is_kicked_by_the_sweep_with_reason_1()
    {
        await using var host = await HostAsync(sweepSeconds: 1);
        var player = await host.SignUpAsync("kicked002", "kickedshow2");
        await using var lobby = await host.ConnectAsync("cardgame", player.Tokens.WsToken, json: false);
        await lobby.LogInAndDrainAsync(player.Tokens.Signature);

        // V5, server side: the administrator's SQL tells nobody — the sweep finds it.
        await using (var lockIt = host.Db.Admin.CreateCommand($"UPDATE identity.player SET status = 2 WHERE id = {player.PlayerId}"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal("""[2,true,1]""", (await lobby.ReceiveAsync()).ToJsonString());
        await lobby.SendAsync(LogIn("Simms", player.Tokens.Signature));
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.AccountLocked}"]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_bad_or_revoked_signature_gets_the_failure_frame_with_its_text_at_index_5_and_no_balance()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket004", "socketshow4");
        // P4.2: the socket's own login is another player's — one live login per player (docs/THIET-KE-P4.md §4.5.1).
        var other = await host.SignUpAsync("socket014", "socketshow14");
        await using var lobby = await host.ConnectAsync("cardgame", other.Tokens.WsToken, json: false);

        await lobby.SendAsync(LogIn("Simms", "sg_" + new string('A', 43)));
        var bad = await lobby.ReceiveAsync();
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, null, Ct);
        await lobby.SendAsync(LogIn("Simms", player.Tokens.Signature));
        var revoked = await lobby.ReceiveAsync();
        await lobby.SendAsync(LogIn("Simms", null));
        var missing = await lobby.ReceiveAsync();
        // Not logged in: a balance request gets nothing — the LogOut after it, through the same work loop, answers first.
        await lobby.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 310 }));
        await lobby.SendAsync(Frame(2, "Simms"));
        var next = await lobby.ReceiveAsync();

        var failure = $"""[1,false,0,"","","{IdentityMessages.SessionEnded}"]""";
        Assert.Equal(failure, bad.ToJsonString(Unescaped));
        // P4.2: a login ended by a sign-out says so (§4.5.2, D3-b).
        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.SignedOut}"]""", revoked.ToJsonString(Unescaped));
        Assert.Equal(failure, missing.ToJsonString(Unescaped));
        Assert.Equal("""[2,true,0]""", next.ToJsonString());
    }

    [Theory]
    [InlineData("cardgame", null, "401")]
    [InlineData("cardgame", "ws_AAAAAAAAAAAAAAAAAAAAAA", "401")]
    [InlineData("cardgame", "not-a-handle", "401")]
    [InlineData("tx88-live", "VALID", "404")]
    public async Task A_socket_is_refused_before_the_upgrade_without_the_handle_of_a_login_or_on_an_unserved_path(
        string endpoint,
        string? token,
        string expectedStatus)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket005", "socketshow5");
        var handle = token == "VALID" ? player.Tokens.WsToken : token;

        var error = await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync(endpoint, handle, json: false));

        Assert.Contains(expectedStatus, error.Message, StringComparison.Ordinal);
    }

    // §4.5.6: the socket of an ended login opens, and its LogIn says why — a 401 told the client nothing (C10).
    [Fact]
    public async Task A_locked_players_socket_opens_and_its_login_is_refused_with_the_reason()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket009", "socketshow9");
        await using (var lockIt = host.Db.Admin.CreateCommand($"UPDATE identity.player SET status = 2 WHERE id = {player.PlayerId}"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        await using var lobby = await host.ConnectAsync("cardgame", player.Tokens.WsToken, json: false);
        await lobby.SendAsync(LogIn("Simms", player.Tokens.Signature));

        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.AccountLocked}"]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_signed_out_logins_socket_opens_and_its_login_is_refused_with_the_reason()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket006", "socketshow6");
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, null, Ct);

        await using var lobby = await host.ConnectAsync("cardgame", player.Tokens.WsToken, json: false);
        await lobby.SendAsync(LogIn("Simms", player.Tokens.Signature));

        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.SignedOut}"]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_device_back_online_after_a_sign_in_elsewhere_opens_its_socket_and_is_told_it_was_replaced()
    {
        await using var host = await HostAsync();
        var first = await host.SignUpAsync("socket010", "socketshow10");

        // V6, server side: device A offline while B signs in; A back, with the wsToken and signature it kept.
        var second = await host.Identity.SignInAsync("socket010", "secret123", IdentityHarnessClient, Ct);
        Assert.True(second.Succeeded, second.Error?.Message);
        await using var lobby = await host.ConnectAsync("cardgame", first.Tokens.WsToken, json: false);
        await lobby.SendAsync(LogIn("Simms", first.Tokens.Signature));

        Assert.Equal($"""[1,false,0,"","","{IdentityMessages.LoggedInElsewhere}"]""", (await lobby.ReceiveAsync()).ToJsonString(Unescaped));
    }

    [Fact]
    public async Task A_frame_that_cannot_be_decoded_closes_the_socket()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("socket007", "socketshow7");
        await using var lobby = await host.ConnectAsync("cardgame", player.Tokens.WsToken, json: false);

        await lobby.SendRawAsync([0xC4, 0x01, 0x00], WebSocketMessageType.Binary);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, await lobby.ReceiveCloseAsync());
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly ClientInfo IdentityHarnessClient = new("device-0001", 4, IPAddress.Loopback, "test-agent/1.0");

    private static JsonArray LogIn(string zone, string? signature) =>
        // [1, zone, "", "", {info, signature, pid, subi}] — info is a JSON STRING (GameNetworkHandler.ts:96-102).
        Frame(1, zone, "", "", new JsonObject { ["info"] = """{"username":"x"}""", ["signature"] = signature, ["pid"] = 4, ["subi"] = true });

    private static JsonArray Frame(params JsonNode?[] items)
    {
        var frame = new JsonArray();
        foreach (var item in items)
        {
            frame.Add(item);
        }

        return frame;
    }

    /// <summary>The crowd's names a virtual table's tests give it: as many as the reserve, so a few sit and a few stand at any hour.</summary>
    private const int SmallCrowdNames = 40;

    /// <summary>
    /// <paramref name="count"/> of the crowd's names (kind 3), made as production's are not — players signed up, then made the
    /// crowd's — named "{prefix}show01" on: their ids.
    /// </summary>
    private static async Task<List<long>> CrowdNamesAsync(GameHostOverDatabase host, string prefix, int count)
    {
        var ids = new List<long>(count);
        for (var i = 1; i <= count; i++)
        {
            ids.Add((await host.SignUpAsync($"{prefix}{i:00}", $"{prefix}show{i:00}")).PlayerId);
        }

        await using var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', ids)})");
        await kind.ExecuteNonQueryAsync(Ct);
        return ids;
    }

    /// <summary><paramref name="player"/> on the dual socket, logged in to its "ShakeDisk" zone.</summary>
    private static async Task<TestSocket> DualAsync(GameHostOverDatabase host, SignedIn player, bool json)
    {
        var dual = await host.ConnectAsync("dual", player.Tokens.WsToken, json);
        await dual.SendAsync(Frame(1, "ShakeDisk", "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
            ["slom"] = false,
        }));
        Assert.Equal("""[1,true]""", (await dual.ReceiveAsync()).ToJsonString());
        return dual;
    }

    /// <summary>The body of the next frame of command <paramref name="cmd"/>, the frames before it passed over.</summary>
    private static async Task<JsonObject> ReceiveUntilAsync(TestSocket socket, long cmd)
    {
        for (var frames = 0; frames < 64; frames++)
        {
            var frame = await socket.ReceiveAsync();
            if (frame.Count > 1 && frame[1] is JsonObject body && body["cmd"]?.GetValue<long>() == cmd)
            {
                return body;
            }
        }

        throw new InvalidOperationException($"No frame of cmd {cmd} among the next 64.");
    }

    /// <param name="budgetClock">
    /// The clock the players' budgets count on (<see cref="PlayerBudgets"/>), when a test must hold a budget to the
    /// request: it refills when the test moves it, not while a slow host serves the requests before.
    /// </param>
    /// <param name="services">Registrations in place of the host's own (the last registration is the one resolved).</param>
    private async Task<GameHostOverDatabase> HostAsync(
        int? sweepSeconds = null,
        TimeProvider? budgetClock = null,
        IReadOnlyDictionary<string, string>? settings = null,
        Action<IServiceCollection>? services = null) =>
        new(await fixture.CreateDatabaseAsync(), sweepSeconds, budgetClock, settings, services);

    /// <summary>The real game host on an in-memory server, a fresh database, and a clock the test moves.</summary>
    private sealed class GameHostOverDatabase : GameHostFactory
    {
        private readonly int? _sweepSeconds;
        private readonly TimeProvider? _budgetClock;
        private readonly IReadOnlyDictionary<string, string>? _settings;
        private readonly Action<IServiceCollection>? _services;
        private bool _busStarted;

        /// <param name="sweepSeconds">The game host's sweep interval, when a test needs it shorter than 30 s.</param>
        /// <param name="budgetClock">The clock of the players' budgets, when it is not the host's.</param>
        /// <param name="settings">More of the host's configuration (a shorter betting time, say).</param>
        /// <param name="services">Registrations in place of the host's own, when a setting is not configuration (Bầu Cua's schedule).</param>
        public GameHostOverDatabase(
            TestDatabase db,
            int? sweepSeconds,
            TimeProvider? budgetClock = null,
            IReadOnlyDictionary<string, string>? settings = null,
            Action<IServiceCollection>? services = null)
        {
            Db = db;
            _sweepSeconds = sweepSeconds;
            _budgetClock = budgetClock;
            _settings = settings;
            _services = services;
            Clock = new ManualClock(DateTimeOffset.UtcNow);
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
                .Build());
            Bus = new PostgresClusterBus(db.App, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(Clock), options, Bus, Clock,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        /// <summary>The bus the test's identity publishes on, as the api's would (not started unless a test needs it).</summary>
        public PostgresClusterBus Bus { get; }

        /// <summary>Starts the test's bus, and waits until the game host's own listens: an event sent earlier would be lost.</summary>
        public async Task StartBusAsync()
        {
            await Bus.StartAsync(Ct);
            _busStarted = true;
            var hostBus = Services.GetRequiredService<PostgresClusterBus>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (hostBus.Connections == 0)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        public ManualClock Clock { get; }

        public PostgresIdentityService Identity { get; }

        /// <summary>
        /// The worker's consumer of the ledger's outbox (Platform.Worker: <see cref="LedgerBalancePublisher"/> behind an
        /// <see cref="OutboxRelay"/>), publishing on the test's bus. Started bus first (<see cref="StartBusAsync"/>).
        /// </summary>
        public async Task<IAsyncDisposable> StartLedgerConsumerAsync()
        {
            var relay = new OutboxRelay(
                Db.App,
                [new LedgerBalancePublisher(Db.Ledger, Bus, Services.GetRequiredService<BalancePushPolicy>(), NullLogger<LedgerBalancePublisher>.Instance)],
                Options.Create(new OutboxRelayOptions { PollInterval = TimeSpan.FromMilliseconds(100) }),
                TimeProvider.System,
                NullLogger<OutboxRelay>.Instance);
            await relay.StartAsync(Ct);
            return new Stopping(relay);
        }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, IdentityHarnessClient), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<TestSocket> ConnectAsync(string endpoint, string? handle, bool json)
        {
            var client = Server.CreateWebSocketClient();
            var query = handle is null ? "" : "?token=" + handle;
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, $"/ws/{endpoint}{query}"), Ct);
            return new TestSocket(socket, json);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_sweepSeconds is { } seconds)
            {
                builder.UseSetting(RealtimeOptions.SweepSecondsKey, seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            foreach (var (key, value) in _settings ?? new Dictionary<string, string>())
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                if (_budgetClock is { } budgetClock)
                {
                    // In place of the host's own: the last registration is the one resolved.
                    services.AddSingleton(new PlayerBudgets(budgetClock));
                }

                _services?.Invoke(services);
            });
        }

        public override async ValueTask DisposeAsync()
        {
            if (_busStarted)
            {
                await Bus.StopAsync(CancellationToken.None);
            }

            Bus.Dispose();
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }

        /// <summary>Stopped, its connections back in the pool, before the database is dropped.</summary>
        private sealed class Stopping(OutboxRelay relay) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                await relay.StopAsync(CancellationToken.None);
                relay.Dispose();
            }
        }
    }

    /// <summary>A client socket speaking one codec, as the client does after reading ?useCardGameWSJson / ?useWSJson.</summary>
    private sealed class TestSocket(WebSocket socket, bool json) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

        public Task SendAsync(JsonArray frame) =>
            json
                ? SendRawAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text)
                : SendRawAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary);

        public Task SendRawAsync(byte[] bytes, WebSocketMessageType type) => socket.SendAsync(bytes, type, true, Ct);

        public async Task LogInAndDrainAsync(string signature)
        {
            await SendAsync(LogIn("Simms", signature));
            Assert.Equal("""[1,true]""", (await ReceiveAsync()).ToJsonString());
            await ReceiveAsync();
            await ReceiveAsync();
        }

        /// <summary>The next frame, which must come in the codec of this socket (a JSON client cannot read binary).</summary>
        public async Task<JsonArray> ReceiveAsync()
        {
            var (type, bytes) = await ReceiveMessageAsync();
            Assert.True(
                type == (json ? WebSocketMessageType.Text : WebSocketMessageType.Binary),
                $"Expected a {(json ? "text" : "binary")} frame, got {type} (close {socket.CloseStatus}: {socket.CloseStatusDescription}).");
            // What the HOST sends: not bound by the limit on what a client may send it (WireCodec.MaxNodes) — a session detail
            // holds thousands of values.
            var frame = json ? WireCodec.DecodeJson(bytes, int.MaxValue) : WireCodec.DecodeMessagePack(bytes, int.MaxValue);
            return Assert.IsType<JsonArray>(frame);
        }

        public async Task<WebSocketCloseStatus?> ReceiveCloseAsync()
        {
            var (type, _) = await ReceiveMessageAsync();
            Assert.Equal(WebSocketMessageType.Close, type);
            return socket.CloseStatus;
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }

        private async Task<(WebSocketMessageType Type, byte[] Bytes)> ReceiveMessageAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            var buffer = new byte[64 * 1024];
            var length = 0;
            while (true)
            {
                // A frame larger than the buffer (a session detail of thousands of bets): it grows, never reads into nothing.
                if (length == buffer.Length)
                {
                    Array.Resize(ref buffer, buffer.Length * 2);
                }

                var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
                length += result.Count;
                if (result.EndOfMessage || result.MessageType == WebSocketMessageType.Close)
                {
                    return (result.MessageType, buffer[..length]);
                }
            }
        }
    }
}

/// <summary>
/// A clock tests move by hand. Only "now" is faked: timers and delays still run on real time — the deadlines and budgets
/// that need timers are tested in SocketProtocolTests, on a FakeTimeProvider.
/// </summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
