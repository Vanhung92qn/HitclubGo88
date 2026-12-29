using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Games.NumberGame;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Games.NumberGame;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The admin's "Cấm game" at the games whose new money comes in by a door of their own — REST, a socket no other game shares — so that no
/// shared gate asks for them (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7): Keno 2415, Number Game 609, the two lotteries 302
/// and 2303, Kho Báu Aztec 635. Until 2026-12-29 four of the five asked nothing, and a banned person went on betting. Which games these are
/// is <see cref="GameBanDoorTests"/>'s to say.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short AztecGid = 635;

    private static readonly JsonSerializerOptions BanUnescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// One host, two people, the same calls: the banned one is told the owner's words at every door and pays nothing; the other is given the
    /// game's own answer. The switch of 2303 is open, so that a ticket it sells is a ticket the banned person was not sold.
    /// </summary>
    [Fact]
    public async Task A_person_banned_from_a_game_with_a_door_of_its_own_stakes_nothing_there()
    {
        await using var host = await BanDoorsHostAsync();
        await OpenAsync(host, LoDeMd5Options.GameId);
        var banned = await host.SignUpAsync("bandoor01", "bandoorshow1");
        var other = await host.SignUpAsync("bandoor02", "bandoorshow2");
        await BanAsync(host, banned, TwentyOfEightyGame.GameId, NumberGameGame.GameId, LoDeClassicOptions.GameId, LoDeMd5Options.GameId);

        // Keno 2415.
        Assert.Equal((HttpStatusCode.Forbidden, IdentityMessages.GameBanned), await KenoTriedAsync(host, banned));
        Assert.NotEqual((HttpStatusCode.Forbidden, IdentityMessages.GameBanned), await KenoTriedAsync(host, other));

        // Number Game 609, on its socket: the refusal of the bet frame, the page left open.
        Assert.Equal(IdentityMessages.GameBanned, await NumberGameTriedAsync(host, banned));
        Assert.Equal(NumberGameBodies.BetsClosed, await NumberGameTriedAsync(host, other));

        // Lô Đề 302: an order and an order over many days.
        foreach (var path in new[] { "/lode/lotte/order", "/lode/lotte/auto-order" })
        {
            Assert.Equal((HttpStatusCode.Forbidden, Msg(IdentityMessages.GameBanned)), await LotteryTriedAsync(host, banned, path, "{}"));
            var (status, body) = await LotteryTriedAsync(host, other, path, "{}");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.DoesNotContain(IdentityMessages.GameBanned, body, StringComparison.Ordinal);
        }

        // Lô Đề Siêu Tốc 2303: a ticket, and Nuôi số, whose page has words for its own codes alone.
        const string Ticket = """{"gameId":5,"betTypeId":1,"categoryId":1,"selectedNumbers":[{"number":"75","amount":1000}],"sessionsAheadList":[1,2,3]}""";
        Assert.Equal((HttpStatusCode.Forbidden, Msg(IdentityMessages.GameBanned)), await LotteryTriedAsync(host, banned, "/lodestmd5/user/bet", Ticket));
        Assert.Equal(
            (HttpStatusCode.OK, """[{"error":"MAINTENANCE"},{"error":"MAINTENANCE"},{"error":"MAINTENANCE"}]"""),
            await LotteryTriedAsync(host, banned, "/lodestmd5/user/pre-bets", Ticket));
        var (sold, tickets) = await LotteryTriedAsync(host, other, "/lodestmd5/user/pre-bets", Ticket);
        Assert.Equal(HttpStatusCode.OK, sold);
        Assert.All(JsonNode.Parse(tickets)!.AsArray(), ticket => Assert.Null(ticket!["error"]));

        // Three tickets of 27,000 left the other's wallet; not a coin the banned person's.
        Assert.Equal(10_000_000 - (3 * 27_000), await MainOfAsync(host, other));
        Assert.Equal(10_000_000, await MainOfAsync(host, banned));

        // The ban lifted, the door opens again: it was the ban that closed it.
        await host.Db.ScalarAsync<object>($"DELETE FROM identity.player_restriction WHERE player_id = {banned.PlayerId}");
        await ReadByTheHostAsync(host, banned, LoDeMd5Options.GameId, banned: false);
        (sold, tickets) = await LotteryTriedAsync(host, banned, "/lodestmd5/user/pre-bets", Ticket);
        Assert.Equal(HttpStatusCode.OK, sold);
        Assert.All(JsonNode.Parse(tickets)!.AsArray(), ticket => Assert.Null(ticket!["error"]));
    }

    /// <summary>
    /// Kho Báu Aztec 635 (the C6 door): a session already paid for goes on to its end after the ban (the owner's Q5) — its steps and what they
    /// win —, a call sent again is answered again, and the next paid spin is refused as the game's maintenance, whose popup leads back to the
    /// lobby. Mutation: ask nothing where a session opens ⇒ the last spin is played, red.
    /// </summary>
    [Fact]
    public async Task A_person_banned_from_the_aztec_slot_ends_the_session_that_is_open_and_opens_no_other()
    {
        await using var host = await BanDoorsHostAsync();
        await OpenAsync(host, AztecGid);
        var player = await host.SignUpAsync("bandoor03", "bandoorshow3");
        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add(C6Wire.TokenHeader, player.Tokens.Signature);
        http.DefaultRequestHeaders.Add(C6Wire.GameHeader, "gps_aztec");
        var info = JsonNode.Parse(await http.GetStringAsync(C6Wire.GameInfoPath + "?game_id=gps_aztec", Ct))!["data"]!["game"]!;
        var bet = info["config"]!["bet_amounts"]!.AsArray().Min(amount => amount!.GetValue<long>());
        var next = info["last_state"]!["spin_info"]!["next_spin_id"]!.GetValue<string>();

        // Paid spins until one leaves its session open (a win: the cascade is a step of its own). One in a few does.
        for (var spin = 0; !next.StartsWith('s') && spin < 400; spin++)
        {
            next = Next(await AztecSpinAsync(http, next, bet));
        }

        Assert.StartsWith("s", next, StringComparison.Ordinal);
        await BanAsync(host, player, AztecGid);

        // The open session, to its end: every step served, the last spin id asked again answered again.
        var steps = 0;
        var asked = next;
        while (next.StartsWith('s'))
        {
            Assert.True(++steps < 2_000, "The session did not end.");
            asked = next;
            next = Next(await AztecSpinAsync(http, asked, bet));
        }

        Assert.StartsWith("p", next, StringComparison.Ordinal);
        Assert.Equal(next, Next(await AztecSpinAsync(http, asked, bet)));

        // The next paid spin: refused, nothing charged, and refused again.
        var wallet = await MainOfAsync(host, player);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var (status, body) = await AztecSpinAsync(http, next, bet);
            Assert.Equal((HttpStatusCode.Forbidden, C6Wire.GameMaintenance), (status, body["error"]?["code"]?.GetValue<string>()));
        }

        Assert.Equal(wallet, await MainOfAsync(host, player));

        static string Next((HttpStatusCode Status, JsonNode Body) answer)
        {
            Assert.True(answer.Status == HttpStatusCode.OK, $"{answer.Status}: {answer.Body.ToJsonString()}");
            return answer.Body["data"]!["spin_info"]!["next_spin_id"]!.GetValue<string>();
        }
    }

    /// <summary>A generation-B host on the wall clock: the draws, the logins and the spins are written on the database's.</summary>
    private Task<GameHostOverDatabase> BanDoorsHostAsync() => HostAsync(
        settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
            services.AddSingleton(TimeProvider.System);
        });

    private static async Task OpenAsync(GameHostOverDatabase host, short game) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(game, open: true, "the tests", "open for the tests", Ct));

    /// <summary>The admin's ban, for good, once the host has read it.</summary>
    private static async Task BanAsync(GameHostOverDatabase host, SignedIn player, params short[] games)
    {
        foreach (var game in games)
        {
            await host.Db.ScalarAsync<object>(
                $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({player.PlayerId}, 2, {game}, NULL, 'kiểm tra', 1)");
        }

        await ReadByTheHostAsync(host, player, games[^1], banned: true);
    }

    /// <summary>
    /// Waits for the host's OWN loop to read the change, woken as player.restricted wakes it. A read by hand here would race it: this host runs
    /// on the wall clock, and a read of the loop's begun before the change can end after the one by hand and put the old bans back.
    /// </summary>
    private static async Task ReadByTheHostAsync(GameHostOverDatabase host, SignedIn player, short game, bool banned)
    {
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        await restrictions.OnResyncedAsync(Ct);
        for (var waited = 0; restrictions.IsBanned(player.PlayerId, game) != banned; waited++)
        {
            Assert.True(waited < 1_000, "The host did not read the change in ten seconds.");
            await Task.Delay(10, Ct);
        }
    }

    private static async Task<long> MainOfAsync(GameHostOverDatabase host, SignedIn player) =>
        (await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct))!.Value;

    private static string Msg(string words) => new JsonObject { ["msg"] = words }.ToJsonString(BanUnescaped);

    /// <summary>A bet on Keno as the page sends it, its session the login's id: the status and the words.</summary>
    private static async Task<(HttpStatusCode Status, string? Words)> KenoTriedAsync(GameHostOverDatabase host, SignedIn player)
    {
        using var http = KenoClient(host, player.Tokens.RefreshToken);
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var (status, body) = await KenoPostAsync(http, "/keno/bet", KenoBet(login.ToString(CultureInfo.InvariantCulture), 1, "big", 10, 1.92m));
        return (status, body["message"]?.GetValue<string>());
    }

    /// <summary>A bet on Number Game as the page sends it, on its socket: the words of the refusal.</summary>
    private static async Task<string> NumberGameTriedAsync(GameHostOverDatabase host, SignedIn player)
    {
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, NumberGameRoutes.Socket), Ct);
        var bet = new JsonObject
        {
            ["bet"] = new JsonObject
            {
                ["session_id"] = player.Tokens.RefreshToken,
                ["odds_id"] = 1,
                ["amount"] = 10_000,
                ["rate"] = 1.95m,
                ["bet_type"] = "big",
                ["bet_desc"] = "Lớn",
            },
        };
        await page.SendAsync(Encoding.UTF8.GetBytes(bet.ToJsonString()), WebSocketMessageType.Text, true, Ct);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(20));
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var received = await page.ReceiveAsync(buffer, patience.Token);
            Assert.True(received.EndOfMessage && received.MessageType == WebSocketMessageType.Text, $"{received.MessageType} of {received.Count} bytes");
            if (JsonNode.Parse(buffer.AsSpan(0, received.Count))!["responeBet"] is { } answer)
            {
                Assert.Equal(1, answer["status"]!.GetValue<int>());
                return answer["message"]!.GetValue<string>();
            }
        }
    }

    /// <summary>A call of a lottery's page, the token in the query: the status and the body, its letters as the page reads them.</summary>
    private static async Task<(HttpStatusCode Status, string Body)> LotteryTriedAsync(GameHostOverDatabase host, SignedIn player, string path, string body)
    {
        using var http = host.Server.CreateClient();
        using var answer = await http.PostAsync(
            $"{path}?token={Uri.EscapeDataString(player.Tokens.Signature)}", new StringContent(body, Encoding.UTF8, "application/json"), Ct);
        return (answer.StatusCode, JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!.ToJsonString(BanUnescaped));
    }

    private static async Task<(HttpStatusCode Status, JsonNode Body)> AztecSpinAsync(HttpClient http, string spinId, long bet)
    {
        var ask = new JsonObject { ["spin_id"] = spinId, ["bet_type"] = 0, ["feature_buy"] = 0, ["bet_amount"] = bet };
        using var answer = await http.PostAsync(C6Wire.SpinPath, new StringContent(ask.ToJsonString(), Encoding.UTF8, "application/json"), Ct);
        return (answer.StatusCode, JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!);
    }
}
