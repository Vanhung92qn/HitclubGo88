using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo end to end — the real game host pipeline, a real database, the cc30 socket spoken as the client speaks it
/// (docs/HOP-DONG-SICBO.md §3–5): rounds on a short schedule, a join, bets, the table's frames and the ledger after.
/// </summary>
public sealed class SicboGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    /// <summary>A round of 9.5 s: the live phases, shortened — betting kept long enough for a slow CI host to bet in it.</summary>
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

    [Fact]
    public async Task A_player_joins_bets_twice_with_one_number_and_is_paid_once_as_the_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo001", "sicboshow1");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);

        var nlr = await client.JoinAsync(player.Tokens.AccessToken);
        Assert.Equal(SicboWire.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        var row = nlr[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal(Grant, row["mn"]!.GetValue<long>());
        Assert.Equal($"{player.PlayerId}:sicboshow1:{SicboRoom.AvatarOf(player.PlayerId)}:100000:0:", row["pi"]!.GetValue<string>());
        var table = nlr[SicboWire.TableId]!;
        Assert.Equal(1_000, table["bam"]!.GetValue<long>());
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000", table["rob"]!.GetValue<string>());
        Assert.Equal("presence-3979", nlr["gc"]!.GetValue<string>());

        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();

        // The same request twice — the client resends what it has no answer for: both answered, taken once. Its gates as the
        // client writes them, strings (bt-betting-gate-manager.ts:215-222): read as numbers only, every real bet was refused.
        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "1", ["betAmount"] = 5_000 } };
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, gn, 1, stakes, "b-1"));
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, gn, 1, stakes, "b-2"));
        var answered = new List<string>();
        long lastVersion = 0;
        while (answered.Count < 2)
        {
            var cbr = await client.NextAsync(m => m.Event == "cbr", Ct);
            answered.Add(cbr.Data["cId"]!.GetValue<string>());
            Assert.True(cbr.Data["v"]!.GetValue<long>() > lastVersion, "Rows reach the client in the order of their versions.");
            lastVersion = cbr.Data["v"]!.GetValue<long>();
            Assert.Equal("1:50,3:100", cbr.Data["pbd"]!.GetValue<string>());
            Assert.Equal(15_000, cbr.Data["ttb"]!.GetValue<long>());
            Assert.Equal(Grant - 15_000, cbr.Data["mn"]!.GetValue<long>());
            Assert.Equal(gn, cbr.Data["gn"]!.GetValue<string>());
        }

        Assert.Equal(["b-1", "b-2"], answered.Order());

        // The table's money: told by tbr while bets are taken — or, a batch landing just before the close, by the lock's tsu
        // at the latest (the client takes tbd from either, GameWriter3979.ts:376-383).
        var totals = await client.NextAsync(m => m.Event == "tbr" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
        Assert.Equal("1:50,3:100", totals.Data["tbd"]!.GetValue<string>());
        Assert.Equal(gn, totals.Data["gn"]!.GetValue<string>());

        var pse = await client.NextAsync(m => m.Event == "pse", Ct);
        var faces = pse.Data["dr"]!.GetValue<string>().Split(':')[0].Split(',').Select(int.Parse).ToArray();
        var dice = new Dice(faces[0], faces[1], faces[2]);
        var keyR = pse.Data["keyR"]!.GetValue<string>();
        var key = pse.Data["key"]!.GetValue<string>();
        // The commitment is binding (the owner reverted V554): keyR is the dice as "d1-d2-d3", so the MD5 shown before the
        // bets encodes the result. It opens with keyR and key exactly as the client recomputes it.
        Assert.Equal(Commitment.KeyROf(dice), keyR);
        Assert.True(Commitment.IsKey(key));
        Assert.Equal(betting.Data["md5"]!.GetValue<string>(), Commitment.Md5Of(keyR, key));

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        var bonus = pse.Data["gb"] is { } gb
            ? new RoundBonus(int.Parse(gb.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture), int.Parse(gb.GetValue<string>().Split(':')[1], CultureInfo.InvariantCulture))
            : (RoundBonus?)null;
        var returned = RoundRules.Settle([new PlacedBet(1, player.PlayerId, 3, 10_000), new PlacedBet(2, player.PlayerId, 1, 5_000)], dice, bonus).TotalReturned;
        Assert.Equal(returned, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(gn, pfe.Data["gn"]!.GetValue<string>());

        var balances = await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct);
        Assert.Equal(Grant - 15_000 + returned, Assert.Single(balances).Gold);
    }

    /// <summary>
    /// The players see each other (owner's web test, 2026-10-12: empty seats, nobody else's chips): a new round seats them,
    /// richest first — the bots are off here, so the count is theirs —, and each sees the other's bets fly from its seat (tbr
    /// lbd) beside the seats' money (psm). The money a bet leaves reaches the table by the bus, whose relay this host lacks.
    /// </summary>
    [Fact]
    public async Task Players_at_the_table_are_seated_from_the_next_round_and_see_each_others_bets()
    {
        await using var host = await HostAsync();
        var first = await host.SignUpAsync("sicbo005", "sicboshow5");
        var second = await host.SignUpAsync("sicbo006", "sicboshow6");
        await using var one = await host.ConnectAsync(first.Tokens.AccessToken);
        await using var two = await host.ConnectAsync(second.Tokens.AccessToken);
        await one.JoinAsync(first.Tokens.AccessToken);
        await two.JoinAsync(second.Tokens.AccessToken);
        await one.OpenChannelAsync(SicboWire.TableNamespace);
        await two.OpenChannelAsync(SicboWire.TableNamespace);

        // Equal money: the lower id first. A round seated while the second was joining does not have it: the next one does.
        var seats = string.Join(',', new[] { first, second }.OrderBy(p => p.PlayerId).Select(p => $"{p.PlayerId}:{p.DisplayName}:{SicboRoom.AvatarOf(p.PlayerId)}:100000:"));
        var start = await two.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0 && m.Data["ps"]!.GetValue<string>() == seats, Ct);
        Assert.Equal(2, start.Data["cp"]!.GetValue<int>());
        var gn = start.Data["gn"]!.GetValue<string>();
        await one.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);

        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "1", ["betAmount"] = 5_000 } };
        await one.RequestAsync("client-betting-request", Bet(first.Tokens.AccessToken, gn, 1, stakes, "b-1"));

        var tbr = await two.NextAsync(m => m.Event == "tbr" && m.Data["lbd"]!.AsArray().Count > 0, Ct);
        Assert.Equal($$"""[{"{{first.PlayerId}}":"1:50,3:100"}]""", tbr.Data["lbd"]!.ToJsonString());
        Assert.Equal("1:50,3:100", tbr.Data["tbd"]!.GetValue<string>());
        Assert.Equal(
            new[] { first.PlayerId, second.PlayerId }.Order().Select(id => id.ToString(CultureInfo.InvariantCulture)),
            tbr.Data["psm"]!.GetValue<string>().Split(',').Select(entry => entry.Split(':')[0]));
    }

    [Fact]
    public async Task A_bet_on_another_round_number_is_refused_with_the_code_that_makes_the_client_drop_it()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo002", "sicboshow2");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);
        await client.JoinAsync(player.Tokens.AccessToken);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);

        // While the table takes bets: refused for its round number alone, never placed on the round that runs.
        var stakes = new JsonArray { new JsonObject { ["type"] = 3, ["betAmount"] = 1_000 } };
        await client.RequestAsync("client-betting-request", Bet(player.Tokens.AccessToken, "#999999", 1, stakes, "late-1"));

        var ep = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal("""[{"code":"0031","commandId":"late-1"}]""", ep.Payload.ToJsonString());
        Assert.Equal(Grant, Assert.Single(await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct)).Gold);
    }

    /// <summary>
    /// A request names in its remains the client's requests still unanswered, whose chips its totals hold again: one of them
    /// refused, the client gave those chips back, so the request is refused too — never charged for chips shown returned
    /// (owner's web test, 2026-10-13). Refused by the session (a gate out of range) or by the round (below the minimum);
    /// what names none is taken at its totals alone, and a remains the client never writes is refused.
    /// </summary>
    [Fact]
    public async Task A_request_naming_in_its_remains_a_refused_one_is_refused_and_one_naming_none_is_taken()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo007", "sicboshow7");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var gn = (await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct)).Data["gn"]!.GetValue<string>();

        static JsonArray On(string gate, long amount) => [new JsonObject { ["type"] = gate, ["betAmount"] = amount }];

        // Each pair sent back to back, as the client sends a request while the one before is unanswered.
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, On("60", 1_000), "b-1"));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 2, On("3", 2_000), "b-2", remains: "1"));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 3, On("3", 500), "b-3"));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 4, On("3", 1_500), "b-4", remains: "3"));
        var refused = new Dictionary<string, string>();
        while (refused.Count < 4)
        {
            var answer = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
            Assert.Equal("ep", answer.Event);
            Assert.Equal("0031", answer.Payload[0]!["code"]!.GetValue<string>());
            var commandIds = answer.Payload[0]!["commandId"]!.GetValue<string>();
            refused.Add(commandIds.Split(';')[0], commandIds);
        }

        Assert.Equal(["b-1", "b-2", "b-3", "b-4"], refused.Keys.Order());
        // A refusal names again the refused requests its remains name: a client that missed their ep (Idle_Mode drops a
        // 0031) forgets them then, and its later requests stop naming them. b-1 was refused before b-2 reached the writer.
        Assert.Equal("b-2;b-1", refused["b-2"]);

        await client.RequestAsync("client-betting-request", Bet(token, gn, 5, On("3", 1_000), "b-5"));
        var cbr = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal(("cbr", "b-5"), (cbr.Event, cbr.Data["cId"]!.GetValue<string>()));
        Assert.Equal("3:10", cbr.Data["pbd"]!.GetValue<string>());
        Assert.Equal(Grant - 1_000, cbr.Data["mn"]!.GetValue<long>());

        await client.RequestAsync("client-betting-request", Bet(token, gn, 6, On("2", 1_000), "b-6", remains: "5,x"));
        var malformed = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal(("ep", "b-6"), (malformed.Event, malformed.Payload[0]!["commandId"]!.GetValue<string>()));
        Assert.Equal(Grant - 1_000, Assert.Single(await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct)).Gold);
    }

    /// <summary>
    /// A copy of a bet placed in the round — the client resends a command it has no ack for after ~1.5 s, the same command
    /// under the same commandId (game-network.ts CommandManager.onCannotSendMessage) — is left to the first one's answer,
    /// whether it comes while the first waits for its batch or after its answer: one cbr, charged once. Refused beside the
    /// first (the socket's cap), the client took back chips the first was then charged; refused after it, the refusal was
    /// noted against a bet that was taken (reviews of the remains fix, 2026-10-13).
    /// </summary>
    [Fact]
    public async Task A_copy_of_a_bet_placed_in_the_round_is_left_to_the_first_ones_answer()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo008", "sicboshow8");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        // A round from its start: its whole betting time ahead.
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var gn = (await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct)).Data["gn"]!.GetValue<string>();

        // The round's row held: a batch reads it FOR SHARE, so the first copy waits in its batch.
        await using var connection = await host.Db.Admin.OpenConnectionAsync(Ct);
        await using var hold = await connection.BeginTransactionAsync(Ct);
        await using (var round = new NpgsqlCommand("SELECT 1 FROM game.sicbo_round WHERE id = (SELECT max(id) FROM game.sicbo_round) FOR UPDATE", connection, hold))
        {
            await round.ExecuteNonQueryAsync(Ct);
        }

        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 2_000 } };
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "c-1"));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "c-1"));
        // Answered at once on the socket's loop, after the two: once it is, the copy has been read.
        await client.RequestAsync("client-betting-request", Bet(token, "#999999", 2, stakes, "probe"));
        var probe = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal(("ep", "probe"), (probe.Event, probe.Payload[0]!["commandId"]!.GetValue<string>()));
        await hold.RollbackAsync(Ct);

        var answer = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal(("cbr", "c-1"), (answer.Event, answer.Data["cId"]!.GetValue<string>()));
        Assert.Equal("3:20", answer.Data["pbd"]!.GetValue<string>());

        // A copy after its answer: left to it too.
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "c-1"));
        await client.RequestAsync("client-betting-request", Bet(token, "#999999", 3, stakes, "probe-2"));
        var second = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
        Assert.Equal(("ep", "probe-2"), (second.Event, second.Payload[0]!["commandId"]!.GetValue<string>()));
        // Nothing more for it before the round locks.
        var after = await client.NextAsync(m => m.Event is "ep" or "cbr" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
        Assert.Equal("tsu", after.Event);
        // Charged once. Asked of the entries, not of the balance: on a loaded machine the round is settled, and a win paid, by now.
        Assert.Equal(-2_000L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT coalesce(sum(e.amount), 0)::bigint
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = {player.PlayerId} AND e.amount < 0
            """));
    }

    /// <summary>
    /// A chat line is told under its writer's id once: the client writes its id before every line it sends
    /// (ChatPopup3979.ts:418-425) — written again by the host, the client stripped one and showed an emotion as
    /// "2:::Emotion_23" (owner's web test, 2026-10-13). The table's history holds it so too. A line under another id, or an
    /// emotion the client does not have, is not told.
    /// </summary>
    [Fact]
    public async Task A_chat_line_is_told_under_its_writers_id_once_and_a_line_under_another_id_is_not_told()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo009", "sicboshow9");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        JsonObject Chat(string content) => new()
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3979", ["groupId"] = SicboWire.TableId, ["content"] = content,
        };

        await client.RequestAsync("chat-message", Chat("999999999:::Emotion_23"));
        await client.RequestAsync("chat-message", Chat(id + ":::Emotion_31"));
        await client.RequestAsync("chat-message", Chat(id + ":::Emotion_23"));
        // Told in the order sent: the first line told is the one taken.
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        Assert.Equal((id + ":::Emotion_23", "sicboshow9"), (line.Data["content"]!.GetValue<string>(), line.Data["senderName"]!.GetValue<string>()));

        await client.RequestAsync("get-chat-history", new JsonObject
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3979", ["groupId"] = SicboWire.TableId, ["numberRecord"] = 40,
        });
        var history = await client.NextAsync(m => m.Event == "chat-history", Ct);
        Assert.Equal([id + ":::Emotion_23"], history.Data["listMessageChat"]!.AsArray().Select(row => row!["content"]!.GetValue<string>()));
    }

    /// <summary>
    /// A socket renews its own access token while its login lives (owner, 2026-10-13: "Gia hạn như live" — the lobby's
    /// 15-minute token ran out under a seated player): at the join, then on exTkn at most once every four minutes, told as
    /// update-token. The new token is a live one, and the socket answers to it and to the one before; an exTkn too soon, or
    /// naming a token not the socket's, renews nothing.
    /// </summary>
    [Fact]
    public async Task A_socket_renews_its_token_at_the_join_and_answers_to_the_new_one_and_the_one_before()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo010", "sicboshow10");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);

        var renewal = await client.NextAsync(m => m.Event == "update-token", Ct);
        var renewed = renewal.Data["token"]!.GetValue<string>();
        Assert.NotEqual(token, renewed);
        Assert.Equal(player.PlayerId, (await host.Identity.AuthenticateAccessTokenAsync(renewed, Ct))?.PlayerId);

        await client.RequestAsync("exTkn", new JsonObject { ["tkn"] = renewed, ["cId"] = "x-1", ["sId"] = "0000" });
        await client.RequestAsync("exTkn", new JsonObject { ["tkn"] = "not-the-sockets", ["cId"] = "x-2", ["sId"] = "0000" });
        await client.RequestAsync("glt", new JsonObject { ["token"] = renewed, ["serviceId"] = "3979", ["commandId"] = "g-1" });
        await client.RequestAsync("glt", new JsonObject { ["token"] = token, ["serviceId"] = "3979", ["commandId"] = "g-2" });
        // In the order sent: neither exTkn told anything before the two answers, nor either glt — four minutes have not
        // passed since the join's renewal.
        var answered = new List<string>();
        while (answered.Count < 2)
        {
            var message = await client.NextAsync(m => m.Event is "mst" or "update-token", Ct);
            Assert.Equal("mst", message.Event);
            answered.Add(message.Data["cId"]!.GetValue<string>());
        }

        Assert.Equal(["g-1", "g-2"], answered);
    }

    /// <summary>
    /// A socket back by a glt — the client's catch-up on a new socket after a reconnect, without a join (BGT:367-411) — renews
    /// its token as a join does: the one it came back with may be near its end, and the client never asks for one (its exTkn
    /// timer is never started, Cc30Tokens). Once: a glt again within four minutes renews nothing.
    /// </summary>
    [Fact]
    public async Task A_socket_back_by_a_glt_renews_its_token_once()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo012", "sicboshow12");
        var token = player.Tokens.AccessToken;
        // The first socket waits for a round the table shows; the client comes back on a second one.
        await using var first = await host.ConnectAsync(token);
        await first.JoinAsync(token);
        await using var client = await host.ConnectAsync(token);
        await client.RequestAsync("glt", new JsonObject { ["token"] = token, ["serviceId"] = "3979", ["commandId"] = "g-1" });

        Assert.Equal("g-1", (await client.NextAsync(m => m.Event is "mst" or "update-token", Ct)).Data["cId"]!.GetValue<string>());
        var renewal = await client.NextAsync(m => m.Event is "mst" or "update-token", Ct);
        Assert.Equal("update-token", renewal.Event);
        var renewed = renewal.Data["token"]!.GetValue<string>();
        Assert.Equal(player.PlayerId, (await host.Identity.AuthenticateAccessTokenAsync(renewed, Ct))?.PlayerId);

        await client.RequestAsync("glt", new JsonObject { ["token"] = renewed, ["serviceId"] = "3979", ["commandId"] = "g-2" });
        await client.RequestAsync("glt", new JsonObject { ["token"] = renewed, ["serviceId"] = "3979", ["commandId"] = "g-3" });
        var answered = new List<string>();
        while (answered.Count < 2)
        {
            var message = await client.NextAsync(m => m.Event is "mst" or "update-token", Ct);
            Assert.Equal("mst", message.Event);
            answered.Add(message.Data["cId"]!.GetValue<string>());
        }

        Assert.Equal(["g-2", "g-3"], answered);
    }

    /// <summary>
    /// A guest of the virtual table talks to the player at this host's table (bot chat, owner 2026-10-13): with the virtual
    /// table and its chat on, the one bot of the roster — a guest at the table — says something to the player who joined, as
    /// a line of the table under its own id written once, its name and its avatar: a line a player could have sent
    /// (SicboSession.ChatLine) that fits the client's box, kept in the table's history.
    /// </summary>
    [Fact]
    public async Task A_guest_of_the_virtual_table_talks_to_the_player_at_the_table_under_its_own_id()
    {
        await using var host = await HostAsync(virtualTable: true, botChat: true);
        // Before the host starts: the roster is read when it does.
        var provisioned = await host.Identity.ProvisionBotAsync("sicbobot01", "sicbobotshow1", Ct);
        Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
        var bot = provisioned.Value;
        var player = await host.SignUpAsync("sicbo011", "sicboshow11");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var id = bot.ToString(CultureInfo.InvariantCulture);

        // The player says nothing: a line is the bot's.
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        Assert.Equal(("sicbobotshow1", SicboRoom.AvatarOf(bot), SicboWire.TableId), (line.Data["senderName"]!.GetValue<string>(), line.Data["av"]!.GetValue<string>(), line.Data["groupId"]!.GetValue<string>()));
        var content = line.Data["content"]!.GetValue<string>();
        Assert.StartsWith(id + ":::", content, StringComparison.Ordinal);
        var text = content[(id.Length + 3)..];
        Assert.DoesNotContain(":::", text, StringComparison.Ordinal);
        Assert.Equal(text, SicboSession.ChatLine(content, id));
        Assert.InRange(text.Length, 1, SicboChatComposer.MaxLength);

        await client.RequestAsync("get-chat-history", new JsonObject
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3979", ["groupId"] = SicboWire.TableId, ["numberRecord"] = 40,
        });
        var history = await client.NextAsync(m => m.Event == "chat-history", Ct);
        Assert.Contains(content, history.Data["listMessageChat"]!.AsArray().Select(row => row!["content"]!.GetValue<string>()));
    }

    /// <summary>
    /// The virtual table (owner, 2026-10-13: every Sicbo bot is display-only) shown to a real socket and written nowhere:
    /// the richest guests in the seats after the player — the players list (getTablePlayers) shows nobody standing richer than
    /// a seated one —, the crowd's chips flying on the gates under "a", the table's money — the player's and the virtual
    /// table's — in tbd, the end of the round on the round's own dice with the virtual table's wins in pfe. Then the database
    /// holds the player's rows alone: its bets, its round, its ledger entries — no bot's, though the guests are real bots of
    /// the roster.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        await using var host = await HostAsync(virtualTable: true);
        // Before the host starts: the roster is read when it does.
        var bots = new List<long>();
        for (var i = 1; i <= 10; i++)
        {
            var provisioned = await host.Identity.ProvisionBotAsync($"sicboguest{i:00}", $"guestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            bots.Add(provisioned.Value);
        }

        var player = await host.SignUpAsync("sicbo012", "sicboshow12");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // A round from its start: the seven richest at the table sit, the player or a guest alike, the richest first (owner,
        // 2026-10-14: "người với bot như nhau, ai nhiều tiền thì được ngồi ghế"), with their money (in hundredths).
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(SicboWire.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat =>
        {
            Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), bots);
            Assert.InRange(decimal.Parse(seat[3], CultureInfo.InvariantCulture) * 100, SicboVirtualTable.LeastMoney, BotSeats.MaxSeatMoney);
        });

        // The players list, asked in the round as the client asks it: every guest, and nobody left standing — a guest or the
        // player — holds more than a seated one (owner, 2026-10-13: "người chơi cùng bàn lại nhiều tiền hơn người ngồi ghế").
        // Only the seated guests bet, never below the richest standing: so whenever in the round it is asked.
        using var http = host.CreateClient();
        using var ask = new HttpRequestMessage(HttpMethod.Post, SicboRest.TablePlayersPath)
        {
            Content = new StringContent("""{"currPage":1,"pageSize":100}""", Encoding.UTF8, "application/json"),
        };
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var listAnswer = await http.SendAsync(ask, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, listAnswer.StatusCode);
        var listed = JsonNode.Parse(await listAnswer.Content.ReadAsStringAsync(Ct))!["data"]!["players"]!.GetValue<string>().Split(',')
            .Select(row => row.Split(':'))
            .ToDictionary(row => long.Parse(row[0], CultureInfo.InvariantCulture), row => decimal.Parse(row[3], CultureInfo.InvariantCulture));
        Assert.All(bots, bot => Assert.True(listed.ContainsKey(bot), $"guest {bot} listed"));
        var seated = seats.Select(seat => long.Parse(seat[0], CultureInfo.InvariantCulture)).ToHashSet();
        var poorestSeat = seated.Min(seat => listed[seat]);
        Assert.All(listed.Where(entry => !seated.Contains(entry.Key)), entry => Assert.True(entry.Value <= poorestSeat, $"standing {entry.Key} with {entry.Value}, a seat with {poorestSeat}"));
        // The count: the player, the ten guests and the audience.
        Assert.True(start.Data["cp"]!.GetValue<int>() > 11 + 100);
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "1", ["betAmount"] = 5_000 } };
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "v-1"));

        // Every tbr until the lock: the crowd's chips under "a" on gates of every kind, the seats' money within its bounds.
        var crowdGates = new HashSet<int>();
        Cc30Message lockFrame;
        while (true)
        {
            var frame = await client.NextAsync(m => (m.Event == "tbr" && m.Data["gn"]!.GetValue<string>() == gn) || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
            if (frame.Event == "tsu")
            {
                lockFrame = frame;
                break;
            }

            foreach (var entry in frame.Data["lbd"]!.AsArray().Select(item => item!.AsObject().Single()))
            {
                foreach (var gate in entry.Value!.GetValue<string>().Split(','))
                {
                    // Every amount a sum of chips: whole thousands, so whole tens in hundredths.
                    Assert.Equal(0, decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) % 10);
                    if (entry.Key == "a")
                    {
                        crowdGates.Add(int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture));
                    }
                }
            }

            Assert.All(frame.Data["psm"]!.GetValue<string>().Split(',').Where(seat => !seat.StartsWith(id + ":", StringComparison.Ordinal)), seat =>
                Assert.InRange(decimal.Parse(seat.Split(':')[1], CultureInfo.InvariantCulture) * 100, SicboVirtualTable.LeastMoney, BotSeats.MaxSeatMoney));
        }

        Assert.True(crowdGates.Count >= 20, $"the crowd's chips flew on {crowdGates.Count} gates");
        var money = lockFrame.Data["tbd"]!.GetValue<string>().Split(',').ToDictionary(
            gate => int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture),
            gate => (long)(decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) * 100));
        Assert.True(money[3] > 10_000 && money[1] > 5_000, "the table holds the player's money and the virtual table's");

        // The end on the round's own dice: each winning gate's net over the table is all its money × (rate × bonus − 1).
        var pse = await client.NextAsync(m => m.Event == "pse", Ct);
        var faces = pse.Data["dr"]!.GetValue<string>().Split(':')[0].Split(',').Select(int.Parse).ToArray();
        var dice = new Dice(faces[0], faces[1], faces[2]);
        var bonus = pse.Data["gb"] is { } gb
            ? new RoundBonus(int.Parse(gb.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture), int.Parse(gb.GetValue<string>().Split(':')[1], CultureInfo.InvariantCulture))
            : (RoundBonus?)null;
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        long Times(int gate) => Paytable.ReturnMultiple(Gates.Of(gate), dice) * (bonus is { } b && b.GateId == gate ? b.Multiplier : 1);
        Assert.Equal(
            string.Join(',', Gates.Winning(dice).Where(money.ContainsKey).Select(gate => $"{gate}:{SicboFrames.Hundredths(money[gate] * (Times(gate) - 1))}")),
            pfe.Data["tbr"]!.GetValue<string>());
        // The player's own, its own alone.
        var returned = RoundRules.Settle([new PlacedBet(1, player.PlayerId, 3, 10_000), new PlacedBet(2, player.PlayerId, 1, 5_000)], dice, bonus).TotalReturned;
        Assert.Equal(returned, pfe.Data["wam"]!.GetValue<long>());

        // Nothing of the virtual table in the database: the player's rows alone, the bots' ledger as provisioned. A player's
        // accounts only: an escrow's owner is its round, whose id a bot's may equal.
        var others = string.Join(',', bots);
        var players = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
        Assert.Equal(2L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round_player WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({players}) AND a.owner_id IN ({others})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.SicboRound})
            """));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = {LedgerReferenceKind.SicboRound}
               AND a.kind IN ({players}) AND a.owner_id <> {player.PlayerId}
            """));
    }

    /// <summary>
    /// With the crowd's names split (Crowd:Uses naming Sicbo's seats and guests; owner, 2026-10-16: wallet bots for card games
    /// only — docs/THIET-KE-BOT-CHUNG.md §3.1), the table's guests are crowd names (kind 3): the seats hold names or the player,
    /// the richest first, nobody standing richer. And the database holds the player's rows alone (server-b6): its bets, its
    /// round, the round's gates and escrow its stake alone — and no ledger entry on any name's account but its sign-up grant.
    /// </summary>
    [Fact]
    public async Task With_crowd_names_the_guests_are_names_and_the_database_holds_only_the_players_own()
    {
        const int Names = 40;
        await using var host = await HostAsync(virtualTable: true, crowdNames: Names);
        // Before the host starts: the names are read when it does. A crowd name holds no wallet on production; here they are
        // signed-up players made kind 3, so that an entry on a name's account would show.
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"sicbocrowd{i:00}", $"crowdshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("sicbo013", "sicboshow13");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.JoinAsync(token);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // A round from its start: seven seats, names or the player, the richest first.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(SicboWire.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat => Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), names));

        // The players list: names and the player only, nobody standing richer than a seat.
        using var http = host.CreateClient();
        using var ask = new HttpRequestMessage(HttpMethod.Post, SicboRest.TablePlayersPath)
        {
            Content = new StringContent("""{"currPage":1,"pageSize":100}""", Encoding.UTF8, "application/json"),
        };
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var listAnswer = await http.SendAsync(ask, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, listAnswer.StatusCode);
        var listed = JsonNode.Parse(await listAnswer.Content.ReadAsStringAsync(Ct))!["data"]!["players"]!.GetValue<string>().Split(',')
            .Select(row => row.Split(':'))
            .ToDictionary(row => long.Parse(row[0], CultureInfo.InvariantCulture), row => decimal.Parse(row[3], CultureInfo.InvariantCulture));
        Assert.All(listed.Keys, listedId => Assert.True(listedId == player.PlayerId || names.Contains(listedId), $"{listedId} is no name"));
        var seated = seats.Select(seat => long.Parse(seat[0], CultureInfo.InvariantCulture)).ToHashSet();
        var poorestSeat = seated.Min(seat => listed[seat]);
        Assert.All(listed.Where(entry => !seated.Contains(entry.Key)), entry => Assert.True(entry.Value <= poorestSeat, $"standing {entry.Key} with {entry.Value}, a seat with {poorestSeat}"));

        // The player bets, the round runs to its end.
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        var stakes = new JsonArray { new JsonObject { ["type"] = "3", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "1", ["betAmount"] = 5_000 } };
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, stakes, "v-1"));
        await client.NextAsync(m => m.Event == "pfe", Ct);

        // The player's rows alone: its bets and its round; the round's gates its stake alone, no other round's; the escrow took
        // its stake and paid it out, no more; and no entry on a name's account but its sign-up grant.
        Assert.Equal(2L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round_player WHERE player_id <> {player.PlayerId}"));
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.sicbo_bet WHERE player_id = {player.PlayerId} LIMIT 1");
        Assert.Equal(15_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.sicbo_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round_gate WHERE round_id <> {round}"));
        var escrows = $"FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = {(short)AccountKind.SicboRoundEscrow}";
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
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.SicboRound})
            """));
    }

    [Fact]
    public async Task A_catch_up_joins_a_new_socket_and_answers_under_its_command_id()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo003", "sicboshow3");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);
        await client.JoinAsync(player.Tokens.AccessToken);
        await using var again = await host.ConnectAsync(player.Tokens.AccessToken);

        // A reconnected client sends no join: its panic mode asks glt (BTGameStateTable.ts:367-420).
        await again.RequestAsync("glt", new JsonObject { ["token"] = player.Tokens.AccessToken, ["serviceId"] = "3979", ["commandId"] = "g-1" });

        var mst = await again.NextAsync(m => m.Event == "mst", Ct);
        Assert.Equal("g-1", mst.Data["commandId"]!.GetValue<string>());
        Assert.Equal("g-1", mst.Data["cId"]!.GetValue<string>());
        Assert.NotNull(mst.Data[player.PlayerId.ToString(CultureInfo.InvariantCulture)]);
        Assert.NotNull(mst.Data[SicboWire.TableId]!["rh"]);
    }

    /// <summary>
    /// The client leaves with socket.io's DISCONNECT on the root, "41" (GN:4780-4784): when it logs in again or leaves the
    /// game. A goodbye — closed normally, never taken for a packet the client could not have sent (first web test,
    /// 2026-10-12).
    /// </summary>
    [Fact]
    public async Task The_clients_goodbye_on_the_root_closes_the_socket_normally()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo004", "sicboshow4");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);

        await client.SendTextAsync("41");

        Assert.Equal(WebSocketCloseStatus.NormalClosure, await client.ReceiveCloseAsync());
    }

    [Fact]
    public async Task A_socket_without_a_live_access_token_is_refused_before_the_upgrade()
    {
        await using var host = await HostAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => host.ConnectAsync("not-a-token"));
    }

    /// <summary>
    /// The operator closes the game: the running round still pays, then — once its result and balances are out — the seated
    /// socket is pushed 0099 (ServerMaintain), on which the BT client shows the maintenance notice and leaves. The 30 s
    /// stale-round trigger is untouched; this is the prompt, switch-driven push.
    /// </summary>
    [Fact]
    public async Task A_seated_player_is_pushed_server_maintain_when_the_game_is_closed_after_the_round()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("sicbo014", "sicboshow14");
        await using var client = await host.ConnectAsync(player.Tokens.AccessToken);
        await client.JoinAsync(player.Tokens.AccessToken);
        await client.OpenChannelAsync(SicboWire.TableNamespace);
        // A round is running: the player is seated in it.
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SicboVariants.TaiPhuGameId, open: false, "the tests", "closed for the tests", Ct));

        var maintenance = await client.NextAsync(
            m => m.Event == "ep" && m.Payload is JsonArray { Count: > 0 } codes && (string?)codes[0]!["code"] == SicboWire.ServerMaintain,
            Ct);
        Assert.Equal(SicboWire.ServerMaintain, maintenance.Payload[0]!["code"]!.GetValue<string>());
    }

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

    /// <param name="remains">The client's requests still unanswered, "1,2" (BGT:531/541); absent when there is none.</param>
    private static JsonObject Bet(string token, string gn, long idx, JsonArray stakes, string commandId, string? remains = null)
    {
        var bet = new JsonObject
        {
            ["serviceId"] = "3979",
            ["bettingDetails"] = stakes.DeepClone(),
            ["token"] = token,
            ["gn"] = gn,
            ["idx"] = idx,
            ["commandId"] = commandId,
        };
        if (remains is not null)
        {
            bet["remains"] = remains;
        }

        return bet;
    }

    /// <param name="virtualTable">The virtual table on (Sicbo:Bots:Enabled): off by default, as on staging.</param>
    /// <param name="botChat">Its chat on too.</param>
    /// <param name="crowdNames">
    /// When above 0, the crowd's names split for that many (Crowd:Uses naming Sicbo's seats and guests, each name in its place
    /// for its whole stint): the guests are crowd names, not the bots' roster.
    /// </param>
    private async Task<SicboHost> HostAsync(bool virtualTable = false, bool botChat = false, int crowdNames = 0)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SicboVariants.TaiPhuGameId, open: true, "the tests", "open for the tests", Ct));
        return new SicboHost(db, virtualTable, botChat, crowdNames);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Sicbo on the short schedule.</summary>
    private sealed class SicboHost : GameHostFactory
    {
        private readonly bool _virtualTable;
        private readonly bool _botChat;
        private readonly int _crowdNames;

        public SicboHost(TestDatabase db, bool virtualTable, bool botChat, int crowdNames)
        {
            Db = db;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-sicbo", 4, System.Net.IPAddress.Loopback, "test-agent/1.0")), Ct);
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
            if (_virtualTable)
            {
                builder.UseSetting(SicboBotOptions.EnabledKey, "true");
                builder.UseSetting(SicboBotOptions.ChatEnabledKey, _botChat ? "true" : "false");
            }

            if (_crowdNames > 0)
            {
                // Two fifths of the names in Sicbo's seats, two fifths among its guests at the audience's peak, each for its
                // whole stint: of 40, ~16 candidates at any hour.
                var place = $"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}";
                var size = (_crowdNames * 2 / 5).ToString(CultureInfo.InvariantCulture);
                var stay = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture);
                builder.UseSetting(CrowdUses.ReserveKey, _crowdNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting($"{place}:Seats:Size", size);
                builder.UseSetting($"{place}:Seats:StayMinutes", stay);
                builder.UseSetting($"{place}:Guests:Size", size);
                builder.UseSetting($"{place}:Guests:StayMinutes", stay);
            }

            builder.ConfigureServices(services =>
                services.AddSingleton(new SicboVariant(SicboVariants.TaiPhuGameId, Short, 1_000, GateLimits.Measured, BonusOdds.Approved)));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>A server message as the client reads it: its namespace, event and data.</summary>
    internal sealed record Cc30Message(string Namespace, string Event, string Channel, JsonNode Payload)
    {
        public JsonObject Data => Payload.AsObject();
    }

    /// <summary>The client's side of a cc30 socket (GN:1213-1345, 1449-1503, 1535-1552), as these tests need it.</summary>
    internal sealed class Cc30Client(WebSocket socket) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
        private long _ack;
        private Cc30Key _key = Cc30Key.FromSessionId(null);

        /// <summary>The opening as the live server writes it: open, root connect, socket-info with the key's session id.</summary>
        public async Task OpenAsync()
        {
            var open = await ReceiveTextAsync();
            Assert.StartsWith("0{", open, StringComparison.Ordinal);
            var handshake = JsonNode.Parse(open[1..])!;
            Assert.Equal(10_000, handshake["pingInterval"]!.GetValue<int>());
            Assert.Equal("40", await ReceiveTextAsync());
            var info = await ReceiveTextAsync();
            Assert.StartsWith("42[\"socket-info\"", info, StringComparison.Ordinal);
            var sessionId = JsonNode.Parse(info[2..])![1]!["sId"]!.GetValue<string>();
            Assert.Equal(handshake["sid"]!.GetValue<string>(), sessionId);
            _key = Cc30Key.FromSessionId(sessionId);

            await socket.SendAsync("2"u8.ToArray(), WebSocketMessageType.Text, true, Ct);
            Assert.Equal("3", await ReceiveTextAsync());
        }

        /// <summary>Joins — asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
        public async Task<JsonObject> JoinAsync(string token)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
                await RequestAsync("client-join-game-request", new JsonObject
                {
                    ["serviceId"] = "3979", ["token"] = token, ["env"] = 0, ["lang"] = "vi", ["commandId"] = commandId,
                });
                var answer = await NextAsync(m => m.Event is "nlr" or "ep", Ct);
                if (answer.Event == "nlr")
                {
                    Assert.Equal(commandId, answer.Data["cId"]!.GetValue<string>());
                    return answer.Data;
                }

                await Task.Delay(200, Ct);
            }

            throw new InvalidOperationException("The table never opened.");
        }

        public Task SendTextAsync(string text) => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, Ct);

        /// <summary>The close the server sends, the messages before it read past.</summary>
        public async Task<WebSocketCloseStatus?> ReceiveCloseAsync()
        {
            while (true)
            {
                var (type, _) = await ReceiveAsync();
                if (type == WebSocketMessageType.Close)
                {
                    return socket.CloseStatus;
                }
            }
        }

        public async Task OpenChannelAsync(string namespaceName)
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes($"40{namespaceName}?token=x&sv=v5,"), WebSocketMessageType.Text, true, Ct);
            Assert.Equal($"40{namespaceName},", await ReceiveTextAsync(skipEvents: true));
        }

        /// <summary>A q52 request (GN:1449-1503): its text with the client's placeholder, then its attachment XOR the key.</summary>
        public async Task RequestAsync(string eventName, JsonObject data)
        {
            var id = Interlocked.Increment(ref _ack);
            var envelope = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("N"),
                ["da"] = new JsonObject { ["ev"] = eventName, ["da"] = data, ["v"] = 1 },
            };
            await socket.SendAsync(Encoding.UTF8.GetBytes($"451-{id}[\"q52\",{{\"p\":1,\"n\":0}}]"), WebSocketMessageType.Text, true, Ct);
            var attachment = _key.Xor(WireCodec.EncodeJson(envelope));
            await socket.SendAsync((byte[])[4, .. attachment], WebSocketMessageType.Binary, true, Ct);
        }

        /// <summary>The next server message that matches within <see cref="Patience"/>, the others read past (and named if none matches).</summary>
        public async Task<Cc30Message> NextAsync(Func<Cc30Message, bool> match, CancellationToken cancellationToken)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var seen = new List<string>();
            while (System.Diagnostics.Stopwatch.GetElapsedTime(started) < Patience)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await ReceiveMessageAsync() is { } message)
                {
                    if (match(message))
                    {
                        return message;
                    }

                    // The phase, for the report alone: a packed "phase:st:nt" string in Tai Phu's dialect, a plain number in
                    // Sicbo Super's. A diagnostic that throws hides the timeout it was written to explain.
                    var phase = message.Payload is JsonObject o && o["cs"] is JsonValue value
                        ? value.TryGetValue<string>(out var packed) ? packed.Split(':')[0] : value.ToJsonString()
                        : null;
                    seen.Add(message.Event + (phase is null ? "" : "(" + phase + ")"));
                }
            }

            throw new TimeoutException("No matching message; seen: " + string.Join(' ', seen));
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }

        /// <summary>A server message, or null for a transport packet (an ack, a pong).</summary>
        private async Task<Cc30Message?> ReceiveMessageAsync()
        {
            var text = await ReceiveTextAsync();
            if (text.StartsWith("42[", StringComparison.Ordinal))
            {
                // A plain event on "/" (update-token): ["name", argument].
                var plain = JsonNode.Parse(text[2..])!.AsArray();
                return new Cc30Message("/", plain[0]!.GetValue<string>(), string.Empty, plain[1]?.DeepClone() ?? new JsonObject());
            }

            if (!text.StartsWith("451-", StringComparison.Ordinal))
            {
                return null;
            }

            var comma = text.IndexOf('[', StringComparison.Ordinal);
            var namespaceName = text[4] == '/' ? text[4..text.IndexOf(',', StringComparison.Ordinal)] : "/";
            var name = JsonNode.Parse(text[comma..])![0]!.GetValue<string>();
            var (type, bytes) = await ReceiveAsync();
            Assert.Equal(WebSocketMessageType.Binary, type);
            Assert.Equal(4, bytes[0]);
            var json = name == "2" ? _key.Xor(bytes.AsSpan(1)) : Cc30PlusOne.Decode(bytes.AsSpan(1));
            var message = JsonNode.Parse(json)!;
            var data = message["da"]!;
            return new Cc30Message(namespaceName, data["ev"]!.GetValue<string>(), data["ch"]!.GetValue<string>(), data["da"]!.DeepClone());
        }

        private async Task<string> ReceiveTextAsync(bool skipEvents = false)
        {
            while (true)
            {
                var (type, bytes) = await ReceiveAsync();
                Assert.True(type == WebSocketMessageType.Text, $"Expected a text message, got {type} ({socket.CloseStatus}: {socket.CloseStatusDescription}).");
                var text = Encoding.UTF8.GetString(bytes);
                if (skipEvents && text.StartsWith("451-", StringComparison.Ordinal))
                {
                    // A server message on the way: its attachment follows.
                    await ReceiveAsync();
                    continue;
                }

                if (skipEvents && text.StartsWith("42[", StringComparison.Ordinal))
                {
                    // A plain event on "/" — the token renewed after a join (update-token) — may come first: the client
                    // handles it on the root socket's own handler (game-network.ts:1338-1345), apart from a channel's
                    // CONNECT, which socket.io answers per namespace.
                    continue;
                }

                return text;
            }
        }

        private async Task<(WebSocketMessageType Type, byte[] Bytes)> ReceiveAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            var buffer = new byte[256 * 1024];
            var length = 0;
            while (true)
            {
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
