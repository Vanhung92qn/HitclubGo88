using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa.HaiThan;
using Games.Plinko;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// The jackpots of the Plinko and Bắn Cá tiles on the real database, through the generation-B minigame socket as JSON (the owner,
/// 2026-12-29: the first stood at 0, the second at the client's own number). Plinko's tile has three labels, filled from the rows of the client's
/// gid 270 in the lobby's 10000 (docs/cong/go88/HOP-DONG-PLINKO.md §13.2): the pools of its levels 1,000, 5,000 and 10,000 — a row of any other the client
/// drops —, only while 608's switch is open. Bắn Cá's tile reads one key of <c>JsKt</c>: the largest jackpot of 2400, while it is open
/// (docs/cong/go88/HOP-DONG-BAN-CA.md §2.2).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_tells_plinko_s_three_pools_and_the_fish_s_largest_only_while_their_games_are_open()
    {
        await using var host = await GenerationBHostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        var board = host.Services.GetRequiredService<SlotBoard>();
        var closed = await board.ReadAsync(Ct);
        Assert.DoesNotContain(closed.Others, row => row.GameId == PlinkoGame.ClientGid);
        Assert.DoesNotContain(closed.Keyed, row => row.TileId == SimmsJsonLobbyJackpotRows.FishTile);

        Assert.NotNull(await switches.SetAsync(PlinkoGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("genbpklobby01", "genbpkshow1");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");

        // No spin yet: each pool at its seed, 5,000 balls of its level (V890); the pools of 100 and 500 are not the lobby's.
        Assert.Equal(
            """[5,{"cmd":10000,"Js":[{"J":5000000,"aid":1,"b":1000,"gid":270},{"J":25000000,"aid":1,"b":5000,"gid":270},{"J":50000000,"aid":1,"b":10000,"gid":270}]}]""",
            await ReceiveLobbyRowsAsync(mini));

        // The fish opened: told in a 10000 of its own, after the rows', with the largest of its three jackpots.
        var largest = await host.Db.ScalarAsync<long>($"SELECT max(seed) FROM game.banca_jackpot WHERE game_id = {BanCaHaiThanRules.GameId}");
        Assert.True(largest > await host.Db.ScalarAsync<long>($"SELECT min(seed) FROM game.banca_jackpot WHERE game_id = {BanCaHaiThanRules.GameId}"));
        Assert.NotNull(await switches.SetAsync(BanCaHaiThanRules.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Contains("\"gid\":270", await ReceiveLobbyJackpotsAsync(mini), StringComparison.Ordinal);
        var keyed = JsonNode.Parse(await ReceiveLobbyJackpotsAsync(mini))![1]!;
        Assert.Empty(keyed["Js"]!.AsArray());
        var amount = largest.ToString(CultureInfo.InvariantCulture);
        Assert.Contains($$"""ktf_1999":{"TPDD1999_JP_GRAND":{{amount}}}""", keyed["JsKt"]!.GetValue<string>(), StringComparison.Ordinal);

        // Both closed again: neither is told.
        Assert.NotNull(await switches.SetAsync(PlinkoGame.GameId, open: false, "the tests", "closed for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(BanCaHaiThanRules.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        var after = await board.ReadAsync(Ct);
        Assert.DoesNotContain(after.Others, row => row.GameId == PlinkoGame.ClientGid);
        Assert.DoesNotContain(after.Keyed, row => row.TileId == SimmsJsonLobbyJackpotRows.FishTile);
    }
}
