using Games.XocDia;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Xóc Đĩa tile on the real database, through the generation-B minigame socket as JSON. Its row of the lobby's 10000 is
/// <c>{gid:9, b:0, aid:1, J, lRs}</c> (LobbySoiCauManager.ts:49-61 reads <c>gid</c> and <c>lRs</c>, :119-135 each mark's parity), both the
/// Phoenix room's (room 9; the owner, 2026-12-26): <c>J</c> "Hũ Phụng"'s pool while it runs, <c>lRs</c> the white counts (<c>rt</c>) of its
/// settled rounds alone, oldest first, the newest ten — not a voided round, not another room's, not the classic game's —, and only while
/// 2009's switch is open.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_tells_xoc_dia_s_tile_hu_phung_and_the_white_counts_of_phung_s_settled_rounds_alone()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:2009:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        // Laid while 2009 is closed (V585), so its driver opens nothing beside them; once open, its rounds are open ones, never settled here.
        // Phụng: eleven settled rounds, laid newest first, and a voided one after them. The table of 100, Long (the road's before 26/12) and
        // Xóc Đĩa 9 (Sunwin's): settled ones.
        int[] whites = [4, 0, 1, 2, 3, 4, 3, 2, 1, 0, 1];
        var phoenix = string.Join(
            ", ", whites.Select((count, at) => $"(2009, 9, {at + 1}, 3, {Coins(count)})").Reverse());
        await LayXocDiaRoundsAsync(
            host,
            $"{phoenix}, (2009, 9, 12, 4, {Coins(0)}), (2009, 0, 1, 3, {Coins(3)}), (2009, 6, 2, 3, {Coins(3)}), (9, 0, 1, 3, {Coins(3)})",
            rounds: 15);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(
            (short)XocDiaVariants.SevenGatesGameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("genbxdlobby01", "genbxdshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        // The jackpots' answer: 2009's row alone (no slot, Trên Dưới, Tài Xỉu jackpot or MD5 is open), J the pool — its seed, no round of
        // Phụng having closed since — and Phụng's ten newest settled rounds, oldest first, as their white counts: rounds 2 to 11.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(
            """[5,{"cmd":10000,"Js":[{"J":50000000,"aid":1,"b":0,"gid":9,"lRs":[0,1,2,3,4,3,2,1,0,1]}]}]""",
            await ReceiveLobbyRowsAsync(mini));
        Assert.Equal("0,1,2,3,4,3,2,1,0,1", string.Join(',', whites[^SimmsJsonLobbyJackpotRows.ResultsShown..]));
    }

    /// <summary>The four coins of a round with <paramref name="whites"/> of them white (1), the rest red (0): <c>c1, c2, c3, c4</c>.</summary>
    private static string Coins(int whites) => string.Join(", ", Enumerable.Range(0, 4).Select(at => at < whites ? "1" : "0"));

    /// <summary>
    /// Xóc Đĩa rounds laid as they ended, each (game, room, number, status, four coins), by the owner: the store writes a round only from its
    /// open. Their times, freeze, settlement or void as the status has them; their commitment the CHECK's (V023).
    /// </summary>
    private static async Task LayXocDiaRoundsAsync(GameHostOverDatabase host, string values, int rounds)
    {
        await using var command = host.Db.Admin.CreateCommand(
            $"""
            INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           closed_at, settled_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
            SELECT g.game_id, g.room, g.gn, g.status, 100,
                   t, t + interval '3 seconds', t + interval '23 seconds', t + interval '23.25 seconds', t + interval '23.5 seconds', t + interval '31 seconds',
                   CASE WHEN g.status <> 1 THEN t + interval '23 seconds' END,
                   CASE WHEN g.status = 3 THEN t + interval '23.5 seconds' END,
                   CASE WHEN g.status = 4 THEN t + interval '24 seconds' END,
                   g.c1, g.c2, g.c3, g.c4, k, md5(g.c1::text || '-' || g.c2::text || '-' || g.c3::text || '-' || g.c4::text || '|' || k)
              FROM (VALUES {values}) AS g(game_id, room, gn, status, c1, c2, c3, c4),
                   (SELECT now() - interval '1 hour' AS t, 'abcdefghij0123456789ABCDEFGHIJKL' AS k) AS fixed
            """);
        Assert.Equal(rounds, await command.ExecuteNonQueryAsync(Ct));
    }
}
