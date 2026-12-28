using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.AutoDrawTo21;
using static Platform.GameHost.Tests.SicboGatewayTests;
using XiDachRules = global::Games.XiDach;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Xì Dách AutoDrawTo21 (2422) end to end on a generation-B portal's game host (go88's) — the real host on its one cc30 socket path, a real
/// database, the socket spoken as the Ktek bundle 7994 speaks it (docs/cong/go88/HOP-DONG-XI-DACH.md): the lobby, a public table by its id and by
/// the quick join, chat, bets, side and cross bets, draws and "Dằn", the settlement against the ledger, the history and top popups — and 🔴 no code
/// of another player's or the dealer's cards in any frame before they are turned over.
/// </summary>
public sealed class XiDachAutoDrawTo21GatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = XiDachRules.XiDachVariants.AutoDrawTo21GameId;

    private const string PortalName = "go88";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round at a public table, its deal scripted — the hand's first card, the dealer's, the hand's second, the dealer's: 2♣ 3♦
    /// against 9♥ 7♠, then K♠ for the hand's draw. The lobby, the table by its id, "chống non" to 21 (22 refused), a main bet, a side bet of
    /// a round gone by and one of this round, a leave refused while its money is in the round, a draw sent twice (one card), "Dằn", the end
    /// with what it netted, the leave, the popups.
    /// </summary>
    [Fact]
    public async Task A_round_at_a_public_table_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync(new DealtFirst("2C", "9H", "3R", "7B", "KB"));
        var player = await host.SignUpAsync("xd2422a", "xdshowa");
        await using var seat = await host.SeatAsync(player);
        var me = seat.UserId;

        // The lobby (KNS:1287-1328, KI:673-689): six tables, seven fields each, their seats with the dealer's; the player as the table knows it.
        await seat.RequestAsync(Cc30Wire.JoinGame, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        var joined = await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);
        var listed = Str(joined.Data[XiDachAutoDrawTo21Wire.ServiceId]!["tl"]).Split(',');
        Assert.Equal(6, listed.Length);
        Assert.All(listed, entry => Assert.Equal(("1", "5", "0", ""), (entry.Split(':')[3], entry.Split(':')[4], entry.Split(':')[5], entry.Split(':')[6])));
        var mdu = joined.Data["extendData"]!["mdu"]!;
        Assert.Equal((me, "xdshowa", Grant), (Str(mdu["eui"]), Str(mdu["dn"]), mdu["mn"]!.GetValue<long>()));
        Assert.Null(joined.Data["extendData"]!["tableId"]);

        // The second table, 1,000 a bet: the table frame under its id, the player frame under the player's, one version (KPM:117-172).
        var tableId = listed[1].Split(':')[0];
        Assert.Equal(("1000", "2000"), (listed[1].Split(':')[1], listed[1].Split(':')[2]));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-1", new JsonObject { ["tableId"] = tableId });
        var sat = await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinTableResult || IsError(m, "t-1"));
        Assert.Equal((XiDachAutoDrawTo21Wire.JoinTableResult, tableId, "t-1"), (sat.Event, Str(sat.Data["groupId"]), Str(sat.Data["commandId"])));
        var table = sat.Data[tableId]!.AsObject();
        Assert.Equal("table", Str(table["stateType"]));
        Assert.EndsWith(":5:1000:2000:200000", Str(table["tbi"]), StringComparison.Ordinal);
        var first = sat.Data[me]!.AsObject();
        Assert.Equal(("player", tableId), (Str(first["stateType"]), Str(first["tableId"])));
        Assert.Equal(table["version"]!.GetValue<long>(), first["version"]!.GetValue<long>());

        // 🔴 The two channels the client opens at a table (KNS:1416-1420): the table's and the player's own. A door that closes the socket on the
        // second meets the client again a second later, for as long as he sits: no bet was ever possible at this table (played in a browser,
        // 2026-12-28).
        await seat.Raw.OpenChannelAsync("/p-" + tableId);
        await seat.Raw.OpenChannelAsync("/private-" + me);

        // "Chống non" (GS:551-583): to 21, this version's highest; 22 refused — the answer tells the setting as stored —; a score no int
        // holds, and on with no score, refused alike (each was once stored as 16); then off.
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SetAutoDraw, "a-1", new JsonObject { ["enable"] = true, ["maxScore"] = 21 });
        Assert.Equal("1:21", Str((await seat.AnswerAsync("a-1"))["adc"]));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SetAutoDraw, "a-2", new JsonObject { ["enable"] = true, ["maxScore"] = 22 });
        Assert.Equal("1:21", Str((await seat.AnswerAsync("a-2"))["adc"]));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SetAutoDraw, "a-4", new JsonObject { ["enable"] = true, ["maxScore"] = 4_294_967_312L });
        Assert.Equal("1:21", Str((await seat.AnswerAsync("a-4"))["adc"]));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SetAutoDraw, "a-5", new JsonObject { ["enable"] = true });
        Assert.Equal("1:21", Str((await seat.AnswerAsync("a-5"))["adc"]));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.xidach_setting WHERE player_id = {player.PlayerId} AND game_id = {GameId} AND auto_draw AND auto_draw_score = 21"));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SetAutoDraw, "a-3", new JsonObject { ["enable"] = false });
        Assert.Equal("0", Str((await seat.AnswerAsync("a-3"))["adc"]));

        // Bets (GS:585-651): the main total; a side bet naming a round gone by is answered with the state, nothing taken; the dealer's pair.
        var betting = await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseBetting);
        var (gn, session) = (Str(betting["gn"]), Str(betting["psId"]));
        Assert.Equal([XiDachAutoDrawTo21Wire.MayBet, XiDachAutoDrawTo21Wire.MaySideBet, XiDachAutoDrawTo21Wire.MayLeave], Cmds(betting));
        await seat.RequestAsync(Cc30Wire.Bet, "b-1", new JsonObject { ["betAmount"] = 5_000 });
        var bet = await seat.AnswerAsync("b-1");
        Assert.Equal("5000", Line(bet)[7]);
        Assert.Equal([XiDachAutoDrawTo21Wire.MayBet, XiDachAutoDrawTo21Wire.MaySideBet], Cmds(bet));
        Assert.Equal(Grant - 5_000, await host.BalanceAsync(player.PlayerId));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SideBet, "x-0", Side(1, 1_000, null, "#0"));
        Assert.Null((await seat.AnswerAsync("x-0"))["pbds"]);
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.SideBet, "x-1", Side(1, 1_000, null, gn));
        Assert.Equal("1|1000", Str((await seat.AnswerAsync("x-1"))["pbds"]));
        Assert.Equal(Grant - 6_000, await host.BalanceAsync(player.PlayerId));

        // A leave while its money is in the round: 0015 — the client registers it, and sends it again when its actions offer it (DLG:118-130).
        await seat.RequestAsync(Cc30Wire.LeaveTable, "l-1");
        Assert.Equal(XiDachAutoDrawTo21Wire.StillPlaying, await seat.ErrorAsync("l-1"));

        // Phase 7: its two cards and their score, a draw and "Dằn" offered. The draw, sent twice — a resend after a reconnect —, draws one card.
        var drawing = await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseDraw && Str(frame["psId"]) == session);
        Assert.Equal(("2", "2C;3R", "5"), (Line(drawing)[9], Line(drawing)[10], Line(drawing)[12]));
        Assert.Equal([XiDachAutoDrawTo21Wire.MayDraw, XiDachAutoDrawTo21Wire.MayStand], Cmds(drawing));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.Draw, "d-1");
        var drew = Line(await seat.AnswerAsync("d-1"));
        Assert.Equal(("3", "2C;3R;KB", "15"), (drew[9], drew[10], drew[12]));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.Draw, "d-1");
        Assert.Equal("3", Line(await seat.AnswerAsync("d-1"))[9]);
        Assert.Equal(3, await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.xidach_hand WHERE player_id = {player.PlayerId}"));
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.Stand, "s-1");
        Assert.Equal("1", Line(await seat.AnswerAsync("s-1"))[8]);

        // The end (FST:221-503): its first frame tells what the player netted and every line's result; the wallet moved by exactly that.
        var finished = await seat.StateAsync(frame => Phase(frame) >= XiDachAutoDrawTo21Wire.PhaseFinish && Str(frame["psId"]) == session);
        Assert.Equal(XiDachAutoDrawTo21Wire.PhaseFinish, Phase(finished));
        var settled = Line(finished);
        Assert.Equal(XiDachAutoDrawTo21Line.Fields, settled.Length);
        Assert.Contains(settled[14], (string[])["2", "1", "0", "-1", "-2"]);
        var net = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
        Assert.Equal(Grant + net, await host.BalanceAsync(player.PlayerId));
        Assert.Equal((me + ":" + net.ToString(CultureInfo.InvariantCulture), me + ":1"), (Str(finished["ws"]), Str(finished["pp"])));

        // 🔴 The dealer's two cards dealt face down: no code of theirs in any frame before phase 8; they show from its reveal on.
        var round = seat.Frames.Where(frame => frame["psId"] is not null && Str(frame["psId"]) == session).ToList();
        var early = round.Where(frame => Phase(frame) < XiDachAutoDrawTo21Wire.PhaseHost).ToList();
        Assert.Contains(early, frame => Dealer(frame)[9] == "2");
        Assert.All(early, frame => Assert.Equal((string.Empty, string.Empty), (Dealer(frame)[10], Dealer(frame)[12])));
        Assert.Contains(round, frame => Dealer(frame)[10].StartsWith("9H;7B", StringComparison.Ordinal));

        // Its money out of the round, it leaves: the client goes to its lobby (KNS:835-868).
        await seat.RequestAsync(Cc30Wire.LeaveTable, "l-2");
        var left = await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.LeaveTableResult || IsError(m, "l-2"));
        Assert.Equal((XiDachAutoDrawTo21Wire.LeaveTableResult, XiDachAutoDrawTo21Wire.ServiceId, "l-2"), (left.Event, Str(left.Data["serviceId"]), Str(left.Data["commandId"])));

        // Back in its lobby it closes both channels and asks for the lobby again on the same socket (KNS:1443-1476).
        await seat.Raw.SendTextAsync("41/private-" + me + ",");
        await seat.Raw.SendTextAsync("41/p-" + tableId + ",");
        await seat.RequestAsync(Cc30Wire.JoinGame, "j-2", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);

        // The history popup (HIS:190-209): the round, its gates — the main and the dealer's pair — adding up to what it netted, its cards.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktc_7994&size=1&curPage=1", seat.Token))["data"]!;
        Assert.Equal((1, 1), (page["curPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var told = page["resultList"]!.AsArray().Single()!["result"]!.AsArray().Single()!;
        Assert.Equal(gn, Str(told["gn"]));
        var gates = told["betInfos"]!.AsArray().Select(gate => (Gate: gate!["gateType"]!.GetValue<int>(), Bet: gate["betAmount"]!.GetValue<long>(), Won: gate["winAmount"]!.GetValue<long>())).ToList();
        Assert.Equal([(0, 5_000L), (1, 1_000L)], gates.Select(gate => (gate.Gate, gate.Bet)));
        Assert.Equal(net, gates.Sum(gate => gate.Won));
        Assert.Equal(["2C", "3R", "KB"], told["player"]!["cards"]!.AsArray().Select(card => card!.GetValue<string>()));
        Assert.Equal(["9H", "7B"], told["dealer"]!["cards"]!.AsArray().Take(2).Select(card => card!.GetValue<string>()));
        Assert.Empty(told["crossBetInfos"]!.AsArray());

        // The day's top winners (TOP:86-100): the player, when the round paid it more than it staked.
        var winners = (await GetAsync(http, "/cc30/action/7994/getTopWinnersInfo?size=10", seat.Token))["data"]!["winners"]!.AsArray();
        (int Rank, string Name, long Won)[] top = net > 0 ? [(1, "xdshowa", net)] : [];
        Assert.Equal(top, winners.Select(w => (w!["rank"]!.GetValue<int>(), Str(w["displayName"]), w["winAmount"]!.GetValue<long>())));
    }

    /// <summary>
    /// The dealer's natural (A♣ K♥), made certain by a scripted deal, ends every hand at the deal (R6, Q5): phase 7 offers no draw and no
    /// "Dằn", turns the dealer over and tells the hand's loss. A "Dằn" sent all the same is answered with the state as it is, nothing written.
    /// </summary>
    [Fact]
    public async Task A_dealers_natural_ends_every_hand_at_the_deal_and_offers_no_turn()
    {
        await using var host = await HostAsync(new DealtFirst("MB", "AC", "8R", "KH"));
        var player = await host.SignUpAsync("xd2422n", "xdshown");
        await using var seat = await host.SeatAsync(player);
        await seat.RequestAsync(Cc30Wire.JoinGame, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        var tableId = Str((await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult)).Data[XiDachAutoDrawTo21Wire.ServiceId]!["tl"]).Split(',')[1].Split(':')[0];
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-1", new JsonObject { ["tableId"] = tableId });
        await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinTableResult);
        var session = Str((await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseBetting))["psId"]);
        await seat.RequestAsync(Cc30Wire.Bet, "b-1", new JsonObject { ["betAmount"] = 5_000 });
        await seat.AnswerAsync("b-1");

        // Phase 7: nothing offered; the hand's line whole — its result told —, the dealer's cards turned over.
        var drawing = await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseDraw && Str(frame["psId"]) == session);
        Assert.Empty(Cmds(drawing));
        var mine = Line(drawing);
        Assert.Equal((XiDachAutoDrawTo21Line.Fields, "MB;8R", "1", "-1", "-5000"), (mine.Length, mine[10], mine[11], mine[14], mine[15]));
        Assert.Equal(("AC;KH", "1"), (Dealer(drawing)[10], Dealer(drawing)[11]));

        // "Dằn" all the same: the state as it is — the hand not stood — and no move written.
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.Stand, "s-1");
        var answered = Line(await seat.AnswerAsync("s-1"));
        Assert.Equal(("0", "MB;8R"), (answered[8], answered[10]));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_move WHERE player_id = {player.PlayerId}"));

        // The round ends by itself: the hand lost once, the wallet down by its stake and no more.
        await seat.StateAsync(frame => Phase(frame) >= XiDachAutoDrawTo21Wire.PhaseFinish && Str(frame["psId"]) == session);
        Assert.Equal(Grant - 5_000, await host.BalanceAsync(player.PlayerId));

        // 🔴 Before phase 7 the dealer's two cards were face down.
        var early = seat.Frames.Where(frame => frame["psId"] is not null && Str(frame["psId"]) == session && Phase(frame) < XiDachAutoDrawTo21Wire.PhaseDraw).ToList();
        Assert.Contains(early, frame => Dealer(frame)[9] == "2");
        Assert.All(early, frame => Assert.Equal(string.Empty, Dealer(frame)[10]));
    }

    /// <summary>
    /// Two players at one table: one by its id, the other by the quick join (the fullest table its wallet reaches); a table id never given is
    /// 0013. Chat on the table's channel, a glt, both stake, one crosses the other's pair; both stand; the round is paid — and 🔴 no frame of
    /// either shows a code, a score or a strength of the other's cards before they turn over. A second socket of the one seated goes straight
    /// back to its table.
    /// </summary>
    [Fact]
    public async Task Two_players_play_a_round_one_crossing_the_other_and_see_nothing_of_each_others_cards_before_they_turn_over()
    {
        await using var host = await HostAsync();
        var an = await host.SignUpAsync("xd2422b", "xdshowb");
        Assert.True(await host.Identity.SetAvatarAsync(an.PlayerId, 37, Ct));
        var binh = await host.SignUpAsync("xd2422c", "xdshowc");
        await using var first = await host.SeatAsync(an);
        await using var second = await host.SeatAsync(binh);
        var (anId, binhId) = (first.UserId, second.UserId);
        foreach (var seat in new[] { first, second })
        {
            await seat.RequestAsync(Cc30Wire.JoinGame, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        }

        var tableId = Str((await first.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult)).Data[XiDachAutoDrawTo21Wire.ServiceId]!["tl"]).Split(',')[1].Split(':')[0];
        await second.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);
        await first.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-1", new JsonObject { ["tableId"] = tableId });
        Assert.Equal(tableId, Str((await first.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinTableResult)).Data["groupId"]));

        // A table id this server never gave, or one of no table: 0013 (CFG:261-287).
        await second.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-0", new JsonObject { ["tableId"] = "nope" });
        Assert.Equal(XiDachAutoDrawTo21Wire.TableNotThere, await second.ErrorAsync("t-0"));
        await second.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-9", new JsonObject { ["tableId"] = XiDachAutoDrawTo21Wire.TableId(999_999) });
        Assert.Equal(XiDachAutoDrawTo21Wire.TableNotThere, await second.ErrorAsync("t-9"));

        // The quick join (KNS:733-763): the fullest table the wallet reaches, a seat free — the first player's.
        await second.RequestAsync(XiDachAutoDrawTo21Wire.QuickJoin, "q-1");
        var quick = await second.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinTableResult || IsError(m, "q-1"));
        Assert.Equal((XiDachAutoDrawTo21Wire.JoinTableResult, tableId), (quick.Event, Str(quick.Data["groupId"])));

        // The table's chat (KNS:615-643, 1141-1162): a line under its writer's id, on the table's channel "presence-" + its id.
        await second.Raw.OpenChannelAsync(Cc30Wire.NamespaceOf(XiDachAutoDrawTo21Wire.TableChannel(tableId)));
        await first.Raw.RequestAsync(Cc30Wire.SendChat, new JsonObject
        {
            ["serviceId"] = Cc30Wire.ChatServiceId,
            ["chatServiceId"] = XiDachAutoDrawTo21Wire.ServiceId,
            ["groupId"] = tableId,
            ["token"] = first.Token,
            ["commandId"] = "m-1",
            ["content"] = anId + ":::Rút tới 21 luôn!",
        });
        var said = await second.NextAsync(m => m.Event == Cc30Wire.SendChat);
        Assert.Equal(
            ("/p-" + tableId, anId + ":::Rút tới 21 luôn!", tableId, "Avatar36"),
            (said.Namespace, Str(said.Data["content"]), Str(said.Data["groupId"]), Str(said.Data["av"])));

        // glt (KNS:969-1010): the player frame and the table frame beside it.
        await first.RequestAsync(Cc30Wire.LatestState, "g-1");
        var latest = await first.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.MultiState);
        Assert.Equal(("player", "table", "g-1"), (Str(latest.Data[anId]!["stateType"]), Str(latest.Data[tableId]!["stateType"]), Str(latest.Data["commandId"])));

        // Both stake; the first crosses the second's pair, offered once the second has a main bet (sc).
        var betting = await first.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseBetting);
        var (gn, session) = (Str(betting["gn"]), Str(betting["psId"]));
        await second.RequestAsync(Cc30Wire.Bet, "b-2", new JsonObject { ["betAmount"] = 8_000 });
        await second.AnswerAsync("b-2");
        await first.RequestAsync(Cc30Wire.Bet, "b-1", new JsonObject { ["betAmount"] = 5_000 });
        Assert.Equal(binhId + ":2|8000", Str((await first.AnswerAsync("b-1"))["sc"]));
        await first.RequestAsync(XiDachAutoDrawTo21Wire.SideBet, "x-1", Side(XiDachAutoDrawTo21Wire.PlayerPairGate, 1_000, binhId, gn));
        Assert.Equal(binhId + ":2|1000", Str((await first.AnswerAsync("x-1"))["ob"]));
        Assert.Equal(binhId + ":2|1000", Str((await second.StateAsync(frame => frame["otb"] is not null))["otb"]));
        Assert.Equal((Grant - 6_000, Grant - 8_000), (await host.BalanceAsync(an.PlayerId), await host.BalanceAsync(binh.PlayerId)));

        // Phase 7: each stands when its hand has a turn (a natural on either side ends it at the deal); the round runs to its end.
        foreach (var (seat, command) in new[] { (first, "s-1"), (second, "s-2") })
        {
            var drawing = await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseDraw && Str(frame["psId"]) == session);
            if (Cmds(drawing).Contains(XiDachAutoDrawTo21Wire.MayStand))
            {
                await seat.RequestAsync(XiDachAutoDrawTo21Wire.Stand, command);
                await seat.AnswerAsync(command);
            }
        }

        var finished = await first.StateAsync(frame => Phase(frame) >= XiDachAutoDrawTo21Wire.PhaseFinish && Str(frame["psId"]) == session);
        Assert.StartsWith(binhId + ":2|", Str(finished["or"]), StringComparison.Ordinal);
        await second.StateAsync(frame => Phase(frame) >= XiDachAutoDrawTo21Wire.PhaseFinish && Str(frame["psId"]) == session);
        foreach (var player in new[] { an, binh })
        {
            var net = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
            Assert.Equal(Grant + net, await host.BalanceAsync(player.PlayerId));
        }

        // 🔴 The other's line: its count, never its codes, score or strength but "Dằn", until it is turned over (isShowCards, field 11).
        foreach (var (seat, other) in new[] { (first, binhId), (second, anId) })
        {
            var hidden = seat.Frames.Where(frame => frame["psId"] is not null && Str(frame["psId"]) == session)
                .SelectMany(frame => Lines(frame).Where(line => line[0] == other))
                .Where(line => line[11] == "0")
                .ToList();
            Assert.Contains(hidden, line => line[9] == "2");
            Assert.All(hidden, line => Assert.Equal((string.Empty, string.Empty), (line[10], line[12])));
            Assert.All(hidden, line => Assert.Contains(line[13], (string[])["", XiDachAutoDrawTo21Wire.Stood]));
        }

        // A second socket of the first player goes straight back to its table: its id, the table frame, the player frame (KNS:1311-1316).
        await using var again = await host.SeatAsync(an);
        await again.RequestAsync(Cc30Wire.JoinGame, "j-2", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        var back = await again.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);
        Assert.Equal((tableId, "table", "player"), (Str(back.Data["extendData"]!["tableId"]), Str(back.Data[tableId]!["stateType"]), Str(back.Data[anId]!["stateType"])));

        // The history popup: the first player's cross on the second, the second's cards; what its gates won adds up to what it netted.
        using var http = host.CreateClient();
        var told = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktc_7994&size=1&curPage=1", first.Token))["data"]!["resultList"]!.AsArray().Single()!["result"]!.AsArray().Single()!;
        Assert.Equal(gn, Str(told["gn"]));
        var cross = told["crossBetInfos"]!.AsArray().Single()!;
        Assert.Equal(("xdshowc", 1_000L), (Str(cross["displayName"]), cross["betAmount"]!.GetValue<long>()));
        var binhCards = await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.xidach_hand WHERE player_id = {binh.PlayerId}");
        Assert.Equal(binhCards, told["crossPlayers"]!.AsArray().Single()!["cards"]!.AsArray().Count);
        var anNet = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {an.PlayerId}");
        Assert.Equal(anNet, told["betInfos"]!.AsArray().Sum(gate => gate!["winAmount"]!.GetValue<long>()) + cross["winAmount"]!.GetValue<long>());
    }

    /// <summary>
    /// What the bundle is told in its own words (CFG:261-287): a seat the table ended without a leave asked — <c>client-leave-table-result</c>
    /// and 0027, its later commands 0013; a player banned from the game — 0100 at a table's join, by id or quick (KI:277-278); a login ended —
    /// 0033, the socket closed (KNS:1036-1047).
    /// </summary>
    [Fact]
    public async Task A_seat_sent_away_a_banned_player_and_an_ended_login_are_told_in_the_bundles_words()
    {
        await using var host = await HostAsync();
        var away = await host.SignUpAsync("xd2422d", "xdshowd");
        var banned = await host.SignUpAsync("xd2422e", "xdshowe");

        // Sent away: seated, its seat ended by the table — never a stale read's doing, never told to one that asked to leave.
        await using var seat = await host.SeatAsync(away);
        await seat.RequestAsync(Cc30Wire.JoinGame, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        var tableId = Str((await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult)).Data[XiDachAutoDrawTo21Wire.ServiceId]!["tl"]).Split(',')[1].Split(':')[0];
        await seat.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-1", new JsonObject { ["tableId"] = tableId });
        await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinTableResult);
        await seat.StateAsync(frame => Phase(frame) == XiDachAutoDrawTo21Wire.PhaseBetting);
        Assert.True(XiDachAutoDrawTo21Wire.TryParseTableId(tableId, out var table));
        await host.AsOwnerAsync(
            $"UPDATE game.xidach_seat SET left_at = now() WHERE player_id = {away.PlayerId} AND left_at IS NULL; UPDATE game.xidach_table SET seq = seq + 1 WHERE id = {table}");
        var sent = await seat.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.LeaveTableResult);
        Assert.Null(sent.Data["commandId"]);
        Assert.Equal(XiDachAutoDrawTo21Wire.SentAway, await seat.ErrorAsync(string.Empty));
        await seat.RequestAsync(Cc30Wire.Bet, "b-1", new JsonObject { ["betAmount"] = 5_000 });
        Assert.Equal(XiDachAutoDrawTo21Wire.TableNotThere, await seat.ErrorAsync("b-1"));

        // Banned from 2422 (the admin's restriction, read by the host): the lobby still shows; a table's join, by id or quick, is 0100.
        await host.AsOwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({banned.PlayerId}, 2, {GameId}, NULL, 'kiểm tra', 1)");
        await host.Services.GetRequiredService<PlayerRestrictions>().ReadAsync(Ct);
        await using var refused = await host.SeatAsync(banned);
        await refused.RequestAsync(Cc30Wire.JoinGame, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" });
        await refused.NextAsync(m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);
        await refused.RequestAsync(XiDachAutoDrawTo21Wire.JoinTable, "t-1", new JsonObject { ["tableId"] = tableId });
        Assert.Equal(XiDachAutoDrawTo21Wire.Banned, await refused.ErrorAsync("t-1"));
        await refused.RequestAsync(XiDachAutoDrawTo21Wire.QuickJoin, "q-1");
        Assert.Equal(XiDachAutoDrawTo21Wire.Banned, await refused.ErrorAsync("q-1"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_seat WHERE player_id = {banned.PlayerId}"));

        // Its login ended (a logout, an admin's end): 0033 — the bundle does not hear "ep" —, then the socket closes.
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {banned.PlayerId}");
        host.Services.GetRequiredService<Cc30Sockets>().EndLogins(new HashSet<long> { login });
        Assert.Equal(XiDachAutoDrawTo21Wire.LoginGone, await refused.ErrorAsync(string.Empty));
        Assert.NotNull(await refused.Raw.ReceiveCloseAsync());
    }

    /// <summary>
    /// go88's host serves AutoDrawTo21, its portal's version (WireDialects.GamesOf), every part of it holding its own game's (XiDachHostingTests).
    /// </summary>
    [Fact]
    public async Task A_generation_B_host_serves_its_version_each_part_holding_its_own_games()
    {
        await using var host = await HostAsync();
        var consumers = XiDachHostingTests.EachPartHoldsItsOwn(host.Services, [XiDachRules.XiDachVariants.AutoDrawTo21]);
        Assert.Contains(consumers, consumer => consumer is XiDachAutoDrawTo21Narrator);
        Assert.Contains(consumers, consumer => consumer is XiDachAutoDrawTo21Game);
        Assert.Contains(consumers, consumer => consumer is XiDachAutoDrawTo21History);
    }

    private static string Str(JsonNode? node) => node!.GetValue<string>();

    private static int Phase(JsonObject frame) => int.Parse(Str(frame["cs"]).Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>What a frame offers (<c>ac.cmds</c>, GS:244-260): none when it has none.</summary>
    private static string[] Cmds(JsonObject frame) => frame["ac"]?["cmds"] is JsonValue cmds ? cmds.GetValue<string>().Split(',') : [];

    /// <summary>The player's own line (<c>pi</c>), its fields.</summary>
    private static string[] Line(JsonObject frame) => Str(frame["pi"]).Split(':');

    /// <summary>Every line of the table (<c>ps</c>), each its fields.</summary>
    private static IEnumerable<string[]> Lines(JsonObject frame) => Str(frame["ps"]).Split(',').Select(line => line.Split(':'));

    private static string[] Dealer(JsonObject frame) => Lines(frame).Single(line => line[0] == XiDachAutoDrawTo21Wire.DealerId);

    /// <summary>A side bet's request (GS:619-651): its gate, amount, the target of a cross bet, the game number.</summary>
    private static JsonObject Side(int type, long amount, string? target, string gn)
    {
        var detail = new JsonObject { ["type"] = type, ["betAmount"] = amount };
        if (target is not null)
        {
            detail["externalId"] = target;
        }

        return new JsonObject { ["bettingDetails"] = new JsonArray(detail), ["gn"] = gn };
    }

    /// <summary>The player frame a message carries, if any: under the table's id, or the player's (KNS:1074-1101).</summary>
    private static JsonObject? PlayerOf(Cc30Message message) =>
        message.Payload is JsonObject data
            ? data.Select(field => field.Value).OfType<JsonObject>().FirstOrDefault(value => value["stateType"] is JsonValue kind && kind.GetValue<string>() == "player")
            : null;

    private static bool IsAnswer(Cc30Message message, string commandId) =>
        message.Event == XiDachAutoDrawTo21Wire.CommandAnswer && message.Payload is JsonObject data && data["commandId"] is JsonValue named && named.GetValue<string>() == commandId;

    private static bool IsError(Cc30Message message, string commandId) =>
        message.Event == XiDachAutoDrawTo21Wire.Error && message.Payload is JsonArray { Count: > 0 } errors
        && errors[errors.Count - 1]?["commandId"] is JsonValue named && named.GetValue<string>() == commandId;

    /// <summary>A REST call as the popups make it: GET, the raw token in Authorization.</summary>
    private static async Task<JsonNode> GetAsync(HttpClient http, string path, string token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, path);
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    private async Task<AutoDrawTo21Host> HostAsync(XiDachRules.IRandomSource? cards = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new AutoDrawTo21Host(db, cards);
    }

    /// <summary>
    /// A socket as the bundle holds it: its requests name service 7994 and carry the socket signature, and every player frame it is sent
    /// is kept, in order.
    /// </summary>
    private sealed class Seat(Cc30Client client, string token, string userId) : IAsyncDisposable
    {
        private static readonly TimeSpan Longest = TimeSpan.FromSeconds(120);

        public Cc30Client Raw => client;

        public string Token => token;

        public string UserId => userId;

        public List<JsonObject> Frames { get; } = [];

        public Task RequestAsync(string eventName, string commandId, JsonObject? data = null)
        {
            var request = data ?? new JsonObject();
            request["serviceId"] = XiDachAutoDrawTo21Wire.ServiceId;
            request["token"] = token;
            request["commandId"] = commandId;
            return client.RequestAsync(eventName, request);
        }

        /// <summary>The next message that matches, every player frame read on the way kept.</summary>
        public Task<Cc30Message> NextAsync(Func<Cc30Message, bool> match) => client.NextAsync(
            message =>
            {
                if (PlayerOf(message) is { } frame)
                {
                    Frames.Add(frame);
                }

                return match(message);
            },
            Ct);

        /// <summary>The next player frame that matches — each frame read on its own wait, as a round takes longer than one.</summary>
        public async Task<JsonObject> StateAsync(Func<JsonObject, bool> match)
        {
            var started = Stopwatch.GetTimestamp();
            while (true)
            {
                var frame = PlayerOf(await NextAsync(message => PlayerOf(message) is not null))!;
                if (match(frame))
                {
                    return frame;
                }

                Assert.True(Stopwatch.GetElapsedTime(started) < Longest, "No frame matched in " + Longest);
            }
        }

        /// <summary>A command's answer (<c>state-update</c> naming it): its player frame. An error naming it fails the test.</summary>
        public async Task<JsonObject> AnswerAsync(string commandId)
        {
            var message = await NextAsync(m => IsAnswer(m, commandId) || IsError(m, commandId));
            Assert.True(message.Event == XiDachAutoDrawTo21Wire.CommandAnswer, $"{commandId} was refused: {message.Payload.ToJsonString()}");
            return PlayerOf(message) ?? throw new InvalidOperationException($"{commandId}'s answer carries no player frame.");
        }

        /// <summary>A command's refusal (<c>error-pushed</c> naming it, "" for none): its code. An answer naming it fails the test.</summary>
        public async Task<string> ErrorAsync(string commandId)
        {
            var message = await NextAsync(m => IsAnswer(m, commandId) || IsError(m, commandId));
            Assert.Equal(XiDachAutoDrawTo21Wire.Error, message.Event);
            var errors = message.Payload.AsArray();
            return Str(errors[errors.Count - 1]!["code"]);
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }

    /// <summary>
    /// The host's card source with its first cards scripted — the next deal, in the order the store draws it (the hand's first card, the
    /// dealer's, the hand's second, the dealer's), then the hand's draws — and the operating system's generator for every card after.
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

                // A scripted card is drawn from the round's deck, whole but for the cards scripted before it.
                if (exclusiveMax != XiDachRules.Card.Count - _out.Count)
                {
                    throw new InvalidOperationException($"The deck drew among {exclusiveMax} cards; the script expected {XiDachRules.Card.Count - _out.Count}.");
                }

                var pick = Enumerable.Range(0, XiDachRules.Card.Count).Where(index => !_out.Contains(index)).ToList().IndexOf(card.Index);
                _out.Add(card.Index);
                return pick;
            }
        }
    }

    /// <summary>The real game host of go88 on an in-memory server and a fresh database; its cards from <c>cards</c> when given.</summary>
    private sealed class AutoDrawTo21Host : GameHostFactory
    {
        private readonly XiDachRules.IRandomSource? _cards;

        public AutoDrawTo21Host(TestDatabase db, XiDachRules.IRandomSource? cards)
        {
            Db = db;
            _cards = cards;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-xd2422", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        /// <summary>A socket opened as the Ktek bundle opens it, with the socket signature its lobby wrote (docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.2).</summary>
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

        /// <summary>A statement as the database's owner, its triggers off: what the test makes happen without the game's own path.</summary>
        public async Task AsOwnerAsync(string statement)
        {
            await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var command = new NpgsqlCommand(statement, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(Portal.ConfigurationKey, PortalName);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(PortalName));
                if (_cards is { } cards)
                {
                    // The driver deals with the host's one card source, and the sessions draw with it.
                    services.AddSingleton(cards);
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
