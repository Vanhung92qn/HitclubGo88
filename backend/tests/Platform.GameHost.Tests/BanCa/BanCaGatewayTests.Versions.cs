using System.Text.Json.Nodes;
using Games.BanCa;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>Which version of the family each portal's host serves (step B4, docs/THIET-KE-BAN-CA.md §4).</summary>
public sealed partial class BanCaGatewayTests
{
    /// <summary>
    /// Sunwin's host serves Thiềm Thừ alone (400). With BOTH versions' switches open on its database, its background services — the
    /// jackpot seeder, the pump, the crowd's roster, the sweep every 100 ms — and a player's lobby and room 1 seed and open 400's, and
    /// write nothing of Hải Thần's (2400): no seed, no jackpot account, no desk, no session. 400's rows are counted beside, so a count
    /// that saw nothing cannot pass.
    /// </summary>
    [Fact]
    public async Task Sunwins_host_serves_Thiem_Thu_alone_and_writes_nothing_of_Hai_Than()
    {
        await using var host = await HostAsync(sweepEveryMs: 100);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("bancagw40", "hunter40");
        await SeededAsync(host);
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en" });
        await lobby.ReceiveAsync();
        await lobby.ReceiveAsync();
        await using var desk = await host.ConnectAsync(await EnterAsync(lobby));
        await host.UntilAsync("SELECT count(*) = 1 FROM game.banca_desk");

        // Twenty looks of the sweep and as many of the pump.
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Equal("400:2:2:1:1|2400:0:0:0:0", await host.Db.ScalarAsync<string>(
            $"""
            SELECT string_agg(g || ':'
                || (SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE CASE WHEN g = 400 THEN 'banca:seed:_' ELSE 'banca:seed:' || g || ':%' END)
                || ':' || (SELECT count(*) FROM ledger.account WHERE kind = 40 AND owner_id >= g::bigint * 1000000000 AND owner_id < (g::bigint + 1) * 1000000000)
                || ':' || (SELECT count(*) FROM game.banca_desk WHERE game_id = g)
                || ':' || (SELECT count(*) FROM game.banca_session WHERE game_id = g), '|' ORDER BY g)
            FROM unnest(ARRAY[{BanCaVersions.ThiemThuGameId}, {BanCaVersions.HaiThanGameId}]) AS g
            """));
    }

