using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.Baccarat;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Baccarat;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Kim Tài end to end — the real game host pipeline beside Sicbo on the one cc30 socket path, a real database, the
/// socket spoken as the client speaks it (docs/HOP-DONG-BACCARAT.md §3–5): rounds on a short schedule, a join, bets, the
/// table's frames, the coup checked against the MD5 shown before the bets, the ledger after; the admin's set result laid at
/// the close; the REST calls; the virtual table shown and written nowhere, its guests' chat.
/// </summary>
public sealed class BaccaratGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    /// <summary>A round of 9.5 to 10.5 s: the approved phases, shortened — betting kept long enough for a slow CI host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(1),
        revealPerThirdCard: TimeSpan.FromMilliseconds(250),
        finish: TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_joins_bets_on_player_and_banker_and_is_paid_as_the_frames_tell_with_the_md5_opened_by_the_key()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bacc001", "baccshow1");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);

        var nlr = await JoinAsync(client, player.Tokens.AccessToken);
        Assert.Equal(BaccaratRoom.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("presence-3971", nlr["gc"]!.GetValue<string>());
        var row = nlr[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal(Grant, row["mn"]!.GetValue<long>());
        var table = nlr[BaccaratRoom.TableId]!;
        Assert.Equal(1, table["feav"]!.GetValue<int>());
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000", table["rob"]!.GetValue<string>());
        Assert.Equal("1:1000000000,2:1000000000,3:120000000,4:120000000,5:120000000", table["mxa"]!.GetValue<string>());

        await client.OpenChannelAsync(BaccaratRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        var md5 = betting.Data["md5"]!.GetValue<string>();

        // Both sides at once — the client forbids nothing (owner 2026-10-28) —, the gates written as strings as the client
        // writes them, and the request sent twice: answered twice, taken once.
        var stakes = new JsonArray { new JsonObject { ["type"] = "1", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "2", ["betAmount"] = 20_000 } };
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, gn, 1, stakes, "b-1"));
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, gn, 1, stakes, "b-2"));
        var answered = new List<string>();
        while (answered.Count < 2)
        {
            var cbr = await client.NextAsync(m => m.Event == "cbr", Ct);
            answered.Add(cbr.Data["cId"]!.GetValue<string>());
            Assert.Equal("1:100,2:200", cbr.Data["pbd"]!.GetValue<string>());
            Assert.Equal(30_000, cbr.Data["ttb"]!.GetValue<long>());
            Assert.Equal(Grant - 30_000, cbr.Data["mn"]!.GetValue<long>());
        }

        Assert.Equal(["b-1", "b-2"], answered.Order());

        // Nothing of the coup before phase 3: no pse comes before the lock's tsu, and that tsu carries no card and no key.
        var locked = await client.NextAsync(m => m.Event == "pse" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
        Assert.Equal("tsu", locked.Event);
        Assert.Null(locked.Data["cr"]);
        Assert.Null(locked.Data["key"]);
        Assert.Equal("tsu", (await client.NextAsync(m => m.Event == "pse" || (m.Event == "tsu" && Phase(m.Data) == 3), Ct)).Event);

        var pse = await client.NextAsync(m => m.Event == "pse", Ct);
        var coup = CoupOf(pse.Data["cr"]!.GetValue<string>());
        var key = pse.Data["key"]!.GetValue<string>();
        var keyIndex = pse.Data["keyI"]!.GetValue<int>();
        Assert.Equal(Commitment.KeyROf(coup), pse.Data["keyR"]!.GetValue<string>());
        Assert.Equal(md5, Commitment.Md5Of(coup, key, keyIndex));

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        var outcome = RoundRules.Settle([new PlacedBet(1, player.PlayerId, 1, 10_000), new PlacedBet(2, player.PlayerId, 2, 20_000)], coup);
        var refunded = coup.Winner == Winner.Tie ? 30_000 : 0;
        Assert.Equal(outcome.TotalReturned - refunded, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(refunded, pfe.Data["tam"]!.GetValue<long>());
        Assert.Equal(gn, pfe.Data["gn"]!.GetValue<string>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 30_000 + outcome.TotalReturned, Assert.Single(balances).Gold);
    }

    /// <summary>
    /// The admin's set result (sign-up closed, the lab): "Tie with a Banker pair" laid at the close — the coup the player is
    /// shown is of that class, paid by it, and the MD5 shown before the bets no longer opens with it (accepted).
    /// </summary>
    [Fact]
    public async Task A_set_result_is_the_coup_the_table_is_shown_and_paid_by()
    {
        await using var host = await HostAsync(signUpClosed: true);
        var player = await host.SignUpAsync("bacc002", "baccshow2");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);
        await JoinAsync(client, player.Tokens.AccessToken);
        await client.OpenChannelAsync(BaccaratRoom.TableNamespace);

        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        await host.Db.ScalarAsync<long>(
            "INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by) VALUES (420, 3, false, true, 'admin:tester') RETURNING id");
        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 2_000 }, new JsonObject { ["type"] = "5", ["betAmount"] = 1_000 } };
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, gn, 1, stakes, "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        var pse = await client.NextAsync(m => m.Event == "pse", Ct);
        var coup = CoupOf(pse.Data["cr"]!.GetValue<string>());
        Assert.Equal(new OutcomeClass(Winner.Tie, false, true), OutcomeClass.Of(coup));
        Assert.NotEqual(betting.Data["md5"]!.GetValue<string>(), Commitment.Md5Of(coup, pse.Data["key"]!.GetValue<string>(), pse.Data["keyI"]!.GetValue<int>()));

        await client.NextAsync(m => m.Event == "pfe", Ct);
        // 2,000 × 9 + 1,000 × 12 = 30,000 back on 3,000.
        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant + 27_000, Assert.Single(balances).Gold);
    }

    /// <summary>
    /// The statistics popup asks without a token (PopupAnalytic3971.ts:159-191) and is answered; the player's history asks with
    /// one, on the path Sicbo shares, by gameId.
    /// </summary>
    [Fact]
    public async Task The_statistics_answer_without_a_token_and_the_history_answers_the_player_by_game()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bacc003", "baccshow3");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);
        await JoinAsync(client, player.Tokens.AccessToken);
        await client.OpenChannelAsync(BaccaratRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var stakes = new JsonArray { new JsonObject { ["type"] = "2", ["betAmount"] = 5_000 } };
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, betting.Data["gn"]!.GetValue<string>(), 1, stakes, "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.NextAsync(m => m.Event == "pfe", Ct);

        using var http = host.CreateClient();
        using var statistic = await http.GetAsync("/cc30/history/getStatisticBaccarat?gameId=ktrng_3971&tableId=3971000001", Ct);
        Assert.Equal(HttpStatusCode.OK, statistic.StatusCode);
        var results = JsonNode.Parse(await statistic.Content.ReadAsStringAsync(Ct))!["data"]!["results"]!.AsArray();
        Assert.NotEmpty(results);
        Assert.InRange(results[0]!["rs"]!.GetValue<int>(), 1, 3);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/cc30/history/getUserHistory?gameId=ktrng_3971&size=1&curPage=1");
        request.Headers.TryAddWithoutValidation("Authorization", player.Tokens.AccessToken);
        using var history = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var data = JsonNode.Parse(await history.Content.ReadAsStringAsync(Ct))!["data"]!;
        var round = data["resultList"]![0]!;
        Assert.Equal(betting.Data["gn"]!.GetValue<string>(), round["gameNum"]!.GetValue<string>());
        Assert.Equal(5_000, round["items"]![0]!["value"]!.GetValue<long>());
        Assert.Equal(1, data["totalPage"]!.GetValue<int>());
    }

    /// <summary>
    /// The virtual table (docs/THIET-KE-BACCARAT.md §4.12, as Sicbo's) shown to a real socket and written nowhere: crowd names
    /// (kind 3) in the seats, the richest first, nobody standing richer in the players list; the crowd's chips under "a" on
    /// every gate, the table's money — the player's and the virtual table's — in tbd; the end of the round on its own coup with
    /// the virtual table's wins in pfe. Then the database holds the player's rows alone: its bets, its round, the round's gates
    /// and escrow its stake alone — and no ledger entry on any name's account but its sign-up grant.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        const int Names = 40;
        await using var host = await HostAsync(virtualTable: true, crowdNames: Names);
        // Before the host starts: the names are read when it does. A crowd name holds no wallet on production; here they are
        // signed-up players made kind 3, so that an entry on a name's account would show.
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"bacccrowd{i:00}", $"bacccrowdshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("bacc004", "baccshow4");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(BaccaratRoom.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // A round from its start: seven seats, names or the player, the richest first; a count above the people at the table.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(BaccaratRoom.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat => Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), names));
        Assert.True(start.Data["cp"]!.GetValue<int>() > BaccaratRoom.SeatCount, "the count holds the guests and the audience");

        // The players list: names and the player only, nobody standing richer than a seat.
        using var http = host.CreateClient();
        using var ask = new HttpRequestMessage(HttpMethod.Post, BaccaratRest.TablePlayersPath)
        {
            Content = new StringContent("""{"from":0,"pageSize":100}""", Encoding.UTF8, "application/json"),
        };
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var listAnswer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, listAnswer.StatusCode);
        var listed = JsonNode.Parse(await listAnswer.Content.ReadAsStringAsync(Ct))!["data"]!["players"]!.GetValue<string>().Split(',')
            .Select(row => row.Split(':'))
            .ToDictionary(row => long.Parse(row[0], CultureInfo.InvariantCulture), row => decimal.Parse(row[3], CultureInfo.InvariantCulture));
        Assert.True(listed.Count > BaccaratRoom.SeatCount, "standing guests beside the seats");
        Assert.All(listed.Keys, listedId => Assert.True(listedId == player.PlayerId || names.Contains(listedId), $"{listedId} is no name"));
        var seated = seats.Select(seat => long.Parse(seat[0], CultureInfo.InvariantCulture)).ToHashSet();
        var poorestSeat = seated.Min(seat => listed[seat]);
        Assert.All(listed.Where(entry => !seated.Contains(entry.Key)), entry => Assert.True(entry.Value <= poorestSeat, $"standing {entry.Key} with {entry.Value}, a seat with {poorestSeat}"));

        // The player bets; every tbr until the lock: the crowd's chips under "a", the seats' money within its bounds.
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        var stakes = new JsonArray { new JsonObject { ["type"] = "1", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "3", ["betAmount"] = 5_000 } };
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "v-1"));
        var crowdGates = new HashSet<int>();
        JsonObject locked;
        while (true)
        {
            var frame = await client.NextAsync(m => m.Event == "tbr" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
            if (frame.Event == "tsu")
            {
                locked = frame.Data;
                break;
            }

            foreach (var entry in frame.Data["lbd"]!.AsArray().Select(item => item!.AsObject()).Where(item => item.ContainsKey("a")))
            {
                foreach (var gate in entry["a"]!.GetValue<string>().Split(','))
                {
                    crowdGates.Add(int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture));
                }
            }

            Assert.All(frame.Data["psm"]!.GetValue<string>().Split(','), seat =>
                Assert.InRange(decimal.Parse(seat.Split(':')[1], CultureInfo.InvariantCulture) * 100, BaccaratVirtualTable.LeastMoney, BotSeats.MaxSeatMoney));
        }

        Assert.NotEmpty(crowdGates);
        // The lock's tbd: every frame of the virtual table counted — money on every gate, the player's in it.
        var money = locked["tbd"]!.GetValue<string>().Split(',').ToDictionary(
            gate => int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture), gate => decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) * 100);
        Assert.Equal([1, 2, 3, 4, 5], money.Keys.Order());
        Assert.True(money[1] > 10_000 && money[3] > 5_000, "the table holds the player's money and the virtual table's");

        // The end: the coup's winning gates paid to the crowd too — "a" in pwr, whatever the coup (one side or the tie always
        // wins, and the crowd is on every gate).
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Contains(pfe.Data["pwr"]!.GetValue<string>().Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));
        Assert.Contains(pfe.Data["prd"]!.GetValue<string>().Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));

        // The player's rows alone: its bets and its round; the round's gates its stake alone, no other round's; the escrow took
        // its stake and paid it out, no more; and no entry on a name's account but its sign-up grant.
        Assert.Equal(2L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baccarat_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baccarat_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baccarat_round_player WHERE player_id <> {player.PlayerId}"));
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.baccarat_bet WHERE player_id = {player.PlayerId} LIMIT 1");
        Assert.Equal(15_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.baccarat_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.baccarat_round_gate WHERE round_id <> {round}"));
        var escrows = $"FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = {(short)AccountKind.BaccaratRoundEscrow}";
        Assert.Equal(15_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0)::bigint {escrows}"));
        Assert.Equal(-15_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount < 0), 0)::bigint {escrows}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({string.Join(',', names)})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.BaccaratRound})
            """));
    }

    /// <summary>
    /// A guest of the virtual table talks to the player at this host's table (§4.12, as Sicbo's): with the virtual table and
    /// its chat on, a crowd name at the table says something to the player who joined, as a line of the table under its own
    /// id written once, its name and its avatar: a line a player could have sent (BaccaratSession.ChatLine) that fits the
    /// client's box, kept in the table's history.
    /// </summary>
    [Fact]
    public async Task A_guest_of_the_virtual_table_talks_to_the_player_at_the_table_under_its_own_id()
    {
        const int Names = 10;
        await using var host = await HostAsync(virtualTable: true, botChat: true, crowdNames: Names);
        var names = new Dictionary<long, string>();
        for (var i = 1; i <= Names; i++)
        {
            var name = $"bacctalk{i:00}";
            names[(await host.SignUpAsync(name, name + "show")).PlayerId] = name + "show";
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names.Keys)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("bacc005", "baccshow5");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(BaccaratRoom.TableNamespace);

        // The player says nothing: a line is a guest's.
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        var content = line.Data["content"]!.GetValue<string>();
        var writer = long.Parse(content[..content.IndexOf(":::", StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        Assert.True(names.ContainsKey(writer), $"{writer} is no guest");
        Assert.Equal((names[writer], BaccaratRoom.AvatarOf(writer), BaccaratRoom.TableId), (line.Data["senderName"]!.GetValue<string>(), line.Data["av"]!.GetValue<string>(), line.Data["groupId"]!.GetValue<string>()));
        var id = writer.ToString(CultureInfo.InvariantCulture);
        var text = content[(id.Length + 3)..];
        Assert.DoesNotContain(":::", text, StringComparison.Ordinal);
        Assert.Equal(text, BaccaratSession.ChatLine(content, id));
        Assert.InRange(text.Length, 1, BaccaratChatComposer.MaxLength);

        await client.RequestAsync("get-chat-history", new JsonObject
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3971", ["groupId"] = BaccaratRoom.TableId, ["numberRecord"] = 40,
        });
        var history = await client.NextAsync(m => m.Event == "chat-history", Ct);
        Assert.Contains(content, history.Data["listMessageChat"]!.AsArray().Select(row => row!["content"]!.GetValue<string>()));
    }

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>The coup of a <c>cr</c>: "p1;p2[;p3]:two:final,b1;b2[;b3]:two:final" (GameWriter3971.ts:615-651).</summary>
    private static Coup CoupOf(string cr)
    {
        var hands = cr.Split(',').Select(hand => hand.Split(':')[0].Split(';').Select(code => new Card(int.Parse(code, CultureInfo.InvariantCulture))).ToList()).ToList();
        return new Coup(hands[0], hands[1]);
    }

    private static JsonObject Bet(string token, string gn, long idx, JsonArray stakes, string commandId) => new()
    {
        ["serviceId"] = "3971",
        ["bettingDetails"] = stakes.DeepClone(),
        ["token"] = token,
        ["gn"] = gn,
        ["idx"] = idx,
        ["commandId"] = commandId,
        ["version"] = 1,
    };

    /// <summary>Joins Baccarat — asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync("client-join-game-request", new JsonObject
            {
                ["serviceId"] = "3971", ["token"] = token, ["env"] = 0, ["lang"] = "vi", ["commandId"] = commandId, ["version"] = 1,
            });
            var answer = await client.NextAsync(m => m.Event is "nlr" or "ep", Ct);
            if (answer.Event == "nlr")
            {
                Assert.Equal(commandId, answer.Data["cId"]!.GetValue<string>());
                return answer.Data;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException("The table never opened.");
    }

    /// <param name="virtualTable">The virtual table on (Baccarat:Bots:Enabled): off by default.</param>
    /// <param name="botChat">Its chat on too.</param>
    /// <param name="crowdNames">
    /// When above 0, the crowd's names split for that many (Crowd:Uses naming the game's seats and guests, each name in its
    /// place for its whole stint).
    /// </param>
    private async Task<BaccaratHost> HostAsync(bool signUpClosed = false, bool virtualTable = false, bool botChat = false, int crowdNames = 0)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(420, open: true, "the tests", "open for the tests", Ct));
        return new BaccaratHost(db, signUpClosed, virtualTable, botChat, crowdNames);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Baccarat on the short schedule.</summary>
    private sealed class BaccaratHost : WebApplicationFactory<Program>
    {
        private readonly bool _signUpClosed;
        private readonly bool _virtualTable;
        private readonly bool _botChat;
        private readonly int _crowdNames;

        public BaccaratHost(TestDatabase db, bool signUpClosed, bool virtualTable, bool botChat, int crowdNames)
        {
            Db = db;
            _signUpClosed = signUpClosed;
            _virtualTable = virtualTable;
            _botChat = botChat;
            _crowdNames = crowdNames;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-bacc", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_signUpClosed)
            {
                builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            }

            if (_virtualTable)
            {
                builder.UseSetting(BaccaratBotOptions.EnabledKey, "true");
                builder.UseSetting(BaccaratBotOptions.ChatEnabledKey, _botChat ? "true" : "false");
            }

            if (_crowdNames > 0)
            {
                // Two fifths of the names in the game's seats, two fifths among its guests at the audience's peak, each for its
                // whole stint: of 40, ~16 candidates at any hour.
                var place = $"{CrowdUses.UsesKey}:{BaccaratOptions.KimTai.GameId}";
                var size = (_crowdNames * 2 / 5).ToString(CultureInfo.InvariantCulture);
                var stay = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture);
                builder.UseSetting(CrowdUses.ReserveKey, _crowdNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting($"{place}:Seats:Size", size);
                builder.UseSetting($"{place}:Seats:StayMinutes", stay);
                builder.UseSetting($"{place}:Guests:Size", size);
                builder.UseSetting($"{place}:Guests:StayMinutes", stay);
            }

            builder.ConfigureServices(services =>
                services.AddSingleton(BaccaratOptions.KimTai with { Schedule = Short }));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
