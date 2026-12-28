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
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.Sicbo.Super;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo.Super;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Super (3407) end to end on a generation-B portal's game host — the real host on its one cc30 socket path, a real
/// database, the socket spoken as bundle ktek_rng_3932 speaks it (docs/cong/go88/HOP-DONG-SICBO-SUPER.md): the join that is the
/// join of its one table, the catch-up on a new socket, a bet and its resend, the table's and the player's frames through a
/// whole round, the settlement against the ledger, the chat, and the leave. Unlike Dragon's bundle this one speaks the SHORT
/// key dialect, so every frame is its own event (nlr, tsu, tbr, cbr, pse, pfe, psu) and nothing is nested under state-updated.
/// </summary>
public sealed class SicboSuperGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = SicboVariants.SuperGameId;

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
    /// One player's round: the join's three keys, a bet on Tài, the same command again (taken once), a second command raising
    /// the TOTAL on the gate, the table's money, the reveal with its commitment, the finish with the ledger's wallet, the leave.
    /// </summary>
    [Fact]
    public async Task A_round_at_the_public_table_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sbs3407a", "sieutoc1");
        await host.PickAvatarAsync(player.PlayerId, "Avatar41");
        await using var seat = await host.SeatAsync(player);
        var me = seat.UserId;

        // 🔴 BGS:505-520 panics unless the answer holds extendData's table id, the row under the user and the table under the
        // table id. This bundle has no table lobby: in is the table at once.
        var joined = await seat.JoinGameAsync("j");
        Assert.Equal(SicboSuperWire.TableId, Str(joined["userInfo"]!["tableId"]));
        var mdu = joined["userInfo"]!["mdu"]!;
        Assert.Equal((me, "sieutoc1", "Avatar41"), (Str(mdu["eui"]), Str(mdu["dn"]), Str(mdu["av"])));
        Assert.Equal(Grant, mdu["mn"]!.GetValue<long>());
        Assert.Equal(0, mdu["env"]!.GetValue<int>());
        var table = joined[SicboSuperWire.TableId]!.AsObject();
        var mine = joined[me]!.AsObject();
        Assert.Equal(SicboSuperWire.RoomChannel, Str(joined["gc"]));

        // The money on the wire is WHOLE coins and the client is told so: GS:168-177 forces both multipliers to 1 anyway.
        Assert.Equal((1, 1), (table["tableAmountMultiplier"]!.GetValue<int>(), table["playerAmountMultiplier"]!.GetValue<int>()));
        Assert.Equal(Grant, mine["mn"]!.GetValue<long>());
        Assert.Equal(52, Str(table["mxa"]).Split(',').Length);
        Assert.Equal("1.0.0", Str(table["gv"]));
        Assert.Matches("^[0-9a-f]{32}$", Str(table["md5"]));
        Assert.Null(table["keyR"]);

        // 🔴 pi has SEVEN fields with a zero where uenv is read, or the client draws a lobby menu with no way out (§6.2).
        var pi = Str(mine["pi"]).Split(':');
        Assert.Equal(7, pi.Length);
        Assert.Equal([me, "sieutoc1", "Avatar41"], pi[..3]);
        Assert.Equal("0", pi[4]);

        await seat.Raw.OpenChannelAsync(SicboSuperWire.TableNamespace);
        var betting = await seat.NextDataAsync(m => m.Event == SicboSuperWire.TableState && Phase(m.Data) == (int)SicboPhase.Betting);
        var gn = Str(betting["gn"]);

        // A bet on Tài (gate 3), whole coins, naming the round: answered with the player's own row carrying the command.
        await seat.BetAsync("b-1", gn, 3, 5_000);
        var took = await seat.AnswerAsync("b-1");
        Assert.Equal("3:5000", Str(took["pbds"]));
        Assert.Equal(5_000, took["ttbam"]!.GetValue<long>());
        Assert.Equal(Grant - 5_000, await host.BalanceAsync(player.PlayerId));

        // 🔴 The same request again, under its own number — the client resends what it is still holding in remains
        // (TBL:823/835). The answer it missed went out already, so the host leaves the copy to that one and sends NOTHING
        // back: the next cbr is the next command's, and the money moved once.
        await seat.BetAsync("b-1", gn, 3, 5_000);

        // 🔴 betAmount is the player's TOTAL on the gate for the round (bt-betting-gate3932.js:151-154), not what is added:
        // 8,000 on a gate holding 5,000 takes 3,000 more.
        await seat.BetAsync("b-2", gn, 3, 8_000, index: 2);
        Assert.Equal("3:8000", Str((await seat.AnswerAsync("b-2", never: "b-1"))["pbds"]));
        Assert.Equal(Grant - 8_000, await host.BalanceAsync(player.PlayerId));

        // The table's money, on tbr while bets are taken or on the lock's tsu at the latest; the seat is shown with it.
        var totals = await seat.NextDataAsync(m =>
            (m.Event == SicboSuperWire.TableBetting || (m.Event == SicboSuperWire.TableState && Phase(m.Data) == (int)SicboPhase.EndBetting))
            && Str(m.Data["gn"]) == gn && m.Data["tbds"] is not null && Str(m.Data["tbds"]).Contains("3:8000", StringComparison.Ordinal));
        Assert.Contains("3:8000", Str(totals["tbds"]), StringComparison.Ordinal);
        Assert.Contains(me + ":sieutoc1:Avatar41:", Str(totals["ps"]), StringComparison.Ordinal);

        // The reveal is PRIVATE here (pse), never on the table's channel: the dice, the gates they won, the commitment's
        // three fields, spliced at 0 so what the player copies is the string the family hashed.
        var shown = await seat.NextDataAsync(m => m.Event == SicboSuperWire.ShowResult && Str(m.Data["gn"]) == gn);
        var faces = Str(shown["dr"]).Split(':')[0].Split(',').Select(face => int.Parse(face, CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(3, faces.Length);
        Assert.All(faces, face => Assert.InRange(face, 1, 6));
        var dice = new Dice(faces[0], faces[1], faces[2]);
        Assert.Equal(faces.Sum(), int.Parse(Str(shown["dr"]).Split(':')[1], CultureInfo.InvariantCulture));
        Assert.Equal(Commitment.KeyROf(dice), Str(shown["keyR"]));
        Assert.Equal(0, shown["keyI"]!.GetValue<int>());
        Assert.StartsWith("|", Str(shown["key"]), StringComparison.Ordinal);
        // 🔴 Against the commitment of THIS round, which rode its own opening frame — not the join's, which committed the
        // round that was open when the socket came in, a round that is already paid by now.
        Assert.Matches("^[0-9a-f]{32}$", Str(betting["md5"]));
        Assert.Equal(Str(betting["md5"]), Commitment.Md5Of(Str(shown["keyR"]), Str(shown["key"])[1..]));

        // The finish (pfe): the winning gates, the win table, and the wallet the ledger holds after the round was paid.
        var won = Gates.Winning(dice);
        var finish = await seat.NextDataAsync(m => m.Event == SicboSuperWire.Finish && Str(m.Data["gn"]) == gn);
        Assert.Equal(Str(shown["dr"]), Str(finish["dr"]));
        Assert.Equal(won.Order(), Str(finish["gwrs"]).Split(',').Select(gate => int.Parse(gate, CultureInfo.InvariantCulture)).Order());
        var paid = await host.BalanceAsync(player.PlayerId);

        // 🔴 A pfe does NOT repeat the player's row (SicboSuperNarrator.PlayerFrame): the client reads pi / pbds / mn
        // only where they are there (GameWriter3932.js:1416-1433), and the wallet it draws comes on its own event after the
        // settlement commits. So the money the ledger holds is proven against THAT, not against the pfe.
        Assert.Null(finish["mn"]);
        var wallet = await seat.NextDataAsync(m => m.Event == Cc30Wire.WalletUpdated && m.Data["amount"]!.GetValue<long>() == paid);
        Assert.Equal(paid, wallet["availableAmount"]!.GetValue<long>());
        if (won.Contains(3))
        {
            // brs is "gate:net:typeWin": the NET on my own winning box, and wam the gross the ledger paid.
            var brs = Str(finish["brs"]).Split(':');
            Assert.Equal("3", brs[0]);
            Assert.Equal("0", brs[2]);
            var gross = finish["wam"]!.GetValue<long>();
            Assert.True(gross > 8_000, $"Tài won and only {gross} came back");
            Assert.Equal(gross - 8_000, long.Parse(brs[1], CultureInfo.InvariantCulture));
            Assert.Equal(Grant - 8_000 + gross, paid);
        }
        else
        {
            Assert.Equal(Grant - 8_000, paid);
            Assert.Equal(string.Empty, Str(finish["brs"]));
            Assert.Equal(0, finish["wam"]!.GetValue<long>());
        }

        // 🔴 The leave is out of the GAME, to the portal's lobby: on a leave-table result this client would join again.
        await seat.RequestAsync(SicboSuperWire.LeaveTable, "l-1");
        var left = await seat.NextAsync(m => m.Event is SicboSuperWire.LeaveGameResult or SicboSuperWire.LeaveTableResult);
        Assert.Equal(SicboSuperWire.LeaveGameResult, left.Event);
        // 🔴 The leave's answer names the command in cId, as every answer of this dialect does: TBL:920-936 waits for
        // "lg" with e.data.cId equal to the id it sent (:927).
        Assert.Equal((SicboSuperWire.ServiceId, "l-1"), (Str(left.Data["serviceId"]), Str(left.Data["cId"])));
        Assert.Equal(SicboSuperWire.RoomChannel, Str(left.Data["gc"]));
    }

    /// <summary>
    /// The catch-up and the chat: a reconnected client asks on a new socket that has joined nothing and is at the table — its
    /// own row names it in <c>tbId</c> —; a line of its own then reaches the table's channel and is kept for the history.
    /// </summary>
    [Fact]
    public async Task A_catch_up_on_a_new_socket_is_at_the_table_and_a_line_is_told_and_kept()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sbs3407b", "sieutoc2");
        await using (var dropped = await host.SeatAsync(player))
        {
            await dropped.JoinGameAsync("j");
        }

        // The connection dropped: the client reconnects and asks for the latest state, never for the game again.
        await using var seat = await host.SeatAsync(player);
        var me = seat.UserId;
        await seat.RequestAsync(SicboSuperWire.LatestState, "g-1");
        var at = (await seat.NextAsync(m => m.Event == SicboSuperWire.MultiState)).Data;

        // Both names of the command are answered: the panic handler reads cId, the waiting glt reads commandId.
        Assert.Equal(("g-1", "g-1"), (Str(at["cId"]), Str(at["commandId"])));
        Assert.Equal((SicboSuperWire.TableId, SicboSuperWire.TableId), (Str(at[me]!["tbId"]), Str(at[SicboSuperWire.TableId]!["tableId"])));
        Assert.NotNull(at[SicboSuperWire.TableId]!["mxa"]);
        await seat.Raw.OpenChannelAsync(SicboSuperWire.TableNamespace);

        // 🔴 The chat channel is the table's with NO language suffix (contract §11): a line under the player's own id reaches
        // it, and comes back from the history.
        await seat.ChatAsync(me + Cc30Wire.ChatIdSeparator + "chào cả nhà");
        var told = (await seat.NextAsync(m => m.Event == SicboSuperWire.SendChat)).Data;
        Assert.Equal(
            ("sieutoc2", me + Cc30Wire.ChatIdSeparator + "chào cả nhà", SicboSuperWire.TableId),
            (Str(told["senderName"]), Str(told["content"]), Str(told["groupId"])));

        await seat.RequestAsync(SicboSuperWire.ReadChat, "c-1", serviceId: Cc30Wire.ChatServiceId);
        var history = (await seat.NextAsync(m => m.Event == SicboSuperWire.ChatHistory)).Data;
        Assert.Equal((SicboSuperWire.TableId, SicboSuperWire.ServiceId), (Str(history["groupId"]), Str(history["serviceId"])));
        var kept = Assert.Single(history["listMessageChat"]!.AsArray());
        Assert.Equal(me + Cc30Wire.ChatIdSeparator + "chào cả nhà", Str(kept!["content"]));
    }

    /// <summary>
    /// The REST the bundle asks on its own paths: the chart popup's statistic history — which answers the SAME rows as the
    /// last result — , the player's own rounds with their gates BY ID, the top winners and the table's player list.
    /// </summary>
    [Fact]
    public async Task The_bundles_rest_paths_answer_from_the_same_rounds_the_socket_played()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sbs3407c", "sieutoc3");
        await using var seat = await host.SeatAsync(player);
        await seat.JoinGameAsync("j");
        await seat.Raw.OpenChannelAsync(SicboSuperWire.TableNamespace);
        var betting = await seat.NextDataAsync(m => m.Event == SicboSuperWire.TableState && Phase(m.Data) == (int)SicboPhase.Betting);
        var gn = Str(betting["gn"]);
        await seat.BetAsync("b-1", gn, 3, 4_000);
        await seat.AnswerAsync("b-1");
        await seat.NextDataAsync(m => m.Event == SicboSuperWire.Finish && Str(m.Data["gn"]) == gn);

        using var rest = host.CreateClient();
        var token = player.Tokens.Signature;

        // 🔴 The chart popup's path answers the shape of getLastResult, which is why it rides the same dispatch
        // (Cc30Rest.StatisticHistoryPath). 3932 declares it (BTBaseConfig3932.js:188) and never asks it — its chart is fed
        // by the last result — so what is proven here is that the path is open and answers the same rows.
        var statistic = await ReadAsync(rest, $"{Cc30Rest.StatisticHistoryPath}?gameId={SicboSuperWire.HistoryGameKey}&size=120");
        var last = await ReadAsync(rest, $"{Cc30Rest.LastResultPath}?gameId={SicboSuperWire.HistoryGameKey}&size=120");
        var rows = statistic["data"]!["resultList"]!.AsArray();
        Assert.NotEmpty(rows);
        Assert.Equal(last["data"]!["resultList"]!.ToJsonString(), rows.ToJsonString());
        var row = rows[0]!;
        Assert.Equal(3, row["facesList"]!.AsArray().Count);
        Assert.StartsWith("#", Str(row["gameNum"]), StringComparison.Ordinal);

        // The player's own rounds: its gates are the gate IDS, as PopupHistory3932 looks the sprite up by them.
        var history = await ReadAsync(rest, $"/cc30/history/getUserHistory?gameId={SicboSuperWire.HistoryGameKey}&size=1&curPage=1", token);
        var mine = Assert.Single(history["data"]!["resultList"]!.AsArray());
        Assert.Equal(4_000, mine!["items"]!.AsArray()[0]!["value"]!.GetValue<long>());
        Assert.Equal(3, mine["items"]!.AsArray()[0]!["code"]!.GetValue<int>());

        // The two action paths of this bundle: the top winners and the table's player list, the ids FIRST in a seat's string.
        var top = await ReadAsync(rest, $"{SicboSuperRest.TopWinnersPath}?size=10", token);
        Assert.NotNull(top["data"]);
        var players = await PostAsync(rest, SicboSuperRest.TablePlayersPath, new JsonObject { ["currPage"] = 1, ["pageSize"] = 15 }, token);
        Assert.True(players["data"]!["totalPage"]!.GetValue<int>() >= 1);
        var listed = Str(players["data"]!["players"]);
        Assert.Contains(player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":", listed, StringComparison.Ordinal);
    }

    /// <summary>
    /// A cc30 GET. 🔴 The token rides the raw <c>Authorization</c> header, no "Bearer" and never a query parameter
    /// (Cc30Rest.AuthenticatedAsync, BGS:1654-1656): a path that wants a login answers 401 without it.
    /// </summary>
    private static async Task<JsonObject> ReadAsync(HttpClient client, string path, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", token);
        }

        using var answer = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!.AsObject();
    }

    private static async Task<JsonObject> PostAsync(HttpClient client, string path, JsonObject body, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        request.Content = content;
        using var answer = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!.AsObject();
    }

    private static string Str(JsonNode? node) => node!.GetValue<string>();

    /// <summary>🔴 The phase is its own numeric field here, not Tài Phú's packed "phase:st:nt" string (contract §4).</summary>
    private static int Phase(JsonObject frame) => frame["cs"]!.GetValue<int>();

    private static bool IsError(Cc30Message message, string commandId) =>
        message.Event == SicboSuperWire.Error && message.Payload is JsonArray { Count: > 0 } errors
        && errors[errors.Count - 1]?["commandId"] is JsonValue named && named.GetValue<string>() == commandId;

    private async Task<SuperHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new SuperHost(db);
    }

    /// <summary>A socket as the bundle holds it: its requests name service 3932 and carry the token.</summary>
    private sealed class Seat(Cc30Client client, string token, string userId) : IAsyncDisposable
    {
        public Cc30Client Raw => client;

        public string UserId => userId;

        public Task RequestAsync(string eventName, string commandId, JsonObject? data = null, string? serviceId = null)
        {
            var request = data ?? new JsonObject();
            request["serviceId"] = serviceId ?? SicboSuperWire.ServiceId;
            if (serviceId == Cc30Wire.ChatServiceId)
            {
                request["chatServiceId"] = SicboSuperWire.ServiceId;
                request["groupId"] = SicboSuperWire.TableId;
            }

            request["token"] = token;
            request["commandId"] = commandId;
            return client.RequestAsync(eventName, request);
        }

        /// <summary>
        /// A bet as the bundle sends one (TBL:805-840): {gn, idx, bettingDetails, remains} — the gate and the player's TOTAL
        /// on it, whole coins. 🔴 The client numbers every request of the round (idx) and a request without one is refused:
        /// a later request naming it in its remains could not be placed against anything.
        /// </summary>
        public Task BetAsync(string commandId, string gn, int gate, long total, long index = 1) => RequestAsync(
            SicboSuperWire.Bet,
            commandId,
            new JsonObject
            {
                ["gn"] = gn,
                ["idx"] = index,
                ["bettingDetails"] = new JsonArray(new JsonObject { ["type"] = gate, ["betAmount"] = total }),
            });

        public Task ChatAsync(string content) => RequestAsync(
            SicboSuperWire.SendChat, "chat-" + Guid.NewGuid().ToString("N"), new JsonObject { ["content"] = content }, Cc30Wire.ChatServiceId);

        /// <summary>Joins the game, asked again while the host has no round to show yet (it answers 0099 then).</summary>
        public async Task<JsonObject> JoinGameAsync(string commandId)
        {
            var last = "none";
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var id = commandId + "-" + attempt.ToString(CultureInfo.InvariantCulture);
                await RequestAsync(SicboSuperWire.JoinGame, id, new JsonObject { ["env"] = 1, ["lang"] = "vi" });
                var answer = await NextAsync(m => m.Event == SicboSuperWire.JoinResult || IsError(m, id));
                if (answer.Event == SicboSuperWire.JoinResult)
                {
                    Assert.Equal(id, Str(answer.Data["cId"]));
                    return answer.Data;
                }

                last = answer.Payload.ToJsonString();
                await Task.Delay(200, Ct);
            }

            throw new InvalidOperationException("The table never opened; the last answer was " + last);
        }

        public Task<Cc30Message> NextAsync(Func<Cc30Message, bool> match) => client.NextAsync(match, Ct);

        public async Task<JsonObject> NextDataAsync(Func<Cc30Message, bool> match) => (await NextAsync(match)).Data;

        /// <summary>
        /// A command's answer: the cbr naming it, among the cbr of other commands. An error naming it fails the test, and so
        /// does a cbr naming <paramref name="never"/> — what the host leaves to an earlier answer it must not send twice.
        /// </summary>
        public async Task<JsonObject> AnswerAsync(string commandId, string? never = null)
        {
            while (true)
            {
                var message = await NextAsync(m => m.Event == SicboSuperWire.BetResult || IsError(m, commandId));
                Assert.True(message.Event == SicboSuperWire.BetResult, $"{commandId} was refused: {message.Payload.ToJsonString()}");
                var named = message.Data["cId"] is JsonValue value
                    ? value.GetValue<string>().Split(';')
                    : [];
                if (named.Contains(commandId, StringComparer.Ordinal))
                {
                    return message.Data;
                }

                Assert.False(
                    never is not null && named.Contains(never, StringComparer.Ordinal),
                    $"{never} was answered a second time: {message.Payload.ToJsonString()}");
            }
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }

    /// <summary>The real game host of a generation-B portal on an in-memory server and a fresh database, Super on the short schedule.</summary>
    private sealed class SuperHost : GameHostFactory
    {
        public SuperHost(TestDatabase db)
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
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-sbs3407", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task PickAvatarAsync(long playerId, string frame) =>
            Assert.True(await Identity.SetAvatarAsync(playerId, AvatarNames.IdOf(frame)!.Value, Ct));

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
                services.AddKeyedSingleton(GameId, SicboVariants.Super with { Schedule = Short });
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
