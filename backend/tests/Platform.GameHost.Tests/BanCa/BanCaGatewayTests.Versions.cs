using System.Text.Json.Nodes;
using Games.BanCa;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
