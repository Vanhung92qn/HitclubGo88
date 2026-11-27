using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.NaTra;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Na Tra end to end (docs/HOP-DONG-SLOT-CC30.md §2–§11) — the real game host, a real database, the socket spoken as the slot
/// GameStateManager speaks it: short commands (<c>jg</c>, <c>ng</c>, <c>fo</c>, <c>fg</c>, <c>mg</c>, <c>glt</c>) and short keys
/// (<c>tkn</c>, <c>sId</c>, <c>cId</c>, <c>bId</c>). A session's frames numbered 1, 2, 3…, a command sent again answered from its step,
/// a glt told the newest step, a session resumed at a join, the jackpots told on their channel, and the refusals' codes.
/// </summary>
public sealed class NaTraGatewayTests(PostgresFixture fixture)
{
    private const string Service = NaTraFrames.ServiceId;
    private const string JackpotNamespace = "/p-9929-jackpot";
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_joins_spins_chooses_and_plays_the_free_game_to_its_end()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra001", "natrashow1");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        var join = await JoinAsync(client, token);
        Assert.Equal("1;25,2;125,3;250,4;1250,5;2500,6;12500,7;25000", join["exD"]!["mb"]!.GetValue<string>());
        Assert.Equal("1;8,2;18,3;38,4;68,5;88", join["exD"]!["eb"]!.GetValue<string>());
        Assert.Equal("presence-9929-jackpot", join["gCN"]!.GetValue<string>());
        var pools = join["jp"]!.AsObject();
        Assert.Equal(28, pools.Count);
        Assert.Equal(500_000_000, pools["9929_5_GRAND"]!.GetValue<long>());
        Assert.Equal(5_000, pools["9929_1_MINI"]!.GetValue<long>());
        Assert.Null(join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]);

        // A paid spin laid by an operator's order: six Scatters or more, the option opens.
        await host.OrderAsync(player.PlayerId, NaTraOrders.FreeOption);
        var spin = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        Assert.Equal((1, 1, "F", "55"), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["isF"]!.GetValue<string>(), spin["bId"]!.GetValue<string>()));
        Assert.Equal([1, 2], spin["fso"]!.AsArray().Select(option => option!.GetValue<int>()));
        var session = spin["id"]!.GetValue<string>();
        Assert.Equal(player.PlayerId.ToString(CultureInfo.InvariantCulture), spin["uId"]!.GetValue<string>());
        Assert.Equal(Service, spin["sId"]!.GetValue<string>());

        var chosen = await StepAsync(client, token, "fo", new JsonObject { ["opt"] = 1 });
        Assert.Equal((2, 3, 1, session), (chosen["v"]!.GetValue<int>(), chosen["s"]!.GetValue<int>(), chosen["opt"]!.GetValue<int>(), chosen["id"]!.GetValue<string>()));
        Assert.Equal(8, chosen["fRe"]!.GetValue<int>());

        // Every free spin to the end, one version each; the last tells the session finished.
        var version = 2;
        JsonObject last;
        string lastCommand;
        do
        {
            lastCommand = NewCommand();
            last = await StepAsync(client, token, "fg", [], lastCommand);
            Assert.Equal(++version, last["v"]!.GetValue<int>());
            Assert.Equal(session, last["id"]!.GetValue<string>());
            Assert.Equal(2, last["s"]!.GetValue<int>());
        }
        while (last["isF"]!.GetValue<string>() == "F");

        var won = last["wat"]?.GetValue<long>() ?? 0;
        Assert.Equal(Grant - 220_000 + won, await BalanceAsync(host, player.PlayerId));

        // The last spin sent again is answered from its step; a glt tells the newest step under its command.
        var again = await StepAsync(client, token, "fg", [], lastCommand);
        Assert.True(JsonNode.DeepEquals(Without(last, "id"), Without(again, "id")));
        Assert.Equal(Grant - 220_000 + won, await BalanceAsync(host, player.PlayerId));
        await client.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = player.PlayerId.ToString(CultureInfo.InvariantCulture), ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await client.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(lastCommand, pushed["cIdt"]!.GetValue<string>());
        Assert.Equal(version, pushed["v"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_socket_back_after_the_token_was_renewed_answers_the_token_the_slot_client_read_as_it_entered()
    {
        // Seen on production (slot QA, 2026-11-21): the host renews a seated socket's token every 10 minutes (update-token); the
        // slot client goes on naming the token it read as it entered the game (gameStateSlot.ts:381, 742), on a socket opened again
        // after a lost network too, whose URL carries the newest one, and sends no join there. Every request of it was dropped as
        // "not the socket's token": its free spin sent again, then a glt every 10 s — the player stuck under "mất kết nối".
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra010", "natrashow10");
        var entered = player.Tokens.AccessToken;
        var login = (await host.Identity.AuthenticateAccessTokenAsync(entered, Ct))!.LoginId;
        string session;
        await using (var first = await host.ConnectAsync(entered))
        {
            await JoinAsync(first, entered);
            await host.OrderAsync(player.PlayerId, NaTraOrders.FreeOption);
            session = (await StepAsync(first, entered, "ng", new JsonObject { ["bId"] = "55" }))["id"]!.GetValue<string>();
            await StepAsync(first, entered, "fo", new JsonObject { ["opt"] = 1 });
            Assert.Equal(3, (await StepAsync(first, entered, "fg", []))["v"]!.GetValue<int>());
        }

        // The renewal the host made in between; the socket the client opens again carries it.
        var newest = await host.Identity.IssueAccessTokenAsync(login, Ct);
        Assert.NotNull(newest);
        await using var back = await host.ConnectAsync(newest);
        var command = NewCommand();
        var free = await StepAsync(back, entered, "fg", [], command);
        Assert.Equal((4, session), (free["v"]!.GetValue<int>(), free["id"]!.GetValue<string>()));
        await back.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = player.PlayerId.ToString(CultureInfo.InvariantCulture), ["tkn"] = entered, ["cId"] = NewCommand() });
        Assert.Equal(command, (await back.NextAsync(m => m.Event == "state-pushed", Ct)).Data["cIdt"]!.GetValue<string>());

        // Another login's token is still no token of this socket: its free spin is dropped, the next request of the player's own answered.
        var other = await host.SignUpAsync("natra011", "natrashow11");
        await back.RequestAsync("fg", new JsonObject { ["tkn"] = other.Tokens.AccessToken, ["sId"] = Service, ["cId"] = NewCommand() });
        await back.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = player.PlayerId.ToString(CultureInfo.InvariantCulture), ["tkn"] = entered, ["cId"] = NewCommand() });
        var answered = await back.NextAsync(m => m.Event is "state-updated" or "state-pushed", Ct);
        Assert.Equal(("state-pushed", command), (answered.Event, answered.Data["cIdt"]!.GetValue<string>()));
        Assert.Equal(4, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE player_id = {player.PlayerId}"));
    }

    [Fact]
    public async Task A_socket_back_without_a_join_has_its_token_renewed_on_the_hosts_schedule_once_it_plays()
    {
        // Seen on production (slot QA, 2026-11-21): a socket opened again after a lost network sends no join; only a join seated it,
        // so the host never renewed its token, and within 15 minutes the lobby's popups had a 401 and the next reconnect was refused.
        var time = new FakeTimeProvider();
        await using var host = await HostAsync(open: true, socketTime: time);
        var player = await host.SignUpAsync("natra012", "natrashow12");
        var entered = player.Tokens.AccessToken;
        var login = (await host.Identity.AuthenticateAccessTokenAsync(entered, Ct))!.LoginId;
        await using (var first = await host.ConnectAsync(entered))
        {
            await JoinAsync(first, entered);
        }

        var newest = await host.Identity.IssueAccessTokenAsync(login, Ct);
        Assert.NotNull(newest);
        await using var back = await host.ConnectAsync(newest);
        Assert.Equal(1, (await StepAsync(back, entered, "ng", new JsonObject { ["bId"] = "55" }))["v"]!.GetValue<int>());

        time.Advance(Cc30Tokens.RenewalPeriod);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var renewed = (await back.NextAsync(m => m.Event == "update-token", wait.Token)).Data["token"]!.GetValue<string>();
        Assert.NotEqual(newest, renewed);
        Assert.Equal(player.PlayerId, (await host.Identity.AuthenticateAccessTokenAsync(renewed, Ct))?.PlayerId);
    }

    [Fact]
    public async Task A_session_left_open_is_resumed_at_the_next_join()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra002", "natrashow2");
        var token = player.Tokens.AccessToken;
        await using (var first = await host.ConnectAsync(token))
        {
            await JoinAsync(first, token);
            await host.OrderAsync(player.PlayerId, NaTraOrders.JackpotPick, tier: 1);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "35" });
            Assert.Equal(1, spin["bg"]!.GetValue<int>());
            await StepAsync(first, token, "mg", new JsonObject { ["cOp"] = 7 });
        }

        await using var second = await host.ConnectAsync(token);
        var join = await JoinAsync(second, token);
        var resumed = join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!.AsObject();
        Assert.Equal(("F", 2, "35"), (resumed["isF"]!.GetValue<string>(), resumed["v"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(1, resumed["bRe"]!.GetValue<int>());
        Assert.Equal(14, resumed["bpRe"]!.GetValue<int>());
        Assert.NotEqual(0, resumed["bMx"]!.AsArray()[7]!.GetValue<int>());
        Assert.Equal(15, resumed["nMx"]!.AsArray().Count);

        // The client resumes the pick where it was: the next pick is version 3.
        var pick = await StepAsync(second, token, "mg", new JsonObject { ["cOp"] = 3 });
        Assert.Equal(3, pick["v"]!.GetValue<int>());
    }

    /// <summary>
    /// Part B2 after review (Q5): a player the admin bans from the game in the middle of Thiên Kiếp — its tier drawn when the pick opened,
    /// its jackpot paid at the last pick — plays it to its end: the socket stays open, a socket back after the ban joins and resumes the
    /// pick (no seat refused), and the jackpot is paid. Only the next paid spin is refused, as a closed game's (0029).
    /// </summary>
    [Fact]
    public async Task A_player_banned_in_the_middle_of_the_jackpot_pick_plays_it_to_its_end_and_no_further()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra009", "natrashow9");
        var token = player.Tokens.AccessToken;
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        var picked = new HashSet<int>();
        await using (var first = await host.ConnectAsync(token))
        {
            await JoinAsync(first, token);
            await host.OrderAsync(player.PlayerId, NaTraOrders.JackpotPick, tier: 1);
            Assert.Equal(1, (await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "35" }))["bg"]!.GetValue<int>());

            await using (var ban = host.Db.Admin.CreateCommand(
                $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({player.PlayerId}, 2, {NaTraGame.Gid}, NULL, 'kiểm tra', 1)"))
            {
                Assert.Equal(1, await ban.ExecuteNonQueryAsync(Ct));
            }

            // Read now (the book told): the socket is not ended — its next pick is answered.
            await restrictions.ReadAsync(Ct);
            Assert.NotNull(restrictions.Refusal(player.PlayerId, NaTraGame.Gid));
            Assert.Equal("F", (await StepAsync(first, token, "mg", new JsonObject { ["cOp"] = 7 }))["isF"]!.GetValue<string>());
            picked.Add(7);
        }

        // Back on a new socket, banned: joined, the pick resumed, and played to its end.
        await using var back = await host.ConnectAsync(token);
        var join = await JoinAsync(back, token);
        Assert.Equal("F", join[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!["isF"]!.GetValue<string>());
        var before = await BalanceAsync(host, player.PlayerId);
        JsonObject last;
        var cell = 0;
        do
        {
            while (!picked.Add(cell))
            {
                cell++;
            }

            last = await StepAsync(back, token, "mg", new JsonObject { ["cOp"] = cell });
        }
        while (last["isF"]!.GetValue<string>() == "F");

        Assert.True(await BalanceAsync(host, player.PlayerId) > before, "the jackpot of the pick is paid");
        Assert.Equal("0029", await RefusedAsync(back, token, "ng", new JsonObject { ["bId"] = "35" }));
        Assert.Equal("0029", await RefusedAsync(back, token, "ngt", new JsonObject { ["bId"] = "35" }));
    }

    [Fact]
    public async Task The_jackpots_moved_by_a_spin_are_told_on_their_channel()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra003", "natrashow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(JackpotNamespace);

        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        // The pump may tell the pools as they stood before the spin first: the one awaited is the one after it.
        var told = await client.NextAsync(m => m.Event == "jud" && m.Namespace == JackpotNamespace && m.Data["9929_5_MINI"]?.GetValue<long>() == 500_000 + 1_100, Ct);
        Assert.Equal(500_000 + 1_100, told.Data["9929_5_MINI"]!.GetValue<long>());
        Assert.Equal(500_000_000 + 440, told.Data["9929_5_GRAND"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_session_over_tells_its_socket_the_wallet_with_no_bus_to_relay_it()
    {
        // The client takes the bet off its label as it spins and shows a balance only once one comes (docs/HOP-DONG-SLOT-CC30.md §11.4).
        // A spin that pays back exactly its bet moves nothing on the wallet: the ledger nets it away, and no balance reaches the bus —
        // seen on the real client (e2e/ongdo-flow.mjs), the label stood at the balance less the bet. The seat tells the socket itself as
        // the session ends; this host runs no worker, so nothing else would.
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra010", "natrashow10");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);

        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        var frame = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        Assert.Equal("T", frame["isF"]!.GetValue<string>());
        var wallet = await client.NextAsync(m => m.Event == "wallet-updated", Ct);
        Assert.Equal(Grant - NaTraGame.Ladder.Of("55")!.Value.TotalBet, wallet.Data["amount"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_socket_back_after_a_lost_network_hears_every_jackpot_then_what_moves_without_a_join()
    {
        // The client back on a new socket opens its channels again by itself and sends no join (gameStateSlot.ts:421-423): the
        // channel is what it listens on. Seen on the real client (e2e/natra-flow.mjs, spin 4): the jackpots stood still on its screen.
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("natra009", "natrashow9");
        var token = player.Tokens.AccessToken;
        await using var back = await host.ConnectAsync(token);
        await back.OpenChannelAsync(JackpotNamespace);

        var every = await back.NextAsync(m => m.Event == "jud" && m.Namespace == JackpotNamespace && m.Data.AsObject().Count == 28, Ct);
        Assert.Equal(500_000, every.Data["9929_5_MINI"]!.GetValue<long>());
        Assert.Equal(500_000_000, every.Data["9929_5_GRAND"]!.GetValue<long>());

        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        await SpinAsync(host, host.Services.GetRequiredService<Cc30SlotSessionStore>(), player, "55");
        var moved = await back.NextAsync(m => m.Event == "jud" && m.Namespace == JackpotNamespace && m.Data["9929_5_MINI"]?.GetValue<long>() == 500_000 + 1_100, Ct);
        Assert.Equal(500_000_000 + 440, moved.Data["9929_5_GRAND"]!.GetValue<long>());
        Assert.True(moved.Data.AsObject().Count < 28, "Once told every pool, the socket is told what moved.");
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_spin_refused_as_maintenance()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("natra004", "natrashow4");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        await JoinAsync(client, token);
        Assert.Equal("0029", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "55" }));
        Assert.Equal("0007", await RefusedAsync(client, token, "fg", []));
        Assert.Equal("0029", await RefusedAsync(client, token, "ngt", new JsonObject { ["bId"] = "55" }));
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
    }

    [Fact]
    public async Task Trial_play_answers_the_recorded_sessions_over_the_socket_and_writes_nothing()
    {
        // The trial's draws: the recorded sessions', in order — so each answer must be the old server's (NaTraTrialTests).
        await using var host = await HostAsync(open: true, trialDraws: [.. NaTraRecording.Steps().SelectMany(step => step.Draws)]);
        var player = await host.SignUpAsync("natra006", "natrashow6");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        var written = await WrittenAsync(host, player.PlayerId);
        Assert.Equal((0L, 0L), (written.Sessions, written.Steps));
        Assert.True(written.Entries > 0, "the sign-up grant's entry is the player's");

        var framed = 0;
        JsonObject last = [];
        RecordedStep? lastStep = null;
        foreach (var recorded in NaTraRecording.Steps())
        {
            // At the client's pace, about: a request is two messages, and a socket earns one every 100 ms past a burst of 60
            // (Cc30Connection.MessageBurst) — the client steps once its reels stop, turbo off in trial play (UIManager.ts:449).
            await Task.Delay(200, Ct);
            var (eventName, data) = recorded.Command switch
            {
                PlayCommand.NormalSpin => ("ngt", new JsonObject { ["bId"] = recorded.BetId }),
                PlayCommand.FreeSpinOption => ("fot", new JsonObject { ["opt"] = recorded.Argument }),
                PlayCommand.FreeSpin => ("fgt", []),
                _ => ("mgt", new JsonObject { ["cOp"] = recorded.Argument }),
            };
            last = await StepAsync(client, token, eventName, data, recorded.CommandId);
            NaTraRecording.AssertFramed(recorded.Frame, last, $"session {recorded.Session} frame {recorded.At + 1}", trial: true, userId);
            lastStep = recorded;
            framed++;
        }

        Assert.Equal(28, framed);

        // The last command sent again: answered as it was. Then trial play left: "left", and its session gone with it.
        Assert.True(JsonNode.DeepEquals(last, await StepAsync(client, token, "fgt", [], lastStep!.CommandId)));
        var leave = NewCommand();
        await client.RequestAsync("lgt", new JsonObject { ["tkn"] = token, ["sId"] = Service, ["cId"] = leave });
        var left = (await client.NextAsync(m => m.Event == "lgtr", Ct)).Data;
        Assert.Equal((leave, "0"), (left["cId"]!.GetValue<string>(), left["status"]!.GetValue<string>()));
        Assert.Equal("0007", await RefusedAsync(client, token, "fgt", []));

        // Nothing written by trial play — and the same count sees a paid spin's session and step.
        Assert.Equal(written, await WrittenAsync(host, player.PlayerId));
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
        await host.OrderAsync(player.PlayerId, NaTraOrders.Nothing);
        await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "55" });
        var paid = await WrittenAsync(host, player.PlayerId);
        Assert.Equal((1L, 1L), (paid.Sessions, paid.Steps));
    }

    [Fact]
    public async Task A_spin_the_wallet_cannot_cover_is_refused_as_no_money_and_an_unknown_bet_as_a_system_error()
    {
        // 100 to start: below the cheapest spin, 25 a coin for 8 coins.
        await using var host = await HostAsync(open: true, grant: 100);
        var player = await host.SignUpAsync("natra005", "natrashow5");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        await JoinAsync(client, token);
        Assert.Equal("0001", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "11" }));
        Assert.Equal("9999", await RefusedAsync(client, token, "ng", new JsonObject { ["bId"] = "18" }));
        Assert.Equal(100, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>
    /// The four history calls (docs/HOP-DONG-SLOT-CC30.md §13) over the real host: a player's own finished sessions newest first, a
    /// page of them, a session's summary and steps as the detail reads them — the steps' list with both — and the jackpot history of
    /// every player's pops of the tiers asked; another player's session is no detail of yours, and a token of no login is a 401
    /// without a body.
    /// </summary>
    [Fact]
    public async Task The_history_tells_a_players_own_sessions_their_steps_and_everyones_pops()
    {
        await using var host = await HostAsync(open: true);
        var a = await host.SignUpAsync("natra007", "natrashow7");
        var b = await host.SignUpAsync("natra008", "natrashow8");
        var store = host.Services.GetRequiredService<Cc30SlotSessionStore>();
        await host.OrderAsync(a.PlayerId, NaTraOrders.Nothing);
        var plain = await SpinAsync(host, store, a, "55");
        await host.OrderAsync(a.PlayerId, NaTraOrders.JackpotPick, tier: 1);
        var mini = await SpinAsync(host, store, a, "35");
        var picks = await PlayOutAsync(store, a, 0);
        await host.OrderAsync(a.PlayerId, NaTraOrders.FreeOption);
        var free = await SpinAsync(host, store, a, "55");
        var fights = await PlayOutAsync(store, a, 1);
        await host.OrderAsync(b.PlayerId, NaTraOrders.JackpotPick, tier: 4);
        var grand = await SpinAsync(host, store, b, "55");
        var grandPicks = await PlayOutAsync(store, b, 0);
        using var http = host.CreateClient();

        // The list: a's own, newest first, the id the frames name the session by.
        var page = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9929&from=0&size=6"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        var rows = page["resultList"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal([Id(free), Id(mini), Id(plain)], rows.Select(row => row["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [Id(free)], plain: [Id(mini), Id(plain)]);
        Assert.All(rows, row => Assert.InRange(row["time"]!.GetValue<long>(), DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds()));
        Assert.Equal((220_000L, 0L, 0), (rows[2]["totalBetAmount"]!.GetValue<long>(), rows[2]["totalWinAmount"]!.GetValue<long>(), rows[2]["selectedOption"]!.GetValue<int>()));
        Assert.Equal(1, rows[0]["selectedOption"]!.GetValue<int>());
        var miniPop = picks[^1].JackpotWon + picks[^1].Boost;
        Assert.Equal((miniPop, miniPop), (rows[1]["totalJpWinAmount"]!.GetValue<long>(), rows[1]["totalBonusWinAmount"]!.GetValue<long>()));
        var second = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9929&from=1&size=1"))["data"]!;
        Assert.Equal((3L, Id(mini)), (second["total"]!.GetValue<long>(), second["resultList"]![0]!["sessionId"]!.GetValue<string>()));
        Assert.Equal([Id(grand)], (await GetAsync(http, b, "/cc30/history/getHistoryUserSpins?serviceId=9929&from=0&size=6"))["data"]!["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));

        // The summary of Đại Chiến, and its steps' list: the paid spin, the choice, a free spin a tab.
        var summary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9929&psId={Id(free)}"))["data"]!;
        var item = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal(1, item["selectedOption"]!.GetValue<int>());
        Assert.Equal(fights.Sum(step => step.Won), item["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(fights[^1].SessionWon, item["totalWinAmount"]!.GetValue<long>());
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(1 + fights.Count, scroll.Count);
        Assert.Equal(["0:normal:0:0:0:0", "1:free_option:1:0:0:0"], scroll.Take(2));
        Assert.All(scroll.Skip(2), entry => Assert.Matches("^[0-9]+:free:1:0:0:[01]$", entry));

        // A free spin as its tab shows it; the choice is no tab; the last pick of the pick that popped Xích Hỏa.
        var step = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9929&psId={Id(free)}&from=2&size=1&scroll=true"))["data"]!;
        var spin = step["resultList"]!.AsArray().Single()!;
        Assert.Equal(15, spin["matrixResult"]!.AsArray().Count);
        Assert.Equal([3, 3, 3, 3, 3], spin["matrixFormat"]!.AsArray().Select(column => column!.GetValue<int>()));
        Assert.NotEmpty(spin["result"]!["scatter"]!.AsArray());
        Assert.NotNull(spin["result"]!["scatter1"]!.AsArray());
        Assert.NotNull(spin["result"]!["scatter2"]!.AsArray());
        Assert.Equal((1, fights[1].Won), (spin["selectedOption"]!.GetValue<int>(), spin["winAmount"]!.GetValue<long>()));
        Assert.Equal(scroll, step["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        var choice = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9929&psId={Id(free)}&from=1&size=1&scroll=true"))["data"]!;
        Assert.Empty(choice["resultList"]!.AsArray());
        var pick = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9929&psId={Id(mini)}&from={picks[^1].Version - 1}&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(15, pick["matrixResult"]!.AsArray().Count(cell => cell!.GetValueKind() == JsonValueKind.Number));
        Assert.Equal(("9929_3_MINI", miniPop), (pick["latestWinJackpotInfo"]![0]!["jackpotId"]!.GetValue<string>(), pick["latestWinJackpotInfo"]![0]!["jackpotAmount"]!.GetValue<long>()));

        // b's session is no detail of a's.
        var stranger = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9929&psId={Id(grand)}"))["data"]!;
        Assert.Equal((0, 0), (stranger["resultList"]!.AsArray().Count, stranger["scroll"]!.AsArray().Count));

        // Everyone's pops of the tiers asked, newest first: b's Lam Hỏa; a's Xích Hỏa only when MINI is asked.
        var jackpots = await GetAsync(http, a, "/cc30/jackpothistory/slot?serviceId=kts_9929&from=0&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        Assert.Equal(1, jackpots["total"]!.GetValue<long>());
        var top = jackpots["data"]![0]!;
        Assert.Equal(("natrashow8", "GRAND", 220_000L, grandPicks[^1].JackpotWon + grandPicks[^1].Boost), (top["dn"]!.GetValue<string>(), top["jpType"]!.GetValue<string>(), top["betAmt"]!.GetValue<long>(), top["jpAmt"]!.GetValue<long>()));
        Assert.Equal(JsonValueKind.Number, top["time"]!.GetValueKind());
        var minis = await GetAsync(http, a, "/cc30/jackpothistory/slot?serviceId=kts_9929&from=0&size=8&type=MINI&betIds=10-20-30-40-50-60");
        Assert.Equal(("natrashow7", "MINI"), (minis["data"]![0]!["dn"]!.GetValue<string>(), minis["data"]![0]!["jpType"]!.GetValue<string>()));

        // A token of no login: 401, and nothing for the client to read.
        using var refused = new HttpRequestMessage(HttpMethod.Get, "/cc30/history/getHistoryUserSpins?serviceId=9929&from=0&size=6");
        refused.Headers.TryAddWithoutValidation("Authorization", "no-such-token");
        using var answer = await http.SendAsync(refused, Ct);
        Assert.Equal((HttpStatusCode.Unauthorized, ""), (answer.StatusCode, await answer.Content.ReadAsStringAsync(Ct)));
    }

    private static string Id(Cc30SlotPlayed played) => played.PublicId.ToString("D");

    private static async Task<JsonNode> GetAsync(HttpClient http, SignedIn player, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", player.Tokens.AccessToken);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>A paid spin through the host's own store, under the player's newest login: as the socket plays it.</summary>
    private static async Task<Cc30SlotPlayed> SpinAsync(NaTraHost host, Cc30SlotSessionStore store, SignedIn player, string betId)
    {
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var result = await store.SpinAsync(new Cc30SpinOrder(await store.NextSessionIdAsync(Ct), Guid.NewGuid(), NaTraGame.Gid, player.PlayerId, login, betId, NewCommand()), Ct);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    /// <summary>Every later step of the player's open session, to its end: the option given, the first closed cell of a pick.</summary>
    private static async Task<List<Cc30SlotPlayed>> PlayOutAsync(Cc30SlotSessionStore store, SignedIn player, int option)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await store.OpenSessionOfAsync(player.PlayerId, NaTraGame.Gid, Ct) is { } open)
        {
            var argument = open.Next switch
            {
                PlayCommand.FreeSpinOption => option,
                PlayCommand.MiniGame => NaTraGame.Read(open.State).Pick!.Cells.Select((value, cell) => (value, cell)).First(entry => entry.value == 0).cell,
                _ => 0,
            };
            var result = await store.AdvanceAsync(new Cc30StepOrder(NaTraGame.Gid, player.PlayerId, NewCommand(), open.Next, argument), Ct);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"Step {open.Version + 1} was refused: {result.Refusal}."));
        }

        return steps;
    }

    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        var command = NewCommand();
        await client.RequestAsync("jg", new JsonObject { ["c"] = "", ["env"] = 1, ["eId"] = "0", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var join = (await client.NextAsync(m => m.Event == "client-join-game-result", Ct)).Data;
        Assert.Equal(command, join["cId"]!.GetValue<string>());
        return join;
    }

    /// <summary>A command as the slot client sends it, and its <c>state-updated</c>, which must name it.</summary>
    private static async Task<JsonObject> StepAsync(Cc30Client client, string token, string eventName, JsonObject data, string? command = null)
    {
        command ??= NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var message = await client.NextAsync(m => m.Event is "state-updated" or "error-pushed", Ct);
        Assert.True(message.Event == "state-updated", $"{eventName} was refused: {message.Payload.ToJsonString()}");
        Assert.Equal(command, message.Data["cId"]!.GetValue<string>());
        return message.Data;
    }

    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var command = NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal(command, refused["cId"]!.GetValue<string>());
        return refused["cd"]!.GetValue<string>();
    }

    private static string NewCommand() => "9929---" + Guid.NewGuid().ToString("D");

    private static JsonObject Without(JsonObject frame, string key)
    {
        var copy = frame.DeepClone().AsObject();
        copy.Remove(key);
        return copy;
    }

    private static async Task<long> BalanceAsync(NaTraHost host, long playerId) =>
        await host.Db.ScalarAsync<long>($"SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = {playerId}");

    /// <summary>What the player has in the family's tables and the ledger: sessions, steps, and entries of their accounts.</summary>
    private static async Task<(long Sessions, long Steps, long Entries)> WrittenAsync(NaTraHost host, long playerId) =>
        (await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE player_id = {playerId}"),
         await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_step WHERE player_id = {playerId}"),
         await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.owner_id = {playerId}"));

    private async Task<NaTraHost> HostAsync(bool open, long grant = Grant, int[]? trialDraws = null, FakeTimeProvider? socketTime = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(NaTraGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new NaTraHost(db, grant, trialDraws is null ? null : new Exactly(trialDraws), socketTime);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class NaTraHost : WebApplicationFactory<Program>
    {
        private readonly IRandomSource? _trialRandom;
        private readonly TimeProvider? _socketTime;

        public NaTraHost(TestDatabase db, long grant, IRandomSource? trialRandom, TimeProvider? socketTime)
        {
            Db = db;
            _trialRandom = trialRandom;
            _socketTime = socketTime;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = grant.ToString(CultureInfo.InvariantCulture) })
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-natra", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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

        /// <summary>An operator's order for the player's next paid spin, written as the admin host writes it.</summary>
        public async Task OrderAsync(long playerId, short kind, short? tier = null)
        {
            await using var command = Db.Admin.CreateCommand(
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({NaTraGame.Gid}, {playerId}, {kind}, {(tier is { } t ? t.ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            if (_trialRandom is { } random)
            {
                builder.ConfigureTestServices(services => services.AddSingleton(new Cc30SlotTrialRandom(random)));
            }

            if (_socketTime is { } time)
            {
                // The sockets' clock only (their tokens' renewal schedule); the rest of the host keeps the real one.
                builder.ConfigureTestServices(services => services.AddSingleton(provider => new Cc30Services(
                    provider.GetRequiredService<ILedgerAccounts>(),
                    provider.GetRequiredService<DatabaseWork>(),
                    provider.GetRequiredService<Cc30Clock>(),
                    time,
                    provider.GetRequiredService<IIdentityService>())));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
