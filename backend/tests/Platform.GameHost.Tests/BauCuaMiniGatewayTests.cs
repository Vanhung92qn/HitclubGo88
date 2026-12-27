using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.BauCua;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Mini;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.BauCua.Mini;
using Platform.Protocol.Cc30;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Mini end to end — the real game host on the one cc30 socket path, a real database, the socket spoken as the
/// bundle speaks it (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §3–§4): the join, a bet on a cell, the five phases in order,
/// the dice kept back until <c>sr</c>, the player's own frame at <c>f</c> and the ledger after it; the "x2"; and a socket
/// that leaves and comes back to its own cells.
/// </summary>
public sealed class BauCuaMiniGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const string Service = BauCuaMiniWire.ServiceId;

    /// <summary>A round of ~9 s: the approved phases, shortened — betting kept long enough for a slow host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(5),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(1),
        finish: TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A whole round as the client plays it: joined, one cell bet, the five phases told in order and each carrying its own
    /// clock, the dice out only from <c>sr</c>, and the finish telling what the cell gave back — which the ledger agrees with,
    /// whether the round won or lost.
    /// </summary>
    [Fact]
    public async Task A_player_joins_bets_on_a_cell_and_is_paid_as_the_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini01", "bcminione");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);

        var join = await JoinAsync(client, player.Tokens.Signature);
        var table = join[Service]!.AsObject();
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000", table["rob"]!.GetValue<string>());
        Assert.Equal(0L, join["jackpot"]![BauCuaMiniWire.SecondJackpotKey]!.GetValue<long>());
        // A player who holds nothing in the round gets no frame of its own (§4.1).
        Assert.Null(join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]);

        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);
        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        var gn = betting["gn"]!.GetValue<long>();
        Assert.True(betting["nt"]!.GetValue<long>() > betting["st"]!.GetValue<long>(), "A phase carries its own clock.");
        Assert.Null(betting["dr"]);

        // One cell, the client's own numbering: Tôm (3) with 10,000 added.
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["delay"] = 0,
            ["gn"] = gn.ToString(CultureInfo.InvariantCulture),
            ["commandId"] = "b-1",
            ["bettingDetails"] = new JsonArray { new JsonObject { ["type"] = BauCuaMiniGates.Shrimp, ["betAmount"] = 10_000 } },
        });

        var taken = await client.NextAsync(m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private", Ct);
        var mine = taken.Data[Service]!["data"]!.AsObject();
        Assert.Equal("b-1", mine["commandId"]!.GetValue<string>());
        Assert.Equal("1:0,2:0,3:10000,4:0,5:0,6:0", mine["bds"]!.GetValue<string>());
        Assert.Equal(mine["bds"]!.GetValue<string>(), mine["le"]!["bds"]!.GetValue<string>());

        // The lock comes before any result, and carries no dice.
        var locked = await NextPhaseAsync(client, BauCuaMiniWire.PhaseEndBetting);
        Assert.Null(locked["dr"]);
        Assert.Equal(gn, locked["gn"]!.GetValue<long>());

        var result = await NextPhaseAsync(client, BauCuaMiniWire.PhaseShowResult);
        var dice = result["dr"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray();
        Assert.Equal(3, dice.Length);
        Assert.All(dice, cell => Assert.True(BauCuaMiniGates.IsCell(cell), $"A die shows a cell 1..6, not {cell}."));

        // The finish: the table's frame, and this player's own — the cells it held and what they gave back.
        var finish = await NextPhaseAsync(client, BauCuaMiniWire.PhaseFinish);
        Assert.Equal(dice, finish["dr"]!.GetValue<string>().Split(',').Select(int.Parse).ToArray());
        var paid = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private"
                && m.Data[Service]!["data"]!["cs"]!.GetValue<string>() == BauCuaMiniWire.PhaseFinish,
            Ct);
        var row = paid.Data[Service]!["data"]!.AsObject();
        Assert.Equal("1:0,2:0,3:10000,4:0,5:0,6:0", row["brs"]!.GetValue<string>());
        // What the round returned never travels with the bets (§4.4).
        Assert.Null(row["bds"]);

        var multiple = Paytable.ReturnMultiple((Animal)BauCuaMiniGates.GateOf(BauCuaMiniGates.Shrimp), DiceOf(dice));
        Assert.Equal(10_000 * multiple, row["wam"]!.GetValue<long>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 10_000 + (10_000 * multiple), Assert.Single(balances).Gold);
    }

    /// <summary>
    /// "Cược X2" doubles what the player holds on every cell, and a socket that joins again — what the bundle does after a
    /// panic, 5998 having no <c>glt</c> — is given its own cells back.
    /// </summary>
    [Fact]
    public async Task The_x2_doubles_every_cell_and_a_second_join_gives_the_cells_back()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini02", "bcminitwo");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);

        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        var gn = betting["gn"]!.GetValue<long>().ToString(CultureInfo.InvariantCulture);
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["delay"] = 0,
            ["gn"] = gn,
            ["commandId"] = "b-1",
            ["bettingDetails"] = new JsonArray
            {
                new JsonObject { ["type"] = BauCuaMiniGates.Gourd, ["betAmount"] = 1_000 },
                new JsonObject { ["type"] = BauCuaMiniGates.Deer, ["betAmount"] = 2_000 },
            },
        });
        await client.NextAsync(m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private", Ct);

        await client.RequestAsync(BauCuaMiniWire.BetX2, new JsonObject
        {
            ["serviceId"] = Service, ["token"] = player.Tokens.Signature, ["gn"] = gn, ["commandId"] = "x2-1",
        });
        var doubled = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "private"
                && m.Data[Service]!["data"]!["commandId"]?.GetValue<string>() == "x2-1",
            Ct);
        Assert.Equal("1:2000,2:0,3:0,4:0,5:0,6:4000", doubled.Data[Service]!["data"]!["bds"]!.GetValue<string>());

        // Joining again, as the bundle does after a panic: the player's own frame comes with the answer.
        var again = await JoinAsync(client, player.Tokens.Signature);
        var row = again[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal("1:2000,2:0,3:0,4:0,5:0,6:4000", row["bds"]!.GetValue<string>());
        Assert.Equal(gn, again[Service]!["gn"]!.GetValue<long>().ToString(CultureInfo.InvariantCulture));

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 6_000, Assert.Single(balances).Gold);
    }

    /// <summary>A bet of a cell the game does not have is refused with one code, and nothing of it reaches the ledger.</summary>
    [Fact]
    public async Task A_bet_on_no_cell_is_refused_with_one_code()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bcmini03", "bcminithree");
        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await client.OpenChannelAsync(BauCuaMiniNarrator.TableNamespace);

        var betting = await NextPhaseAsync(client, BauCuaMiniWire.PhaseBetting);
        await client.RequestAsync(Cc30Wire.Bet, new JsonObject
        {
            ["serviceId"] = Service,
            ["token"] = player.Tokens.Signature,
            ["gn"] = betting["gn"]!.GetValue<long>().ToString(CultureInfo.InvariantCulture),
            ["commandId"] = "b-bad",
            ["bettingDetails"] = new JsonArray { new JsonObject { ["type"] = 7, ["betAmount"] = 1_000 } },
        });

        var refused = await client.NextAsync(m => m.Event == BauCuaMiniWire.Error, Ct);
        var codes = refused.Payload.AsArray();
        // gameState reads the last of the array and Director the first: one element, so they read the same (§4.5).
        Assert.Equal(BauCuaMiniWire.BetFailed, Assert.Single(codes)!["code"]!.GetValue<string>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant, Assert.Single(balances).Gold);
    }

    /// <summary>The dice as the family reads them, from the cells the wire sent.</summary>
    private static Dice DiceOf(int[] cells) => new(
        (Animal)BauCuaMiniGates.GateOf(cells[0]),
        (Animal)BauCuaMiniGates.GateOf(cells[1]),
        (Animal)BauCuaMiniGates.GateOf(cells[2]));

    /// <summary>The next table frame of <paramref name="phase"/> on the presence channel.</summary>
    private static async Task<JsonObject> NextPhaseAsync(Cc30Client client, string phase)
    {
        var message = await client.NextAsync(
            m => m.Event == BauCuaMiniWire.StateUpdated && m.Channel == "presence"
                && m.Data[Service]!["data"]!["cs"]!.GetValue<string>() == phase,
            Ct);
        return message.Data[Service]!["data"]!.AsObject();
    }

    /// <summary>The join, asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync(Cc30Wire.JoinGame, new JsonObject
            {
                ["serviceId"] = Service, ["token"] = token, ["delay"] = 0, ["commandId"] = commandId,
            });
            var answer = await client.NextAsync(m => m.Event is BauCuaMiniWire.JoinGameResult or BauCuaMiniWire.Error, Ct);
            if (answer.Event == BauCuaMiniWire.JoinGameResult)
            {
                Assert.Equal(commandId, answer.Data["commandId"]!.GetValue<string>());
                return answer.Data;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException("The game never opened a round.");
    }

    private async Task<BauCuaMiniTestHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BauCuaMiniOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        return new BauCuaMiniTestHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Bầu Cua Mini on the short schedule.</summary>
    private sealed class BauCuaMiniTestHost : GameHostFactory
    {
        public BauCuaMiniTestHost(TestDatabase db)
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
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-bcmini", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            // The generation-B portal: 4012 is one of the games only those portals serve (WireDialects.GamesOf).
            builder.UseSetting("Platform:Portal", "hitclub");
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.ConfigureServices(services =>
                services.AddKeyedSingleton(BauCuaMiniOptions.GameId, BauCuaMiniOptions.Production with { Schedule = Short }));
            // The fixture's databases are stamped with Sunwin's name: the guard reads this one's as the portal it runs for.
            builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub")));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
