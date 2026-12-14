using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 step 6 on the real database (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4; HOP-DONG-MINI-SLOT.md §3.3, HOP-DONG-TREN-DUOI.md §6.2,
/// HOP-DONG-TAI-XIU.md §1): the generation-B lobby's 10000, the only way its icons and its jackpot table hear of a jackpot. Every row names
/// its client's gid — JackpotContent.ts:39-50 reads <c>Js[e].gid.toString()</c> unguarded —: the mini slots' (2202 as 202), Trên Dưới's three
/// stakes, and Tài Xỉu's while its jackpot runs, its pool as the game has told it and the totals of its settled rounds only (lead,
/// 2026-12-14: a closed round's dice are still shaking in the window).
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The lobby's rows of the mini slots at their seeds (V571, as Sunwin's), 199 then 2202 under 202.</summary>
    private const string GenerationBSlotRows =
        """{"J":500000,"aid":1,"b":100,"gid":199},{"J":5000000,"aid":1,"b":1000,"gid":199},{"J":50000000,"aid":1,"b":10000,"gid":199},"""
        + """{"J":500000,"aid":1,"b":100,"gid":202},{"J":5000000,"aid":1,"b":1000,"gid":202},{"J":50000000,"aid":1,"b":10000,"gid":202}""";

    /// <summary>Trên Dưới's rows at their seeds: the three stakes Sunwin's icon shows, 1K, 10K and 100K, of its five (<see cref="Jars"/>).</summary>
    private const string GenerationBTrenDuoiRows =
        """{"J":20000,"aid":1,"b":1000,"gid":206},{"J":200000,"aid":1,"b":10000,"gid":206},{"J":2000000,"aid":1,"b":100000,"gid":206}""";

    [Fact]
    public async Task A_generation_b_lobby_is_told_the_mini_slots_under_202_and_tren_duoi_s_three_stakes_and_no_tai_xiu_while_its_jackpot_is_off()
    {
        await using var host = await GenerationBHostAsync();
        await OpenGenerationBSlotsAsync(host);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        // Tài Xỉu's game is open and has its pool: only its jackpot switch, off, keeps its row out.
        await OpenTaiXiuRoundAsync(host);
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {TaiXiuClassicGame.GameId}"));
        var player = await host.SignUpAsync("genblobby01", "genblobbyshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        // WMH:118-137: the lobby subscribes; every row under its client's gid, never 2202, never 100.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBSlotRows}},{{GenerationBTrenDuoiRows}}]}]""", await ReceiveTextAsync(mini));
        // C8: Tài Xỉu's round is open — the icon's 1016 and its money follow the jackpots' answer (HOP-DONG-TAI-XIU.md §3.9).
        await IconFollowsAsync(mini, 0, 0);
        await LiveIconsUnderMaintenanceAsync(mini);

        // Trên Dưới closed: its rows go, the slots' stay — told at the pump's next reading.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TrenDuoiOptions.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBSlotRows}}]}]""", await ReceiveTextAsync(mini));
    }

    [Fact]
    public async Task A_generation_b_lobby_tells_tai_xiu_s_jackpot_as_the_game_told_it_and_the_totals_of_its_settled_rounds_only()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:100:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("genblobby02", "genblobbyshow2");
        var xiu = await host.SignUpAsync("genblobby03", "genblobbyshow3");
        var watcher = await host.SignUpAsync("genblobby04", "genblobbyshow4");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var lobby = await GenerationBMiniAsync(host, watcher);

        // No game but Tài Xỉu's is open: its row alone, the pool at its seed (V577), no round settled yet.
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal("""[5,{"cmd":10000,"Js":[{"J":50000000,"aid":1,"b":0,"gid":100,"lRs":[]}]}]""", await ReceiveTextAsync(lobby));
        // C8: the icon follows the round as well — its frames come between the jackpots' from now on.
        await IconFollowsAsync(lobby, 0, 0);
        await LiveIconsUnderMaintenanceAsync(lobby);

        // C4b's round: 20,000 matched a side, 400 into the pool, an ask on Tài ⇒ 6-6-6 and 50,000,400 popped.
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));
        Assert.True((await new TaiXiuClassicJackpotAsker(host.Db.App).AskAsync(TaiXiuClassicGame.GameId, TaiXiuClassicWire.Tai, "the tests", null, Ct)).Stands);

        var world = new TaiXiuWorld(host.Db);
        var playing = PlayOutAsync(host, round);
        using (var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            closing.CancelAfter(TimeSpan.FromSeconds(15));
            while ((await world.Store.ReadRoundAsync(round.Id, closing.Token))!.Status == RoundStatus.Open)
            {
                await Task.Delay(20, closing.Token);
            }
        }

        // Closed, not settled: the pump's next reading shows what popped — never the seed the close left — and the round's 18 is in no
        // total yet: the window is still shaking its dice (HOP-DONG-TAI-XIU.md §1, §4).
        host.Clock.Advance(SlotBoard.Every);
        var told = await ReceiveBesideTheIconAsync(lobby);
        Assert.True(
            (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status == RoundStatus.Closed,
            "The round was settled before the lobby was told (the machine stalled for seconds): nothing was shown. Run it again.");
        Assert.Equal("""[5,{"cmd":10000,"Js":[{"J":50000400,"aid":1,"b":0,"gid":100,"lRs":[]}]}]""", told);

        // Settled: the pool back at its seed, and the round's total, oldest first.
        Assert.Equal(RoundStatus.Settled, (await playing).Status);
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal("""[5,{"cmd":10000,"Js":[{"J":50000000,"aid":1,"b":0,"gid":100,"lRs":[18]}]}]""", await ReceiveBesideTheIconAsync(lobby));
        Assert.Equal(18, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice!.Value.Total);

        // A reading that moves nothing is no new version: the totals are compared one by one (LobbyJackpotShown), so the lobby is not
        // told the same rows at every tick.
        var board = host.Services.GetRequiredService<SlotBoard>();
        var read = await board.ReadAsync(Ct);
        Assert.Equal(read.Version, (await board.ReadAsync(Ct)).Version);
        Assert.Equal("18", string.Join(',', Assert.Single(read.Others).Results!));
    }
}
