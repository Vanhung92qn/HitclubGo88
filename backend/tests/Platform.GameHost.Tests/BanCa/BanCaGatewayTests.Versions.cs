using System.Text.Json;
using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.HaiThan;
using Platform.Core.Ledger;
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
    /// Hải Thần has rooms 1, 3 and 4 (docs/cong/go88/HOP-DONG-BAN-CA.md §0): a room it has not is refused with 1002 {code:103} — no session,
    /// nothing bought in —, its room 3 opens a session of 2400 at a dragon's desk, its room 4 at a desk of the gods.
    /// </summary>
    [Fact]
    public async Task A_generation_B_lobby_serves_rooms_3_and_4_and_refuses_a_room_it_has_not()
    {
        await using var host = await GenerationBHostAsync();
        var player = await host.SignUpAsync("bancagw46", "hunter46");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.Signature));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "2" });
        Assert.Equal("""{"requestId":1002,"content":{"code":103}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));

        foreach (var room in new[] { RoomKind.Dragon, RoomKind.Frog })
        {
            await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = ((int)room).ToString(System.Globalization.CultureInfo.InvariantCulture) });
            Assert.Equal((int)room, (await lobby.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo))["content"]!["kind"]!.GetValue<long>());
            Assert.Equal($"{BanCaVersions.HaiThanGameId}:{(short)room}", await host.Db.ScalarAsync<string>(
                $"SELECT d.game_id || ':' || d.room_kind FROM game.banca_session AS s JOIN game.banca_desk AS d ON d.id = s.desk_id WHERE s.player_id = {player.PlayerId} AND s.status = 1"));
        }
    }

    /// <summary>
    /// A generation-B host's seeder seeds Hải Thần's jackpots once, and ends: room 3's, and room 4's two — the gods', each under its own key
    /// and owner (V605) —, and nothing of Thiềm Thừ's.
    /// </summary>
    [Fact]
    public async Task A_generation_B_hosts_seeder_seeds_Hai_Thans_jackpots_and_ends()
    {
        await using var host = await GenerationBHostAsync();
        var seeder = host.Services.GetServices<IHostedService>().OfType<BanCaJackpotSeeder>().Single();

        Assert.Same(seeder.ExecuteTask, await Task.WhenAny(seeder.ExecuteTask!, Task.Delay(Patience, Ct)));
        await seeder.ExecuteTask!;
        var (game, dragon) = (BanCaVersions.HaiThanGameId, BanCaGame.JackpotOwnerOf(BanCaVersions.HaiThanGameId, RoomKind.Dragon));
        var (silver, golden) = (BanCaGame.JackpotOwnerOf(game, RoomKind.Frog, BanCaPot.Silver), BanCaGame.JackpotOwnerOf(game, RoomKind.Frog, BanCaPot.Golden));
        Assert.Equal(
            $"banca:seed:{game}:3,banca:seed:{game}:4:39,banca:seed:{game}:4:79|{dragon},{silver},{golden}",
            await host.Db.ScalarAsync<string>(
                """
                SELECT (SELECT string_agg(idempotency_key, ',' ORDER BY idempotency_key) FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:%')
                    || '|' || (SELECT string_agg(owner_id::text, ',' ORDER BY owner_id) FROM ledger.account WHERE kind = 40)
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

        // The hunter's lobby: the avatar it chose; the gods' two jackpots (1012), then 1007 the dragon's seed (Hải Thần's own), objects.
        await using var watcher = await host.ConnectAsync(Lobby(hunter.Tokens.Signature));
        await watcher.SendAsync(BanCaWire.LobbyOpen, HaiThanOpen());
        Assert.Equal("Avatar19", (await watcher.ReceiveUntilAsync(BanCaWire.LobbyLogin))["content"]!["av"]!.GetValue<string>());
        Assert.Equal("""{"requestId":1012,"content":{"kind":79,"am":10000000}}""", Plain(await watcher.ReceiveAsync()));
        Assert.Equal("""{"requestId":1012,"content":{"kind":39,"am":2000000}}""", Plain(await watcher.ReceiveAsync()));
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

    /// <summary>
    /// Trấn Hải Thần at a generation-B desk (step B4.4; docs/cong/go88/HOP-DONG-BAN-CA.md §4.4, §4.5; the portal lead's Q4), every draw
    /// planned: a fin and the shield told as 2007 <c>mnbi {iid}</c> once written, <c>grw</c> what each paid. The trident's batch then LOSES
    /// its race — another writer broke it first, its row locked by this test until the batch waits on it — and is told nothing; a player
    /// sitting down meanwhile is shown the items WRITTEN (the trident still on); each seat's avatar as Hải Thần reads it. The shoulder,
    /// the hat, then the gem: <c>grw</c> the boss and its four guards — the sum of the shot's kills, what the batch moved into the escrow —,
    /// <c>mnbi {iid: 6, die: true, bf}</c> each guard with its pay, and no 2007 of their own.
    /// </summary>
    [Fact]
    public async Task A_generation_B_desk_tells_its_mini_bosss_items_once_written_none_of_a_piece_that_lost_its_race_and_its_gem_whole()
    {
        var draws = new PlannedDraws();
        await using var host = await GenerationBHostAsync(draws: draws);
        var shooter = await host.SignUpAsync("bancagw53", "haithan53");
        var joiner = await host.SignUpAsync("bancagw54", "haithan54");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(joiner.PlayerId, 20, Ct));

        // Both sessions opened in room 1 before the race (an opening writes the ledger); the desk's world moved into parade 0.
        await using var shooterLobby = await host.ConnectAsync(Lobby(shooter.Tokens.Signature));
        var ticket = await RoomTicketAsync(shooterLobby, "1");
        await using var joinerLobby = await host.ConnectAsync(Lobby(joiner.Tokens.Signature));
        var joinerTicket = await RoomTicketAsync(joinerLobby, "1");
        var (session, parade) = await MoveWorldToMiniBossAsync(host, shooter.PlayerId);
        Assert.Equal(session.DeskId, (await host.Services.GetRequiredService<BanCaSessionStore>().FindOpenAsync(joiner.PlayerId, Ct))!.DeskId);
        var boss = parade.Slots.Single(slot => slot.Kind == MiniBoss.Kind).FishId;
        var guards = parade.Slots.Where(slot => MiniBoss.GuardKinds.Contains(slot.Kind)).Select(slot => slot.FishId).ToHashSet();
        Assert.Equal(4, guards.Count);

        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var board = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
        Assert.Equal($$"""{"fid":{{boss}},"fkd":33,"lItm":[2,3,4,5,6]}""", board["rd"]!["lpf"]![0]!.ToJsonString());
        Assert.Equal("Avatar19", board["lu"]!.AsArray().Single(player => player!["uid"]!.GetValue<long>() == joiner.PlayerId)!["av"]!.GetValue<string>());

        // A fin ×7, then the shield (×120) from no piece broken.
        var fin = await HitBossAsync(seat, heard, draws, bullet: 1, boss, item: 1, 0, 0, 5);
        Assert.Equal((7_000L, 1_000L), (fin["grw"]!.GetValue<long>(), fin["bmul"]!.GetValue<long>()));
        var shield = await HitBossAsync(seat, heard, draws, bullet: 2, boss, item: 5, 50, 0);
        Assert.Equal(120_000L, shield["grw"]!.GetValue<long>());

        // The race: another writer breaks the trident — this test, its row locked and not yet committed. The shooter's trident is decided
        // from one piece broken; its batch waits on the row.
        await using (var other = await host.Db.Admin.OpenConnectionAsync(Ct))
        await using (var race = await other.BeginTransactionAsync(Ct))
        {
            await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", other, race))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var broke = new Npgsql.NpgsqlCommand(
                $"UPDATE game.banca_miniboss SET stage = 2, version = version + 1 WHERE desk_id = {session.DeskId} AND boss_fish_id = {boss} AND stage = 1", other, race))
            {
                Assert.Equal(1, await broke.ExecuteNonQueryAsync(Ct));
            }

            draws.Plan(50, 0);
            await seat.SendAsync(BanCaWire.GameFire, Shot(3, 1_000));
            await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(boss, 3));
            await host.UntilAsync(
                "SELECT EXISTS (SELECT 1 FROM pg_locks AS l JOIN pg_stat_activity AS a ON a.pid = l.pid WHERE NOT l.granted AND a.datname = current_database())");

            // A player sitting down meanwhile: the items WRITTEN — the shield gone, the trident still on, not the one being written.
            await using var mate = await host.ConnectAsync(joinerTicket);
            var mateHeard = mate.Listen();
            await mate.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
            var joined = (await HeardAsync(mateHeard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
            Assert.Equal($$"""{"fid":{{boss}},"fkd":33,"lItm":[2,3,4,6]}""", joined["rd"]!["lpf"]![0]!.ToJsonString());
            Assert.Equal(
                $"Avatar{AvatarUrls.DefaultIdFor(shooter.PlayerId) - 1}",
                joined["lu"]!.AsArray().Single(player => player!["uid"]!.GetValue<long>() == shooter.PlayerId)!["av"]!.GetValue<string>());

            await race.CommitAsync(Ct);

            // The shoulder from the two pieces now broken — its frame after whatever the lost batch told: nothing.
            var shoulder = await HitBossAsync(seat, heard, draws, bullet: 4, boss, item: 2, 50, 0);
            Assert.Equal(60_000L, shoulder["grw"]!.GetValue<long>());
            Assert.Equal([1L, 5L, 2L], heard.Where(IsBossFrame).Select(frame => frame["content"]!["mnbi"]!["iid"]!.GetValue<long>()));
            Assert.Equal(
                "1|0",
                await host.Db.ScalarAsync<string>($"SELECT outcome || '|' || (SELECT count(*) FROM game.banca_award WHERE session_id = {session.Id} AND bullet_id = 3) FROM game.banca_bullet WHERE session_id = {session.Id} AND bullet_id = 3"));
            await HeardAsync(mateHeard, frame => IsBossFrame(frame) && frame["content"]!["mnbi"]!["iid"]!.GetValue<long>() == 2);
            Assert.DoesNotContain(mateHeard, frame => IsBossFrame(frame) && frame["content"]!["mnbi"]!["iid"]!.GetValue<long>() == 4);
        }

        var hat = await HitBossAsync(seat, heard, draws, bullet: 5, boss, item: 3, 50, 0);
        Assert.Equal(30_000L, hat["grw"]!.GetValue<long>());
        Assert.Equal(
            "1:1:7000,2:5:120000,4:2:60000,5:3:30000",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(bullet_id || ':' || ordinal || ':' || won, ',' ORDER BY bullet_id) FROM game.banca_award WHERE session_id = {session.Id}"));

        // The gem (class 7: with four pieces broken, every class from 6 on), its four guards alive.
        var gem = await HitBossAsync(seat, heard, draws, bullet: 6, boss, item: 6, 7, 0);
        var told = gem["mnbi"]!;
        Assert.True(told["die"]!.GetValue<bool>());
        var bonus = told["bf"]!.AsArray().ToDictionary(guard => guard!["fid"]!.GetValue<long>(), guard => guard!["grw"]!.GetValue<long>());
        Assert.Equal(guards.Order(), bonus.Keys.Order());

        // Q4: grw == the shot's kills (the boss via 0, its guards via 1 caused by it) == what its batch moved into the escrow.
        Assert.Equal(
            $"33:0:0,34:1:{boss},35:1:{boss},36:1:{boss},37:1:{boss}",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(fish_kind || ':' || via || ':' || coalesce(cause_fish_id, 0), ',' ORDER BY fish_kind) FROM game.banca_kill WHERE session_id = {session.Id} AND bullet_id = 6"));
        var killed = await host.Db.ScalarAsync<long>($"SELECT sum(won)::bigint FROM game.banca_kill WHERE session_id = {session.Id} AND bullet_id = 6");
        Assert.Equal((killed, 295_000L), (gem["grw"]!.GetValue<long>(), killed));
        foreach (var (guard, won) in bonus)
        {
            Assert.Equal(await host.Db.ScalarAsync<long>($"SELECT won FROM game.banca_kill WHERE session_id = {session.Id} AND fish_id = {guard}"), won);
        }

        var seq = await host.Db.ScalarAsync<int>($"SELECT seq FROM game.banca_kill WHERE session_id = {session.Id} AND fish_id = {boss}");
        var escrow = await host.Db.ScalarAsync<long>(
            $"""
            SELECT e.amount
              FROM ledger.entry AS e
              JOIN ledger.transaction AS x ON x.id = e.transaction_id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE x.idempotency_key = 'banca:b:{session.Id}:{seq}' AND a.kind = {(short)AccountKind.BanCaSessionEscrow}
            """);
        var staked = await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(bet), 0)::bigint FROM game.banca_bullet WHERE session_id = {session.Id} AND fired_seq = {seq}");
        Assert.Equal(killed, escrow + staked);

        // The guards died with it: no 2007 of their own, to the shooter or the mate.
        Assert.DoesNotContain(heard, frame => Id(frame) == BanCaWire.GameCatchFish && guards.Contains(frame["content"]!["fid"]!.GetValue<long>()));
        Assert.Single(heard, frame => IsBossFrame(frame) && frame["content"]!["mnbi"]!["iid"]!.GetValue<long>() == 6);
    }

    /// <summary>A 2007 of Trấn Hải Thần: one with <c>mnbi</c>.</summary>
    private static bool IsBossFrame(JsonObject frame) => Id(frame) == BanCaWire.GameCatchFish && frame["content"]!["mnbi"] is not null;

    /// <summary>One shot at Trấn Hải Thần with the draws planned for its hit: its 2007 that tells <paramref name="item"/>.</summary>
    private static async Task<JsonNode> HitBossAsync(
        GfClient seat, System.Collections.Concurrent.ConcurrentQueue<JsonObject> heard, PlannedDraws draws, long bullet, long boss, int item, params int[] plan)
    {
        draws.Plan(plan);
        await seat.SendAsync(BanCaWire.GameFire, Shot(bullet, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(boss, bullet));
        var frame = (await HeardAsync(heard, frame => IsBossFrame(frame) && frame["content"]!["mnbi"]!["iid"]!.GetValue<long>() == item))["content"]!;
        Assert.Equal(boss, frame["fid"]!.GetValue<long>());
        Assert.Null(frame["lItm"]);
        return frame;
    }

    /// <summary>A gen-B lobby's 1006 for room <paramref name="kind"/>: its session opened, its desk's ticket.</summary>
    private static async Task<string> RoomTicketAsync(GfClient lobby, string kind)
    {
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = kind });
        return (await lobby.ReceiveUntilAsync(BanCaWire.LobbyRoomInfo))["content"]!["tok"]!.GetValue<string>();
    }

    /// <summary>
    /// The player's desk (Hải Thần's room 1) moved — as the owner, its guard off — so that now is 2 s into its first parade 0's window: its
    /// Trấn Hải Thần and four guards hittable for a minute more. The desk is opened on the host by the first 3001, which reads the moved row.
    /// </summary>
    private static async Task<(BanCaSessionRow Session, ParadeRun Parade)> MoveWorldToMiniBossAsync(BanCaHost host, long playerId)
    {
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(playerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        Assert.Equal((BanCaVersions.HaiThanGameId, RoomKind.Normal), (desk.GameId, desk.Room));
        var world = BanCaHaiThanRules.Rules.WorldOf(desk.Seed, RoomKind.Normal);
        var parade = Enumerable.Range(0, 200).Select(world.Phase).Select(phase => phase.Parade).First(parade => parade is { Shape.ParadeKind: 0 })!;
        Assert.True(parade.UntilMs - parade.FromMs > 60_000);
        await ReplicaAsync(host, $"UPDATE game.banca_desk SET world_started_at = to_timestamp({Now() - (parade.FromMs + 2_000)} / 1000.0) WHERE id = {desk.Id}");
        return (session, parade);
    }

    /// <summary>
    /// What a generation-B desk shows of its seats and its fish (step B4.4; HĐ-B §2.1, §4.2, §4.4, §5), every catch drawn: in room 1 a
    /// lucky fish with its times (<c>mul</c>), its catch paying them — <c>grw</c> its kill's row, the bet × its multiplier × its times —,
    /// <c>lpf</c> empty without a parade, the seat's avatar the one its player chose; in room 3 the dragon along its path (<c>ip</c>, no
    /// <c>isL</c>).
    /// </summary>
    [Fact]
    public async Task A_generation_B_desk_shows_a_lucky_fish_with_its_times_the_dragons_path_and_the_avatars_as_Hai_Than_reads_them()
    {
        await using var host = await GenerationBHostAsync(draws: new ScriptedDraws());
        var hunter = await host.SignUpAsync("bancagw55", "haithan55");
        var diver = await host.SignUpAsync("bancagw56", "haithan56");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(hunter.PlayerId, 7, Ct));

        // Room 1, its world moved 2 s into a lucky fish's path (a fixed multiplier: its pay is known).
        await using var hunterLobby = await host.ConnectAsync(Lobby(hunter.Tokens.Signature));
        var ticket = await RoomTicketAsync(hunterLobby, "1");
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(hunter.PlayerId, Ct))!;
        var world = BanCaHaiThanRules.Rules.WorldOf((await store.ReadDeskAsync(session.DeskId, Ct))!.Seed, RoomKind.Normal);
        var lucky = Enumerable.Range(0, 60).Select(index => world.Phase(index)).Where(phase => phase.Kind == PhaseKind.Normal).SelectMany(phase => phase.Spawns)
            .First(spawn => spawn.Lucky > LuckyFish.None && spawn.EndMs - spawn.AtMs > 15_000 && world.Rules.KindOf(spawn.Kind).Role == FishRole.Fixed);
        await ReplicaAsync(host, $"UPDATE game.banca_desk SET world_started_at = to_timestamp({Now() - (lucky.AtMs + 2_000)} / 1000.0) WHERE id = {session.DeskId}");

        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var board = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
        Assert.Equal("[]", board["rd"]!["lpf"]!.ToJsonString());
        Assert.Equal(lucky.Lucky, board["rd"]!["lf"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == lucky.FishId)!["mul"]!.GetValue<long>());
        Assert.Equal("Avatar6", board["lu"]!.AsArray().Single(player => player!["uid"]!.GetValue<long>() == hunter.PlayerId)!["av"]!.GetValue<string>());

        await seat.SendAsync(BanCaWire.GameFire, Shot(1, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(lucky.FishId, 1));
        var caught = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameCatchFish && frame["content"]!["fid"]!.GetValue<long>() == lucky.FishId))["content"]!;
        var multiplier = world.Rules.KindOf(lucky.Kind).MultiplierValues.Single();
        Assert.Equal(
            $"{lucky.Lucky}|{1_000L * multiplier * lucky.Lucky}",
            await host.Db.ScalarAsync<string>($"SELECT lucky || '|' || won FROM game.banca_kill WHERE session_id = {session.Id} AND fish_id = {lucky.FishId}"));
        Assert.Equal(1_000L * multiplier * lucky.Lucky, caught["grw"]!.GetValue<long>());

        // Room 3: the dragon along its path, never from a side.
        await using var diverLobby = await host.ConnectAsync(Lobby(diver.Tokens.Signature));
        var diverTicket = await RoomTicketAsync(diverLobby, "3");
        var diverSession = (await store.FindOpenAsync(diver.PlayerId, Ct))!;
        var dragon = BanCaHaiThanRules.Rules.WorldOf((await store.ReadDeskAsync(diverSession.DeskId, Ct))!.Seed, RoomKind.Dragon).Phase(0).Dragon!;
        await ReplicaAsync(host, $"UPDATE game.banca_desk SET world_started_at = to_timestamp({Now() - (dragon.AtMs + 2_000)} / 1000.0) WHERE id = {diverSession.DeskId}");
        await using var diverSeat = await host.ConnectAsync(diverTicket);
        var diverHeard = diverSeat.Listen();
        await diverSeat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var diverBoard = (await HeardAsync(diverHeard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!;
        var shown = diverBoard["rd"]!["lf"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == dragon.FishId)!;
        Assert.Equal((32L, (long)dragon.Path, false), (shown["fkd"]!.GetValue<long>(), shown["ip"]!.GetValue<long>(), shown.AsObject().ContainsKey("isL")));
        Assert.Equal(
            $"Avatar{AvatarUrls.DefaultIdFor(diver.PlayerId) - 1}",
            diverBoard["lu"]!.AsArray().Single(player => player!["uid"]!.GetValue<long>() == diver.PlayerId)!["av"]!.GetValue<string>());
    }

    /// <summary>
    /// Hải Thần's jackpot history (step B4.5; docs/cong/go88/HOP-DONG-BAN-CA.md §7), asked as the bundle 1999 asks it — at
    /// <c>/jackpothistory/fish</c>, no Authorization, no room, <c>type</c> and <c>betIds</c>: the dragon's jackpot, its real pop newest and
    /// the crowd's virtual ones after it, each row the four names and <c>jpType</c> GRAND, <c>dn</c> a string. A level the room does not
    /// have, or a type without GRAND: an empty page. Sunwin's path is not this host's.
    /// </summary>
    [Fact]
    public async Task A_generation_B_hosts_jackpot_history_is_the_dragons_its_real_pop_and_the_virtual_ones_typed_GRAND()
    {
        await using var host = await GenerationBHostAsync();
        var seeder = host.Services.GetServices<IHostedService>().OfType<BanCaJackpotSeeder>().Single();
        Assert.Same(seeder.ExecuteTask, await Task.WhenAny(seeder.ExecuteTask!, Task.Delay(Patience, Ct)));
        var hunter = await host.SignUpAsync("bancagw57", "sanrong57");

        // The crowd: names of room 3, made before the virtual history's first day — the poppers of its pops up to now.
        var crowd = new Dictionary<long, string>();
        for (var index = 0; crowd.Count < 2; index++)
        {
            Assert.True(index < 40, "no crowd name of room 3");
            var made = await host.SignUpAsync($"bancagc{index:D2}", $"daithan{index:D2}");
            if (BanCaCrowd.RoomOf(made.PlayerId) == RoomKind.Dragon)
            {
                crowd[made.PlayerId] = $"daithan{index:D2}";
            }
        }

        await using (var made = host.Db.Admin.CreateCommand(
            $"UPDATE identity.player SET kind = 3, created_at = '2026-11-07T00:00:00+07:00' WHERE id IN ({string.Join(',', crowd.Keys)})"))
        {
            Assert.Equal(crowd.Count, await made.ExecuteNonQueryAsync(Ct));
        }

        // The hunter's pop of room 3 — written here as its seat would write it (it is not seated).
        await using var lobby = await host.ConnectAsync(Lobby(hunter.Tokens.Signature));
        await RoomTicketAsync(lobby, "3");
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var popper = (await store.FindOpenAsync(hunter.PlayerId, Ct))!;
        Assert.NotNull((await store.WriteAsync(new BanCaBatch(popper.Id, popper.DeskId, 1, [new BanCaShot(1, 1_000)], [], []), Ct)).Written);
        var popped = await store.WriteAsync(
            new BanCaBatch(popper.Id, popper.DeskId, 2, [], [new BanCaHit(1, 900, FishKinds.Dragon, 0) { Pop = new BanCaPopAsk(3, BanCaPopCause.DragonBall, null) }], []), Ct);
        var amount = Assert.Single(popped.Written!.Pops).Amount;
        var levels = await host.Db.ScalarAsync<string>(
            $"SELECT array_to_string(bets, '-') FROM game.banca_room WHERE game_id = {BanCaVersions.HaiThanGameId} AND room_kind = {(short)RoomKind.Dragon}");

        // Page 1 as the popup asks it: four rows, newest first, more than a page in all.
        using var http = host.CreateClient();
        var page = JsonNode.Parse(await http.GetStringAsync(
            new Uri($"/jackpothistory/fish?serviceId=ktf_1999&from=0&size=4&type=GRAND-MAJOR-FORTUNE&betIds={levels}&c=VND", UriKind.Relative), Ct))!;
        var rows = page["data"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(4, rows.Count);
        Assert.True(page["total"]!.GetValue<long>() > rows.Count, page.ToJsonString());
        Assert.All(rows, row =>
        {
            Assert.Equal(["time", "dn", "betAmt", "jpAmt", "jpType"], row.Select(field => field.Key));
            Assert.Equal(JsonValueKind.String, row["dn"]!.GetValueKind());
            Assert.Equal("GRAND", row["jpType"]!.GetValue<string>());
        });
        var times = rows.Select(row => row["time"]!.GetValue<long>()).ToList();
        Assert.Equal(times.OrderDescending(), times);

        // The real pop first: its popper, its bullet, what it paid, now. Then the crowd's.
        Assert.Equal(("sanrong57", 1_000L, amount), (rows[0]["dn"]!.GetValue<string>(), rows[0]["betAmt"]!.GetValue<long>(), rows[0]["jpAmt"]!.GetValue<long>()));
        Assert.InRange(times[0], Now() - 60_000, Now() + 1_000);
        Assert.All(rows.Skip(1), row => Assert.Contains(row["dn"]!.GetValue<string>(), crowd.Values));

        // A level the room does not have, a type without GRAND: nothing. Sunwin's path is not this host's.
        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri("/jackpothistory/fish?type=GRAND-MAJOR-FORTUNE&betIds=7", UriKind.Relative), Ct));
        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri($"/jackpothistory/fish?type=MAJOR-FORTUNE&betIds={levels}", UriKind.Relative), Ct));
        using var sunwins = await http.GetAsync(new Uri("/cc30/jackpothistory/fish/v2?roomType=3", UriKind.Relative), Ct);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, sunwins.StatusCode);
    }

    /// <summary>
    /// Hải Thần's room 4, "Đón Lộc Thần Tiền", told by a generation-B host (step P4c; docs/cong/go88/HOP-DONG-BAN-CA.md §2.1, §2.2, §5, §6,
    /// §7), every draw planned: the lobby's 1001 with the gods' ceilings (<c>jpifn</c>) and their two jackpots (1012) BEFORE 1007; a desk of
    /// the room — never a frog's row — with <c>jpifn</c> in its 2001, the golden god in its 2002 (<c>ip</c>, <c>dur</c>, no points), the
    /// gods' 2034 once read and never 2033; a hit's item told 2042, then its wallet; the golden jackpot popped at ANOTHER desk of the room —
    /// 2043 to its winner, the banner 79 to every desk and lobby —: here the golden god vanishes (2057) and a hit on it misses; the history
    /// types the pop FORTUNE.
    /// </summary>
    [Fact]
    public async Task A_generation_B_room_4_tells_its_gods_as_Hai_Than_reads_them()
    {
        var draws = new PlannedDraws();
        await using var host = await GenerationBHostAsync(draws: draws);
        var seeder = host.Services.GetServices<IHostedService>().OfType<BanCaJackpotSeeder>().Single();
        Assert.Same(seeder.ExecuteTask, await Task.WhenAny(seeder.ExecuteTask!, Task.Delay(Patience, Ct)));

        // The hunter's lobby: 1001 with jpifn, the gods' two jackpots, then 1007.
        var hunter = await host.SignUpAsync("bancagw60", "thanvang60");
        await using var lobby = await host.ConnectAsync(Lobby(hunter.Tokens.Signature));
        var lobbyHeard = lobby.Listen();
        await lobby.SendAsync(BanCaWire.LobbyOpen, HaiThanOpen());
        var login = await HeardAsync(lobbyHeard, frame => Id(frame) == BanCaWire.LobbyLogin);
        Assert.Equal("""{"79":80000000,"39":10000000}""", login["content"]!["jpifn"]!.ToJsonString());
        await HeardAsync(lobbyHeard, frame => Id(frame) == BanCaWire.LobbyJackpot);
        Assert.Equal(
            ["""{"requestId":1012,"content":{"kind":79,"am":10000000}}""", """{"requestId":1012,"content":{"kind":39,"am":2000000}}""", "1007"],
            lobbyHeard.SkipWhile(frame => Id(frame) != BanCaWire.LobbyLogin).Skip(1).Take(3).Select(frame => Id(frame) == BanCaWire.LobbyJackpot ? "1007" : Plain(frame)));

        // Desk A: the hunter and three more, full; the popper's room 4 opens desk B. (The hunter's lobby is listened to: its 1006 is heard.)
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "4" });
        var ticket = (await HeardAsync(lobbyHeard, frame => Id(frame) == BanCaWire.LobbyRoomInfo))["content"]!["tok"]!.GetValue<string>();
        var fillers = new List<GfClient>();
        for (var index = 0; index < 3; index++)
        {
            var filler = await host.SignUpAsync($"bancagw6{index + 1}", $"thanbac6{index + 1}");
            var fillerLobby = await host.ConnectAsync(Lobby(filler.Tokens.Signature));
            fillers.Add(fillerLobby);
            await RoomTicketAsync(fillerLobby, "4");
        }

        var popper = await host.SignUpAsync("bancagw64", "nohu64");
        await using var popperLobby = await host.ConnectAsync(Lobby(popper.Tokens.Signature));
        var popperTicket = await RoomTicketAsync(popperLobby, "4");
        var (session, god) = await MoveWorldToGoldenGodAsync(host, hunter.PlayerId);
        var (popperSession, popperGod) = await MoveWorldToGoldenGodAsync(host, popper.PlayerId);
        Assert.NotEqual(session.DeskId, popperSession.DeskId);
        Assert.Equal(2L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_desk WHERE game_id = {BanCaVersions.HaiThanGameId} AND room_kind = 4"));

        // The hunter sits at desk A: jpifn in 2001; the golden god along its path in 2002, no frog; 2034 once the host read the gods.
        await using var seat = await host.ConnectAsync(ticket);
        var heard = seat.Listen();
        await seat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        var joined = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameLogin))["content"]!;
        Assert.Equal((4L, """{"79":80000000,"39":10000000}"""), (joined["kind"]!.GetValue<long>(), joined["jpifn"]!.ToJsonString()));
        var board = (await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBoard))["content"]!["rd"]!["lf"]!.AsArray();
        var shown = board.Single(fish => fish!["fid"]!.GetValue<long>() == god.FishId)!;
        Assert.Equal(
            (79L, (long)god.Path, (long)god.DurationMs, "[]"),
            (shown["fkd"]!.GetValue<long>(), shown["ip"]!.GetValue<long>(), shown["dur"]!.GetValue<long>(), shown["pos"]!.ToJsonString()));
        Assert.DoesNotContain(board, fish => fish!["fkd"]!.GetValue<long>() == FishKinds.GoldenFrog);
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameGodJackpot && frame["content"]!["kind"]!.GetValue<long>() == 39);
        Assert.Equal(
            """{"requestId":2034,"content":{"kind":79,"am":10000000}}""",
            Plain(heard.First(frame => Id(frame) == BanCaWire.GameGodJackpot)));

        // The popper sits at desk B.
        await using var popperSeat = await host.ConnectAsync(popperTicket);
        var popperHeard = popperSeat.Listen();
        await popperSeat.SendAsync(BanCaWire.GameJoinDesk, new JsonObject { ["dId"] = "" });
        await HeardAsync(popperHeard, frame => Id(frame) == BanCaWire.GameBoard);

        // An item (ItemID 1, ×2): 2042 to the hunter's seat, then the wallet.
        draws.Plan(0);
        await seat.SendAsync(BanCaWire.GameFire, Shot(1, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(god.FishId, 1));
        var item = await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameBossAward);
        Assert.Equal("""{"requestId":2042,"content":[{"iid":1,"staId":0,"grw":2000}]}""", Plain(item));
        await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameWallet, skip: heard.TakeWhile(frame => !ReferenceEquals(frame, item)).Count(frame => Id(frame) == BanCaWire.GameWallet));
        Assert.Equal("5:1:2000", await host.Db.ScalarAsync<string>($"SELECT kind || ':' || ordinal || ':' || won FROM game.banca_award WHERE session_id = {session.Id}"));

        // The popper pops the golden jackpot at desk B: 2043 to it; the banner 79 at desk A and in the lobby; 2057 at desk A.
        draws.Plan(GoldenGod.ItemDraw - 1, 0);
        await popperSeat.SendAsync(BanCaWire.GameFire, Shot(1, 1_000));
        await popperSeat.SendAsync(BanCaWire.GameCatchFish, HitOn(popperGod.FishId, 1));
        var end = await HeardAsync(popperHeard, frame => Id(frame) == BanCaWire.GameBossEnd);
        var amount = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.banca_pop WHERE cause = 4 AND pot_kind = 79 AND session_id = {popperSession.Id}");
        Assert.True(amount >= 10_000_000, $"popped {amount}");
        Assert.Equal($$$"""{"requestId":2043,"content":{"w":true,"r":[{"staId":0,"wam":{{{amount}}}}]}}""", Plain(end));
        var notice = $$$"""{"typ":1,"data":["nohu64",{{{amount}}},79]}""";
        Assert.Equal(notice, Plain((await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameNotify))["content"]!.AsObject()));
        Assert.Equal(notice, Plain((await HeardAsync(lobbyHeard, frame => Id(frame) == BanCaWire.LobbyNotify))["content"]!.AsObject()));
        Assert.Equal("""{"requestId":2057,"content":{}}""", Plain(await HeardAsync(heard, frame => Id(frame) == BanCaWire.GameGoldenGodGone)));
        Assert.DoesNotContain(heard, frame => Id(frame) == BanCaWire.GameBossEnd);
        Assert.DoesNotContain(popperHeard, frame => Id(frame) == BanCaWire.GameGoldenGodGone);

        // Desk A's golden god is gone: a hit on it misses, whatever the draw.
        draws.Plan(0);
        await seat.SendAsync(BanCaWire.GameFire, Shot(2, 1_000));
        await seat.SendAsync(BanCaWire.GameCatchFish, HitOn(god.FishId, 2));
        await host.UntilAsync($"SELECT count(*) = 1 FROM game.banca_bullet WHERE session_id = {session.Id} AND bullet_id = 2 AND outcome IS NOT NULL");
        Assert.Equal("1|1", await host.Db.ScalarAsync<string>(
            $"SELECT (SELECT outcome FROM game.banca_bullet WHERE session_id = {session.Id} AND bullet_id = 2) || '|' || (SELECT count(*) FROM game.banca_award WHERE session_id = {session.Id})"));
        Assert.Single(heard, frame => Id(frame) == BanCaWire.GameBossAward);

        // Never a room jackpot's 2033 here; no frog's row; the history types the pop FORTUNE.
        Assert.DoesNotContain(heard.Concat(popperHeard), frame => Id(frame) == BanCaWire.GameJackpot);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_frog"));
        using var http = host.CreateClient();
        var page = JsonNode.Parse(await http.GetStringAsync(new Uri("/jackpothistory/fish?serviceId=ktf_1999&from=0&size=4&type=FORTUNE&betIds=&c=VND", UriKind.Relative), Ct))!;
        Assert.Equal(1L, page["total"]!.GetValue<long>());
        var row = page["data"]![0]!;
        Assert.Equal(("nohu64", 1_000L, amount, "FORTUNE"), (row["dn"]!.GetValue<string>(), row["betAmt"]!.GetValue<long>(), row["jpAmt"]!.GetValue<long>(), row["jpType"]!.GetValue<string>()));
        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri("/jackpothistory/fish?type=MAJOR&betIds=", UriKind.Relative), Ct));

        foreach (var filler in fillers)
        {
            await filler.DisposeAsync();
        }
    }

    /// <summary>
    /// The gods' virtual pops (step P4d; docs/cong/go88/HOP-DONG-BAN-CA.md §7): the silver god's board turned on by the admin's lever, the
    /// history asked by its type shows the crowd's virtual pops of it — names of room 4, typed MAJOR, never above its jackpot's ceiling —;
    /// the golden god's board as deployed (off), nothing of it.
    /// </summary>
    [Fact]
    public async Task A_gods_virtual_pops_show_typed_by_its_jackpot_while_its_board_is_on()
    {
        await using var host = await GenerationBHostAsync();

        // The crowd: names of room 4, made before the virtual history's first day.
        var crowd = new Dictionary<long, string>();
        for (var index = 0; crowd.Count < 2; index++)
        {
            Assert.True(index < 40, "no crowd name of room 4");
            var made = await host.SignUpAsync($"bancath{index:D2}", $"thantai{index:D2}");
            if (BanCaCrowd.RoomOf(made.PlayerId) == RoomKind.Frog)
            {
                crowd[made.PlayerId] = $"thantai{index:D2}";
            }
        }

        await using (var made = host.Db.Admin.CreateCommand(
            $"UPDATE identity.player SET kind = 3, created_at = '2026-11-07T00:00:00+07:00' WHERE id IN ({string.Join(',', crowd.Keys)})"))
        {
            Assert.Equal(crowd.Count, await made.ExecuteNonQueryAsync(Ct));
        }

        await using (var office = Npgsql.NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(host.Db.AppConnectionString)))
        await using (var lever = office.CreateCommand("SELECT game.admin_set_banca_virtual_board(2400::smallint, 4::smallint, 39::smallint, true, 'tests')"))
        {
            Assert.Equal(true, await lever.ExecuteScalarAsync(Ct));
        }

        using var http = host.CreateClient();
        var page = JsonNode.Parse(await http.GetStringAsync(new Uri("/jackpothistory/fish?serviceId=ktf_1999&from=0&size=20&type=MAJOR&betIds=&c=VND", UriKind.Relative), Ct))!;
        var rows = page["data"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.NotEmpty(rows);
        Assert.True(page["total"]!.GetValue<long>() >= rows.Count, page.ToJsonString());
        Assert.All(rows, row =>
        {
            Assert.Equal(["time", "dn", "betAmt", "jpAmt", "jpType"], row.Select(field => field.Key));
            Assert.Equal("MAJOR", row["jpType"]!.GetValue<string>());
            Assert.Contains(row["dn"]!.GetValue<string>(), crowd.Values);
            Assert.InRange(row["jpAmt"]!.GetValue<long>(), 2_000_000L, 10_000_000L);
        });
        var times = rows.Select(row => row["time"]!.GetValue<long>()).ToList();
        Assert.Equal(times.OrderDescending(), times);

        // All three asked: the silver god's the same; the golden god's board off, none of it.
        var all = JsonNode.Parse(await http.GetStringAsync(new Uri("/jackpothistory/fish?serviceId=ktf_1999&from=0&size=20&type=GRAND-MAJOR-FORTUNE&betIds=&c=VND", UriKind.Relative), Ct))!;
        Assert.Equal(page["total"]!.GetValue<long>(), all["total"]!.GetValue<long>());
        Assert.All(all["data"]!.AsArray(), row => Assert.Equal("MAJOR", row!["jpType"]!.GetValue<string>()));
        Assert.Equal("""{"total":0,"data":[]}""", await http.GetStringAsync(new Uri("/jackpothistory/fish?type=FORTUNE&betIds=", UriKind.Relative), Ct));
    }

    /// <summary>
    /// The player's desk (Hải Thần's room 4) moved — as the owner, its guard off — so that now is 2 s into its first golden god's visit; the
    /// desk is opened on the host by the first 3001, which reads the moved row.
    /// </summary>
    private static async Task<(BanCaSessionRow Session, GodVisit God)> MoveWorldToGoldenGodAsync(BanCaHost host, long playerId)
    {
        var store = host.Services.GetRequiredService<BanCaSessionStore>();
        var session = (await store.FindOpenAsync(playerId, Ct))!;
        var desk = (await store.ReadDeskAsync(session.DeskId, Ct))!;
        Assert.Equal((BanCaVersions.HaiThanGameId, RoomKind.Frog), (desk.GameId, desk.Room));
        var world = BanCaHaiThanRules.Rules.WorldOf(desk.Seed, RoomKind.Frog);
        var god = Enumerable.Range(0, 40).Select(index => world.Phase(index * 2).God).First(visit => visit is { Golden: true })!;
        await ReplicaAsync(host, $"UPDATE game.banca_desk SET world_started_at = to_timestamp({Now() - (god.AtMs + 2_000)} / 1000.0) WHERE id = {desk.Id}");
        return (session, god);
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

    /// <summary>
    /// A generation-B portal's host (go88's) on a fresh database; Hải Thần's switch (closed by V590) opened as an operator would; the
    /// money's draws scripted when given.
    /// </summary>
    private async Task<BanCaHost> GenerationBHostAsync(bool open = true, IRandomSource? draws = null)
    {
        var host = new BanCaHost(await fixture.CreateDatabaseAsync(), Grant, null, null, null) { PortalName = "go88", Draws = draws };
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BanCaVersions.HaiThanGameId, open: true, "the tests", "open for the tests", Ct));
        }

        return host;
    }
}