    /// <summary>
    /// Sunwin's lobby is admitted by the access token its client was given (at_…), never by a socket signature (sg_…): 3000 {code:2},
    /// closed — the generation-B door is not Sunwin's.
    /// </summary>
    [Fact]
    public async Task Sunwins_lobby_is_admitted_by_an_access_token_and_refused_by_a_socket_signature()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw41", "hunter41");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en" });
        var login = await lobby.ReceiveAsync();
        Assert.Equal(BanCaWire.LobbyLogin, login["requestId"]!.GetValue<long>());
        Assert.Equal(player.PlayerId, login["content"]!["uid"]!.GetValue<long>());

        await using var refused = await host.ConnectAsync(Lobby(player.Tokens.Signature));
        Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", Plain(await refused.ReceiveAsync()));
        await refused.ExpectClosedAsync();
    }

    /// <summary>
    /// A generation-B portal's host (go88's; Hitclub's speaks the same wire) admits a lobby by its login's socket signature — what the
    /// fish bundle 1999 reads from the lobby's USER_TOKEN (F9/T217/gfMainController.js:118-135) — and refuses an access token and a
    /// signature that stands for no login: 3000 {code:2}, closed.
    /// </summary>
    [Fact]
    public async Task A_generation_B_lobby_is_admitted_by_its_socket_signature_and_refused_by_an_access_token()
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync("bancagw42", "hunter42");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.Signature));
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en", ["gmId"] = "1999" });
        var login = await lobby.ReceiveAsync();
        Assert.Equal(BanCaWire.LobbyLogin, login["requestId"]!.GetValue<long>());
        Assert.Equal(player.PlayerId, login["content"]!["uid"]!.GetValue<long>());

        foreach (var offered in new[] { Lobby(player.Tokens.AccessToken), Lobby("sg_" + new string('A', 22)) })
        {
            await using var refused = await host.ConnectAsync(offered);
            Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", Plain(await refused.ReceiveAsync()));
            await refused.ExpectClosedAsync();
        }
    }

    /// <summary>
    /// A generation-B portal's host serves Hải Thần (2400) alone: with Thiềm Thừ's switch open and its own closed, room 1 is refused as a
    /// closed game (1002 {code:503}, no session); its switch opened, room 1 opens a session of 2400.
    /// </summary>
    [Fact]
    public async Task A_generation_B_host_serves_Hai_Than_alone()
    {
        await using var host = await GenerationBHostAsync(open: false);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BanCaVersions.ThiemThuGameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("bancagw43", "hunter43");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.Signature));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        Assert.Equal("""{"requestId":1002,"content":{"code":503}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        await EnterAsync(lobby);
        Assert.Equal($"{BanCaVersions.HaiThanGameId}:{BanCaVersions.HaiThanGameId}", await host.Db.ScalarAsync<string>(
            $"SELECT s.game_id || ':' || d.game_id FROM game.banca_session AS s JOIN game.banca_desk AS d ON d.id = s.desk_id WHERE s.player_id = {player.PlayerId}"));
    }

    /// <summary>
    /// A generation-B lobby's 1031 must carry its bundle's version tag, <c>gmId</c> "1999" (docs/cong/go88/HOP-DONG-BAN-CA.md §1.2): none,
    /// or another, is told 3000 {code:2} and closed — the lead's Q2 of step B4.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("1993")]
    [InlineData("")]
    public async Task A_generation_B_lobby_without_its_version_tag_is_told_3000_code_2(string? tag)
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync("bancagw44", "hunter44");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.Signature));
        var open = new JsonObject { ["promC"] = "", ["lang"] = "vi" };
        if (tag is not null)
        {
            open[BanCaWire.GameTagKey] = tag;
        }

        await lobby.SendAsync(BanCaWire.LobbyOpen, open);

        Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", Plain(await lobby.ReceiveAsync()));
        await lobby.ExpectClosedAsync();
    }

    /// <summary>Sunwin's bundle sends no version tag, and its host reads none: a 1031 that carries one is answered as any.</summary>
    [Fact]
    public async Task Sunwins_lobby_reads_no_version_tag()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw45", "hunter45");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en", [BanCaWire.GameTagKey] = "1999" });

        Assert.Equal(BanCaWire.LobbyLogin, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());
        Assert.Equal(BanCaWire.LobbyJackpot, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());
    }

    /// <summary>
    /// Hải Thần has rooms 1 and 3 (docs/cong/go88/HOP-DONG-BAN-CA.md §0): its room 4 is refused with 1002 {code:103} — no session, nothing
    /// bought in —, its room 3 opens a session of 2400 at a dragon's desk.
    /// </summary>
    [Fact]
    public async Task A_generation_B_lobby_refuses_room_4_and_serves_room_3()
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync("bancagw46", "hunter46");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.Signature));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "4" });
        Assert.Equal("""{"requestId":1002,"content":{"code":103}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        Assert.Equal(3, (await lobby.ReceiveAsync())["content"]!["kind"]!.GetValue<long>());
        Assert.Equal($"{BanCaVersions.HaiThanGameId}:{(short)RoomKind.Dragon}", await host.Db.ScalarAsync<string>(
            $"SELECT d.game_id || ':' || d.room_kind FROM game.banca_session AS s JOIN game.banca_desk AS d ON d.id = s.desk_id WHERE s.player_id = {player.PlayerId}"));
    }

    /// <summary>
    /// A generation-B host's seeder seeds Hải Thần's one jackpot room, 3, once, and ends: no room 4 to seed (it has none), and nothing of
    /// Thiềm Thừ's.
    /// </summary>
    [Fact]
    public async Task A_generation_B_hosts_seeder_seeds_Hai_Thans_dragon_jackpot_and_ends()
    {
        await using var host = await GenerationBHostAsync();
        var seeder = host.Services.GetServices<IHostedService>().OfType<BanCaJackpotSeeder>().Single();

        Assert.Same(seeder.ExecuteTask, await Task.WhenAny(seeder.ExecuteTask!, Task.Delay(Patience, Ct)));
        await seeder.ExecuteTask!;
        Assert.Equal(
            $"banca:seed:{BanCaVersions.HaiThanGameId}:3|{BanCaGame.JackpotOwnerOf(BanCaVersions.HaiThanGameId, RoomKind.Dragon)}",
            await host.Db.ScalarAsync<string>(
                """
                SELECT (SELECT string_agg(idempotency_key, ',') FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:%')
                    || '|' || (SELECT string_agg(owner_id::text, ',') FROM ledger.account WHERE kind = 40)
                """));
    }

    /// <summary>
    /// What Hải Thần's bundle reads its own way, told by a generation-B host (step B4.3; docs/cong/go88/HOP-DONG-BAN-CA.md §2.1, §2.2, §6,
    /// §9): 1001's <c>av</c> "Avatar{n−1}" of the avatar the player chose (20, the most: "Avatar19"), else of its default; 1007 ONE object,
    /// the dragon's jackpot; 2033 as Thiềm Thừ's; 2048 answered <c>{}</c> to its sender alone; a pop of room 3 told
    /// <c>[name, amount, 32]</c> to the lobbies (1008) and the desks (2036).
    /// </summary>
    [Fact]
    public async Task A_generation_B_host_tells_the_avatar_the_jackpots_2048_and_a_pop_as_Hai_Than_reads_them()
    {
        await using var host = await GenerationBHostAsync();
        var diver = await host.SignUpAsync("bancagw47", "rongthan47");
        var mate = await host.SignUpAsync("bancagw48", "rongthan48");
        var hunter = await host.SignUpAsync("bancagw49", "sanrong49");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(hunter.PlayerId, 20, Ct));
        var seeder = host.Services.GetServices<IHostedService>().OfType<BanCaJackpotSeeder>().Single();
        Assert.Same(seeder.ExecuteTask, await Task.WhenAny(seeder.ExecuteTask!, Task.Delay(Patience, Ct)));
        var seed = await host.Db.ScalarAsync<long>(
            $"SELECT seed FROM game.banca_jackpot WHERE game_id = {BanCaVersions.HaiThanGameId} AND room_kind = {(short)RoomKind.Dragon}");

        // The diver's lobby: the default avatar of its id; then room 3, and its mate at the same desk.
        await using var diverLobby = await host.ConnectAsync(Lobby(diver.Tokens.Signature));
        await diverLobby.SendAsync(BanCaWire.LobbyOpen, HaiThanOpen());
        Assert.Equal($"Avatar{AvatarUrls.DefaultIdFor(diver.PlayerId) - 1}", (await diverLobby.ReceiveUntilAsync(BanCaWire.LobbyLogin))["content"]!["av"]!.GetValue<string>());
        await diverLobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        var ticket = (await diverLobby.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo))["content"]!["tok"]!.GetValue<string>();
        await using var mateLobby = await host.ConnectAsync(Lobby(mate.Tokens.Signature));
        await mateLobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        var mateTicket = (await mateLobby.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo))["content"]!["tok"]!.GetValue<string>();

        // The hunter's lobby: the avatar it chose; 1007 the dragon's seed (Hải Thần's own), an object.
        await using var watcher = await host.ConnectAsync(Lobby(hunter.Tokens.Signature));
        await watcher.SendAsync(BanCaWire.LobbyOpen, HaiThanOpen());
        Assert.Equal("Avatar19", (await watcher.ReceiveUntilAsync(BanCaWire.LobbyLogin))["content"]!["av"]!.GetValue<string>());
        Assert.Equal($$$"""{"requestId":1007,"content":{"am":{{{seed}}}}}""", Plain(await watcher.ReceiveAsync()));

        // Both seated in room 3, at one desk: 2033 {am}.
        await using var desk = await host.ConnectAsync(ticket);
        await desk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        Assert.Equal(3, (await desk.ReceiveUntilAsync(BanCaWire.GameLogin))["content"]!["kind"]!.GetValue<long>());
        Assert.Equal(seed, (await desk.ReceiveUntilAsync(BanCaWire.GameJackpot))["content"]!["am"]!.GetValue<long>());
        await using var mateDesk = await host.ConnectAsync(mateTicket);
        await mateDesk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await mateDesk.ReceiveUntilAsync(BanCaWire.GameLogin);
        var mateHeard = mateDesk.Listen();
        Assert.Equal(1L, await host.Db.ScalarAsync<long>("SELECT count(DISTINCT desk_id) FROM game.banca_session"));

        // The auto-fire popup: {} to the diver, before the ping sent after it (the read loop answers both, in order).
        await desk.SendAsync(BanCaWire.GameAutoBot, new JsonObject { ["rk"] = 3 });
        await desk.SendAsync(BanCaWire.Ping, new JsonObject());
        var answered = await UntilPongAsync(desk);
        Assert.Equal("""{"requestId":2048,"content":{}}""", Plain(Assert.Single(answered, frame => Id(frame) == BanCaWire.GameAutoBot)));

        // The hunter enters room 3 and pops its jackpot — written here as its seat would write it (it is not seated).
        await watcher.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "3" });
        await watcher.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo);
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var popper = (await store.FindOpenAsync(hunter.PlayerId, Ct))!;
        Assert.NotNull((await store.WriteAsync(new BanCaBatch(popper.Id, popper.DeskId, 1, [new BanCaShot(1, 1_000)], [], []), Ct)).Written);
        var popped = await store.WriteAsync(
            new BanCaBatch(popper.Id, popper.DeskId, 2, [], [new BanCaHit(1, 900, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk(3, BanCaPopCause.DragonBall, null) }], []), Ct);
        var amount = Assert.Single(popped.Written!.Pops).Amount;
        Assert.Equal(seed, amount);

        var notice = $$"""{"typ":1,"data":["sanrong49",{{amount}},32]}""";
        Assert.Equal(notice, Plain((await desk.ReceiveUntilAsync(BanCaWire.GameNotify))["content"]!));
        Assert.Equal(notice, Plain((await watcher.ReceiveUntilAsync(BanCaWire.LobbyNotify))["content"]!));

        // The mate heard the pop — so it heard what the desk told — and never the diver's 2048.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!mateHeard.Any(frame => Id(frame) == BanCaWire.GameNotify))
        {
            Assert.True(waited.Elapsed < Patience, "the mate never heard the pop");
            await Task.Delay(50, Ct);
        }

        Assert.DoesNotContain((long)BanCaWire.GameAutoBot, mateHeard.Select(Id));
    }

    /// <summary>Sunwin's bundle never sends 2048 (docs/HOP-DONG-BAN-CA.md §15): its host answers none — the ping sent after it comes first.</summary>
    [Fact]
    public async Task Sunwins_desk_answers_no_2048()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw50", "hunter50");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await using var desk = await host.ConnectAsync(await EnterAsync(lobby));
        await desk.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await desk.ReceiveUntilAsync(BanCaWire.GameLogin);

        await desk.SendAsync(BanCaWire.GameAutoBot, new JsonObject { ["rk"] = 1 });
        await desk.SendAsync(BanCaWire.Ping, new JsonObject());

        Assert.DoesNotContain((long)BanCaWire.GameAutoBot, (await UntilPongAsync(desk)).Select(Id));
    }

    /// <summary>Every frame up to the answer of a ping sent last, that answer included.</summary>
    private static async Task<List<JsonObject>> UntilPongAsync(GfClient socket)
    {
        var frames = new List<JsonObject>();
        do
        {
            frames.Add(await socket.ReceiveAsync());
        }
        while (Id(frames[^1]) != BanCaWire.Ping);

        return frames;
    }

    /// <summary>The gen-B bundle's 1031 (docs/cong/go88/HOP-DONG-BAN-CA.md §1.2): its version tag "1999".</summary>
    private static JsonObject HaiThanOpen() => new() { ["promC"] = "", ["lang"] = "vi", [BanCaWire.GameTagKey] = "1999" };

    /// <summary>A generation-B portal's host (go88's) on a fresh database; Hải Thần's switch (closed by V590) opened as an operator would.</summary>
    private async Task<BanCaHost> GenerationBHostAsync(bool open = true)
    {
        var host = new BanCaHost(await fixture.CreateDatabaseAsync(), Grant, null, null, null) { PortalName = "go88" };
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        }

        return host;
    }
}
