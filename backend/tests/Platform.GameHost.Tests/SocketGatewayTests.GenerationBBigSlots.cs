using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B Thần Tài on the real database (docs/cong/go88/HOP-DONG-SLOT-LON.md §3; THIET-KE-SLOT-LON.md steps 1–3): a host of a
/// generation-B portal plays the gid 204 its client sends on the WildPops machine, 2204 — the row the store writes says so — and tells
/// every frame of it under 204, in the shape that client reads: 1300 with a free spins row for every stake and then the jackpots, a spin
/// with its lines by id and the screens it opens, a pop's sum in 1310 before its spin, a bonus round ending on −1, X2's pick, and its
/// stop answered on every way out. Closed, it is still answered: its spin is told why not. The games of that client with no wire yet are
/// paused, never left to turn; and Sunwin's host serves no 2204. Tây Du Ký, the other generation-B big slot, is in
/// SocketGatewayTests.TayDuKy.cs.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short ThanTaiWildPops = SlotMachines.ThanTaiWildPopsGid;

    private const string EveryThanTaiLine = "[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24]";

    private const string ThanTaiTenLinesText = "[0,1,2,3,4,5,6,7,8,9]";

    // Grids of Thần Tài's symbols (Wild 0 … Ace 5, King 6, Queen 7, Jack 8, Scatter 9, Lucky Cat 10), reel by reel: five Aces on the
    // middle row, nothing, three scatters, three lucky cats.
    private static readonly short[] ThanTaiAces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];
    private static readonly short[] ThanTaiBlank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];
    private static readonly short[] ThanTaiScatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];
    private static readonly short[] ThanTaiCats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    /// <summary>2204's three pools at their seeds (V608), as 1304 tells them to this client: by stake, no gid on a row.</summary>
    private const string WildPopsJackpots = """[5,{"cmd":1304,"gid":204,"Js":[{"J":500000,"aid":1,"b":100},{"J":5000000,"aid":1,"b":1000},{"J":50000000,"aid":1,"b":10000}]}]""";

    [Fact]
    public async Task A_generation_b_than_tai_204_plays_2204_answers_closed_then_open_and_its_1300_comes_with_its_jackpots()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        var player = await host.SignUpAsync("genbtt01", "genbttshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        // Closed as V608 brings it: 1300 is answered (ThanTaiController.ts:286), every stake's row with none left, and then the jackpots,
        // which this client reads from 1304 alone (:411-413) and its stake button waits for (:564).
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":204}]""");
        Assert.Equal(
            """[5,{"cmd":1300,"gid":204,"lss":[],"fss":[{"b":100,"fs":0,"ls":[]},{"b":1000,"fs":0,"ls":[]},{"b":10000,"fs":0,"ls":[]}]}]""",
            await ReceiveTextAsync(mini));
        Assert.Equal(WildPopsJackpots, await ReceiveTextAsync(mini));

        // Its spin and its trial are told why not, under 204 (ThanTaiController.ts:416-423); nothing written.
        await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
        Assert.Equal($$"""[5,{"cmd":1302,"gid":204,"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await GenerationBSlotAnswerAsync(mini)));
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsSpin(10_000, EveryThanTaiLine, trial: true));
        Assert.Equal($$"""[5,{"cmd":1307,"gid":204,"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await GenerationBSlotAnswerAsync(mini)));

        // Bóng Đá and Mèo Tài Lộc have no wire: their spins are told the game is paused, in the refusal each reads
        // (SFController.ts:347-354, SlotCandyController.ts:568-576), rather than left to turn. Tây Du Ký (218) is served now
        // (SocketGatewayTests.TayDuKy.cs).
        foreach (var (command, gid) in new[] { (1302, 205), (1302, 224), (1307, 224) })
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await SendTextAsync(mini, $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":{{command}},"aid":1,"b":100,"gid":{{gid}},"ls":[0]}]""");
            Assert.Equal($$"""[5,{"cmd":{{command}},"gid":{{gid}},"mgs":"{{SlotMessages.Maintenance}}"}]""", Unescape(await GenerationBSlotAnswerAsync(mini)));
        }

        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // Open: five Aces on the middle row are lid 0 of this client's table, 150 line stakes; a big win (≥ 100 line stakes, no pop) that
        // may be gambled, the row's id told as sid.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThanTaiWildPops, open: true, "the tests", "open for the tests", Ct));
        await Task.Delay(SlotBoard.Every + SlotBoard.Every, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, ThanTaiAces);
        await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
        var spun = await GenerationBSlotAnswerAsync(mini);
        var (id, game, won) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(ThanTaiWildPops, game);
        Assert.Equal(15_000, won);
        Assert.Equal(
            $$"""[5,{"cmd":1302,"gid":204,"sbs":[7,6,8,8,8,5,5,5,5,5,7,6,8,8,8],"wls":[{"lid":0}],"mX":15000,"fss":0,"iJ":false,"bw":true,"hFS":false,"hMG":false,"lsp":{"ex2":true,"m":15000},"sid":{{id.ToString(CultureInfo.InvariantCulture)}}}]""",
            spun);
        Assert.Equal(Grant - 2_500 + 15_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The lobby's icons read 204, never 2204 (MiniGameData.ts:110-135).
        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var lobby = await ReceiveLobbyFrameAsync(mini);
        Assert.DoesNotContain("2204", lobby, StringComparison.Ordinal);
        var rows = JsonNode.Parse(lobby)![1]!["Js"]!.AsArray().Where(row => row!["gid"]!.GetValue<long>() == 204).ToList();
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public async Task A_generation_b_than_tai_tells_x2_free_spins_and_a_bonus_round_ending_on_minus_one_as_its_client_reads_them()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("genbtt02", "genbttshow2");
        using var mini = await GenerationBMiniAsync(host, player);

        // X2: a pick answers iid and crd under 204 (X2Controller.ts:85-126); the gamble that plays is reopened by 1300 (ThanTaiController.ts:389).
        long credit = 0;
        for (var attempt = 0; attempt < 20 && credit == 0; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
            await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, ThanTaiAces);
            await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
            var win = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!;
            Assert.Equal(15_000, win["mX"]!.GetValue<long>());
            await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1306,"aid":1,"gid":204}]""");
            var pick = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
            Assert.Equal("cmd,gid,iid,crd", string.Join(',', pick.Select(field => field.Key)));
            Assert.Equal((1306L, 204L), (pick["cmd"]!.GetValue<long>(), pick["gid"]!.GetValue<long>()));
            if (pick["iid"]!.GetValue<long>() == 0)
            {
                credit = pick["crd"]!.GetValue<long>();
                Assert.Equal(15_000 * 198 / 100, credit);
            }
        }

        Assert.NotEqual(0, credit);
        Assert.Equal($$"""[{"m":{{credit}},"ex2":true,"gs":true}]""", (await WildPopsSubscribeAsync(mini))["lss"]!.ToJsonString());

        // Three scatters on ten lines: no money, free spins at the stake (hFS plays their screen, fss counts them, ThanTaiController.ts:649, 684-706).
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, ThanTaiScatters);
        await SendTextAsync(mini, WildPopsSpin(100, ThanTaiTenLinesText));
        var scattered = await GenerationBSlotAnswerAsync(mini);
        var (scatterId, _, _) = await SpinRowAsync(host, player.PlayerId);
        Assert.Equal(
            $$"""[5,{"cmd":1302,"gid":204,"sbs":[7,6,8,9,8,7,6,8,8,8,7,6,9,8,9],"wls":[],"mX":0,"fss":3,"iJ":false,"bw":false,"hFS":true,"hMG":false,"sid":{{scatterId.ToString(CultureInfo.InvariantCulture)}}}]""",
            scattered);

        // 1300 names each stake by its row's place: the ten lines' free spins on the first row, none on the others (ThanTaiController.ts:391-398).
        Assert.Equal(
            """[{"b":100,"fs":3,"ls":[0,1,2,3,4,5,6,7,8,9]},{"b":1000,"fs":0,"ls":[]},{"b":10000,"fs":0,"ls":[]}]""",
            (await WildPopsSubscribeAsync(mini))["fss"]!.ToJsonString());

        // A free spin opening the bonus round: its items end on −1, never on the machine's lamp 0 (MinigameController.ts:84-85), and the
        // client's sum of them is the round's money (b2 × the total bet × rate, :106-109, 215-230): ten lines of 100.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, ThanTaiCats);
        await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
        var bonus = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!;
        Assert.Equal((2L, false, true), (bonus["fss"]!.GetValue<long>(), bonus["hFS"]!.GetValue<bool>(), bonus["hMG"]!.GetValue<bool>()));
        var round = bonus["MG"]!;
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        Assert.Equal("-1,1,2,3,4,5", string.Join(',', stg.Keys.Order()));
        Assert.Equal(0, stg[-1]);
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.Equal(-1, items[^1]);
        Assert.DoesNotContain(0L, items);
        Assert.Single(items, item => item == -1);
        var rate = round["rate"]!.GetValue<long>();
        Assert.InRange(rate, 1, 3);
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(items.Sum(item => stg[item]) * 1_000 * rate, m);
        Assert.Equal(m, bonus["mX"]!.GetValue<long>());
        Assert.Equal(m >= 100 * 100, bonus["bw"]!.GetValue<bool>());
        Assert.Equal(m, bonus["lsp"]!["m"]!.GetValue<long>());
        Assert.Null(bonus["mgs"]);
    }

    [Fact]
    public async Task A_generation_b_than_tai_pop_tells_its_pool_in_1310_before_its_1302_and_its_balance_after_its_commit()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await host.StartBusAsync();
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("genbtt05", "genbttshow5");
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        using var mini = await GenerationBMiniAsync(host, player);
        await using var consumer = await host.StartLedgerConsumerAsync();

        // An admin's pop order (game.slot_force with no grid): the next spin, at 1,000, takes its pool.
        await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, null);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsSpin(1_000, EveryThanTaiLine));

        // 1310 first, J the pool the row took (ThanTaiController.ts:447-448); then, the very next frame and no 1304 between, the pop's
        // 1302, whose stop opens the screen that counts up to J (:729-741). The pop's screen, never the big win's; no X2 (:429-430, 677-683).
        var popped = await GenerationBSlotAnswerAsync(mini);
        var spin = $"FROM game.slot_spin WHERE player_id = {player.PlayerId} AND game_id = {ThanTaiWildPops}";
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) {spin}"));
        var pool = await host.Db.ScalarAsync<long>($"SELECT jackpot_won {spin}");
        var paid = await host.Db.ScalarAsync<long>($"SELECT won + bonus_won + jackpot_won {spin}");
        var id = await host.Db.ScalarAsync<long>($"SELECT id {spin}");
        Assert.True(pool >= 5_000_000, $"The pop paid {pool}.");
        Assert.Equal($$"""[5,{"cmd":1310,"gid":204,"J":{{pool.ToString(CultureInfo.InvariantCulture)}}}]""", popped);
        var pop = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!.AsObject();
        Assert.Equal(
            (1302L, 204L, true, false, paid, id),
            (pop["cmd"]!.GetValue<long>(), pop["gid"]!.GetValue<long>(), pop["iJ"]!.GetValue<bool>(), pop["bw"]!.GetValue<bool>(),
                pop["mX"]!.GetValue<long>(), pop["sid"]!.GetValue<long>()));
        Assert.NotEmpty(pop["wls"]!.AsArray());
        Assert.False(pop.ContainsKey("lsp"));
        Assert.False(pop.ContainsKey("mgs"));

        // Its balance after its COMMIT, on the card socket: the ledger's, the bet out and the pop's whole pay in.
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        Assert.Equal(Grant - 25_000 + paid, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task A_generation_b_than_tai_stop_is_answered_once_its_escrow_is_paid_and_when_there_is_nothing_left_to_pay()
    {
        await using var host = await WildPopsHostEveryPickWinsAsync();
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("genbtt06", "genbttshow6");
        using var mini = await GenerationBMiniAsync(host, player);
        var credit = await WildPopsWinAPickAsync(host, mini, player.PlayerId);
        var gamble = await host.Db.ScalarAsync<long>($"SELECT id FROM game.slot_gamble WHERE player_id = {player.PlayerId}");
        var wallet = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gamble, Ct));

        // A stop that must wait on its gamble's row is not answered while it waits, its escrow untouched; it is answered once it has
        // paid, the escrow then in the wallet (THIET-KE-SLOT-LON.md D5: after the COMMIT).
        await using (var connection = await host.Db.Admin.OpenConnectionAsync(Ct))
        await using (var hold = await connection.BeginTransactionAsync(Ct))
        {
            await using (var row = new NpgsqlCommand($"SELECT 1 FROM game.slot_gamble WHERE id = {gamble} FOR UPDATE", connection, hold))
            {
                await row.ExecuteScalarAsync(Ct);
            }

            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await SendTextAsync(mini, WildPopsStop);
            var answer = GenerationBSlotAnswerAsync(mini);
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            Assert.False(answer.IsCompleted, "The stop was answered before it paid.");
            Assert.Equal(credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gamble, Ct));
            await hold.RollbackAsync(Ct);
            Assert.Equal(Stopped, await answer);
        }

        Assert.Equal(0, await host.Db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gamble, Ct));
        Assert.Equal(wallet + credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(
            (short)SlotGambleCollector.Player,
            await host.Db.ScalarAsync<short>($"SELECT collected_by FROM game.slot_gamble WHERE id = {gamble} AND status = 3"));

        // Stopped with nothing left to pay (the client's "Dừng" before any pick, or twice): answered all the same, nothing moves.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsStop);
        Assert.Equal(Stopped, await GenerationBSlotAnswerAsync(mini));
        Assert.Equal(wallet + credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Three winning picks: the version pays the escrow into the wallet on its own, and the client stops then (X2Controller.ts:122-125);
        // that stop is answered too, and pays nothing more.
        var before = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        var held = await WildPopsWinAPickAsync(host, mini, player.PlayerId);
        for (var pick = 2; pick <= 3; pick++)
        {
            // A pick within a second of the last is dropped (SlotGambleStore's click window).
            await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
            await SendTextAsync(mini, WildPopsPick);
            var won = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!;
            Assert.Equal(0, won["iid"]!.GetValue<long>());
            held = won["crd"]!.GetValue<long>();
        }

        var ceiling = await host.Db.ScalarAsync<long>($"SELECT id FROM game.slot_gamble WHERE player_id = {player.PlayerId} ORDER BY id DESC LIMIT 1");
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_gamble WHERE id = {ceiling} AND status = 3"));
        // The spin's 15,000 went into the wallet and out with the first pick; what the third pick held came back.
        var afterCeiling = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(before - 2_500 + held, afterCeiling);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsStop);
        Assert.Equal(Stopped, await GenerationBSlotAnswerAsync(mini));
        Assert.Equal(afterCeiling, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task A_generation_b_than_tai_stop_that_cannot_pay_is_answered_all_the_same_and_the_next_spin_pays_its_escrow_once()
    {
        await using var host = await WildPopsHostEveryPickWinsAsync();
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("genbtt07", "genbttshow7");
        using var mini = await GenerationBMiniAsync(host, player);
        var credit = await WildPopsWinAPickAsync(host, mini, player.PlayerId);
        var gamble = await host.Db.ScalarAsync<long>($"SELECT id FROM game.slot_gamble WHERE player_id = {player.PlayerId}");
        var wallet = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);

        // The stop's transaction is refused (the runtime role may not end a gamble for now: 42501, an error nobody expected): the
        // stop is answered all the same, and its escrow is still the player's, untouched (THIET-KE-SLOT-LON.md D5).
        await AdminAsync(host, "REVOKE UPDATE (status) ON game.slot_gamble FROM platform_app");
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsStop);
        Assert.Equal(Stopped, await GenerationBSlotAnswerAsync(mini));
        Assert.Equal(credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gamble, Ct));
        Assert.Equal(wallet, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_gamble WHERE id = {gamble} AND status = 2"));
        await AdminAsync(host, "GRANT UPDATE (status) ON game.slot_gamble TO platform_app");

        // The next spin pays it into the wallet first, once: the escrow empty, the wallet up by the credit, the gamble ended by that spin.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThanTaiWildPops, ThanTaiBlank);
        await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
        var spin = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!;
        Assert.Equal(1302, spin["cmd"]!.GetValue<long>());
        var paid = await host.Db.ScalarAsync<long>(
            $"SELECT won + bonus_won + jackpot_won FROM game.slot_spin WHERE player_id = {player.PlayerId} ORDER BY id DESC LIMIT 1");
        Assert.Equal(paid, spin["mX"]!.GetValue<long>());
        Assert.Equal(0, await host.Db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gamble, Ct));
        Assert.Equal(wallet + credit - 2_500 + paid, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(
            (short)SlotGambleCollector.NextSpin,
            await host.Db.ScalarAsync<short>($"SELECT collected_by FROM game.slot_gamble WHERE id = {gamble} AND status = 3"));
    }

    [Fact]
    public async Task A_generation_b_than_tai_trial_answers_as_1307_under_204_with_its_screens_and_moves_nothing()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("genbtt03", "genbttshow3");
        using var mini = await GenerationBMiniAsync(host, player);
        await Task.Delay(SlotBoard.Every + SlotBoard.Every, Ct);

        // The trial as ThanTaiController.ts:516-520 sends it: 10K on 25 lines. Every kind of the socket's deck comes within its draws.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long held = 0;
        for (var request = 0; request < 120 && (held > 0 || seen.Count < 4); request++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await SendTextAsync(mini, WildPopsSpin(10_000, EveryThanTaiLine, trial: true));
            var trial = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
            Assert.Equal((1307L, 204L, 15), (trial["cmd"]!.GetValue<long>(), trial["gid"]!.GetValue<long>(), trial["sbs"]!.AsArray().Count));
            Assert.False(trial.ContainsKey("mgs"), trial.ToJsonString());
            Assert.False(trial.ContainsKey("lsp"), trial.ToJsonString());
            Assert.False(trial.ContainsKey("sid"), trial.ToJsonString());
            var paid = trial["mX"]!.GetValue<long>();
            var popped = trial["iJ"]!.GetValue<bool>();
            var awarded = trial["hFS"]!.GetValue<bool>();
            var left = trial["fss"]!.GetValue<long>();
            Assert.True(paid > 0, trial.ToJsonString());
            Assert.Equal(!popped && paid >= TrialDraw.BigWinStakes * 10_000, trial["bw"]!.GetValue<bool>());
            Assert.Equal(held == 0 && left > 0, awarded);
            if (trial["MG"] is { } round)
            {
                Assert.True(trial["hMG"]!.GetValue<bool>());
                Assert.Equal(-1, round["items"]!.AsArray()[^1]!.GetValue<long>());
                seen.Add("bonus");
            }

            seen.UnionWith(new[] { popped ? "jackpot" : null, awarded ? "free spins" : null, trial["bw"]!.GetValue<bool>() ? "big win" : null }.OfType<string>());
            held = left;
        }

        Assert.Equal(["big win", "bonus", "free spins", "jackpot"], seen.Order(StringComparer.Ordinal));
        Assert.Equal(0, held);
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    /// <summary>Sunwin's client has no gid 2204: open, with its pools there, a host of that wire neither answers it nor spins it.</summary>
    [Fact]
    public async Task A_sunwin_host_serves_no_2204_even_open()
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenSlotsAsync(host);
        await OpenWildPopsAsync(host);
        var player = await host.SignUpAsync("slotsun02", "slotsunshow2");
        await using var mini = await MiniGameAsync(host, player, json: false);

        await mini.SendAsync(SlotSubscribe(ThanTaiWildPops));
        await mini.SendAsync(SlotSpin(ThanTaiWildPops, 100, [.. Enumerable.Range(0, 25)]));
        await mini.SendAsync(SlotSubscribe(MiniPokerMachine.Gid));

        // One queue, in order: the first answer is Mini Poker's.
        Assert.Equal($$"""[5,{"cmd":1300,"gid":199,"Js":[{{Seeds}}]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    /// <summary>X2's stop as X2Controller.ts:127-162 sends it (SlotRequestHandle.ts:96-103).</summary>
    private const string WildPopsStop = """[6,"MiniGame","slotMachinePlugin",{"cmd":1309,"aid":1,"gid":204}]""";

    private const string WildPopsPick = """[6,"MiniGame","slotMachinePlugin",{"cmd":1306,"aid":1,"gid":204}]""";

    /// <summary>1309's answer: X2's screen closes on it (ThanTaiController.ts:441-446).</summary>
    private const string Stopped = """[5,{"cmd":1309,"gid":204}]""";

    /// <summary>A generation-B host whose X2 picks all win (<see cref="Gamble.Wins"/> draws 0 of 2): its ceiling reached at will.</summary>
    private Task<GameHostOverDatabase> WildPopsHostEveryPickWinsAsync() =>
        GenerationBHostAsync(settings: LeversOn, services: registered => registered.AddSingleton(provider => new SlotGambleStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<TimeProvider>(),
            new EveryPickWins(),
            provider.GetRequiredService<IConfiguration>())));

    /// <summary>Five Aces on 25 lines at 100 (15,000), then a pick that wins: the gamble's credit, its escrow.</summary>
    private static async Task<long> WildPopsWinAPickAsync(GameHostOverDatabase host, WebSocket mini, long playerId)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, playerId, ThanTaiWildPops, ThanTaiAces);
        await SendTextAsync(mini, WildPopsSpin(100, EveryThanTaiLine));
        Assert.Equal(15_000, JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!["mX"]!.GetValue<long>());
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, WildPopsPick);
        var pick = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!;
        Assert.Equal((1306L, 0L), (pick["cmd"]!.GetValue<long>(), pick["iid"]!.GetValue<long>()));
        return pick["crd"]!.GetValue<long>();
    }

    private static async Task AdminAsync(GameHostOverDatabase host, string sql)
    {
        await using var command = host.Db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task OpenWildPopsAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThanTaiWildPops, open: true, "the tests", "open for the tests", Ct));

    /// <summary>A spin of Thần Tài as SlotRequestHandle.ts:34-46 sends it (the trial's under 1307, :67-79): <c>ls</c> a prefix of the lines.</summary>
    private static string WildPopsSpin(long stake, string lines, bool trial = false) =>
        $$"""[6,"MiniGame","slotMachinePlugin",{"cmd":{{(trial ? 1307 : 1302)}},"aid":1,"b":{{stake}},"gid":204,"ls":{{lines}}}]""";

    /// <summary>1300, and the body of its answer; the 1304 sent with it, and any the pump pushes, are passed over.</summary>
    private static async Task<JsonObject> WildPopsSubscribeAsync(WebSocket mini)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1300,"gid":204}]""");
        var answer = JsonNode.Parse(await GenerationBSlotAnswerAsync(mini))![1]!.AsObject();
        Assert.Equal(1300, answer["cmd"]!.GetValue<long>());
        return answer;
    }

    /// <summary>
    /// The next frame that is no 1304: a zone following 204 is pushed one whenever a pool moves, before or after any answer (the pump
    /// reads the pools on its own beat), and 1300 is followed by one.
    /// </summary>
    private static async Task<string> GenerationBSlotAnswerAsync(WebSocket socket)
    {
        while (true)
        {
            var frame = await ReceiveTextAsync(socket);
            if (JsonNode.Parse(frame)![1]?["cmd"]?.GetValue<long>() != SlotWire.Jackpots)
            {
                return frame;
            }
        }
    }

    /// <summary>The lobby's 10000 of slot rows, past any 1304 and any keyed 10000.</summary>
    private static async Task<string> ReceiveLobbyFrameAsync(WebSocket socket)
    {
        while (true)
        {
            var frame = await GenerationBSlotAnswerAsync(socket);
            var body = JsonNode.Parse(frame)![1]!;
            if (body["cmd"]?.GetValue<long>() == SlotWire.LobbyJackpots && body["Js"] is JsonArray { Count: > 0 })
            {
                return frame;
            }
        }
    }

    private sealed class EveryPickWins : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}
