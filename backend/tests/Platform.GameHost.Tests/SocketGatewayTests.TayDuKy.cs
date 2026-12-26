using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tây Du Ký on the real database (docs/cong/go88/HOP-DONG-SLOT-LON.md §4): a host of a generation-B portal plays the gid 218 its client
/// sends on the 606 machine — the row the store writes says so — and tells every frame of it under 218, in the shape THAT scene reads,
/// which is not Thần Tài's: 1300 carries <c>Js</c>, three rows, for its room picker reads them unchecked (AVGChooseRooms.ts:36-44); every
/// spin carries <c>b</c>, the line stake, for the scene counts its free spins down by it (AVGController.ts:407); nothing is ever told in
/// <c>lss</c> or <c>lsp</c>, the scene having no X2; and a round of gifts holds three items, each worth its own id in line stakes. Closed
/// as its migration brings it, its spin is still answered: it is told why not.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short TayDuKy = SlotMachines.TayDuKyGid;

    private const string EveryTayDuKyLine = "[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]";

    // Grids of its symbols (Jackpot 2, Circlet 3 … Peach 6, Lotus 7, Ace 8, King 9, Jack 11, Ten 12, Bonus 13, Free 14), reel by reel from
    // the bottom row. The rows above and below the middle hold one symbol per reel, so no line through them runs on.
    private static readonly short[] TayDuKyKings = [6, 7, 8, 6, 7, 9, 9, 9, 9, 9, 6, 7, 8, 6, 7];
    private static readonly short[] TayDuKyBlank = [6, 7, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];
    private static readonly short[] TayDuKyFrees = [6, 7, 8, 14, 7, 6, 7, 14, 6, 7, 6, 7, 8, 6, 14];
    private static readonly short[] TayDuKyGifts = [13, 7, 8, 13, 7, 6, 7, 13, 6, 7, 6, 7, 8, 6, 13];

    /// <summary>606's three pools at their seeds (V870, 10,000 line stakes): the three numbers its lobby tile prints, as 1304 tells them.</summary>
    private const string TayDuKyJackpots = """[{"J":1000000,"aid":1,"b":100},{"J":10000000,"aid":1,"b":1000},{"J":100000000,"aid":1,"b":10000}]""";

    [Fact]
    public async Task A_generation_b_tay_du_ky_218_plays_606_and_its_1300_carries_its_three_jackpots()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        var player = await host.SignUpAsync("genbtdk1", "genbtdkshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        // Closed as V870 brings it: 1300 is answered all the same, with a free-spins row for every stake, lss an ARRAY (the scene indexes
        // it without checking it, AVGController.ts:407) and Js, which the scene hands straight to its room picker (:379).
        await SendTextAsync(mini, TayDuKySubscribe);
        Assert.Equal(
            $$"""[5,{"cmd":1300,"gid":218,"lss":[],"fss":[{"b":100,"fs":0,"ls":[]},{"b":1000,"fs":0,"ls":[]},{"b":10000,"fs":0,"ls":[]}],"Js":{{TayDuKyJackpots}}}]""",
            await GenerationBSlotAnswerAsync(mini));

        // Its spin and its trial are told why not, under 218 (AVGController.ts:386-392); nothing written.
        await SendTextAsync(mini, TayDuKySpin(100, EveryTayDuKyLine));
        Assert.Equal($$"""[5,{"cmd":1302,"gid":218,"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await GenerationBSlotAnswerAsync(mini)));
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySpin(10_000, EveryTayDuKyLine, trial: true));
        Assert.Equal($$"""[5,{"cmd":1307,"gid":218,"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await GenerationBSlotAnswerAsync(mini)));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // Open: five Kings on the MIDDLE row are lid 0 of this client's table (its line 1, where Avenger's is the top row), 150 line
        // stakes. A big win (≥ 100 line stakes, no pop), its row's id as sid, b the line stake, and never an lsp: the scene has no X2.
        await OpenTayDuKyAsync(host);
        await SlotOrderAsync(host, player.PlayerId, TayDuKy, TayDuKyKings);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySpin(100, EveryTayDuKyLine));
        var spun = await GenerationBSlotAnswerAsync(mini);
        var (id, game, won) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(TayDuKy, game);
        Assert.Equal(15_000, won);
        Assert.Equal(
            $$"""[5,{"cmd":1302,"gid":218,"sbs":[6,7,8,6,7,9,9,9,9,9,6,7,8,6,7],"wls":[{"lid":0}],"mX":15000,"fss":0,"iJ":false,"bw":true,"hFS":false,"hMG":false,"b":100,"sid":{{id.ToString(CultureInfo.InvariantCulture)}}}]""",
            spun);
        Assert.Equal(Grant - 2_000 + 15_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // A losing spin: nothing paid, no line, no screen opened, and b told all the same.
        await SlotOrderAsync(host, player.PlayerId, TayDuKy, TayDuKyBlank);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySpin(1_000, EveryTayDuKyLine));
        var lost = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
        Assert.Equal(
            (1302L, 218L, 0L, 1_000L, false, false, false, false),
            (lost["cmd"]!.GetValue<long>(), lost["gid"]!.GetValue<long>(), lost["mX"]!.GetValue<long>(), lost["b"]!.GetValue<long>(),
                lost["iJ"]!.GetValue<bool>(), lost["bw"]!.GetValue<bool>(), lost["hFS"]!.GetValue<bool>(), lost["hMG"]!.GetValue<bool>()));
        Assert.Empty(lost["wls"]!.AsArray());
        Assert.False(lost.ContainsKey("lsp"));
        Assert.False(lost.ContainsKey("mgs"));
        Assert.Equal(Grant - 2_000 + 15_000 - 20_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The lobby's icons read 218, never 606 (MiniGameData.ts:110-135): its tile's three jackpot numbers come from here.
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var lobby = await ReceiveLobbyFrameAsync(mini);
        Assert.DoesNotContain("606", lobby, StringComparison.Ordinal);
        Assert.Equal(3, JsonNode.Parse(lobby)![1]!["Js"]!.AsArray().Count(row => row!["gid"]!.GetValue<long>() == 218));
    }

    [Fact]
    public async Task A_generation_b_tay_du_ky_tells_a_round_of_three_gifts_and_its_free_spins_as_its_scene_reads_them()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await OpenTayDuKyAsync(host);
        var player = await host.SignUpAsync("genbtdk2", "genbtdkshow2");
        using var mini = await GenerationBMiniAsync(host, player);

        // Four bonus symbols anywhere open the round of gifts (trang3, "nhiều hơn 3 con"). The scene prints each gift as its b2 × b and
        // its board as m (AVGMinigameController.ts:58-70, 105-110), so the round never doubles: rate 1, and m the three gifts' prices at
        // the line stake. It opens three and closes the round (:84-89): every round holds exactly three.
        await SlotOrderAsync(host, player.PlayerId, TayDuKy, TayDuKyGifts);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySpin(100, EveryTayDuKyLine));
        var opened = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
        Assert.True(opened["hMG"]!.GetValue<bool>());
        var round = opened["MG"]!;
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        Assert.Equal("2,4,8,16,32", string.Join(',', stg.Keys.Order()));
        Assert.All(stg, item => Assert.Equal(item.Key, item.Value));
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.Equal(3, items.Length);
        Assert.All(items, item => Assert.Contains(item, stg.Keys));
        Assert.Equal(1, round["rate"]!.GetValue<long>());
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(items.Sum() * 100, m);

        // "tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" (trang3): three gifts of 32 are 96 line stakes, under the 20 lines' bet
        // five times over. The round is the whole of the spin's pay here: no line of this grid runs on.
        Assert.InRange(m, 6 * 100, 5 * 20 * 100);
        Assert.Equal(m, opened["mX"]!.GetValue<long>());
        Assert.Equal(0L, opened["fss"]!.GetValue<long>());
        Assert.False(opened.ContainsKey("lsp"));
        Assert.Equal(m, await host.Db.ScalarAsync<long>($"SELECT bonus_won FROM game.slot_spin WHERE player_id = {player.PlayerId}"));

        // Three Free symbols anywhere award 5 free spins (trang4: 5, 6, 7 — not Avenger's 5, 10, 20). hFS plays their screen, fss counts
        // them down, and 1300 then tells the stake's row.
        await SlotOrderAsync(host, player.PlayerId, TayDuKy, TayDuKyFrees);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySpin(100, EveryTayDuKyLine));
        var free = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
        Assert.Equal((0L, 5L, true, false), (free["mX"]!.GetValue<long>(), free["fss"]!.GetValue<long>(), free["hFS"]!.GetValue<bool>(), free["hMG"]!.GetValue<bool>()));

        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, TayDuKySubscribe);
        var again = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
        Assert.Equal(
            """[{"b":100,"fs":5,"ls":[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]},{"b":1000,"fs":0,"ls":[]},{"b":10000,"fs":0,"ls":[]}]""",
            again["fss"]!.ToJsonString());
        Assert.Equal("[]", again["lss"]!.ToJsonString());
        Assert.Equal(3, again["Js"]!.AsArray().Count);
    }

    /// <summary>1300 as SlotRequestHandle.ts:20-26 sends it, the scene's own gid.</summary>
    private const string TayDuKySubscribe = """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":218}]""";

    /// <summary>A spin of Tây Du Ký as SlotRequestHandle.ts:34-46 sends it (the trial's under 1307, :67-79, always at 10,000 on 20 lines).</summary>
    private static string TayDuKySpin(long stake, string lines, bool trial = false) =>
        $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":{{(trial ? 1307 : 1302)}},"aid":1,"b":{{stake}},"gid":218,"ls":{{lines}}}]""";

    private static async Task OpenTayDuKyAsync(GameHostOverDatabase host)
    {
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TayDuKy, open: true, "the tests", "open for the tests", Ct));
        await Task.Delay(SlotBoard.Every + SlotBoard.Every, Ct);
    }
}
