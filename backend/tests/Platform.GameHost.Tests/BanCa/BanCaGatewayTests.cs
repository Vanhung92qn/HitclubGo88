using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's gateway end to end (docs/HOP-DONG-BAN-CA.md §2–§3, docs/THIET-KE-BAN-CA.md §4, plan step C): the real game host
/// pipeline on an in-memory server, a real database, players signed up for real, every frame sent and read as MessagePack —
/// the gf client's only codec — and compared WHOLE with what the client reads.
/// </summary>
public sealed partial class BanCaGatewayTests(PostgresFixture fixture)
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const long Grant = 10_000_000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_lobby_answers_1031_with_1001_then_1007_on_the_subprotocol_it_offered()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw01", "camap01");
        // The game open, the host seeds both rooms' jackpots on its own, before anyone enters them (BanCaJackpotSeeder).
        await SeededAsync(host);
        var offered = Lobby(player.Tokens.AccessToken);
        await using var lobby = await host.ConnectAsync(offered);

        Assert.Equal(offered, lobby.SubProtocol);
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en" });
        var login = await lobby.ReceiveAsync();
        var jackpots = await lobby.ReceiveAsync();

        var content = login["content"]!.AsObject();
        Assert.Equal(BanCaWire.LobbyLogin, login["requestId"]!.GetValue<long>());
        Assert.InRange(content["st"]!.GetValue<long>(), DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());
        content.Remove("st");
        Assert.Equal(
            $$"""{"nn":"camap01","wl":{{Grant}},"av":"avatar_{{(player.PlayerId % 20) + 1:00}}","uid":{{player.PlayerId}},"toc":"VND","cr":1,"jpif":[{{DragonPage}}],"iuig":false,"bc":[1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000]}""",
            Plain(content));
        Assert.Equal(
            $$"""{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":{{BossJackpots.Seed}}},{"kind":4,"am":{{BossJackpots.Seed}}}]}""",
            Plain(jackpots));
        Assert.Equal(2L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:%'"));
    }

    [Fact]
    public async Task A_ping_is_answered_and_what_the_lobby_has_no_answer_for_is_dropped()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw02", "pinger");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRefresh, null);
        await lobby.SendAsync(BanCaWire.GameHide, new JsonObject());
        await lobby.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal("""{"requestId":3999,"content":{}}""", Plain(await lobby.ReceiveAsync()));

        await lobby.SendAsync(BanCaWire.LobbyResume, new JsonObject());
        Assert.Equal($$$"""{"requestId":1005,"content":{"wl":{{{Grant}}},"toc":"VND","cr":1,"jpif":[{{{DragonPage}}}]}}""", Plain(await lobby.ReceiveAsync()));
    }

    [Fact]
    public async Task Entering_room_1_opens_a_session_and_its_ticket_opens_the_desk_socket()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw03", "diver01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var entry = await lobby.ReceiveAsync();

        var content = entry["content"]!.AsObject();
        var ticket = content["tok"]!.GetValue<string>();
        Assert.Equal(BanCaWire.LobbyRoomInfo, entry["requestId"]!.GetValue<long>());
        Assert.Equal("wss://localhost/ws/banca", content["url"]!.GetValue<string>());
        Assert.Equal(1, content["kind"]!.GetValue<long>());
        Assert.Equal(BanCaCredentialKind.Desk, BanCaCredential.Read(ticket).Kind);
        Assert.Equal(
            $"1|0|{Grant}|{Convert.ToHexStringLower(BanCaCredential.HashOf(ticket))}",
            await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', status, seat, buy_in, encode(ticket_hash, 'hex')) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0, await host.MainAsync(player.PlayerId));

        await using var desk = await host.ConnectAsync(ticket);
        Assert.Equal(ticket, desk.SubProtocol);
        await desk.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal("""{"requestId":3999,"content":{}}""", Plain(await desk.ReceiveAsync()));
    }

    [Theory]
    [InlineData("2")]
    [InlineData("x")]
    [InlineData(null)]
    public async Task A_room_not_served_is_refused_with_103(string? kind)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw04", "lost0001");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, kind is null ? new JsonObject() : new JsonObject { ["kind"] = kind });

        Assert.Equal("""{"requestId":1002,"content":{"code":103}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_closed_game_refuses_entry_with_503()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("bancagw05", "early01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });

        Assert.Equal("""{"requestId":1002,"content":{"code":503}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));
    }

    /// <summary>
    /// Gate G6 (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md): a person the admin banned from Bắn Cá enters no room — the lobby's
    /// maintenance popup (503: its frames carry codes only), no session, no coin moved; one at sea when the ban comes is kicked as in
    /// maintenance (3000, 503) at the host's next read of the bans, and its ticket opens no desk again.
    /// </summary>
    [Fact]
    public async Task A_person_banned_from_the_game_enters_no_room_and_one_at_sea_is_kicked_as_in_maintenance()
    {
        await using var host = await HostAsync();
        var restrictions = host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>();
        var banned = await host.SignUpAsync("bancagw31", "banned01");
        await host.Db.ScalarAsync<object>(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({banned.PlayerId}, 2, {BanCaVersions.ThiemThuGameId}, NULL, 'kiểm tra', 1)");
        await restrictions.ReadAsync(Ct);
        await using (var lobby = await host.ConnectAsync(Lobby(banned.Tokens.AccessToken)))
        {
            await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
            Assert.Equal("""{"requestId":1002,"content":{"code":503}}""", Plain(await lobby.ReceiveAsync()));
        }

        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_session WHERE player_id = {banned.PlayerId}"));
        Assert.Equal(Grant, await host.MainAsync(banned.PlayerId));

        // At sea when the ban comes.
        var diver = await host.SignUpAsync("bancagw32", "diver032");
        await using var sea = await host.ConnectAsync(Lobby(diver.Tokens.AccessToken));
        await sea.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var ticket = (await sea.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        await using var desk = await host.ConnectAsync(ticket);
        await desk.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal(BanCaWire.Ping, (await desk.ReceiveAsync())["requestId"]!.GetValue<long>());
        await host.Db.ScalarAsync<object>(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({diver.PlayerId}, 2, {BanCaVersions.ThiemThuGameId}, NULL, 'kiểm tra', 1)");
        var kicked = desk.ReceiveAsync();
        await restrictions.ReadAsync(Ct);
        Assert.Equal("""{"requestId":3000,"content":{"code":503}}""", Plain(await kicked));
        await desk.ExpectClosedAsync();

        await using var again = await host.ConnectAsync(ticket);
        Assert.Equal("""{"requestId":3000,"content":{"code":503}}""", Plain(await again.ReceiveAsync()));
    }

    [Fact]
    public async Task A_wallet_below_the_smallest_bullet_is_refused_with_106()
    {
        await using var host = await HostAsync(grant: 99);
        var player = await host.SignUpAsync("bancagw06", "broke01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });

        Assert.Equal("""{"requestId":1002,"content":{"code":106}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(99, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_credential_that_does_not_authenticate_is_accepted_then_kicked_with_3000_code_2()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw07", "stale01");
        await using var entering = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await entering.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var ticket = (await entering.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        await entering.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        Assert.Equal(BanCaWire.LobbyRoomInfo, (await entering.ReceiveAsync())["requestId"]!.GetValue<long>());

        // An unknown access token; a ticket never given; the ticket of a session closed since (the second entry closed it).
        foreach (var offered in new[] { Lobby("at_" + new string('A', 43)), BanCaCredential.NewTicket(), ticket, "not a credential" })
        {
            await using var refused = await host.ConnectAsync(offered);

            Assert.Equal(offered, refused.SubProtocol);
            Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", Plain(await refused.ReceiveAsync()));
            await refused.ExpectClosedAsync();
        }
    }

    [Fact]
    public async Task A_second_entry_pays_back_the_first_sitting_before_it_opens_its_own()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw08", "twice01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var first = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var second = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();

        Assert.NotEqual(first, second);
        Assert.Equal(
            $"2|{Grant},1",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(concat_ws('|', status, cashed_out), ',' ORDER BY id) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
        Assert.Equal(Grant, await host.Db.ScalarAsync<long>($"SELECT buy_in FROM game.banca_session WHERE player_id = {player.PlayerId} AND status = 1"));
        Assert.Equal(0, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_ticket_never_used_is_paid_back_by_the_sweep()
    {
        await using var host = await HostAsync(seatHoldMs: 300, sweepEveryMs: 100);
        var player = await host.SignUpAsync("bancagw09", "gone0001");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        Assert.Equal(BanCaWire.LobbyRoomInfo, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());
        Assert.Equal(0, await host.MainAsync(player.PlayerId));

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(Patience);
        while (await host.MainAsync(player.PlayerId) != Grant)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), patience.Token);
        }

        Assert.Equal($"2|{Grant}", await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', status, cashed_out) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
    }

    [Fact]
    public async Task A_login_replaced_by_another_sign_in_kicks_its_sockets_with_3000_code_1()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw10", "moved01");
        var session = await host.Identity.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct);
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal(BanCaWire.Ping, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());

        // The bus hears what is sent once its listener has said LISTEN (PostgresClusterBus); on a loaded cluster the host may still
        // be connecting it, and an event sent before is lost. Sent again until the socket hears: a login ends once, however told.
        var bus = host.Services.GetRequiredService<IClusterBus>();
        var kicked = lobby.ReceiveAsync();
        while (!kicked.IsCompleted)
        {
            bus.Publish(new LoginsEnded([session!.LoginId], LoginEnd.Replaced));
            await Task.WhenAny(kicked, Task.Delay(TimeSpan.FromMilliseconds(500), Ct));
        }

        Assert.Equal("""{"requestId":3000,"content":{"code":1}}""", Plain(await kicked));
        await lobby.ExpectClosedAsync();
    }

    [Fact]
    public async Task The_path_is_the_games_and_the_remote_config_names_it()
    {
        await using var host = await HostAsync();
        using var http = host.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync(new Uri(BanCaWire.Path, UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri("/ws/banca-nothing", UriKind.Relative), Ct)).StatusCode);
        var config = JsonNode.Parse(await http.GetStringAsync(new Uri("/cc30/config.json", UriKind.Relative), Ct))!;
        Assert.Equal("wss://localhost/ws/banca", config[BanCaWire.ConfigKey]!.GetValue<string>());
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The desk (plan step D)
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Two_players_sit_at_one_desk_see_each_other_hide_show_and_leave()
    {
        await using var host = await HostAsync();
        var first = await host.SignUpAsync("bancagw11", "seated01");
        var second = await host.SignUpAsync("bancagw12", "seated02");
        await using var firstLobby = await host.ConnectAsync(Lobby(first.Tokens.AccessToken));
        var firstTicket = await EnterAsync(firstLobby);
        var deskId = await host.Db.ScalarAsync<long>($"SELECT desk_id FROM game.banca_session WHERE player_id = {first.PlayerId}");

        await using var firstDesk = await host.ConnectAsync(firstTicket);
        await firstDesk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var login = (await firstDesk.ReceiveUntilAsync(BanCaWire.GameLogin))["content"]!;
        Assert.Equal(
            $$"""{"staId":0,"dId":{{deskId}},"bc":[100,200,500,1000,2000,5000,10000,20000,50000,100000],"kind":1,"fs":[0.15,0.25],"tgt":5,"lItm":[],"toc":"VND","cr":1,"jpif":[{{DragonPage}}]}""",
            Plain(login));
        var board = (await firstDesk.ReceiveAsync())["content"]!;
        Assert.InRange(board["st"]!.GetValue<long>(), DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());
        Assert.Equal(-1, board["rd"]!["pkd"]!.GetValue<long>());
        Assert.NotEmpty(board["rd"]!["lf"]!.AsArray());
        Assert.Equal(
            $$$"""[{"staId":0,"uid":{{{first.PlayerId}}},"nn":"seated01","av":"avatar_{{{(first.PlayerId % 20) + 1:00}}}","wl":{{{Grant}}},"bmul":0,"skInf":[]}]""",
            Plain(board["lu"]!));

        // The world goes on: fish arrive (every 0.7-1.7 s).
        Assert.NotEmpty((await firstDesk.ReceiveUntilAsync(BanCaWire.GameCreateFish))["content"]!.AsArray());

        // A second player enters: the first is told 2003 within a read of the desk (1 s); the second sees both seats.
        await using var secondLobby = await host.ConnectAsync(Lobby(second.Tokens.AccessToken));
        var secondTicket = await EnterAsync(secondLobby);
        var entered = (await firstDesk.ReceiveUntilAsync(BanCaWire.GamePlayerEnter))["content"]!;
        Assert.Equal(
            $$$"""{"staId":1,"uid":{{{second.PlayerId}}},"nn":"seated02","av":"avatar_{{{(second.PlayerId % 20) + 1:00}}}","wl":{{{Grant}}},"bmul":100,"skInf":[]}""",
            Plain(entered));
        await using var secondDesk = await host.ConnectAsync(secondTicket);
        await secondDesk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        Assert.Equal(1, (await secondDesk.ReceiveUntilAsync(BanCaWire.GameLogin))["content"]!["staId"]!.GetValue<long>());
        var seen = (await secondDesk.ReceiveAsync())["content"]!["lu"]!.AsArray();
        Assert.Equal([(0L, 100L), (1L, 0L)], seen.Select(seat => (seat!["staId"]!.GetValue<long>(), seat["bmul"]!.GetValue<long>())));

        // Hidden, then shown again: a full 2002.
        await secondDesk.SendAsync(BanCaWire.GameHide, new JsonObject());
        await secondDesk.SendAsync(BanCaWire.GameShowAgain, new JsonObject());
        Assert.Equal(2, (await secondDesk.ReceiveUntilAsync(BanCaWire.GameBoard))["content"]!["lu"]!.AsArray().Count);

        // The first leaves: both hear 2008 for seat 0, the session pays back.
        await firstDesk.SendAsync(BanCaWire.GameExit, new JsonObject());
        Assert.Equal("""{"staId":0}""", Plain((await firstDesk.ReceiveUntilAsync(BanCaWire.GameExit))["content"]!));
        Assert.Equal("""{"staId":0}""", Plain((await secondDesk.ReceiveUntilAsync(BanCaWire.GameExit))["content"]!));
        Assert.Equal($"2|{Grant}", await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', status, cashed_out) FROM game.banca_session WHERE player_id = {first.PlayerId}"));
        Assert.Equal(Grant, await host.MainAsync(first.PlayerId));
    }

    [Fact]
    public async Task A_fish_caught_on_any_host_is_not_shown_to_whoever_sits_down_after()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw13", "catcher1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(player.PlayerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        var world = ThiemThu.WorldOf(desk.Seed, RoomKind.Normal);
        var worldNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - desk.WorldStartedAt.ToUnixTimeMilliseconds();

        // A fish swimming now with long left, of a kind a plain hit catches; caught as the seat's batches would.
        var fish = world.SwimmingAt(worldNow).First(spawn => spawn.EndMs - worldNow > 20_000 && ThiemThu.KindOf(spawn.Kind).Role == FishRole.Fixed);
        await store.WriteAsync(new BanCaBatch(session.Id, desk.Id, 1, [new BanCaShot(1, 100)], [], []), Ct);
        var caught = await store.WriteAsync(new BanCaBatch(session.Id, desk.Id, 2, [], [new BanCaHit(1, fish.FishId, fish.Kind, ThiemThu.KindOf(fish.Kind).Multiplier)], []), Ct);
        Assert.Single(caught.Written!.Caught);

        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameLogin);
        var board = (await seat.ReceiveAsync())["content"]!;

        var at = board["st"]!.GetValue<long>() - desk.WorldStartedAt.ToUnixTimeMilliseconds();
        var shown = board["rd"]!["lf"]!.AsArray().Select(one => one!["fid"]!.GetValue<long>()).ToHashSet();
        Assert.True(fish.AtMs <= at && at + 1_000 <= fish.EndMs, "the caught fish would still be swimming");
        Assert.DoesNotContain(fish.FishId, shown);
        Assert.Equal(world.SwimmingAt(at).Where(spawn => at + 1_000 <= spawn.EndMs && spawn.FishId != fish.FishId).Select(spawn => spawn.FishId).Order(), shown.Order());
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Shooting (plan step E)
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A seat's fires and hits through its socket, each bullet the desk took charged once and settled once. The desk may refuse a fire
    /// for its pace (BulletBook: faster than a client fires, more in flight than a client holds — dropped silently, as from a client
    /// that far ahead), which a machine whose CPU is saturated makes happen: the bullets settled are those it TOOK, as a second seat at
    /// the desk hears them relayed (2005, BanCaSeat.Fire: to the others only). A bullet taken and never settled is what this test is
    /// for; one refused for its pace was never the desk's. A desk still taking fires when the wait is up is behind, and fails as such,
    /// never as a bullet not settled. Either way the failure says how many were sent, taken, written and settled.
    /// </summary>
    [Fact]
    public async Task Fires_and_hits_through_the_socket_settle_bullet_by_bullet()
    {
        const int Shots = 120;
        // Fewer taken than this and the test proves too little: it fails as refused for its pace, not as a fault of the money.
        const int LeastTaken = 100;
        const long Bet = 100;
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw14", "shooter1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(player.PlayerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        var world = ThiemThu.WorldOf(desk.Seed, RoomKind.Normal);

        // A second player at the same desk, who never fires: it hears each fire the desk took.
        var watcher = await host.SignUpAsync("bancagw15", "watcher1");
        await using var watcherLobby = await host.ConnectAsync(Lobby(watcher.Tokens.AccessToken));
        await using var watching = await host.ConnectAsync(await EnterAsync(watcherLobby));
        await watching.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await watching.ReceiveUntilAsync(BanCaWire.GameBoard);
        Assert.Equal(session.DeskId, (await store.FindOpenAsync(watcher.PlayerId, Ct))!.DeskId);
        var relayed = watching.Listen();
        var heard = seat.Listen();

        // As the client: a fire, then its one hit on a fish swimming now — Date.now() ids sent as float64 (msgpack-lite).
        var firstId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 10;
        for (var i = 0; i < Shots; i++)
        {
            var bulletId = firstId + i;
            await seat.SendAsync(BanCaWire.GameFire, new JsonObject
            {
                ["bmul"] = Bet, ["bid"] = (double)bulletId, ["ag"] = 87.25, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0,
            });
            var worldNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - desk.WorldStartedAt.ToUnixTimeMilliseconds();
            var target = world.SwimmingAt(worldNow).Where(spawn => spawn.EndMs - worldNow > 3_000 && ThiemThu.KindOf(spawn.Kind).Role is FishRole.Fixed or FishRole.Ranged).ToList();
            var fish = target[i % target.Count];
            await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = fish.FishId, ["mult"] = Bet, ["bid"] = (double)bulletId, ["fty"] = 0, ["sid"] = 0 });
            await Task.Delay(TimeSpan.FromMilliseconds(30), Ct);
        }

        // A second hit of a bullet already hit counts for nothing.
        await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = 1, ["mult"] = Bet, ["bid"] = (double)firstId, ["fty"] = 0, ["sid"] = 0 });

        // Until the desk has taken no new fire for a second AND every bullet it took is written and settled (20 s at most). Equal
        // counts alone do not end the wait: a desk behind on its queue shows taken = written = settled while it still takes fires.
        // Only a count of fires that stood still for that second can be short of written or settled.
        int Taken() => relayed.Count(frame => Id(frame) == BanCaWire.GameFire && frame["content"]!["bid"]!.GetValue<long>() - firstId is >= 0 and < Shots);
        async Task<(int Taken, long Written, long Settled)> CountsAsync()
        {
            var taken = Taken();
            var rows = (await host.Db.ScalarAsync<string>($"SELECT count(*) || ':' || count(outcome) FROM game.banca_bullet WHERE session_id = {session.Id}")).Split(':');
            return (taken, long.Parse(rows[0], CultureInfo.InvariantCulture), long.Parse(rows[1], CultureInfo.InvariantCulture));
        }

        var waitFor = Patience;
        var stillFor = TimeSpan.FromSeconds(1);
        var waited = Stopwatch.StartNew();
        var sinceTaken = Stopwatch.StartNew();
        var counts = await CountsAsync();
        var still = TimeSpan.Zero;
        while ((counts.Written != counts.Taken || counts.Settled != counts.Taken || still < stillFor) && waited.Elapsed < waitFor)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
            var next = await CountsAsync();
            if (next.Taken != counts.Taken)
            {
                sinceTaken.Restart();
            }

            counts = next;
            still = sinceTaken.Elapsed;
        }

        var told = $"sent {Shots}, taken {counts.Taken} (relayed 2005; none new for {still.TotalSeconds:0.0} s), written {counts.Written}, settled {counts.Settled}, after {waited.Elapsed.TotalSeconds:0.0} s";
        TestContext.Current.TestOutputHelper?.WriteLine(told);
        Assert.True(still >= stillFor, $"still taking fires after {waitFor.TotalSeconds:0} s (desk behind): {told}");
        Assert.True(counts.Written == counts.Taken && counts.Settled == counts.Taken, $"taken but not settled within {waitFor.TotalSeconds:0} s: {told}");
        Assert.True(counts.Taken >= LeastTaken, $"refused for its pace (fewer than {LeastTaken} taken; no fault of the money): {told}");
        var taken = counts.Taken;

        // Every bullet taken charged once and resolved once; every catch paid bet x multiplier, once per fish.
        var sums = await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', staked, won, refunded, buy_in + top_ups - staked + won + refunded) FROM game.banca_session WHERE id = {session.Id}");
        var kills = await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.Id}");
        var won = await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(won), 0)::bigint FROM game.banca_kill WHERE session_id = {session.Id} AND won = bet * multiplier AND bet = {Bet}");
        var escrow = await host.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 72 AND owner_id = {session.Id}");
        Assert.Equal($"{taken * Bet}|{won}|0|{Grant - (taken * Bet) + won}", sums);
        Assert.Equal(Grant - (taken * Bet) + won, escrow);
        Assert.Equal(kills, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_bullet WHERE session_id = {session.Id} AND outcome = 2"));
        Assert.True(kills > 0, $"with {taken} hits at 96 % a catch happens");

        // The desk heard each catch once (2007), then the wallet (2037) as the escrow stands.
        var frames = heard.ToList();
        var catches = frames.Where(frame => Id(frame) == BanCaWire.GameCatchFish).Select(frame => frame["content"]!).ToList();
        Assert.Equal(kills, catches.Count);
        Assert.All(catches, frame => Assert.Equal((0L, Bet), (frame["staId"]!.GetValue<long>(), frame["bmul"]!.GetValue<long>())));
        Assert.Equal(won, catches.Sum(frame => frame["grw"]!.GetValue<long>()));
        Assert.Equal(
            (await host.Db.ScalarAsync<string>($"SELECT string_agg(fish_id::text, ',' ORDER BY fish_id) FROM game.banca_kill WHERE session_id = {session.Id}")).Split(',').Select(long.Parse),
            catches.Select(frame => frame["fid"]!.GetValue<long>()).Order());
        Assert.Equal(escrow, frames.Last(frame => Id(frame) == BanCaWire.GameWallet)["content"]!["wl"]!.GetValue<long>());

        // Leaving pays the escrow back whole.
        await seat.SendAsync(BanCaWire.GameExit, new JsonObject());
        await host.UntilAsync($"SELECT status = 2 FROM game.banca_session WHERE id = {session.Id}");
        Assert.Equal(escrow, await host.MainAsync(player.PlayerId));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 72 AND owner_id = {session.Id}"));
    }

    [Fact]
    public async Task A_catch_is_told_only_once_its_batch_has_committed()
    {
        const int Shots = 22;
        const long Bet = 100;
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw18", "patient1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(player.PlayerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        var world = ThiemThu.WorldOf(desk.Seed, RoomKind.Normal);

        // While this trigger stands no catch commits: the batch carrying one fails, and the seat writes it again, same content.
        await AdminAsync(host, """
            CREATE FUNCTION public.banca_hold_catches() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'the test holds the catch back'; END $$;
            CREATE TRIGGER banca_hold_catches BEFORE INSERT ON game.banca_kill FOR EACH ROW EXECUTE FUNCTION public.banca_hold_catches();
            """);
        var heard = seat.Listen();

        // Hits on the cheapest fish swimming now: at x2 a hit catches about one time in two.
        var firstId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 10;
        for (var i = 0; i < Shots; i++)
        {
            var bulletId = firstId + i;
            await seat.SendAsync(BanCaWire.GameFire, new JsonObject
            {
                ["bmul"] = Bet, ["bid"] = (double)bulletId, ["ag"] = 12.5, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0,
            });
            var worldNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - desk.WorldStartedAt.ToUnixTimeMilliseconds();
            var targets = world.SwimmingAt(worldNow)
                .Where(spawn => spawn.EndMs - worldNow > 5_000 && ThiemThu.KindOf(spawn.Kind).Role == FishRole.Fixed)
                .OrderBy(spawn => ThiemThu.KindOf(spawn.Kind).Multiplier).ThenBy(spawn => spawn.FishId)
                .Take(3)
                .Select(spawn => spawn.FishId)
                .ToList();
            var fishId = targets.Count > 0 ? targets[i % targets.Count] : 1;
            await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = fishId, ["mult"] = Bet, ["bid"] = (double)bulletId, ["fty"] = 0, ["sid"] = 0 });
            await Task.Delay(TimeSpan.FromMilliseconds(40), Ct);
        }

        // Two seconds of attempts that fail: no catch is told, none is in the database (rule 19).
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.DoesNotContain(heard.ToList(), frame => Id(frame) == BanCaWire.GameCatchFish);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.Id}"));

        // The trigger goes: the batch lands at its next attempt, and its catches are told then — each once.
        await AdminAsync(host, "DROP TRIGGER banca_hold_catches ON game.banca_kill; DROP FUNCTION public.banca_hold_catches();");
        await host.UntilAsync($"SELECT count(*) = {Shots} FROM game.banca_bullet WHERE session_id = {session.Id} AND outcome IS NOT NULL");
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        var kills = await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.Id}");
        Assert.True(kills > 0, "a hit on a x2 fish catches it about one time in two: at least one of the batches held back carried a catch");
        Assert.Equal(
            (await host.Db.ScalarAsync<string>($"SELECT string_agg(fish_id::text, ',' ORDER BY fish_id) FROM game.banca_kill WHERE session_id = {session.Id}")).Split(',').Select(long.Parse),
            heard.Where(frame => Id(frame) == BanCaWire.GameCatchFish).Select(frame => frame["content"]!["fid"]!.GetValue<long>()).Order());
    }

    [Fact]
    public async Task A_fire_the_escrow_cannot_pay_is_refused_and_told_205_once_a_top_up_found_nothing()
    {
        await using var host = await HostAsync(grant: 250);
        var player = await host.SignUpAsync("bancagw15", "shortof1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);

        foreach (var bulletId in new[] { 11L, 12, 13 })
        {
            await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = 100, ["bid"] = (double)bulletId, ["ag"] = 90, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 });
            await Task.Delay(TimeSpan.FromMilliseconds(40), Ct);
        }

        await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = 1, ["mult"] = 100, ["bid"] = 13.0, ["fty"] = 0, ["sid"] = 0 });

        // Two fires charged — in one batch or two, as the batch's 300 ms fall — leave 50.
        await seat.WalletAsync(50);
        Assert.Equal("""{"code":205}""", Plain((await seat.ReceiveUntilAsync(BanCaWire.GameError))["content"]!));
        var session = (await host.Services.GetRequiredService<BanCaSessionStore>().FindOpenAsync(player.PlayerId, Ct))!;
        Assert.Equal("11,12", await host.Db.ScalarAsync<string>($"SELECT string_agg(bullet_id::text, ',' ORDER BY bullet_id) FROM game.banca_bullet WHERE session_id = {session.Id}"));
        Assert.Equal(200, session.Staked);
    }

    [Fact]
    public async Task A_2002_refunds_the_bullets_its_client_dropped()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw16", "dropped1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);

        for (var bulletId = 21L; bulletId <= 25; bulletId++)
        {
            await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = 1_000, ["bid"] = (double)bulletId, ["ag"] = 45, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 });
            await Task.Delay(TimeSpan.FromMilliseconds(40), Ct);
        }

        await seat.WalletAsync(Grant - 5_000);
        await seat.SendAsync(BanCaWire.GameHide, new JsonObject());
        await seat.SendAsync(BanCaWire.GameShowAgain, new JsonObject());
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);

        await seat.WalletAsync(Grant);
        var session = (await host.Services.GetRequiredService<BanCaSessionStore>().FindOpenAsync(player.PlayerId, Ct))!;
        Assert.Equal("5|5000", await host.Db.ScalarAsync<string>($"SELECT count(*) || '|' || sum(bet) FROM game.banca_bullet WHERE session_id = {session.Id} AND outcome = 3"));
        Assert.Equal((5_000L, 5_000L), (session.Staked, session.Refunded));
    }

    [Fact]
    public async Task A_seat_that_stops_firing_is_sent_away_and_paid_back()
    {
        await using var host = await HostAsync(idleKickMs: 1_500);
        var player = await host.SignUpAsync("bancagw17", "sleepy01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);
        await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = 100, ["bid"] = 31.0, ["ag"] = 10, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 });

        Assert.Equal(BanCaWire.GameIdle, Id(await seat.ReceiveUntilAsync(BanCaWire.GameIdle)));
        Assert.Equal("""{"staId":0}""", Plain((await seat.ReceiveUntilAsync(BanCaWire.GameExit))["content"]!));
        await host.UntilAsync($"SELECT status = 2 FROM game.banca_session WHERE player_id = {player.PlayerId}");
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The special fish (plan step G): the draws scripted, the desk's world moved to the moment a fish of the kind swims
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_squid_grants_a_laser_whose_beam_is_paid_and_told_after_its_batch_and_fires_once()
    {
        const long Bet = 100;
        await using var host = await HostAsync(draws: new ScriptedDraws());
        var player = await host.SignUpAsync("bancagw19", "lasered1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        // A squid with three plain fish swimming from 2 s into its path to 16 s, each 4 s from its end or more: the desk's seed is drawn
        // at random, and about one world in fifty has fewer near its first squid.
        var (session, world, worldStart) = await MoveWorldToAsync(host, player.PlayerId, FishKinds.LaserSquid,
            (schedule, squid) => schedule.SwimmingAt(squid.AtMs + 16_000)
                .Count(fish => fish.AtMs <= squid.AtMs + 2_000 && fish.EndMs - squid.AtMs > 20_000 && ThiemThu.KindOf(fish.Kind).Role == FishRole.Fixed) >= 3);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await seat.ReceiveUntilAsync(BanCaWire.GameBoard);
        var heard = seat.Listen();
        var squid = world.Find(world.SwimmingAt(Now() - worldStart).First(spawn => spawn.Kind == FishKinds.LaserSquid).FishId)!;

        await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = Bet, ["bid"] = 1.0, ["ag"] = 30, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 });
        await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = squid.FishId, ["mult"] = Bet, ["bid"] = 1.0, ["fty"] = 0, ["sid"] = 0 });

        // 2007 with sid 1 — the client's laser gun — and the laser held in the database, at the bullet's bet.
        var caught = await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameCatchFish);
        var afterSquid = Grant - Bet + (Bet * SpecialFish.SquidMultiplier);
        Assert.Equal($$$"""{"fid":{{{squid.FishId}}},"staId":0,"grw":5000,"bmul":100,"wl":{{{afterSquid}}},"sid":1}""", Plain(caught["content"]!));
        Assert.Equal($"1|{Bet}|{SpecialFish.LaserBudget}", await host.Db.ScalarAsync<string>(
            $"SELECT status || '|' || bet || '|' || budget FROM game.banca_laser WHERE player_id = {player.PlayerId}"));

        // The laser at three plain fish swimming now: the beam paid at the laser's bet, told to the desk with its angle.
        var worldNow = Now() - worldStart;
        long[] targets = [.. world.SwimmingAt(worldNow)
            .Where(spawn => spawn.EndMs - worldNow > 4_000 && ThiemThu.KindOf(spawn.Kind).Role == FishRole.Fixed)
            .Select(spawn => spawn.FishId)
            .Take(3)];
        Assert.Equal(3, targets.Length);
        await seat.SendAsync(BanCaWire.GameSkill, new JsonObject { ["ag"] = 12.5, ["lf"] = new JsonArray([.. targets.Select(id => (JsonNode)(double)id)]), ["sid"] = 1 });
        var beam = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameSkill))["content"]!;

        var killed = await host.Db.ScalarAsync<string>($"SELECT string_agg(fish_id::text, ',' ORDER BY fish_id) FROM game.banca_kill WHERE laser_id IS NOT NULL AND session_id = {session.Id}");
        var paid = await host.Db.ScalarAsync<long>($"SELECT sum(won)::bigint FROM game.banca_kill WHERE laser_id IS NOT NULL AND session_id = {session.Id}");
        Assert.Equal(killed.Split(',').Select(long.Parse), beam["lf"]!.AsArray().Select(fish => fish!["fid"]!.GetValue<long>()).Order());
        Assert.Equal((1L, 0L, 12.5, Bet, paid), (beam["sid"]!.GetValue<long>(), beam["staId"]!.GetValue<long>(), beam["ag"]!.GetValue<double>(), beam["bmul"]!.GetValue<long>(), beam["ttr"]!.GetValue<long>()));
        Assert.Equal(afterSquid + paid, beam["wl"]!.GetValue<long>());
        Assert.Equal(afterSquid + paid, await host.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 72 AND owner_id = {session.Id}"));
        Assert.Equal("2", await host.Db.ScalarAsync<string>($"SELECT status::text FROM game.banca_laser WHERE player_id = {player.PlayerId}"));

        // Fired again: answered at once with an empty beam, nothing written.
        var beams = heard.Count(frame => Id(frame) == BanCaWire.GameSkill);
        await seat.SendAsync(BanCaWire.GameSkill, new JsonObject { ["ag"] = 1, ["lf"] = new JsonArray(-1.0), ["sid"] = 1 });
        await host.UntilAsync("SELECT true");
        var again = await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameSkill, skip: beams);
        Assert.Equal((0, 0L), (again["content"]!["lf"]!.AsArray().Count, again["content"]!["ttr"]!.GetValue<long>()));
        Assert.Equal(paid, await host.Db.ScalarAsync<long>($"SELECT sum(won)::bigint FROM game.banca_kill WHERE laser_id IS NOT NULL AND session_id = {session.Id}"));
    }

    [Fact]
    public async Task The_king_swims_with_its_payout_grows_hit_by_hit_and_its_catch_takes_its_soldiers()
    {
        const long Bet = 100;
        // Two hits that miss, then the catch.
        await using var host = await HostAsync(draws: new ScriptedDraws(int.MaxValue, int.MaxValue));
        var player = await host.SignUpAsync("bancagw20", "kingslay");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        var ticket = await EnterAsync(lobby);
        var (session, world, worldStart) = await MoveWorldToAsync(host, player.PlayerId, FishKinds.KingFish);
        await using var seat = await host.ConnectAsync(ticket);
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var board = await seat.ReceiveUntilAsync(BanCaWire.GameBoard);
        var heard = seat.Listen();
        var king = world.SwimmingAt(Now() - worldStart).First(spawn => spawn.Kind == FishKinds.KingFish);

        // 2002 shows the king with its payout and level, after its eight soldiers.
        var shown = board["content"]!["rd"]!["lf"]!.AsArray().Select(fish => fish!.AsObject()).ToList();
        var kingShown = shown.Single(fish => fish["fid"]!.GetValue<long>() == king.FishId);
        Assert.Equal((50L, 1L), (kingShown["po"]!.GetValue<long>(), kingShown["lvl"]!.GetValue<long>()));
        var at = shown.IndexOf(kingShown);
        Assert.All(shown.Take(at).Skip(at - SpecialFish.KingSoldiers), fish => Assert.Equal(SpecialFish.SoldierKind, fish["fkd"]!.GetValue<long>()));

        for (var bullet = 1; bullet <= 3; bullet++)
        {
            await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = Bet, ["bid"] = (double)bullet, ["ag"] = 30, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 });
            await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = king.FishId, ["mult"] = Bet, ["bid"] = (double)bullet, ["fty"] = 0, ["sid"] = 0 });
            await Task.Delay(TimeSpan.FromMilliseconds(60), Ct);
        }

        var caught = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameCatchFish))["content"]!;
        Assert.Equal([51L, 52L], heard.Where(frame => Id(frame) == BanCaWire.GameKingPayout).Select(frame => frame["content"]!["po"]!.GetValue<long>()));
        Assert.Equal((king.FishId, 52L * Bet), (caught["fid"]!.GetValue<long>(), caught["grw"]!.GetValue<long>()));
        var soldiers = caught["lf"]!.AsArray().Select(fish => (fish!["fid"]!.GetValue<long>(), fish["grw"]!.GetValue<long>())).OrderBy(fish => fish.Item1).ToList();
        Assert.Equal(Enumerable.Range(1, SpecialFish.KingSoldiers).Select(rank => (king.FishId - rank, 18L * Bet)).OrderBy(fish => fish.Item1), soldiers);
        Assert.Equal($"{king.FishId}:", await host.Db.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT coalesce(cause_fish_id::text, fish_id || ':'), ',') FROM game.banca_kill WHERE session_id = {session.Id} AND cause_fish_id IS NULL"));
        Assert.Equal((long)SpecialFish.KingSoldiers, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE session_id = {session.Id} AND cause_fish_id = {king.FishId}"));
        await host.UntilAsync($"SELECT balance = {Grant - (3 * Bet) + (Bet * (52 + (18 * SpecialFish.KingSoldiers)))} FROM ledger.account WHERE kind = 72 AND owner_id = {session.Id}");
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// The session's desk's world moved — as the owner, its guard off — so that now is 2 s into the path of its first fish of
    /// <paramref name="kind"/> that swims long (and <paramref name="fits"/>, when given): the desk is opened on the host by the first
    /// 3001, which reads the moved row.
    /// </summary>
    private static async Task<(BanCaSessionRow Session, FishSchedule World, long WorldStart)> MoveWorldToAsync(
        BanCaHost host, long playerId, int kind, Func<FishSchedule, Spawn, bool>? fits = null)
    {
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(playerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        var world = ThiemThu.WorldOf(desk.Seed, RoomKind.Normal);
        var fish = Enumerable.Range(0, 200).Select(index => world.Phase(index * 2))
            .SelectMany(phase => phase.Spawns)
            .First(spawn => spawn.Kind == kind && spawn.EndMs - spawn.AtMs > 15_000 && (fits is null || fits(world, spawn)));
        var worldStart = Now() - (fish.AtMs + 2_000);
        await using (var connection = await host.Db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var move = new Npgsql.NpgsqlCommand($"UPDATE game.banca_desk SET world_started_at = to_timestamp({worldStart} / 1000.0) WHERE id = {desk.Id}", connection, transaction))
            {
                Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        var moved = (await store.ReadDeskAsync(desk.Id, Ct))!.WorldStartedAt.ToUnixTimeMilliseconds();
        return (session, world, moved);
    }

    /// <summary>
    /// The desk of the player's session (room 3) moved so that phase 0's dragon swims <paramref name="msIn"/> into its visit; the
    /// desk is opened on the host by the first 3001, which reads the moved row.
    /// </summary>
    private static async Task<(BanCaSessionRow Session, DragonVisit Dragon)> MoveWorldToDragonAsync(BanCaHost host, long playerId, long msIn)
    {
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(playerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        Assert.Equal(RoomKind.Dragon, desk.Room);
        var dragon = ThiemThu.WorldOf(desk.Seed, RoomKind.Dragon).Phase(0).Dragon!;
        await using (var connection = await host.Db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var move = new Npgsql.NpgsqlCommand($"UPDATE game.banca_desk SET world_started_at = to_timestamp({Now() - (dragon.AtMs + msIn)} / 1000.0) WHERE id = {desk.Id}", connection, transaction))
            {
                Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        return (session, dragon);
    }

    private static JsonObject Shot(long bulletId, long bet) =>
        new() { ["bmul"] = bet, ["bid"] = (double)bulletId, ["ag"] = 45, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0 };

    private static JsonObject HitOn(long fishId, long bulletId) =>
        new() { ["fid"] = (double)fishId, ["mult"] = 1_000, ["bid"] = (double)bulletId, ["fty"] = 0, ["sid"] = 0 };

    /// <summary>
    /// Room 3 (docs/THIET-KE-BAN-CA.md §10.1), every draw a hit: the dragon in the 2002 of a seat joining while it swims; six hits on
    /// it drop six balls — paid in their batches, told as each seat's total (2042) — and the seventh pops the jackpot: 2043 with
    /// the winner and what it held, the wallet, the notice.
    /// </summary>
    [Fact]
    public async Task The_dragons_balls_are_told_and_paid_and_the_seventh_pops_its_jackpot()
    {
        await using var host = await HostAsync(draws: new ScriptedDraws());
        var player = await host.SignUpAsync("bancagw50", "sanrong02");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        var ticket = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        var (session, dragon) = await MoveWorldToDragonAsync(host, player.PlayerId, msIn: 2_000);

        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var board = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
        var shown = board["rd"]!["lf"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == dragon.FishId)!;
        Assert.Equal((32L, dragon.FromLeft), (shown["fkd"]!.GetValue<long>(), shown["isL"]!.GetValue<bool>()));
        Assert.Equal(0, board["lu"]![0]!["dgbtyp"]!.GetValue<long>());
        // The pump has read the jackpot: a pop may be drawn against it.
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameJackpot);

        for (var bullet = 1; bullet <= 6; bullet++)
        {
            await seat.SendAsync(BanCaWire.GameFire, Shot(bullet, 1_000));
            await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(dragon.FishId, bullet));
        }

        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward && frame["content"]!.AsArray().Any(entry => entry!["dgbtyp"]!.GetValue<long>() == 6));
        var ball = DragonBalls.PayOf(1_000, DragonBalls.ChanceOf(0), 9_600);
        Assert.Equal($"6|{6 * ball}", await host.Db.ScalarAsync<string>($"SELECT count(*) || '|' || sum(won) FROM game.banca_award WHERE session_id = {session.Id} AND kind = 1"));

        await seat.SendAsync(BanCaWire.GameFire, Shot(7, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(dragon.FishId, 7));
        var end = await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossEnd);
        var jackpot = BossJackpots.Seed + (6 * BossJackpots.ContributionOf(1_000));
        Assert.Equal($$"""{"w":true,"staId":0,"r":[{"staId":0,"wam":{{jackpot}},"dgbtyp":6}]}""", Plain(end["content"]!));
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameWallet && frame["content"]!["wl"]!.GetValue<long>() == Grant - 7_000 + (6 * ball) + jackpot);
        Assert.Equal(jackpot, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.banca_pop WHERE session_id = {session.Id}"));
        Assert.Equal($$"""{"typ":1,"data":["sanrong02",32,{{jackpot}}]}""", Plain((await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameNotify))["content"]!));
    }

    /// <summary>
    /// Room 3: a dragon nobody pops leaves — 2043 told after its stay and the margin of the hits on it, with each seat's balls and
    /// what they paid; a ball dropped by a hit near its end is told, then counted in it.
    /// </summary>
    [Fact]
    public async Task A_dragon_nobody_pops_leaves_and_its_end_tells_each_seats_balls()
    {
        await using var host = await HostAsync(draws: new ScriptedDraws());
        var player = await host.SignUpAsync("bancagw51", "sanrong03");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        var ticket = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        var (session, dragon) = await MoveWorldToDragonAsync(host, player.PlayerId, msIn: DragonBalls.StaysMs - 4_000);

        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard);
        await seat.SendAsync(BanCaWire.GameFire, Shot(1, 2_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(dragon.FishId, 1));

        Assert.Equal("""[{"staId":0,"dgbtyp":1}]""", Plain((await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward))["content"]!));
        var ball = DragonBalls.PayOf(2_000, DragonBalls.ChanceOf(1), 9_600);
        var end = await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossEnd);
        Assert.Equal($$"""{"w":false,"r":[{"staId":0,"wam":{{ball}},"dgbtyp":1}]}""", Plain(end["content"]!));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_pop WHERE session_id = {session.Id}"));
    }

    /// <summary>
    /// Room 4 (docs/THIET-KE-BAN-CA.md §10.1), the draws planned hit by hit: the frog in a seat's 2002; a hit that roars (2042 to state
    /// 1, then 2 with the roar's fish and their pay), a coin (iid 1, ×3), a critical shot (2043: the jackpot, the gun); 2057 answered
    /// with the gun's end; a free bullet at a plain fish caught at the gun's multiplier, told to its shooter with the gun's count.
    /// </summary>
    [Fact]
    public async Task The_frog_roars_drops_a_coin_and_pops_and_its_gun_fires_free_bullets_at_its_multiplier()
    {
        var draws = new PlannedDraws();
        await using var host = await HostAsync(draws: draws);
        var player = await host.SignUpAsync("bancagw60", "thiemthu1");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "4" });
        var ticket = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(player.PlayerId, Ct))!;

        // The desk opened a minute before: its first frog's entrance (4 s) is over.
        await ReplicaAsync(host, $"UPDATE game.banca_desk SET opened_at = opened_at - interval '1 minute', world_started_at = world_started_at - interval '1 minute' WHERE id = {session.DeskId}");
        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var board = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
        var frog = BanCaGame.FrogFishId(1);
        var shown = board["rd"]!["lf"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == frog)!;
        Assert.Equal((64L, 0L), (shown["fkd"]!.GetValue<long>(), shown["stt"]!.GetValue<long>()));
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameJackpot);

        // The roar: no critical shot, no coin, the stage.
        draws.Plan(int.MaxValue, int.MaxValue);
        await seat.SendAsync(BanCaWire.GameFire, Shot(1, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(frog, 1));
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward && frame["content"]!["stt"]!.GetValue<long>() == 1);
        var roared = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward && frame["content"]!["stt"]!.GetValue<long>() == 2))["content"]!;
        Assert.Equal(
            await host.Db.ScalarAsync<string>($"SELECT count(*) || '|' || coalesce(sum(won), 0) FROM game.banca_kill WHERE session_id = {session.Id} AND via = 3"),
            $"{roared["lf"]!.AsArray().Count}|{roared["grw"]!.GetValue<long>()}");

        // A coin: ×3 of the bullet, from the frog's body.
        draws.Plan(int.MaxValue, 0);
        await seat.SendAsync(BanCaWire.GameFire, Shot(2, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(frog, 2));
        var coin = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward && frame["content"]!["iid"]!.GetValue<long>() == 1))["content"]!;
        Assert.Equal((0L, 3_000L), (coin["staId"]!.GetValue<long>(), coin["grw"]!.GetValue<long>()));

        // A critical shot: the jackpot as it held (its seed and the two bullets' share), and the gun.
        draws.Plan();
        await seat.SendAsync(BanCaWire.GameFire, Shot(3, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(frog, 3));
        var popped = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossEnd))["content"]!;
        var jackpot = BossJackpots.Seed + (2 * BossJackpots.ContributionOf(1_000));
        var ends = popped["r"]!["skInf"]!["ttl"]!.GetValue<long>();
        Assert.Equal($$$$"""{"w":true,"r":{"staId":0,"wam":{{{{jackpot}}}},"iids":[],"skInf":{"sid":64,"br":100,"bmul":1000,"ttl":{{{{ends}}}}}}}""", Plain(popped));
        Assert.InRange(ends - Now(), 280_000, 301_000);

        // The popup closed: the gun's end, for its countdown.
        await seat.SendAsync(BanCaWire.GameFrogGunTime, null);
        Assert.Equal($$"""{"sid":64,"ttl":{{ends}}}""", Plain((await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameFrogGunTime))["content"]!));

        // A free bullet at a plain fish swimming now: caught, paid times ×2 (the gun's first multiplier); the count 99.
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        var world = ThiemThu.WorldOf(desk.Seed, RoomKind.Normal);
        var worldNow = Now() - desk.WorldStartedAt.ToUnixTimeMilliseconds();
        var dead = (await host.Db.ScalarAsync<string>($"SELECT coalesce(string_agg(fish_id::text, ','), '') FROM game.banca_kill WHERE desk_id = {desk.Id}")).Split(',');
        var target = world.SwimmingAt(worldNow).First(spawn => SpecialFish.Blastable(ThiemThu, spawn.Kind) && spawn.EndMs - worldNow > 5_000
            && !dead.Contains(spawn.FishId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await seat.SendAsync(BanCaWire.GameFire, new JsonObject { ["bmul"] = 1_000, ["bid"] = 4.0, ["ag"] = 45, ["staId"] = 0, ["isMe"] = true, ["lfid"] = -1, ["fty"] = 0, ["sid"] = 64 });
        await seat.SendAsync(BanCaWire.GameCatchFish, new JsonObject { ["fid"] = (double)target.FishId, ["mult"] = 1_000, ["bid"] = 4.0, ["fty"] = 0, ["sid"] = 64 });
        var free = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameCatchFish && frame["content"]!["mulier"] is not null))["content"]!;
        var multiplier = await host.Db.ScalarAsync<int>($"SELECT multiplier FROM game.banca_kill WHERE session_id = {session.Id} AND via = 4");
        Assert.Equal(
            (target.FishId, 1_000L * multiplier * 2, 99L, 2L),
            (free["fid"]!.GetValue<long>(), free["grw"]!.GetValue<long>(), free["skInf"]!["br"]!.GetValue<long>(), free["mulier"]!.GetValue<long>()));
        Assert.Equal("1|1", await host.Db.ScalarAsync<string>($"SELECT fired || '|' || status FROM game.banca_cannon WHERE session_id = {session.Id}"));
    }

    /// <summary>A statement as the owner with the triggers off: what the test does to a row the game guards.</summary>
    private static async Task ReplicaAsync(BanCaHost host, string sql)
    {
        await using var connection = await host.Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new Npgsql.NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>The money's draws planned before each hit, each within its range, then always 0.</summary>
    private sealed class PlannedDraws : IRandomSource
    {
        private readonly Lock _lock = new();
        private readonly Queue<int> _next = new();

        public void Plan(params int[] draws)
        {
            lock (_lock)
            {
                _next.Clear();
                foreach (var draw in draws)
                {
                    _next.Enqueue(draw);
                }
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_lock)
            {
                return Math.Min(_next.Count > 0 ? _next.Dequeue() : 0, exclusiveMax - 1);
            }
        }
    }

    /// <summary>The first frame heard after <paramref name="skip"/> of its kind that matches, waited for.</summary>
    private static async Task<JsonObject> HeardAsync(System.Collections.Concurrent.ConcurrentQueue<JsonObject> heard, Func<JsonObject, bool> match, int skip = 0)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(Patience);
        while (true)
        {
            if (heard.Where(match).Skip(skip).FirstOrDefault() is { } frame)
            {
                return frame;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), patience.Token);
        }
    }

    /// <summary>The money's draws in order — <see cref="int.MaxValue"/> the last of its range, a miss — then always 0: a catch, the least budget.</summary>
    private sealed class ScriptedDraws(params int[] draws) : IRandomSource
    {
        private readonly Lock _lock = new();
        private int _next;

        public int NextBelow(int exclusiveMax)
        {
            lock (_lock)
            {
                return Math.Min(_next < draws.Length ? draws[_next++] : 0, exclusiveMax - 1);
            }
        }
    }

    private static long Id(JsonObject frame) => frame["requestId"]!.GetValue<long>();

    /// <summary>The info popup's dragon page (<c>jpif</c>) of the default rooms, as the frames write it.</summary>
    private static string DragonPage => string.Join(",", DragonBalls.InfoPage(global::Games.BanCa.Rooms.Of(global::Games.BanCa.Rooms.Defaults, RoomKind.Dragon)));

    /// <summary>
    /// Rooms 3 and 4 (docs/THIET-KE-BAN-CA.md §10.1): the host seeds both jackpots once the game is open; a lobby's 1007 tells them, a
    /// seated desk's 2033 too; a pop of another session — any host's, read from the database — is told to every socket here: 1008
    /// to a lobby, 2036 to a desk.
    /// </summary>
    [Fact]
    public async Task The_jackpots_are_told_to_the_lobbies_and_the_desks_and_a_pop_to_every_socket()
    {
        await using var host = await HostAsync();
        var diver = await host.SignUpAsync("bancagw40", "rongthan");
        var hunter = await host.SignUpAsync("bancagw41", "sanrong01");
        await SeededAsync(host);
        await using var diverLobby = await host.ConnectAsync(Lobby(diver.Tokens.AccessToken));
        await diverLobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        var ticket = (await diverLobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();

        // Another player's lobby: its 1007 holds the two seeds.
        await using var watcher = await host.ConnectAsync(Lobby(hunter.Tokens.AccessToken));
        await watcher.SendAsync(BanCaWire.LobbyOpen, new JsonObject());
        await watcher.ReceiveUntilAsync(BanCaWire.LobbyLogin);
        Assert.Equal(
            $$"""{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":{{BossJackpots.Seed}}},{"kind":4,"am":{{BossJackpots.Seed}}}]}""",
            Plain(await watcher.ReceiveAsync()));

        // Seated in room 3: 2001 of room 3, then its jackpot.
        await using var desk = await host.ConnectAsync(ticket);
        await desk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        Assert.Equal(3, (await desk.ReceiveUntilAsync(BanCaWire.GameLogin))["content"]!["kind"]!.GetValue<long>());
        Assert.Equal(BossJackpots.Seed, (await desk.ReceiveUntilAsync(BanCaWire.GameJackpot))["content"]!["am"]!.GetValue<long>());

        // The other player enters room 3 and pops its jackpot — written here as its seat would write it (it is not seated).
        await watcher.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        await watcher.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo);
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var popper = (await store.FindOpenAsync(hunter.PlayerId, Ct))!;
        Assert.NotNull((await store.WriteAsync(new BanCaBatch(popper.Id, popper.DeskId, 1, [new BanCaShot(1, 1_000)], [], []), Ct)).Written);
        var popped = await store.WriteAsync(
            new BanCaBatch(popper.Id, popper.DeskId, 2, [], [new BanCaHit(1, 900, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk(3, BanCaPopCause.DragonBall, null) }], []), Ct);
        var amount = Assert.Single(popped.Written!.Pops).Amount;
        Assert.Equal(BossJackpots.Seed, amount);

        var notice = $$"""{"typ":1,"data":["sanrong01",32,{{amount}}]}""";
        Assert.Equal(notice, Plain((await desk.ReceiveUntilAsync(BanCaWire.GameNotify))["content"]!));
        Assert.Equal(notice, Plain((await watcher.ReceiveUntilAsync(BanCaWire.LobbyNotify))["content"]!));

        // The jackpot history (docs §13): no Authorization; the room's pops of the levels named, newest first.
        using var http = host.CreateClient();
        var page = JsonNode.Parse(await http.GetStringAsync(new Uri("/cc30/jackpothistory/fish/v2?serviceId=ktf_1993&from=0&size=5&roomType=3&betIDs=1000-2000&c=VND", UriKind.Relative), Ct))!;
        Assert.Equal(1, page["total"]!.GetValue<long>());
        Assert.Equal(("sanrong01", 1_000L, amount), (page["data"]![0]!["dn"]!.GetValue<string>(), page["data"]![0]!["betAmt"]!.GetValue<long>(), page["data"]![0]!["jpAmt"]!.GetValue<long>()));
        Assert.InRange(page["data"]![0]!["time"]!.GetValue<long>(), Now() - 60_000, Now() + 1_000);
        // Thiềm Thừ's row as it always was (step B4.5): its four names, no jpType; the generation-B path is not this host's.
        Assert.Equal(["time", "dn", "betAmt", "jpAmt"], page["data"]![0]!.AsObject().Select(field => field.Key));
        using (var genB = await http.GetAsync(new Uri("/jackpothistory/fish?type=GRAND-MAJOR-FORTUNE&betIds=1000", UriKind.Relative), Ct))
        {
            Assert.Equal(System.Net.HttpStatusCode.NotFound, genB.StatusCode);
        }

        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri("/cc30/jackpothistory/fish/v2?roomType=4", UriKind.Relative), Ct));
        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri("/cc30/jackpothistory/fish/v2?roomType=3&betIDs=5000", UriKind.Relative), Ct));
    }

    /// <summary>Both rooms' jackpots hold their seed: the host's seeder runs at its start, beside the test (BanCaJackpotSeeder).</summary>
    private static async Task SeededAsync(BanCaHost host)
    {
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var waited = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyDictionary<RoomKind, long> held;
        while ((held = await store.ReadJackpotsAsync(BanCaVersions.ThiemThuGameId, Ct)).Values.Any(amount => amount != BossJackpots.Seed))
        {
            Assert.True(waited.Elapsed < Patience, $"the jackpots were not seeded: {string.Join(", ", held)}");
            await Task.Delay(100, Ct);
        }
    }

    /// <summary>A statement as the database's owner: what the test does to the database, not what the game may.</summary>
    private static async Task AdminAsync(BanCaHost host, string sql)
    {
        await using var command = host.Db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>
    /// 1006 for room 1 on a lobby socket: the ticket of the new session. The answer, not the next frame: the jackpots' pump tells every
    /// lobby 1007 on its first reading (whose content is an array for Thiềm Thừ), which may land between the ask and the answer.
    /// </summary>
    private static async Task<string> EnterAsync(GfClient lobby)
    {
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        return (await lobby.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo))["content"]!["tok"]!.GetValue<string>();
    }

    /// <summary>The lobby's subprotocol as the client builds it: encodeURIComponent(token + "|5|1|1|1") (CC/r044/gfMainController.ts:95).</summary>
    private static string Lobby(string accessToken) => Uri.EscapeDataString(accessToken + "|5|1|1|1");

    /// <summary>A frame as JSON, characters as they are (not escaped): what the client's map reads.</summary>
    private static string Plain(JsonNode node) => node.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private async Task<BanCaHost> HostAsync(bool open = true, long grant = Grant, int? seatHoldMs = null, int? sweepEveryMs = null, int? idleKickMs = null, IRandomSource? draws = null)
    {
        var host = new BanCaHost(await fixture.CreateDatabaseAsync(), grant, seatHoldMs, sweepEveryMs, idleKickMs) { Draws = draws };
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(400, open: true, "the tests", "open for the tests", Ct));
        }

        return host;
    }

    /// <summary>The real game host on an in-memory server and a fresh database.</summary>
    private sealed class BanCaHost : GameHostFactory
    {
        private readonly long _grant;
        private readonly int? _seatHoldMs;
        private readonly int? _sweepEveryMs;
        private readonly int? _idleKickMs;

        public BanCaHost(TestDatabase db, long grant, int? seatHoldMs, int? sweepEveryMs, int? idleKickMs)
        {
            Db = db;
            _grant = grant;
            _seatHoldMs = seatHoldMs;
            _sweepEveryMs = sweepEveryMs;
            _idleKickMs = idleKickMs;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = grant.ToString(System.Globalization.CultureInfo.InvariantCulture) })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        /// <summary>The money's draws, scripted (the desk takes them from its services); null: the cryptographic generator.</summary>
        public IRandomSource? Draws { get; init; }

        /// <summary>
        /// The portal the host runs for; null: Sunwin's, the fixture's databases' stamp. Another is told its name, and the stamp reads it
        /// (PortalGuard reads the stamp elsewhere).
        /// </summary>
        public string? PortalName { get; init; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-banca", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>Until a boolean query of the database holds (20 s at most).</summary>
        public async Task UntilAsync(string sql)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            while (!await Db.ScalarAsync<bool>(sql))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), patience.Token);
            }
        }

        public async Task<long> MainAsync(long playerId) =>
            await Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, playerId, Ct) ?? throw new InvalidOperationException("No main account.");

        public async Task<GfClient> ConnectAsync(string subprotocol)
        {
            var client = Server.CreateWebSocketClient();
            client.SubProtocols.Add(subprotocol);
            return new GfClient(await client.ConnectAsync(new Uri(Server.BaseAddress, BanCaWire.Path), Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", _grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (_seatHoldMs is { } hold)
            {
                builder.UseSetting("BanCa:SeatHoldMs", hold.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (_sweepEveryMs is { } sweep)
            {
                builder.UseSetting("BanCa:SweepEveryMs", sweep.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (_idleKickMs is { } idle)
            {
                builder.UseSetting("BanCa:IdleKickMs", idle.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (Draws is { } draws)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(draws));
            }

            if (PortalName is { } portal)
            {
                builder.UseSetting(Portal.ConfigurationKey, portal);
                builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(portal)));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The gf client's side of a socket: binary MessagePack <c>{requestId, content}</c> both ways.</summary>
    private sealed class GfClient(WebSocket socket) : IAsyncDisposable
    {
        public string? SubProtocol => socket.SubProtocol;

        public Task SendAsync(int requestId, JsonObject? content) =>
            socket.SendAsync(WireCodec.EncodeMessagePack(new JsonObject { ["requestId"] = requestId, ["content"] = content }), WebSocketMessageType.Binary, endOfMessage: true, Ct);

        public async Task<JsonObject> ReceiveAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[64 * 1024];
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(buffer.AsMemory(length), patience.Token);
                Assert.Equal(WebSocketMessageType.Binary, received.MessageType);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            return WireCodec.DecodeMessagePack(buffer.AsMemory(0, length), 10_000)!.AsObject();
        }

        /// <summary>Every frame from now on, read in the background (the test reads the list when it is done sending).</summary>
        public System.Collections.Concurrent.ConcurrentQueue<JsonObject> Listen()
        {
            var heard = new System.Collections.Concurrent.ConcurrentQueue<JsonObject>();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        heard.Enqueue(await ReceiveAsync());
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or Xunit.Sdk.XunitException)
                {
                    // The socket closed, or the test is over.
                }
            });
            return heard;
        }

        /// <summary>Until a 2037 shows this balance: a batch boundary falls where the clock puts it, so earlier 2037s are read past.</summary>
        public async Task WalletAsync(long expected)
        {
            while ((await ReceiveUntilAsync(BanCaWire.GameWallet))["content"]!["wl"]!.GetValue<long>() != expected)
            {
            }
        }

        /// <summary>The next frame with this id; the world's frames in between (2006, 2022, 2028) are read past.</summary>
        public async Task<JsonObject> ReceiveUntilAsync(int requestId)
        {
            while (true)
            {
                var frame = await ReceiveAsync();
                if (frame["requestId"]!.GetValue<long>() == requestId)
                {
                    return frame;
                }
            }
        }

        public async Task ExpectClosedAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[1024];
            var received = await socket.ReceiveAsync(buffer.AsMemory(), patience.Token);
            Assert.Equal(WebSocketMessageType.Close, received.MessageType);
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }
    }
}
