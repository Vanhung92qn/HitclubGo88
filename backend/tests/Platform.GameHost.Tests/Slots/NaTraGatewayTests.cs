using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Na Tra end to end (docs/HOP-DONG-SLOT-CC30.md §2–§11) — the real game host, a real database, the socket spoken as the slot
/// GameStateManager speaks it: short commands (<c>jg</c>, <c>ng</c>, <c>fo</c>, <c>fg</c>, <c>mg</c>, <c>glt</c>) and short keys
/// (<c>tkn</c>, <c>sId</c>, <c>cId</c>, <c>bId</c>). A session's frames numbered 1, 2, 3…, a command sent again answered from its step,
/// a glt told the newest step, a session resumed at a join, the jackpots told on their channel, and the refusals' codes.
/// </summary>
public sealed class NaTraGatewayTests(PostgresFixture fixture)
{
    private const string Service = NaTraFrames.ServiceId;
    private const string JackpotNamespace = "/p-9929-jackpot";
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_joins_spins_chooses_and_plays_the_free_game_to_its_end()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra001", "natrashow1");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        var join = await JoinAsync(client, token);
        Assert.Equal("1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000", join["exD"]!["mb"]!.GetValue<string>());
        Assert.Equal("1;8,2;18,3;38,4;68,5;88", join["exD"]!["eb"]!.GetValue<string>());
        Assert.Equal("presence-9929-jackpot", join["gCN"]!.GetValue<string>());
        var pools = join["jp"]!.AsObject();
        Assert.Equal(28, pools.Count);
        Assert.Equal(500_000_000, pools["9929_5_GRAND"]!.GetValue<long>());
        Assert.Equal(5_000, pools["9929_1_MINI"]!.GetValue<long>());
        Assert.Null(join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]);

        // A paid spin laid by an operator's order: six Scatters or more, the option opens.
        await host.OrderAsync(player.PlayerId, NaTraOrders.FreeOption);
        var spin = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        Assert.Equal((1, 1, "F", "55"), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["isF"]!.GetValue<string>(), spin["bId"]!.GetValue<string>()));
        Assert.Equal([1, 2], spin["fso"]!.AsArray().Select(option => option!.GetValue<int>()));
        var session = spin["id"]!.GetValue<string>();
        Assert.Equal(player.PlayerId.ToString(CultureInfo.InvariantCulture), spin["uId"]!.GetValue<string>());
        Assert.Equal(Service, spin["sId"]!.GetValue<string>());

        var chosen = await StepAsync(client, token, "fo", new JsonObject { ["opt"] = 1 });
        Assert.Equal((2, 3, 1, session), (chosen["v"]!.GetValue<int>(), chosen["s"]!.GetValue<int>(), chosen["opt"]!.GetValue<int>(), chosen["id"]!.GetValue<string>()));
        Assert.Equal(8, chosen["fRe"]!.GetValue<int>());

        // Every free spin to the end, one version each; the last tells the session finished.
        var version = 2;
        JsonObject last;
        string lastCommand;
        do
        {
            lastCommand = NewCommand();
            last = await StepAsync(client, token, "fg", [], lastCommand);
            Assert.Equal(++version, last["v"]!.GetValue<int>());
            Assert.Equal(session, last["id"]!.GetValue<string>());
            Assert.Equal(2, last["s"]!.GetValue<int>());
        }
        while (last["isF"]!.GetValue<string>() == "F");

        var won = last["wat"]?.GetValue<long>() ?? 0;
        Assert.Equal(Grant - 220_000 + won, await BalanceAsync(host, player.PlayerId));

        // The last spin sent again is answered from its step; a glt tells the newest step under its command.
        var again = await StepAsync(client, token, "fg", [], lastCommand);
        Assert.True(JsonNode.DeepEquals(Without(last, "id"), Without(again, "id")));
        Assert.Equal(Grant - 220_000 + won, await BalanceAsync(host, player.PlayerId));
        await client.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = player.PlayerId.ToString(CultureInfo.InvariantCulture), ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await client.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(lastCommand, pushed["cIdt"]!.GetValue<string>());
        Assert.Equal(version, pushed["v"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_session_left_open_is_resumed_at_the_next_join()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra002", "natrashow2");
        var token = player.Tokens.AccessToken;
        await using (var first = await host.ConnectAsync(token))
        {
            await JoinAsync(first, token);
            await host.OrderAsync(player.PlayerId, NaTraOrders.JackpotPick, tier: 1);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "35" });
            Assert.Equal(1, spin["bg"]!.GetValue<int>());
            await StepAsync(first, token, "mg", new JsonObject { ["cOp"] = 7 });
        }

        await using var second = await host.ConnectAsync(token);
        var join = await JoinAsync(second, token);
        var resumed = join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!.AsObject();
        Assert.Equal(("F", 2, "35"), (resumed["isF"]!.GetValue<string>(), resumed["v"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(1, resumed["bRe"]!.GetValue<int>());
        Assert.Equal(14, resumed["bpRe"]!.GetValue<int>());
        Assert.NotEqual(0, resumed["bMx"]!.AsArray()[7]!.GetValue<int>());
        Assert.Equal(15, resumed["nMx"]!.AsArray().Count);

        // The client resumes the pick where it was: the next pick is version 3.
        var pick = await StepAsync(second, token, "mg", new JsonObject { ["cOp"] = 3 });
        Assert.Equal(3, pick["v"]!.GetValue<int>());
    }

    [Fact]
    public async Task The_jackpots_moved_by_a_spin_are_told_on_their_channel()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra003", "natrashow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(JackpotNamespace);

        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        // The pump may tell the pools as they stood before the spin first: the one awaited is the one after it.
        var told = await client.NextAsync(m => m.Event == "jud" && m.Namespace == JackpotNamespace && m.Data["9929_5_MINI"]?.GetValue<long>() == 500_000 + 1_100, Ct);
        Assert.Equal(500_000 + 1_100, told.Data["9929_5_MINI"]!.GetValue<long>());
        Assert.Equal(500_000_000 + 440, told.Data["9929_5_GRAND"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_spin_refused_as_maintenance()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("natra004", "natrashow4");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        await JoinAsync(client, token);
        Assert.Equal("0029", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "55" }));
        Assert.Equal("0007", await RefusedAsync(client, token, "fg", []));
        Assert.Equal("0029", await RefusedAsync(client, token, "ngt", new JsonObject { ["bId"] = "55" }));
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
    }

    [Fact]
    public async Task Trial_play_answers_the_recorded_sessions_over_the_socket_and_writes_nothing()
    {
        // The trial's draws: the recorded sessions', in order — so each answer must be the old server's (NaTraTrialTests).
        await using var host = await HostAsync(open: true, trialDraws: [.. NaTraRecording.Steps().SelectMany(step => step.Draws)]);
        var player = await host.SignUpAsync("natra006", "natrashow6");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        var written = await WrittenAsync(host, player.PlayerId);
        Assert.Equal((0L, 0L), (written.Sessions, written.Steps));
        Assert.True(written.Entries > 0, "the sign-up grant's entry is the player's");

        var framed = 0;
        JsonObject last = [];
        RecordedStep? lastStep = null;
        foreach (var recorded in NaTraRecording.Steps())
        {
            // At the client's pace, about: a request is two messages, and a socket earns one every 100 ms past a burst of 60
            // (Cc30Connection.MessageBurst) — the client steps once its reels stop, turbo off in trial play (UIManager.ts:449).
            await Task.Delay(200, Ct);
            var (eventName, data) = recorded.Command switch
            {
                PlayCommand.NormalSpin => ("ngt", new JsonObject { ["bId"] = recorded.BetId }),
                PlayCommand.FreeSpinOption => ("fot", new JsonObject { ["opt"] = recorded.Argument }),
                PlayCommand.FreeSpin => ("fgt", []),
                _ => ("mgt", new JsonObject { ["cOp"] = recorded.Argument }),
            };
            last = await StepAsync(client, token, eventName, data, recorded.CommandId);
            NaTraRecording.AssertFramed(recorded.Frame, last, $"session {recorded.Session} frame {recorded.At + 1}", trial: true, userId);
            lastStep = recorded;
            framed++;
        }

        Assert.Equal(28, framed);

        // The last command sent again: answered as it was. Then trial play left: "left", and its session gone with it.
        Assert.True(JsonNode.DeepEquals(last, await StepAsync(client, token, "fgt", [], lastStep!.CommandId)));
        var leave = NewCommand();
        await client.RequestAsync("lgt", new JsonObject { ["tkn"] = token, ["sId"] = Service, ["cId"] = leave });
        var left = (await client.NextAsync(m => m.Event == "lgtr", Ct)).Data;
        Assert.Equal((leave, "0"), (left["cId"]!.GetValue<string>(), left["status"]!.GetValue<string>()));
        Assert.Equal("0007", await RefusedAsync(client, token, "fgt", []));

        // Nothing written by trial play — and the same count sees a paid spin's session and step.
        Assert.Equal(written, await WrittenAsync(host, player.PlayerId));
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        var paid = await WrittenAsync(host, player.PlayerId);
        Assert.Equal((1L, 1L), (paid.Sessions, paid.Steps));
    }

    [Fact]
    public async Task A_spin_the_wallet_cannot_cover_is_refused_as_no_money_and_an_unknown_bet_as_a_system_error()
    {
        // 100 to start: below the cheapest spin, 25 a coin for 8 coins.
        await using var host = await HostAsync(open: true, grant: 100);
        var player = await host.SignUpAsync("natra005", "natrashow5");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        await JoinAsync(client, token);
        Assert.Equal("0001", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "11" }));
        Assert.Equal("9999", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "18" }));
        Assert.Equal(100, await BalanceAsync(host, player.PlayerId));
    }

    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        var command = NewCommand();
        await client.RequestAsync("jg", new JsonObject { ["c"] = "", ["env"] = 1, ["eId"] = "0", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var join = (await client.NextAsync(m => m.Event == "client-join-game-result", Ct)).Data;
        Assert.Equal(command, join["cId"]!.GetValue<string>());
        return join;
    }

    /// <summary>A command as the slot client sends it, and its <c>state-updated</c>, which must name it.</summary>
    private static async Task<JsonObject> StepAsync(Cc30Client client, string token, string eventName, JsonObject data, string? command = null)
    {
        command ??= NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var message = await client.NextAsync(m => m.Event is "state-updated" or "error-pushed", Ct);
        Assert.True(message.Event == "state-updated", $"{eventName} was refused: {message.Payload.ToJsonString()}");
        Assert.Equal(command, message.Data["cId"]!.GetValue<string>());
        return message.Data;
    }

    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var command = NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal(command, refused["cId"]!.GetValue<string>());
        return refused["cd"]!.GetValue<string>();
    }

    private static string NewCommand() => "9929---" + Guid.NewGuid().ToString("D");

    private static JsonObject Without(JsonObject frame, string key)
    {
        var copy = frame.DeepClone().AsObject();
        copy.Remove(key);
        return copy;
    }

    private static async Task<long> BalanceAsync(NaTraHost host, long playerId) =>
        await host.Db.ScalarAsync<long>($"SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = {playerId}");

    /// <summary>What the player has in the family's tables and the ledger: sessions, steps, and entries of their accounts.</summary>
    private static async Task<(long Sessions, long Steps, long Entries)> WrittenAsync(NaTraHost host, long playerId) =>
        (await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE player_id = {playerId}"),
         await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE player_id = {playerId}"),
         await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.owner_id = {playerId}"));

    private async Task<NaTraHost> HostAsync(bool open, long grant = Grant, int[]? trialDraws = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(NaTraGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new NaTraHost(db, grant, trialDraws is null ? null : new Exactly(trialDraws));
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class NaTraHost : WebApplicationFactory<Program>
    {
        private readonly IRandomSource? _trialRandom;

        public NaTraHost(TestDatabase db, long grant, IRandomSource? trialRandom)
        {
            Db = db;
            _trialRandom = trialRandom;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = grant.ToString(CultureInfo.InvariantCulture) })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-natra", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&sv=v5&env=portal&games=all&ssid={Uri.EscapeDataString(token)}&EIO=3&transport=websocket&t=x";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        /// <summary>An operator's order for the player's next paid spin, written as the admin host writes it.</summary>
        public async Task OrderAsync(long playerId, short kind, short? tier = null)
        {
            await using var command = Db.Admin.CreateCommand(
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({NaTraGame.Gid}, {playerId}, {kind}, {(tier is { } t ? t.ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            if (_trialRandom is { } random)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(new Cc30SlotTrialRandom(random)));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
