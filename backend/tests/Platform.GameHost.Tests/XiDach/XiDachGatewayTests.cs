using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;
using XiDachRules = global::Games.XiDach;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Xì Hoàng Gia end to end at a solo table — the real game host on the one cc30 socket path, a real database, the socket spoken as the client
/// speaks it (docs/HOP-DONG-XI-HOANG-GIA.md §4–8): the lobby, the solo table's jtr, a bet, "Bắt đầu", a stand, the dealer's turn, the
/// settlement against the ledger — and 🔴 no code of the dealer's cards in any frame before the dealer plays.
/// </summary>
public sealed class XiDachGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = 422;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_solo_round_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xidach01", "xidachshow1");
        var token = player.Tokens.AccessToken;
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);

        // The lobby: six public tables, the solo frame 1K-200M, the player as the table knows it (GS:201-226).
        await client.RequestAsync("client-join-game-request", Request(token, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var joined = await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
        Assert.Equal(6, joined.Data["3966"]!["tl"]!.GetValue<string>().Split(',').Length);
        Assert.Equal("1:200000", joined.Data["pt"]!.GetValue<string>());
        Assert.Equal(me, joined.Data["userInfo"]!["mdu"]!["eui"]!.GetValue<string>());

        // The solo table: jtr naming the command, the table under groupId, the player under its id (GS:625-647).
        await client.RequestAsync("join-private-table", Request(token, "p-1"));
        var jtr = await client.NextAsync(m => m.Event == "jtr", Ct);
        var tableId = jtr.Data["groupId"]!.GetValue<string>();
        Assert.Equal("p-1", jtr.Data["cId"]!.GetValue<string>());
        Assert.Equal(1, jtr.Data[tableId]!["pt"]!.GetValue<int>());
        Assert.NotNull(jtr.Data[me]!["pi"]);

        // The driver opens the round; the bet is a total on the middle hand; "Bắt đầu" ends the betting.
        var frames = new List<JsonObject>();
        var betting = await NextStateAsync(client, frames, phase: 4);
        var gn = betting["gn"]!.GetValue<string>();
        await client.RequestAsync("private-betting", Request(token, "b-1", new JsonObject
        {
            ["bettingDetails"] = new JsonArray(new JsonObject { ["betAmount"] = 10_000, ["handId"] = 0 }),
            ["channelId"] = tableId,
            ["tableId"] = tableId,
            ["gn"] = gn,
        }));
        var pbt = await client.NextAsync(m => m.Event is "pbt" or "ep", Ct);
        Assert.Equal("pbt", pbt.Event);
        Assert.Equal("b-1", pbt.Data["cId"]!.GetValue<string>());
        Assert.Equal("0:10000", pbt.Data["pmb"]!.GetValue<string>());
        Assert.Equal(Grant - 10_000, await host.BalanceAsync(player.PlayerId));

        await client.RequestAsync("confirm-bet", Request(token, "c-1"));
        var cb = await client.NextAsync(m => m.Event == "cb", Ct);
        Assert.Equal("c-1", cb.Data["cId"]!.GetValue<string>());

        // Phase 7: its two cards, turned over. The hand has its turn — a draw and "Dằn" offered (dc, sdc) — unless a natural on either side
        // ended every hand at the deal (R6, Q5; about one deal in ten): nothing is offered then, and the client, which shows those buttons
        // only when offered (GameWriterPublicTable3966.ts:438-447, GameDirector3966.ts:542-543), sends nothing. With its turn, it stands at once.
        var drawing = await NextStateAsync(client, frames, phase: 7);
        var hand = Hand(drawing["cr"]!.GetValue<string>(), 0);
        Assert.Equal(("2", "1"), (hand[2], hand[4]));
        Assert.Equal(2, hand[3].Split(',').Length);
        var naturals = await NaturalsAsync(host, player.PlayerId);
        var hasTurn = !naturals.Dealer && !naturals.Player;
        Assert.Equal((hasTurn, hasTurn), (Actions(drawing).Contains(XiDachWire_MayDraw), Actions(drawing).Contains(XiDachWire_MayStand)));
        if (hasTurn)
        {
            await client.RequestAsync("client-stop-draw-card-request", Request(token, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
            var stood = await client.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "s-1", Ct);
            Assert.Equal("1", Hand(stood.Data["cr"]!.GetValue<string>(), 0)[1]);
        }

        // The dealer plays, the round is paid: phase 10 tells the hand's result, and the wallet moved by exactly its money.
        var finished = await NextStateAsync(client, frames, phase: 10);
        var result = Hand(finished["cr"]!.GetValue<string>(), 0)[7];
        Assert.Contains(result, (string[])["2", "1", "0", "-1", "-2"]);
        var returned = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
        Assert.Equal(Grant - 10_000 + returned, await host.BalanceAsync(player.PlayerId));
        Assert.Contains(XiDachWire_MayNextGame, finished["ac"]!.AsArray().Select(a => a!.GetValue<string>()));

        // 🔴 No frame before the dealer turns over carried a code of its cards (dcr: stake-less, its codes the third field). It turns over in
        // phase 8 — or as phase 7 begins when its two cards are a natural (R6).
        var turnedOver = naturals.Dealer ? 7 : 8;
        var early = frames.Where(f => Phase(f) < turnedOver && f["dcr"] is not null).ToList();
        Assert.NotEmpty(early);
        Assert.All(early, f => Assert.Equal(string.Empty, f["dcr"]!.GetValue<string>().Split(':')[2]));

        // The history popup through its real path (PH:122-265): the round, a solo one, its hand as the table showed it at the end; its win is the
        // money the round moved — the wallet holds plenty, no double loss is cut short — and its result the frame's, in the history's words.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktrng_3966&size=1&curPage=1&type=1", token))["data"]!;
        Assert.Equal((1, 1), (page["curPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var told = page["resultList"]!.AsArray().Single()!;
        Assert.Equal((2, gn), (told["tableType"]!.GetValue<int>(), told["gameNum"]!.GetValue<string>()));
        var toldHand = told["hands"]!.AsArray().Single()!;
        Assert.Equal((0, 10_000L, returned - 10_000), (toldHand["handId"]!.GetValue<int>(), toldHand["betAmount"]!.GetValue<long>(), toldHand["winAmount"]!.GetValue<long>()));
        Assert.Equal(HistoryWord(result), toldHand["status"]!.GetValue<string>());
        Assert.Equal(Hand(finished["cr"]!.GetValue<string>(), 0)[3].Split(','), toldHand["cards"]!.AsArray().Select(card => card!.GetValue<string>()));
        Assert.Empty(toldHand["sideBetInfos"]!.AsArray());
        Assert.InRange(told["dealer"]!["cards"]!.AsArray().Count, 2, 5);

        // The day's top winners (PTW:81-126): the player, when the round paid it more than it staked.
        var winners = (await GetAsync(http, "/cc30/action/3966/getTopWinnersInfo?size=100", token))["data"]!["winners"]!.AsArray();
        (int Rank, string Name, long Won)[] top = returned > 10_000 ? [(1, "xidachshow1", returned - 10_000)] : [];
        Assert.Equal(
            top,
            winners.Select(w => (w!["rank"]!.GetValue<int>(), w["displayName"]!.GetValue<string>(), w["winAmount"]!.GetValue<long>())));
    }

    /// <summary>
    /// The deal the test above meets about once in ten, made certain by a scripted deal: the dealer's natural (A♣ K♥, a Xì Dách) ends every
    /// hand at the deal (R6, Q5). Phase 7 offers the hand no turn — neither a draw nor "Dằn", so the client shows no button — and turns the
    /// dealer over as it begins. A "Dằn" sent all the same (a tap that arrives as the turn is gone; the test above once sent one every round)
    /// is answered with the state as it is: the hand not stood, nothing written. The round runs on by itself: the hand loses once, nobody draws.
    /// </summary>
    [Fact]
    public async Task A_solo_round_dealt_a_dealers_natural_offers_no_turn_and_answers_a_stand_with_the_state_as_it_is()
    {
        // The deal in the store's order — the hand's first card, the dealer's, the hand's second, the dealer's: 10♠ 8♦ against A♣ K♥.
        await using var host = await HostAsync(new DealtFirst("MB", "AC", "8R", "KH"));
        var player = await host.SignUpAsync("xidach04", "xidachshow4");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.RequestAsync("client-join-game-request", Request(token, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
        await client.RequestAsync("join-private-table", Request(token, "p-1"));
        var tableId = (await client.NextAsync(m => m.Event == "jtr", Ct)).Data["groupId"]!.GetValue<string>();
        var frames = new List<JsonObject>();
        var gn = (await NextStateAsync(client, frames, phase: 4))["gn"]!.GetValue<string>();
        await client.RequestAsync("private-betting", Request(token, "b-1", new JsonObject
        {
            ["bettingDetails"] = new JsonArray(new JsonObject { ["betAmount"] = 10_000, ["handId"] = 0 }),
            ["channelId"] = tableId,
            ["tableId"] = tableId,
            ["gn"] = gn,
        }));
        Assert.Equal("pbt", (await client.NextAsync(m => m.Event is "pbt" or "ep", Ct)).Event);
        await client.RequestAsync("confirm-bet", Request(token, "c-1"));
        await client.NextAsync(m => m.Event == "cb", Ct);

        // Phase 7: no turn offered; the dealer turned over, its two cards; the hand's loss told already (R6).
        var drawing = await NextStateAsync(client, frames, phase: 7);
        var hand = Hand(drawing["cr"]!.GetValue<string>(), 0);
        Assert.Equal(("0", "2", "MB,8R", "1", "-1", "-10000"), (hand[1], hand[2], hand[3], hand[4], hand[7], hand[8]));
        Assert.DoesNotContain(XiDachWire_MayDraw, Actions(drawing));
        Assert.DoesNotContain(XiDachWire_MayStand, Actions(drawing));
        var dealer = drawing["dcr"]!.GetValue<string>().Split(':');
        Assert.Equal(("2", "AC,KH", "1"), (dealer[1], dealer[2], dealer[3]));

        // "Dằn" all the same: the state as it is — the hand not stood — and no move written.
        await client.RequestAsync("client-stop-draw-card-request", Request(token, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        var answered = await client.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "s-1", Ct);
        var after = Hand(answered.Data["cr"]!.GetValue<string>(), 0);
        Assert.Equal(("0", "MB,8R"), (after[1], after[3]));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_move WHERE player_id = {player.PlayerId}"));

        // The round ends by itself: the hand lost once — the wallet down by its stake, no more —, the hand and the dealer as dealt.
        var finished = await NextStateAsync(client, frames, phase: 10);
        Assert.Equal("-1", Hand(finished["cr"]!.GetValue<string>(), 0)[7]);
        Assert.Equal(Grant - 10_000, await host.BalanceAsync(player.PlayerId));
        var handCards = await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.xidach_hand WHERE player_id = {player.PlayerId}");
        var dealerCards = await host.Db.ScalarAsync<int>(
            $"SELECT cardinality(r.dealer_cards) FROM game.xidach_round AS r JOIN game.xidach_hand AS h ON h.round_id = r.id WHERE h.player_id = {player.PlayerId}");
        Assert.Equal((2, 2), (handCards, dealerCards));

        // 🔴 Before phase 7 the dealer's two cards were dealt face down: no code of theirs in any frame.
        var early = frames.Where(f => Phase(f) < 7 && f["dcr"] is not null).ToList();
        Assert.NotEmpty(early);
        Assert.All(early, f => Assert.Equal(string.Empty, f["dcr"]!.GetValue<string>().Split(':')[2]));
    }

    /// <summary>
    /// Two players at one public table (the lobby's second, 1,000 a bet): both stake, one crosses the other's pair; both stand; the round is
    /// paid — and 🔴 no frame of the one shows a code of the other's cards before the dealer turns them over.
    /// </summary>
    [Fact]
    public async Task Two_players_play_a_public_round_one_crossing_the_other_and_see_nothing_of_each_others_cards_before_their_turn_over()
    {
        await using var host = await HostAsync();
        var an = await host.SignUpAsync("xidach02", "xidachshow2");
        var binh = await host.SignUpAsync("xidach03", "xidachshow3");
        var binhId = binh.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var first = await host.ConnectAsync(an.Tokens.AccessToken);
        await using var second = await host.ConnectAsync(binh.Tokens.AccessToken);

        await first.RequestAsync("client-join-game-request", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var lobby = await first.NextAsync(m => m.Event == "client-join-game-result", Ct);
        var tableId = lobby.Data["3966"]!["tl"]!.GetValue<string>().Split(',')[1].Split(':')[0];
        foreach (var (client, player) in new[] { (first, an), (second, binh) })
        {
            await client.RequestAsync("client-join-table-with-id-request", Request(player.Tokens.AccessToken, "t-" + player.PlayerId, new JsonObject { ["tableId"] = tableId, ["lang"] = "vi" }));
            var jtr = await client.NextAsync(m => m.Event is "jtr" or "ep", Ct);
            Assert.Equal("jtr", jtr.Event);
            Assert.Equal(0, jtr.Data[tableId]!["pt"]!.GetValue<int>());
        }

        // The table's chat: a line under its writer's id, on the table's channel, to the others there (PUB:869-891).
        var anId = an.PlayerId.ToString(CultureInfo.InvariantCulture);
        await second.OpenChannelAsync("/p-" + tableId);
        await first.RequestAsync("chat-message", new JsonObject
        {
            ["serviceId"] = "chat-service",
            ["chatServiceId"] = "3966",
            ["groupId"] = tableId,
            ["token"] = an.Tokens.AccessToken,
            ["commandId"] = "m-1",
            ["content"] = anId + ":::Bài này rút tới nái luôn!",
        });
        var said = await second.NextAsync(m => m.Event == "chat-message", Ct);
        Assert.Equal(anId + ":::Bài này rút tới nái luôn!", said.Data["content"]!.GetValue<string>());
        Assert.Equal(tableId, said.Data["groupId"]!.GetValue<string>());

        var anFrames = new List<JsonObject>();
        var betting = await NextStateAsync(first, anFrames, phase: 4);
        var gn = betting["gn"]!.GetValue<string>();
        await second.RequestAsync("client-betting-request", Request(binh.Tokens.AccessToken, "b-2", new JsonObject { ["betAmount"] = 8_000, ["channelId"] = tableId, ["tableId"] = tableId, ["gn"] = gn }));
        Assert.Equal("b-2", (await second.NextAsync(m => m.Event == "state-updated" && m.Data["cId"] is not null, Ct)).Data["cId"]!.GetValue<string>());
        await first.RequestAsync("client-betting-request", Request(an.Tokens.AccessToken, "b-1", new JsonObject { ["betAmount"] = 5_000, ["channelId"] = tableId, ["tableId"] = tableId, ["gn"] = gn }));
        await first.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "b-1", Ct);
        await first.RequestAsync("client-sidebetting-request", Request(an.Tokens.AccessToken, "x-1", new JsonObject
        {
            ["bettingDetails"] = new JsonArray(new JsonObject { ["type"] = 2, ["betAmount"] = 1_000, ["externalId"] = binhId }),
            ["channelId"] = tableId,
            ["tableId"] = tableId,
            ["gn"] = gn,
        }));
        var crossed = await first.NextAsync(m => (m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "x-1") || m.Event == "ep", Ct);
        Assert.Equal("state-updated", crossed.Event);
        Assert.Equal(binhId + ":2|1000", crossed.Data["ob"]!.GetValue<string>());
        Assert.Equal(Grant - 6_000, await host.BalanceAsync(an.PlayerId));
        Assert.Equal(Grant - 8_000, await host.BalanceAsync(binh.PlayerId));

        // Phase 7: each stands; the round runs to its end.
        await NextStateAsync(first, anFrames, phase: 7);

        // A draw sent for another round — its gn not this one's — draws nothing here (GS:689-699 sends it; review 2026-11-06, L2).
        await first.RequestAsync("client-draw-card-request", Request(an.Tokens.AccessToken, "d-old", new JsonObject { ["gn"] = "#0", ["channelId"] = tableId, ["tableId"] = tableId }));
        await first.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "d-old", Ct);
        Assert.Equal(2, await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.xidach_hand WHERE player_id = {an.PlayerId}"));
        await first.RequestAsync("client-stop-draw-card-request", Request(an.Tokens.AccessToken, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        await second.RequestAsync("client-stop-draw-card-request", Request(binh.Tokens.AccessToken, "s-2", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        var finished = await NextStateAsync(first, anFrames, phase: 10);
        Assert.NotNull(finished["or"]);

        foreach (var player in new[] { an, binh })
        {
            var back = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
            var staked = await host.Db.ScalarAsync<long>($"SELECT stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
            Assert.Equal(Grant - staked + back, await host.BalanceAsync(player.PlayerId));
        }

        // 🔴 The other's line: its count, never its codes, until it is turned over (isShowCards, field 11).
        // A frame An was sent before Bình sat down has no line of Bình's: only the frames that have one are looked at.
        var hidden = anFrames.SelectMany(frame => frame["ps"]!.GetValue<string>().Split(',').Select(line => line.Split(':')).Where(line => line[0] == binhId))
            .Where(line => line[11] == "0")
            .ToList();
        Assert.NotEmpty(hidden);
        Assert.All(hidden, line => Assert.Equal(string.Empty, line[10]));

        // The history popup through its real path (PH:122-265): a public round, An's hand and its main bet, its cross on Bình with Bình's cards; what the
        // gates won adds up to what the round moved on An's wallet.
        using var http = host.CreateClient();
        var told = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktrng_3966&size=1&curPage=1&type=1", an.Tokens.AccessToken))["data"]!["resultList"]!.AsArray().Single()!;
        Assert.Equal((1, gn), (told["tableType"]!.GetValue<int>(), told["gameNum"]!.GetValue<string>()));
        var result = told["result"]!.AsArray().Single()!;
        Assert.Equal(0, result["player"]!["handId"]!.GetValue<int>());
        var main = result["betInfos"]!.AsArray().Single()!;
        Assert.Equal((0, 5_000L), (main["gateType"]!.GetValue<int>(), main["betAmount"]!.GetValue<long>()));
        var cross = result["crossBetInfos"]!.AsArray().Single()!;
        Assert.Equal(("xidachshow3", 1_000L), (cross["displayName"]!.GetValue<string>(), cross["betAmount"]!.GetValue<long>()));
        var binhCards = await host.Db.ScalarAsync<string>($"SELECT array_to_string(cards, ',') FROM game.xidach_hand WHERE player_id = {binh.PlayerId}");
        Assert.Equal(binhCards.Split(',').Length, result["crossPlayers"]!.AsArray().Single()!["cards"]!.AsArray().Count);
        var anNet = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {an.PlayerId}");
        Assert.Equal(anNet, main["winAmount"]!.GetValue<long>() + cross["winAmount"]!.GetValue<long>());
        Assert.Contains(result["status"]!.GetValue<string>(), (string[])["WINx2", "WIN", "TIE", "LOSE", "LOSEx2"]);

        // The day's top winners (PTW:81-126): whoever the round paid more than it staked, best first.
        var nets = new List<(string Name, long Net)>();
        foreach (var (player, name) in new[] { (an, "xidachshow2"), (binh, "xidachshow3") })
        {
            nets.Add((name, await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}")));
        }

        var winners = (await GetAsync(http, "/cc30/action/3966/getTopWinnersInfo?size=10", an.Tokens.AccessToken))["data"]!["winners"]!.AsArray();
        Assert.Equal(
            nets.Where(n => n.Net > 0).OrderByDescending(n => n.Net).Select((n, i) => (i + 1, n.Name, n.Net)),
            winners.Select(w => (w!["rank"]!.GetValue<int>(), w["displayName"]!.GetValue<string>(), w["winAmount"]!.GetValue<long>())));
    }

    /// <summary>
    /// A public table with guests (docs/THIET-KE-XI-HOANG-GIA.md §19, the owner's Q23–Q28): the crowd's names given to game 422's seats, the
    /// guests on. A player sits and stakes: the driver seats guests with the round, they bet for show and are dealt real cards, they decide, the
    /// dealer checks them — and 🔴 no frame of the player shows a code of a guest's cards before its hand turns over; the money is the player's
    /// alone: no crowd name holds a position, a bet or an account.
    /// </summary>
    [Fact]
    public async Task A_public_table_seats_guests_with_a_player_and_shows_their_cards_only_when_turned_over()
    {
        await using var host = await HostAsync(guests: true);
        var names = new HashSet<string>();
        for (var i = 0; i < GuestNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdguest{i:00}", $"xdgshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            names.Add(provisioned.Value.ToString(CultureInfo.InvariantCulture));
        }

        var an = await host.SignUpAsync("xidach05", "xidachshow5");
        await using var socket = await host.ConnectAsync(an.Tokens.AccessToken);
        await socket.RequestAsync("client-join-game-request", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var lobby = await socket.NextAsync(m => m.Event == "client-join-game-result", Ct);
        var tableId = lobby.Data["3966"]!["tl"]!.GetValue<string>().Split(',')[1].Split(':')[0];
        await socket.RequestAsync("client-join-table-with-id-request", Request(an.Tokens.AccessToken, "t-1", new JsonObject { ["tableId"] = tableId, ["lang"] = "vi" }));
        Assert.Equal("jtr", (await socket.NextAsync(m => m.Event is "jtr" or "ep", Ct)).Event);

        // The round opens with guests: their lines among the others, under crowd names, a seat left free.
        var frames = new List<JsonObject>();
        var betting = await NextStateAsync(socket, frames, phase: 4);
        var gn = betting["gn"]!.GetValue<string>();
        await socket.RequestAsync("client-betting-request", Request(an.Tokens.AccessToken, "b-1", new JsonObject { ["betAmount"] = 5_000, ["channelId"] = tableId, ["tableId"] = tableId, ["gn"] = gn }));
        await socket.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "b-1", Ct);
        var dealt = await NextStateAsync(socket, frames, phase: 7);
        var seated = await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_guest WHERE left_at IS NULL");
        Assert.InRange(seated, 1, 3);
        var guestLines = dealt["ps"]!.GetValue<string>().Split(',').Select(line => line.Split(':')).Where(line => names.Contains(line[0])).ToList();
        Assert.Equal(seated, guestLines.Count);

        // A stand; the round runs to its end, the guests deciding by themselves.
        if (Actions(dealt).Contains(XiDachWire_MayStand))
        {
            await socket.RequestAsync("client-stop-draw-card-request", Request(an.Tokens.AccessToken, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        }

        await NextStateAsync(socket, frames, phase: 10);

        // 🔴 A guest's line: its count, never its codes, until it is turned over (isShowCards, field 11).
        var hidden = frames.SelectMany(frame => frame["ps"]!.GetValue<string>().Split(',').Select(line => line.Split(':')).Where(line => names.Contains(line[0])))
            .Where(line => line[11] == "0")
            .ToList();
        Assert.NotEmpty(hidden);
        Assert.All(hidden, line => Assert.Equal(string.Empty, line[10]));

        // The money is An's alone; the guests' hands are rows of the round, their bets shown ones.
        var staked = await host.Db.ScalarAsync<long>($"SELECT stake FROM game.xidach_round_player WHERE player_id = {an.PlayerId}");
        var back = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid FROM game.xidach_round_player WHERE player_id = {an.PlayerId}");
        Assert.Equal(Grant - staked + back, await host.BalanceAsync(an.PlayerId));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_round_player"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE p.kind = 3 AND a.kind IN (1, 2)"));
        Assert.Equal(
            await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_guest_bet"),
            await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_hand AS h JOIN identity.player AS p ON p.id = h.player_id WHERE p.kind = 3"));
    }

    /// <summary>The crowd's names the guests' test makes; game 422's seats hold <see cref="GuestSeats"/> of them at a time.</summary>
    private const int GuestNames = 20;

    private const int GuestSeats = 12;

    private const string XiDachWire_MayNextGame = "png";

    /// <summary>A draw and "Dằn" offered in <c>ac</c> (DRAW_CARD, STAND_CARD: CFG:400-401).</summary>
    private const string XiDachWire_MayDraw = "dc";

    private const string XiDachWire_MayStand = "sdc";

    /// <summary>The commands a state offers (<c>ac</c>, GS:734-740): none when it has none.</summary>
    private static List<string> Actions(JsonObject state) => state["ac"] is JsonArray offered ? [.. offered.Select(a => a!.GetValue<string>())] : [];

    /// <summary>
    /// Whether the deal gave a natural (R6) to the dealer and to the player's middle hand: the round as stored, judged by the rules — the truth
    /// the frames are held to.
    /// </summary>
    private static async Task<(bool Dealer, bool Player)> NaturalsAsync(XiDachHost host, long playerId)
    {
        var dealer = await host.Db.ScalarAsync<short[]>(
            $"SELECT r.dealer_cards[1:2] FROM game.xidach_round AS r JOIN game.xidach_hand AS h ON h.round_id = r.id WHERE h.player_id = {playerId} AND h.hand_no = 0");
        var hand = await host.Db.ScalarAsync<short[]>($"SELECT cards[1:2] FROM game.xidach_hand WHERE player_id = {playerId} AND hand_no = 0");
        return (IsNatural(dealer), IsNatural(hand));
    }

    private static bool IsNatural(short[] cards) => XiDachRules.Hand.Of([.. cards.Select(index => new XiDachRules.Card(index))]).IsNatural;

    /// <summary>A frame's result (MAP_CARD_RESULT, CFG:234-240) in the history's words (CARD_RESULT, CFG:227-233).</summary>
    private static string HistoryWord(string result) => result switch
    {
        "2" => "WINx2",
        "1" => "WIN",
        "0" => "TIE",
        "-1" => "LOSE",
        _ => "LOSEx2",
    };

    /// <summary>A REST call as the popups make it: GET, the raw token in Authorization (SR:85-110).</summary>
    private static async Task<JsonNode> GetAsync(HttpClient http, string path, string token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, path);
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>
    /// T6 (docs/cong/THIET-KE-XI-DACH-DOI-B.md §4): a "chống non" setting the store refuses — above 422's highest, 18 — is answered with the
    /// setting as STORED, and the table goes on telling the stored one. Before X1 the answer echoed what was asked and the watch's copy took
    /// it while the database kept the old one (CLAUDE.md rule 12). Sunwin's client always sends 16 (docs/HOP-DONG-XI-HOANG-GIA.md §4): its
    /// player sees no change.
    /// </summary>
    [Fact]
    public async Task A_chong_non_setting_the_store_refuses_is_answered_and_shown_as_the_stored_one()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xidach09", "xidachshow9");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await client.RequestAsync("client-join-game-request", Request(token, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var lobby = await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
        var tableId = lobby.Data["3966"]!["tl"]!.GetValue<string>().Split(',')[1].Split(':')[0];
        await client.RequestAsync("client-join-table-with-id-request", Request(token, "t-1", new JsonObject { ["tableId"] = tableId, ["lang"] = "vi" }));
        Assert.Equal("jtr", (await client.NextAsync(m => m.Event is "jtr" or "ep", Ct)).Event);

        await client.RequestAsync("client-setting-auto-draw-card-request", Request(token, "a-1", new JsonObject { ["enable"] = true, ["maxScore"] = 17 }));
        var set = await client.NextAsync(m => m.Event == "ust", Ct);
        Assert.Equal(("1:17", "a-1"), (set.Data["adc"]!.GetValue<string>(), set.Data["cId"]!.GetValue<string>()));

        await client.RequestAsync("client-setting-auto-draw-card-request", Request(token, "a-2", new JsonObject { ["enable"] = false, ["maxScore"] = 19 }));
        var refused = await client.NextAsync(m => m.Event == "ust", Ct);
        Assert.Equal(("1:17", "a-2"), (refused.Data["adc"]!.GetValue<string>(), refused.Data["cId"]!.GetValue<string>()));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {player.PlayerId} AND game_id = {GameId} AND auto_draw AND auto_draw_score = 17"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_setting WHERE player_id = {player.PlayerId}"));

        // The table's next state tells the stored setting, not the refused one.
        var state = await client.NextAsync(m => m.Event == "state-updated" && m.Data["adc"] is not null, Ct);
        Assert.Equal("1:17", state.Data["adc"]!.GetValue<string>());
    }

    private static JsonObject Request(string token, string commandId, JsonObject? data = null)
    {
        var request = data ?? new JsonObject();
        request["serviceId"] = "3966";
        request["token"] = token;
        request["commandId"] = commandId;
        return request;
    }

    /// <summary>The next private state at <paramref name="phase"/> or later, every state seen on the way kept.</summary>
    private static async Task<JsonObject> NextStateAsync(Cc30Client client, List<JsonObject> frames, int phase)
    {
        while (true)
        {
            var message = await client.NextAsync(m => m.Event is "state-updated" or "pbt" or "psb" or "cb" or "pdc" or "png" && m.Payload is JsonObject o && o["cs"] is not null, Ct);
            frames.Add(message.Data);
            if (Phase(message.Data) >= phase)
            {
                return message.Data;
            }
        }
    }

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>A solo hand's fields from <c>cr</c> (PRV:436-465): stake, isStand, numOfCards, cards, isShowCards, score, strength, result, won.</summary>
    private static string[] Hand(string cr, int handNo) =>
        cr.Split(';').Select(entry => entry.Split('|')).Single(entry => entry[0] == handNo.ToString(CultureInfo.InvariantCulture))[1].Split(':');

    private async Task<XiDachHost> HostAsync(XiDachRules.IRandomSource? cards = null, bool guests = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new XiDachHost(db, cards, guests);
    }

    /// <summary>
    /// The host's card source with its first cards scripted — a table's next deal, in the order the store draws it: the hand's first card,
    /// the dealer's first, the hand's second, the dealer's second — and the operating system's generator for every card after.
    /// </summary>
    private sealed class DealtFirst(params string[] codes) : XiDachRules.IRandomSource
    {
        private readonly Queue<XiDachRules.Card> _script = new(codes.Select(XiDachRules.Card.Parse));
        private readonly List<int> _out = [];
        private readonly XiDachRules.CryptoRandomSource _after = new();

        public int NextBelow(int exclusiveMax)
        {
            lock (_script)
            {
                if (!_script.TryDequeue(out var card))
                {
                    return _after.NextBelow(exclusiveMax);
                }

                // The deal is its round's first draw: the deck is whole but for the cards scripted before this one.
                if (exclusiveMax != XiDachRules.Card.Count - _out.Count)
                {
                    throw new InvalidOperationException($"The deal drew among {exclusiveMax} cards; the script expected {XiDachRules.Card.Count - _out.Count}.");
                }

                var pick = Enumerable.Range(0, XiDachRules.Card.Count).Where(index => !_out.Contains(index)).ToList().IndexOf(card.Index);
                _out.Add(card.Index);
                return pick;
            }
        }
    }

    /// <summary>The real game host on an in-memory server and a fresh database; its cards from <c>cards</c> when given, else the host's own source.</summary>
    private sealed class XiDachHost : GameHostFactory
    {
        private readonly XiDachRules.IRandomSource? _cards;
        private readonly bool _guests;

        public XiDachHost(TestDatabase db, XiDachRules.IRandomSource? cards, bool guests = false)
        {
            Db = db;
            _cards = cards;
            _guests = guests;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-xidach", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
            if (_guests)
            {
                // Game 422's seats hold most of the crowd names the test makes (§19.3).
                builder.UseSetting(XiDachBotOptions.EnabledKey, "true");
                builder.UseSetting(CrowdUses.ReserveKey, GuestNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("Crowd:Uses:422:Seats:Size", GuestSeats.ToString(CultureInfo.InvariantCulture));
            }

            if (_cards is { } cards)
            {
                // The driver deals with the host's one card source, and the sessions draw with it.
                builder.ConfigureTestServices(services => services.AddSingleton(cards));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
