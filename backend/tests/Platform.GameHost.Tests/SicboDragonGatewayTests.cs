using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo.Dragon;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo.Dragon;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Dragon (2407) end to end on a generation-B portal's game host — the real host on its one cc30 socket path, a real database, the
/// socket spoken as the Ktek bundle 3998 speaks it (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md): the lobby and its one public table, the join by
/// id and the quick join, the catch-up, a bet and its resend, the table's and the player's frames through a whole round, the settlement
/// against the ledger, the chat, and the leave.
/// </summary>
public sealed class SicboDragonGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = SicboVariants.DragonGameId;

    private const string PortalName = "go88";

    /// <summary>A round of 9.5 s: the live phases, shortened — betting kept long enough for a slow host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        declaredBetting: TimeSpan.FromSeconds(7),
        locked: TimeSpan.FromMilliseconds(500),
        declaredLocked: TimeSpan.FromSeconds(1),
        reveal: TimeSpan.FromSeconds(1),
        revealWithBonus: TimeSpan.FromSeconds(1.5),
        finish: TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round: the lobby's one public row, the table by that row's id, a bet on Tài, the same command sent again (taken once),
    /// a second command raising the TOTAL on the gate, the finish with the result and the money, and the leave.
    /// </summary>
    [Fact]
    public async Task A_round_at_the_public_table_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sbd2407a", "rongmot");
        await using var seat = await host.SeatAsync(player);
        var me = seat.UserId;
        var tableId = SicboDragonWire.TableId(1);

        // The lobby (GS:346-381): the player as it shows them, and ONE public row — id, stake, the most on a gate, its seats, the people
        // at it. A socket that has not joined a table is told no tableId.
        var joined = await seat.JoinGameAsync("j");
        var mdu = joined["extendData"]!["mdu"]!;
        Assert.Equal((me, "rongmot", Grant), (Str(mdu["eui"]), Str(mdu["dn"]), mdu["mn"]!.GetValue<long>()));
        Assert.Null(joined["extendData"]!["tableId"]);
        var row = Assert.Single(Str(joined[SicboDragonWire.ServiceId]!["tlc"]).Split(',')).Split(':');
        Assert.Equal(
            (tableId, "1000", SicboDragonSession.MostOnAGate(SicboVariants.Dragon).ToString(CultureInfo.InvariantCulture), "7"),
            (row[0], row[1], row[2], row[3]));
        Assert.True(int.Parse(row[4], CultureInfo.InvariantCulture) >= 0);

        // The table's channel, then the table by the row's id (GS:1091-1108): the table frame under its id, the player's under the user's.
        await seat.Raw.OpenChannelAsync(SicboDragonWire.NamespaceOf(SicboDragonWire.TableChannel(tableId)));
        await seat.RequestAsync(SicboDragonWire.JoinTableWithId, "t-1", new JsonObject { ["tableId"] = tableId });
        var sat = (await seat.NextAsync(m => m.Event == SicboDragonWire.JoinTableResult)).Data;
        Assert.Equal((tableId, "t-1"), (Str(sat["groupId"]), Str(sat["commandId"])));
        var table = sat[tableId]!.AsObject();
        var mine = sat[me]!.AsObject();
        Assert.Equal((tableId, Grant), (Str(table["tableId"]), mine["mn"]!.GetValue<long>()));
        Assert.Equal(Str(table["gn"]), Str(mine["gn"]));
        Assert.Equal(52, Str(table["mxa"]).Split(',').Length);
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000", Str(table["rob"]));
        Assert.Matches("^[0-9a-f]{32}$", Str(table["md5"]));
        Assert.Null(table["keyR"]);

        // A bet on Tài (gate 3), whole coins, naming the round: answered with the player's own frame carrying the command.
        var betting = await seat.TableAsync(frame => Phase(frame) == (int)SicboPhase.Betting);
        var gn = Str(betting["gn"]);
        await seat.BetAsync("b-1", gn, 3, 5_000);
        // 🔴 bds is in HUNDREDTHS of a coin (GS:1282-1302 reads it back as 100 × parseInt), while betAmount above is whole coins.
        var took = await seat.AnswerAsync("b-1");
        Assert.Equal("3:50", Str(took["bds"]));
        Assert.Equal(Grant - 5_000, await host.BalanceAsync(player.PlayerId));

        // The same command again — the client resends what it had no answer for: answered, and taken once.
        await seat.BetAsync("b-1", gn, 3, 5_000);
        Assert.Equal("3:50", Str((await seat.AnswerAsync("b-1"))["bds"]));
        Assert.Equal(Grant - 5_000, await host.BalanceAsync(player.PlayerId));

        // 🔴 betAmount is the player's TOTAL on the gate for the round (betting-gate-3998.js:127-130), not what is added: 8,000 on a gate
        // holding 5,000 takes 3,000 more.
        await seat.BetAsync("b-2", gn, 3, 8_000);
        Assert.Equal("3:80", Str((await seat.AnswerAsync("b-2"))["bds"]));
        Assert.Equal(Grant - 8_000, await host.BalanceAsync(player.PlayerId));

        // The table shows the stake on the gate and the player at it.
        var withBet = await seat.TableAsync(frame => Str(frame["gn"]) == gn && frame["bds"] is not null && Str(frame["bds"]).Contains("3:80", StringComparison.Ordinal));
        Assert.Contains("3:80", Str(withBet["bds"]), StringComparison.Ordinal);
        Assert.Contains(me, Str(withBet["ps"]), StringComparison.Ordinal);
        Assert.True(withBet["cps"]!.GetValue<int>() >= 1);

        // The result, on the table's frame: the commitment opens — its keyR is the dice in brackets and its key carries the separator, so
        // keyR + key is the string that was hashed (contract §7.2-7.3).
        var shown = await seat.TableAsync(frame => Str(frame["gn"]) == gn && frame["keyR"] is not null);
        var dice = Str(shown["dr"]).Split(':')[0].Split(',').Select(face => int.Parse(face, CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(3, dice.Length);
        Assert.All(dice, face => Assert.InRange(face, 1, 6));
        Assert.Equal($"[{dice[0]}-{dice[1]}-{dice[2]}]", Str(shown["keyR"]));
        Assert.StartsWith("|", Str(shown["key"]), StringComparison.Ordinal);
        Assert.Equal(Commitment.Md5Of(Str(shown["keyR"]), Str(shown["key"])[1..]), Str(shown["md5"]));

        // The finish, on the player's own frame (GS:671-697): the gates that won, and the wallet the ledger holds.
        var won = Gates.Winning(new Dice(dice[0], dice[1], dice[2]));
        var finish = await seat.StateAsync(frame => Str(frame["gn"]) == gn && Phase(frame) == (int)SicboPhase.Finish && frame["dr"] is not null);
        Assert.Equal(Str(shown["dr"]), Str(finish["dr"]));
        Assert.Equal(won.Order(), Str(finish["gwrs"]).Split(',').Select(gate => int.Parse(gate, CultureInfo.InvariantCulture)).Order());
        var paid = await host.BalanceAsync(player.PlayerId);
        // 🔴 The wallet on this frame is the one the client then believes (gameState3998.js:365-366): the ledger's, after the
        // round was paid, not the table's copy from before it.
        Assert.Equal(paid, finish["mn"]!.GetValue<long>());
        if (won.Contains(3))
        {
            // What came back on the gate is on the frame, in hundredths, and it is what the ledger paid.
            Assert.StartsWith("3:", Str(finish["brs"]), StringComparison.Ordinal);
            var returned = (long)(decimal.Parse(Str(finish["brs"]).Split(':')[1], CultureInfo.InvariantCulture) * 100);
            Assert.True(returned > 8_000, $"Tài won and only {returned} came back");
            Assert.Equal(Grant - 8_000 + returned, paid);
        }
        else
        {
            Assert.Equal(Grant - 8_000, paid);
            Assert.Null(finish["brs"]);
        }

        // The leave: its answer is not empty, and the lobby's row holds the table again.
        await seat.RequestAsync(SicboDragonWire.LeaveTable, "l-1");
        var left = (await seat.NextAsync(m => m.Event == SicboDragonWire.LeaveTableResult)).Data;
        Assert.Equal((SicboDragonWire.ServiceId, "l-1"), (Str(left["serviceId"]), Str(left["commandId"])));
    }

    /// <summary>
    /// The catch-up and the chat: a <c>glt</c> in the lobby answers the room, one at the table answers the player's own frame naming the
    /// table in <c>tbId</c>; a line is pushed to the table's channel and kept for the history.
    /// </summary>
    [Fact]
    public async Task A_catch_up_answers_the_room_or_the_table_and_a_line_is_told_and_kept()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sbd2407b", "ronghai");
        await using var seat = await host.SeatAsync(player);
        var me = seat.UserId;
        var tableId = SicboDragonWire.TableId(1);

        await seat.JoinGameAsync("j");

        // In the lobby: the room under the service id, no table frame (GS:832-867).
        await seat.RequestAsync(SicboDragonWire.LatestState, "g-1");
        var lobby = (await seat.NextAsync(m => m.Event == SicboDragonWire.MultiState)).Data;
        Assert.Equal("g-1", Str(lobby["commandId"]));
        Assert.NotNull(lobby[SicboDragonWire.ServiceId]!["tlc"]);
        Assert.Null(lobby[tableId]);

        // The quick join names no table: this server has one, and both joins reach it (RV:150-153).
        await seat.Raw.OpenChannelAsync(SicboDragonWire.NamespaceOf(SicboDragonWire.TableChannel(tableId)));
        await seat.RequestAsync(SicboDragonWire.QuickJoinTable, "q-1");
        var sat = (await seat.NextAsync(m => m.Event == SicboDragonWire.JoinTableResult)).Data;
        Assert.Equal(tableId, Str(sat["groupId"]));

        // At the table: the player's own frame, whose tbId names the table frame beside it.
        await seat.RequestAsync(SicboDragonWire.LatestState, "g-2");
        var at = (await seat.NextAsync(m => m.Event == SicboDragonWire.MultiState)).Data;
        Assert.Equal((tableId, tableId), (Str(at[me]!["tbId"]), Str(at[tableId]!["tableId"])));
        Assert.Null(at[me]!["tableId"]);

        // A line of the player's own, under its own id: pushed to the table's channel, then read back from the history.
        await seat.ChatAsync(me + Cc30Wire.ChatIdSeparator + "chào cả nhà");
        var told = (await seat.NextAsync(m => m.Event == SicboDragonWire.ChatMessage)).Data;
        Assert.Equal(("ronghai", me + Cc30Wire.ChatIdSeparator + "chào cả nhà", tableId), (Str(told["senderName"]), Str(told["content"]), Str(told["groupId"])));

        await seat.RequestAsync(SicboDragonWire.ReadChat, "c-1", serviceId: Cc30Wire.ChatServiceId);
        var history = (await seat.NextAsync(m => m.Event == SicboDragonWire.ChatHistory)).Data;
        Assert.Equal((tableId, SicboDragonWire.ServiceId), (Str(history["groupId"]), Str(history["serviceId"])));
        var kept = Assert.Single(history["listMessageChat"]!.AsArray());
        Assert.Equal(me + Cc30Wire.ChatIdSeparator + "chào cả nhà", Str(kept!["content"]));
    }

    private static string Str(JsonNode? node) => node!.GetValue<string>();

    private static int Phase(JsonObject frame) => frame["cs"]!.GetValue<int>();

    /// <summary>A pushed frame's body: <c>state-updated</c> is nested, the body under its key and a second <c>data</c> (GS:537-559, 762-800).</summary>
    private static JsonObject? Nested(Cc30Message message, string channel, string key) =>
        message.Event == SicboDragonWire.StateUpdated && message.Channel == channel
        && message.Payload is JsonObject data && data[key] is JsonObject holder && holder["data"] is JsonObject body
            ? body
            : null;

    private static JsonObject? PlayerOf(Cc30Message message) => Nested(message, Cc30Wire.Private, SicboDragonWire.ServiceId);

    private static JsonObject? TableOf(Cc30Message message) => Nested(message, Cc30Wire.Presence, SicboDragonWire.TableId(1));

    private static bool IsError(Cc30Message message, string commandId) =>
        message.Event == SicboDragonWire.Error && message.Payload is JsonArray { Count: > 0 } errors
        && errors[errors.Count - 1]?["commandId"] is JsonValue named && named.GetValue<string>() == commandId;

    private async Task<DragonHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new DragonHost(db);
    }

    /// <summary>A socket as the bundle holds it: its requests name service 3998 and carry the token, and every frame it is sent is kept.</summary>
    private sealed class Seat(Cc30Client client, string token, string userId) : IAsyncDisposable
    {
        private static readonly TimeSpan Longest = TimeSpan.FromSeconds(120);

        public Cc30Client Raw => client;

        public string UserId => userId;

        public Task RequestAsync(string eventName, string commandId, JsonObject? data = null, string? serviceId = null)
        {
            var request = data ?? new JsonObject();
            request["serviceId"] = serviceId ?? SicboDragonWire.ServiceId;
            if (serviceId == Cc30Wire.ChatServiceId)
            {
                request["chatServiceId"] = SicboDragonWire.ServiceId;
            }

            request["token"] = token;
            request["commandId"] = commandId;
            return client.RequestAsync(eventName, request);
        }

        /// <summary>A bet as the bundle sends one (GS:1208-1246): the gate and the player's TOTAL on it, whole coins.</summary>
        public Task BetAsync(string commandId, string gn, int gate, long total) => RequestAsync(
            SicboDragonWire.Bet,
            commandId,
            new JsonObject
            {
                ["gn"] = gn,
                ["skin"] = 0,
                ["bettingDetails"] = new JsonArray(new JsonObject { ["type"] = gate, ["betAmount"] = total }),
            });

        /// <summary>A chat line, under the chat service and naming the game (Cc30Session: chatServiceId says whose).</summary>
        public Task ChatAsync(string content) => RequestAsync(
            SicboDragonWire.SendChat, "chat-" + Guid.NewGuid().ToString("N"), new JsonObject { ["content"] = content }, Cc30Wire.ChatServiceId);

        /// <summary>Joins the game, asked again while the host has no round to show yet (it answers 0099 then).</summary>
        public async Task<JsonObject> JoinGameAsync(string commandId)
        {
            var last = "none";
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var id = commandId + "-" + attempt.ToString(CultureInfo.InvariantCulture);
                await RequestAsync(SicboDragonWire.JoinGame, id, new JsonObject { ["env"] = 1, ["lang"] = "vi" });
                var answer = await NextAsync(m => m.Event == SicboDragonWire.JoinGameResult || IsError(m, id));
                if (answer.Event == SicboDragonWire.JoinGameResult)
                {
                    Assert.Equal(id, answer.Data["commandId"]!.GetValue<string>());
                    return answer.Data;
                }

                last = answer.Payload.ToJsonString();
                await Task.Delay(200, Ct);
            }

            throw new InvalidOperationException("The table never opened; the last answer was " + last);
        }

        public Task<Cc30Message> NextAsync(Func<Cc30Message, bool> match) => client.NextAsync(match, Ct);

        /// <summary>The next player frame that matches — each read on its own wait, as a round takes longer than one.</summary>
        public Task<JsonObject> StateAsync(Func<JsonObject, bool> match) => FrameAsync(PlayerOf, match);

        /// <summary>The next table frame that matches.</summary>
        public Task<JsonObject> TableAsync(Func<JsonObject, bool> match) => FrameAsync(TableOf, match);

        /// <summary>A command's answer: the player frame naming it. An error naming it fails the test.</summary>
        public async Task<JsonObject> AnswerAsync(string commandId)
        {
            var message = await NextAsync(m =>
                (PlayerOf(m) is { } frame && frame["commandId"] is JsonValue named && named.GetValue<string>() == commandId)
                || IsError(m, commandId));
            Assert.True(message.Event == SicboDragonWire.StateUpdated, $"{commandId} was refused: {message.Payload.ToJsonString()}");
            return PlayerOf(message)!;
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();

        private async Task<JsonObject> FrameAsync(Func<Cc30Message, JsonObject?> of, Func<JsonObject, bool> match)
        {
            var started = Stopwatch.GetTimestamp();
            while (true)
            {
                var frame = of(await NextAsync(message => of(message) is not null))!;
                if (match(frame))
                {
                    return frame;
                }

                Assert.True(Stopwatch.GetElapsedTime(started) < Longest, "No frame matched in " + Longest);
            }
        }
    }

    /// <summary>The real game host of a generation-B portal on an in-memory server and a fresh database, Dragon on the short schedule.</summary>
    private sealed class DragonHost : GameHostFactory
    {
        public DragonHost(TestDatabase db)
        {
            Db = db;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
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
            var result = await Identity.SignUpAsync(
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-sbd2407", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        /// <summary>A socket opened as the Ktek bundle opens it, with the socket signature its lobby wrote.</summary>
        public async Task<Seat> SeatAsync(SignedIn player)
        {
            var token = player.Tokens.Signature;
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&stkn=&sv=v5&env=portal&games=all&ssid=x&EIO=3&transport=websocket";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return new Seat(cc30, token, player.PlayerId.ToString(CultureInfo.InvariantCulture));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(Portal.ConfigurationKey, PortalName);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(PortalName));

                // The version's values with the short schedule: registered after the hosting's, so this is the one its parts read.
                services.AddKeyedSingleton(GameId, SicboVariants.Dragon with { Schedule = Short });
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
