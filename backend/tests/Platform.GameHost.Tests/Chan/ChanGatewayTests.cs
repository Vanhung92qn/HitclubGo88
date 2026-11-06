using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Chan;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Chan;

/// <summary>
/// Chắn end to end — the real game host on the one cc30 socket path, a real database, the socket spoken as the client speaks it
/// (docs/HOP-DONG-CHAN.md §4–11): the lobby, a group's table for two, ready, the owner's start, the dealer drawn, the deal, a win as dealt
/// declared and called, the round paid by the ledger as the frames tell — and 🔴 nothing of the dealer's hand in the other seat's frames
/// before the call phase opens it. The deck is dealt by a scripted shuffle (the store's own Fisher–Yates, its draws chosen).
/// </summary>
public sealed class ChanGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = 408;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_players_play_a_heaven_win_through_the_socket_and_the_ledger_pays_what_the_frames_tell()
    {
        // Ten same pairs as dealt: the dealer wins at once (Thiên Ù). Its first card, Chi Chi, turned over, counts the drawer as the dealer.
        var dealer = new[] { 24, 24, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8 };
        var deck = TwoSeats(dealer);
        await using var host = await HostAsync(deck);
        var an = await host.SignUpAsync("chan01", "chanshow1");
        var binh = await host.SignUpAsync("chan02", "chanshow2");
        var anId = an.PlayerId.ToString(CultureInfo.InvariantCulture);
        var binhId = binh.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var first = await host.ConnectAsync(an.Tokens.AccessToken);
        await using var second = await host.ConnectAsync(binh.Tokens.AccessToken);
        var anFrames = new List<Cc30Message>();
        var binhFrames = new List<Cc30Message>();

        // The lobby (DIR:387-405): the hall entries, the stakes, the group tiles; the player's mdu with its avatar (BTD:783).
        await first.RequestAsync("cjg", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var joined = await first.NextAsync(m => m.Event == "client-join-game-result", Ct);
        Assert.Equal(6, joined.Data["7992"]!["rln"]!.GetValue<string>().Split(',').Length);
        Assert.Equal(90, joined.Data["7992"]!["grn"]!.GetValue<string>().Split(',').Length);
        Assert.Equal(anId, joined.Data["userInfo"]!["mdu"]!["eui"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(joined.Data["userInfo"]!["mdu"]!["av"]!.GetValue<string>()));

        // A group's table for two (Nhà tranh, đền làng, Tự do, 1,000): jtr naming the command, the table under groupId (GS:693-721).
        var group = await host.Db.ScalarAsync<long>("SELECT id FROM game.chan_group WHERE hall_id = 1 AND rule = 1 AND capacity = 2 AND stake = 1000");
        await first.RequestAsync("cjt", Request(an.Tokens.AccessToken, "t-1", new JsonObject { ["groupId"] = group }));
        var jtr = await first.NextAsync(m => m.Event is "jtr" or "ep", Ct);
        Assert.Equal("jtr", jtr.Event);
        Assert.Equal("t-1", jtr.Data["cId"]!.GetValue<string>());
        var tableId = jtr.Data["groupId"]!.GetValue<string>();
        Assert.StartsWith(anId + ":", jtr.Data[anId]!["pi"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("0", Phase(jtr.Data[anId]!));

        await second.RequestAsync("cjt", Request(binh.Tokens.AccessToken, "t-2", new JsonObject { ["groupId"] = group }));
        var jtr2 = await second.NextAsync(m => m.Event is "jtr" or "ep", Ct);
        Assert.Equal(tableId, jtr2.Data["groupId"]!.GetValue<string>());
        Assert.Contains("9", Actions(jtr2.Data[binhId]!));

        // The owner hears who came (psu: the list); the other gets ready; the owner may start (ac 10).
        var psu = await first.NextAsync(Keep(anFrames, m => m.Event == "psu"), Ct);
        Assert.Equal(2, psu.Data["ps"]!.GetValue<string>().Split(',').Length);
        await second.RequestAsync("pr", Request(binh.Tokens.AccessToken, "r-2"));
        var ready = await second.NextAsync(Keep(binhFrames, m => m.Event == "pr" && m.Data["cId"]?.GetValue<string>() == "r-2"), Ct);
        Assert.Contains(anId, ready.Data["rp"]!.GetValue<string>().Split(','));
        await first.NextAsync(Keep(anFrames, m => m.Event == "pr" && Actions(m.Data).Contains("10")), Ct);

        // The start: the client's path 0 → 1 → 2 → 3 (GS:84-98), then the dealer draw at 4 — the owner draws (pbc, ac 11).
        await first.RequestAsync("hr", Request(an.Tokens.AccessToken, "h-1"));
        await first.NextAsync(Keep(anFrames, m => m.Event == "hr" && m.Data["cId"]?.GetValue<string>() == "h-1"), Ct);
        var drawing = await first.NextAsync(Keep(anFrames, m => m.Event == "bce"), Ct);
        Assert.Equal(anId, drawing.Data["pbc"]!.GetValue<string>());
        Assert.Contains("11", Actions(drawing.Data));
        Assert.Equal(Grant - 20_000, await host.BalanceAsync(an.PlayerId));
        Assert.Equal(Grant - 20_000, await host.BalanceAsync(binh.PlayerId));

        // cbc: the spare cards dropped on group 1 (the stock), then group 2 turned over (DC:291-310).
        await first.RequestAsync("cbc", Request(an.Tokens.AccessToken, "d-1", new JsonObject { ["nocIndex"] = 1 }));
        var stock = await first.NextAsync(Keep(anFrames, m => m.Event == "pbc" && m.Data["cId"]?.GetValue<string>() == "d-1"), Ct);
        Assert.Equal(1, stock.Data["ni"]!.GetValue<int>());
        await first.RequestAsync("cbc", Request(an.Tokens.AccessToken, "d-2", new JsonObject { ["index"] = 2, ["nocIndex"] = 1 }));
        var dealt = await first.NextAsync(Keep(anFrames, m => m.Event == "pbc" && m.Data["cId"]?.GetValue<string>() == "d-2"), Ct);
        Assert.Equal("5", Phase(dealt.Data));
        Assert.Equal($"{anId}:2:{deck[19].Id}:{anId}|2,{binhId}|3", dealt.Data["bc"]!.GetValue<string>());
        Assert.Equal(20, dealt.Data["hc"]!.GetValue<string>().Split('|')[0].Split(';').Length);

        // The deal's animation ends: the dealer may declare its win (ac 4, 16) — and does (cbu ⇒ pu at 7, 8, then 9 naming the command, then ptu).
        var opened = await first.NextAsync(Keep(anFrames, m => m.Event == "pse"), Ct);
        Assert.Equal(new HashSet<string> { "4", "16" }, Actions(opened.Data).ToHashSet());
        await first.RequestAsync("cbu", Request(an.Tokens.AccessToken, "w-1"));
        var won = await first.NextAsync(Keep(anFrames, m => m.Event == "pu" && m.Data["cId"]?.GetValue<string>() == "w-1"), Ct);
        Assert.Equal("9", Phase(won.Data));
        Assert.Equal("ptu", (await first.NextAsync(Keep(anFrames, _ => true), Ct)).Event);

        // The call: Thiên Ù (4 points) — right; px naming the command at 10, then ptu.
        await first.RequestAsync("cx", Request(an.Tokens.AccessToken, "x-1", new JsonObject { ["type"] = new JsonArray(4) }));
        var called = await first.NextAsync(Keep(anFrames, m => m.Event == "px" && m.Data["cId"]?.GetValue<string>() == "x-1"), Ct);
        Assert.Equal("10", Phase(called.Data));
        Assert.Equal("ptu", (await first.NextAsync(Keep(anFrames, _ => true), Ct)).Event);

        // The other seat: the call phase opens the stock (61 cards) and its own hand; the results show its money.
        var show = await second.NextAsync(Keep(binhFrames, m => m.Data["cs"] is { } cs && cs.GetValue<string>().StartsWith("11:", StringComparison.Ordinal)), Ct);
        Assert.Equal(-4_000, show.Data["wam"]!.GetValue<long>());
        Assert.Equal($"{anId}:3920", show.Data["pwa"]!.GetValue<string>());
        var calling = binhFrames.First(m => m.Data["cs"] is not null && Phase(m.Data) == "9");
        Assert.Equal(61, calling.Data["nc"]!.GetValue<string>().Split(';').Length);

        // The ledger: 4 points × 1,000 from the loser; the winner keeps it less 2 % (80) — the house's.
        Assert.Equal(2, await host.Db.ScalarAsync<short>("SELECT status FROM game.chan_round"));
        Assert.Equal(Grant + 3_920, await host.BalanceAsync(an.PlayerId));
        Assert.Equal(Grant - 4_000, await host.BalanceAsync(binh.PlayerId));
        Assert.Equal(80, await host.Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = (SELECT code FROM ledger.account_kind WHERE name = 'house_rake')"));

        // 🔴 Nothing of the dealer's hand reached the other seat before the call phase, but the card turned over.
        var secret = deck.Skip(19).Take(19).Append(deck[0]).Select(card => card.Id).Where(id => id != deck[19].Id).ToHashSet();
        var early = binhFrames.Where(m => m.Payload is JsonObject o && o["cs"] is not null && int.Parse(Phase(o), CultureInfo.InvariantCulture) < 9).ToList();
        Assert.True(early.Count > 5, $"{early.Count} frames before the call");
        foreach (var frame in early)
        {
            Assert.Null(frame.Data["nc"]);
            Assert.Null(frame.Data["psc"]);
            if (frame.Data["hc"] is { } hc)
            {
                var shown = hc.GetValue<string>().Split('|', ';', ':').Where(part => part.Length > 0).Select(int.Parse).ToList();
                Assert.DoesNotContain(shown, secret.Contains);
            }

            if (frame.Data["ohc"] is { } ohc && ohc.GetValue<string>().Contains('|', StringComparison.Ordinal))
            {
                Assert.All(ohc.GetValue<string>().Split(','), entry => Assert.Equal(string.Empty, entry.Split('|')[2]));
            }
        }

        // The history popup through its real path (PopupHistory7992.ts:230-246): the round, the winner's own, its call and its money.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, "/cc30/history/getUserHistoryChan?gameId=ktc_7992&size=5&curPage=1", an.Tokens.AccessToken))["data"]!;
        Assert.Equal((1, 1), (page["curPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var line = page["resultList"]!.AsArray().Single()!;
        Assert.Equal(dealt.Data["gn"]!.GetValue<string>(), line["gameNum"]!.GetValue<string>());
        Assert.Equal((3_920L, true, 1, 2), (line["winLoss"]!.GetValue<long>(), line["isPlayerU"]!.GetValue<bool>(), line["tableType"]!.GetValue<int>(), line["totalPlayer"]!.GetValue<int>()));
        Assert.Equal((4, 4), (line["mainCuoc"]!["id"]!.GetValue<int>(), line["mainCuoc"]!["point"]!.GetValue<int>()));
        Assert.StartsWith(anId + "|", line["playerWinCards"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(line["xuongInvalids"]!.AsArray());
        var lost = (await GetAsync(http, "/cc30/history/getUserHistoryChan?gameId=ktc_7992&size=5&curPage=1", binh.Tokens.AccessToken))["data"]!["resultList"]!.AsArray().Single()!;
        Assert.Equal((-4_000L, false), (lost["winLoss"]!.GetValue<long>(), lost["isPlayerU"]!.GetValue<bool>()));

        // Every answer was followed by ptu (GS:561-572), for the one who acted.
        var answers = new HashSet<string> { "ppc", "pdc", "pec", "pst", "ptc", "px", "pc", "pcs", "pku" };
        for (var index = 0; index < anFrames.Count - 1; index++)
        {
            if (answers.Contains(anFrames[index].Event))
            {
                Assert.Equal("ptu", anFrames[index + 1].Event);
            }
        }
    }

    /// <summary>A REST call as the popups make it: GET, the raw token in Authorization.</summary>
    private static async Task<JsonNode> GetAsync(HttpClient http, string path, string token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, path);
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>
    /// A person alone at a table for two: a bot of the reserve sits down with it within seconds and gets ready; the person starts and draws
    /// the dealer, and the bot plays its seat by itself — its moves recorded under its own command ids ("bot-…"), every one accepted.
    /// </summary>
    [Fact]
    public async Task A_bot_sits_with_a_person_alone_gets_ready_and_plays_its_seat()
    {
        var reserve = new ListReserve();
        await using var host = await HostAsync(null, reserve);
        var an = await host.SignUpAsync("chan11", "chanshow11");
        var bot = await host.SignUpAsync("chanbot1", "chanbotshow1");
        reserve.Rows.Add(new CardBotRow(bot.PlayerId, 0, "chanbot1", "chanbotshow1", Grant));
        var anId = an.PlayerId.ToString(CultureInfo.InvariantCulture);
        var botId = bot.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(an.Tokens.AccessToken);
        var frames = new List<Cc30Message>();

        await client.RequestAsync("cjg", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
        var group = await host.Db.ScalarAsync<long>("SELECT id FROM game.chan_group WHERE hall_id = 1 AND rule = 1 AND capacity = 2 AND stake = 1000");
        await client.RequestAsync("cjt", Request(an.Tokens.AccessToken, "t-1", new JsonObject { ["groupId"] = group }));
        await client.NextAsync(m => m.Event == "jtr", Ct);

        // The bot sits down (psu: two players) and gets ready: the person may start.
        var two = await client.NextAsync(Keep(frames, m => m.Event == "psu" && m.Data["ps"]!.GetValue<string>().Split(',').Length == 2), Ct);
        Assert.Contains(two.Data["ps"]!.GetValue<string>().Split(','), line => line.StartsWith(botId + ":", StringComparison.Ordinal));
        await client.NextAsync(Keep(frames, m => m.Data["ac"] is not null && Actions(m.Data).Contains("10")), Ct);
        await client.RequestAsync("hr", Request(an.Tokens.AccessToken, "h-1"));
        await client.NextAsync(Keep(frames, m => m.Event == "bce"), Ct);

        // Only the second cbc arrives (the first was lost): the stock is chosen, then the group turned — both under the client's command.
        await client.RequestAsync("cbc", Request(an.Tokens.AccessToken, "d-2", new JsonObject { ["index"] = 2, ["nocIndex"] = 1 }));
        await client.NextAsync(Keep(frames, m => m.Event == "pbc" && m.Data["bc"] is not null && m.Data["cId"]?.GetValue<string>().Contains("d-2", StringComparison.Ordinal) == true), Ct);

        // The round plays: the person draws, passes, discards its last card when asked; the bot plays by itself.
        const string BotMoves = "SELECT count(*) FROM game.chan_move WHERE command_id LIKE 'bot-%'";
        var acted = new HashSet<string>(StringComparer.Ordinal);
        var started = DateTime.UtcNow;
        while (await host.Db.ScalarAsync<long>(BotMoves) < 3)
        {
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(90), $"the bot made {await host.Db.ScalarAsync<long>(BotMoves)} moves");
            var frame = await client.NextAsync(Keep(frames, m => m.Data["ac"] is not null), Ct);
            var ac = Actions(frame.Data);
            var key = frames.Count + ":" + string.Join(',', ac);
            if (!acted.Add(key))
            {
                continue;
            }

            var hand = frame.Data["hc"]?.GetValue<string>().Split('|')[0].Split(';', StringSplitOptions.RemoveEmptyEntries) ?? [];
            var (ev, data) = ac switch
            {
                _ when ac.Contains("4") => ("cbu", new JsonObject()),
                _ when ac.Contains("13") => ("kcr", new JsonObject()),
                _ when ac.Contains("16") => ("kur", new JsonObject()),
                _ when ac.Contains("6") => ("cdc", new JsonObject()),
                _ when ac.Contains("3") => ("cst", new JsonObject()),
                _ when ac.Contains("1") && hand.Length > 0 => ("cpc", new JsonObject { ["cardId"] = int.Parse(hand[^1], CultureInfo.InvariantCulture) }),
                _ when ac.Contains("7") && hand.Length > 0 => ("ctc", new JsonObject { ["cardId"] = int.Parse(hand[^1], CultureInfo.InvariantCulture) }),
                _ => (null, null),
            };
            if (ev is not null)
            {
                await client.RequestAsync(ev, Request(an.Tokens.AccessToken, "a-" + key, data));
            }
        }

        // Every move the bot made is its own seat's, and the round has no refused one (only accepted moves are recorded).
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT count(*) FROM game.chan_move WHERE command_id LIKE 'bot-%' AND player_id <> {bot.PlayerId}")));
        Assert.DoesNotContain(frames, m => m.Event == "ep");
    }

    private sealed class ListReserve : ICardBotReserve
    {
        public List<CardBotRow> Rows { get; } = [];

        public Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<CardBotRow>>([.. Rows]);
    }

    private static Func<Cc30Message, bool> Keep(List<Cc30Message> frames, Func<Cc30Message, bool> match) =>
        message =>
        {
            // Only the table's frames are objects: a frame of another kind (a list, a word) is never what a test waits for.
            if (message.Payload is not JsonObject)
            {
                return false;
            }

            frames.Add(message);
            return match(message);
        };

    private static string Phase(JsonNode data) => data["cs"]!.GetValue<string>().Split(':')[0];

    private static string[] Actions(JsonNode data) => data["ac"]!.GetValue<string>().Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static JsonObject Request(string token, string commandId, JsonObject? data = null)
    {
        var request = data ?? new JsonObject();
        request["serviceId"] = "7992";
        request["token"] = token;
        request["commandId"] = commandId;
        return request;
    }

    /// <summary>
    /// Two seats: the dealer at place 0 is dealt <paramref name="dealer"/> (20 faces; its first card is turned over for the dealer), the other
    /// seat a spread of the rest. Group 1 (the stock): the dealer's twentieth, then the stock; group 2: the dealer's nineteen; group 3: the
    /// other seat's; then the rest.
    /// </summary>
    private static List<Card> TwoSeats(int[] dealer)
    {
        var copies = Enumerable.Range(0, Face.Count).Select(face => new Queue<Card>(Enumerable.Range(0, 4).Select(copy => Card.Of(new Face(face), copy)))).ToArray();
        var dealt = dealer.Select(face => copies[face].Dequeue()).ToList();
        var rest = copies.SelectMany(queue => queue.Select((card, index) => (card, index))).OrderBy(pair => pair.index).ThenBy(pair => pair.card.Id)
            .Select(pair => pair.card).ToList();
        var other = rest.Take(19).ToList();
        var stock = rest.Skip(19).ToList();
        var deck = new List<Card> { dealt[19] };
        deck.AddRange(stock.Take(18));
        deck.AddRange(dealt.Take(19));
        deck.AddRange(other);
        deck.AddRange(stock.Skip(23));
        deck.AddRange(stock.Skip(18).Take(5));
        Assert.Equal(100, deck.Distinct().Count());
        return deck;
    }

    private async Task<ChanHost> HostAsync(IReadOnlyList<Card>? deck, ICardBotReserve? reserve = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new ChanHost(db, deck is null ? new CryptoRandomSource() : new ScriptedDeck(deck), reserve);
    }

    /// <summary>The store's Fisher–Yates shuffle asked for the draws that bring <paramref name="wanted"/> into place; any further draw is a fair one.</summary>
    private sealed class ScriptedDeck : IRandomSource
    {
        private readonly Queue<int> _draws = new();

        public ScriptedDeck(IReadOnlyList<Card> wanted)
        {
            var cards = Card.Deck.ToList();
            for (var i = cards.Count - 1; i > 0; i--)
            {
                var j = cards.IndexOf(wanted[i]);
                _draws.Enqueue(j);
                (cards[i], cards[j]) = (cards[j], cards[i]);
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_draws)
            {
                return _draws.TryDequeue(out var draw) ? draw : RandomNumberGenerator.GetInt32(exclusiveMax);
            }
        }
    }

    /// <summary>The real game host on an in-memory server and a fresh database, its deck scripted.</summary>
    private sealed class ChanHost : WebApplicationFactory<Program>
    {
        private readonly IRandomSource _deck;
        private readonly ICardBotReserve? _reserve;

        public ChanHost(TestDatabase db, IRandomSource deck, ICardBotReserve? reserve)
        {
            Db = db;
            _deck = deck;
            _reserve = reserve;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-chan", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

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
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(_deck);
                if (_reserve is not null)
                {
                    services.AddSingleton(_reserve);
                }
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
