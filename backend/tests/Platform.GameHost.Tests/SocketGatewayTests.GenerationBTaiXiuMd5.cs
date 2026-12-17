using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5 (2100) on a generation-B host, on the real database (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §2-§7; the lane's step M3b):
/// framed as its client writes and reads them — <c>["6","MiniGame","taixiuKCBPlugin",{…}]</c>, 2009's <c>sid</c> and <c>aid</c> as strings
/// (TXR:61-67) —, its game's switch opened before the host starts, as the operator would. The house pays it out of its capital (the
/// owner, 2026-12-17): no fund to fill, no bet refused for the house. The round's md5 shows
/// before its bets, its <c>rs</c> after its close and hashes to it; each zone's 2006 says what its player gets back, and the
/// settlement pays exactly that, once — after one that failed too. Nothing of a live round's result is told (§6). Sunwin's host has none
/// of it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string TaiXiuMd5Plugin = "taixiuKCBPlugin";

    [Fact]
    public async Task A_tai_xiu_md5_round_shows_its_md5_before_the_bets_its_rs_after_and_pays_each_player_once_what_its_2006_said()
    {
        await using var host = await Md5HostAsync();
        await host.StartBusAsync();
        var round = await OpenMd5RoundAsync(host);
        var narrator = host.Services.GetRequiredKeyedService<TaiXiuNarrator>(TaiXiuMd5Game.GameId);
        var commitment = await Md5CommitmentAsync(host, round.Id);
        var tai = await host.SignUpAsync("md5tx01", "md5show1");
        var xiu = await host.SignUpAsync("md5tx02", "md5show2");
        var watcher = await host.SignUpAsync("md5tx03", "md5show3");
        using var taiCard = await GenerationBCardAsync(host, tai);
        using var xiuCard = await GenerationBCardAsync(host, xiu);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var peek = await GenerationBMiniAsync(host, watcher);

        // §3.1: the window opens on a round taking bets — its md5 (TXM:750), nothing of its result (§6).
        await SendTextAsync(mini, Md5Text(2000));
        var opening = await ReceiveTextAsync(mini);
        var snapshot = JsonNode.Parse(opening)![1]!.AsObject();
        Assert.Equal((2000L, round.Sid, 2L), (snapshot["cmd"]!.GetValue<long>(), snapshot["sid"]!.GetValue<long>(), snapshot["gS"]!.GetValue<long>()));
        Assert.Equal((50_000L, 15_000L), (snapshot["tFB"]!.GetValue<long>(), snapshot["tFP"]!.GetValue<long>()));
        Assert.Equal(commitment.Md5, snapshot["md5"]!.GetValue<string>());
        Assert.Equal(("[]", "[]", 0L), (snapshot["htr"]!.ToJsonString(), snapshot["cH"]!.ToJsonString(), snapshot["tJpV"]!.GetValue<long>()));
        AssertNothingOfTheResult(opening, commitment.Key);
        Assert.Equal(1, narrator.Watching);
        // Tài Xỉu 100's narrator was not told of it.
        Assert.Equal(0, host.Services.GetRequiredService<TaiXiuNarrator>().Watching);

        // §3.6: a line told live, in this game's room.
        await SendTextAsync(mini, Md5Text(2008, """ "mgs":"tai" """));
        Assert.Equal("""[5,{"cmd":2008,"c":0,"fu":"md5show1","mgs":"tai"}]""", await ReceiveTextAsync(mini));

        // §2, §3.4: the bet as TXR:20-30 writes it; its 2002, and cmd 317 on the card socket once the ledger moved (§7).
        await SendTextAsync(mini, Md5Text(2002, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":30000}]}]""", await ReceiveTextAsync(mini));
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), await ReceiveTextAsync(taiCard));
        // §3.9: a refusal is the MD5 window's error frame.
        await SendTextAsync(mini, Md5Text(2002, $$""" "b":1000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1,"c":2001,"mgs":"Mỗi phiên chỉ được đặt một cửa."}]""", Unescape(await ReceiveTextAsync(mini)));
        await SendTextAsync(other, Md5Text(2002, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":true,"a":false """));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":2,"b":20000}]}]""", await ReceiveTextAsync(other));
        Assert.Equal(await BalancesPushedAsync(host, xiu.PlayerId), await ReceiveTextAsync(xiuCard));

        // §3.5: the live totals, each side's money and players.
        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":2007,"bs":[{"eid":1,"v":30000,"bc":1},{"eid":2,"v":20000,"bc":1}]}]""", await ReceiveTextAsync(mini));

        // Back mid-round on a new socket: the snapshot shows the player's own bet.
        using (var again = await GenerationBMiniAsync(host, tai))
        {
            await SendTextAsync(again, Md5Text(2000));
            var resumed = await ReceiveTextAsync(again);
            Assert.Equal(30_000, JsonNode.Parse(resumed)![1]!["bs"]![0]!["b"]!.GetValue<long>());
            AssertNothingOfTheResult(resumed, commitment.Key);
        }

        // §3.7, §6: 2009 of the round still running — or of none before it — is "not ended" under the round shown, and nothing else.
        await SendTextAsync(peek, Md5Text(2009, $$""" "sid":"{{round.Sid}}","aid":"1" """));
        Assert.Equal($$"""[5,{"cmd":2009,"sid":{{round.Sid}},"ended":false,"bs":[]}]""", await ReceiveTextAsync(peek));
        await SendTextAsync(peek, Md5Text(2009, $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal($$"""[5,{"cmd":2009,"sid":{{round.Sid}},"ended":false,"bs":[]}]""", await ReceiveTextAsync(peek));
        await SendTextAsync(peek, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(peek))![1]!["cmd"]!.GetValue<long>());
        await SendTextAsync(other, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(other))![1]!["cmd"]!.GetValue<long>());
        var balancesBefore = (await LedgerBalancesAsync(host, tai.PlayerId), await LedgerBalancesAsync(host, xiu.PlayerId));

        // §3.3: the close is one 2006 a zone — or, seen late, a result snapshot in its place — with what its player gets back.
        var clock = Stopwatch.StartNew();
        var playing = PlayOutAsync(host, round);
        var taiClose = await Md5CloseAsync(mini);
        var xiuClose = await Md5CloseAsync(other);
        var watcherClose = await Md5CloseAsync(peek);
        var played = await playing;
        var dice = played.Dice!.Value;
        Assert.Equal(commitment.Drawn, dice);
        var positions = await new TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct);
        var taiBack = positions.Single(p => p.PlayerId == tai.PlayerId).Payout!.Value;
        var xiuBack = positions.Single(p => p.PlayerId == xiu.PlayerId).Payout!.Value;
        Assert.Equal(dice.Total > 10 ? (59_400L, 0L) : (0L, 39_600L), (taiBack, xiuBack));
        var rs = Md5Commitment.ResultString(round.Sid, dice, commitment.Key);
        Assert.Equal(commitment.Md5, Md5Commitment.Md5Of(rs));
        AssertClosed(taiClose, dice, rs, taiBack);
        AssertClosed(xiuClose, dice, rs, xiuBack);
        AssertClosed(watcherClose, dice, rs, 0);

        // §7: the settlement pays what the 2006 said, once: the winner's 317 after the close's frame, and nothing more.
        var (winner, winnerCard, back, before) = taiBack > 0 ? (tai, taiCard, taiBack, balancesBefore.Item1) : (xiu, xiuCard, xiuBack, balancesBefore.Item2);
        var pushed = await ReceiveTextAtAsync(winnerCard, clock, TimeSpan.FromSeconds(60));
        Assert.Equal(await BalancesPushedAsync(host, winner.PlayerId), pushed.Frame);
        Assert.Equal(before.Gold + back, (await LedgerBalancesAsync(host, winner.PlayerId)).Gold);
        Assert.Equal(balancesBefore.Item1.Gold + taiBack, (await LedgerBalancesAsync(host, tai.PlayerId)).Gold);
        Assert.Equal(balancesBefore.Item2.Gold + xiuBack, (await LedgerBalancesAsync(host, xiu.PlayerId)).Gold);
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:md5-settle:{round.Id}'"));

        // §3.7: the session, ended, asked with strings: its dice, rs and md5, when it opened, each player's bet.
        await SendTextAsync(peek, Md5Text(2009, $$""" "sid":"{{round.Sid}}","aid":"1" """));
        var detail = JsonNode.Parse((await UntilCommandAsync(peek, 2009))[^1])![1]!.AsObject();
        Assert.True(detail["ended"]!.GetValue<bool>());
        Assert.Equal(round.Sid, detail["sid"]!.GetValue<long>());
        Assert.Equal((dice.First, dice.Second, dice.Third), (detail["d1"]!.GetValue<int>(), detail["d2"]!.GetValue<int>(), detail["d3"]!.GetValue<int>()));
        Assert.Equal((rs, commitment.Md5), (detail["rs"]!.GetValue<string>(), detail["md5"]!.GetValue<string>()));
        Assert.Equal(played.OpensAt.ToUnixTimeMilliseconds(), detail["st"]!.GetValue<long>());
        Assert.Equal(
            ["md5show1:1:30000", "md5show2:2:20000"],
            detail["bs"]!.AsArray().Select(entry => $"{entry!["dn"]}:{entry["bs"]![0]!["eid"]}:{entry["bs"]![0]!["b"]}"));

        // §3.8: the jackpot's history, always empty.
        await SendTextAsync(peek, Md5Text(2010, """ "aid":"1" """));
        Assert.Equal("""[5,{"cmd":2010,"jpL":[]}]""", (await UntilCommandAsync(peek, 2010))[^1]);

        // 2001 (TXR:46-51): the zone stops watching, answered nothing — its next frame is the answer to its next request.
        Assert.Equal(3, narrator.Watching);
        await SendTextAsync(mini, Md5Text(2001));
        await SendTextAsync(mini, Md5Text(2010, """ "aid":"1" """));
        Assert.Equal("""[5,{"cmd":2010,"jpL":[]}]""", (await UntilCommandAsync(mini, 2010))[^1]);
        Assert.Equal(2, narrator.Watching);
    }

    /// <summary>
    /// The refusals of 2002 only this game has, through the socket, in the words the lead approved on 2026-12-14 (M3b) — the caps named with
    /// the round's own, here 2,000 a bet and 3,000 a round —, and an all-in above the caps taken at them (the lead's N2): 2002's <c>b</c> is
    /// what the player stakes on the side, cut (TXM:1464-1486). Nothing else refuses a bet for the house: one side alone up to the caps is
    /// taken, whatever reserve it needs.
    /// </summary>
    [Fact]
    public async Task A_tai_xiu_md5_bet_above_a_cap_is_refused_in_the_approved_words_and_an_all_in_is_taken_at_the_caps()
    {
        await using var host = await Md5HostAsync(new Dictionary<string, string> { [TaiXiuMd5Options.BetCapKey] = "2000", [TaiXiuMd5Options.RoundCapKey] = "3000" });
        await host.StartBusAsync();
        var round = await OpenMd5RoundAsync(host);
        var tai = await host.SignUpAsync("md5cap01", "md5capshow1");
        var xiu = await host.SignUpAsync("md5cap02", "md5capshow2");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);

        Assert.Equal("Mức cược tối đa mỗi lần đặt là 2.000.", await Md5RefusalAsync(mini, round.Sid, 2_001, eid: 1));
        await SendTextAsync(mini, Md5Bet(round.Sid, 2_000, eid: 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":2000}]}]""", await ReceiveTextAsync(mini));
        Assert.Equal("Tổng cược mỗi phiên tối đa là 3.000.", await Md5RefusalAsync(mini, round.Sid, 1_001, eid: 1));
        // 1,000 more on Tài, nothing on Xỉu yet: taken (before 2026-12-17 the fund refused it).
        await SendTextAsync(mini, Md5Bet(round.Sid, 1_000, eid: 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":3000}]}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(mini, Md5Text(2002, $$""" "b":1000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":"true" """));
        Assert.Equal("Bet không hợp lệ!", ErrorWords(await ReceiveTextAsync(mini)));

        // All-in with 10,000,000 (the sign-up grant): taken at the bet's cap, then at what the round's cap leaves, then refused for it.
        var grant = (await LedgerBalancesAsync(host, xiu.PlayerId)).Gold;
        await SendTextAsync(other, Md5Bet(round.Sid, grant, eid: 2, allIn: true));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":2,"b":2000}]}]""", await ReceiveTextAsync(other));
        await SendTextAsync(other, Md5Bet(round.Sid, grant - 2_000, eid: 2, allIn: true));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":2,"b":3000}]}]""", await ReceiveTextAsync(other));
        Assert.Equal("Tổng cược mỗi phiên tối đa là 3.000.", await Md5RefusalAsync(other, round.Sid, grant - 3_000, eid: 2, allIn: true));
        Assert.Equal(grant - 3_000, (await LedgerBalancesAsync(host, xiu.PlayerId)).Gold);
        Assert.Equal(
            "2000,1000,2000,1000",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(amount::text, ',' ORDER BY id) FROM game.bet WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// A bet of 500,000,000 on Tài with nothing on Xỉu (the owner, 2026-12-17: the house pays MD5 out of its capital, with no cap), through
    /// the JSON wire end to end: its 2002 and the card socket's 317; the reserve, 490,000,000, out of the house's capital into the round's
    /// escrow; the round set to Tài, its 2006's <c>wm</c> 990,000,000; the settlement's 317, and the house's capital down by what the
    /// player won — and the game's fund never moved.
    /// </summary>
    [Fact]
    public async Task A_tai_xiu_md5_bet_of_500_million_on_one_side_alone_is_taken_and_its_win_paid_out_of_the_houses_capital()
    {
        await using var host = await Md5HostAsync(LeversOn);
        await host.StartBusAsync();
        var round = await OpenMd5RoundAsync(host);
        var set = new Dice(6, 6, 5);
        await using (var insert = host.Db.Admin.CreateCommand(
            $"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5Game.GameId}, {set.First}, {set.Second}, {set.Third}, 'admin:tester')"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var tai = await host.SignUpAsync("md5big01", "md5bigshow1");
        await GiveFromTheHouseAsync(host, tai.PlayerId, 500_000_000);
        using var taiCard = await GenerationBCardAsync(host, tai);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, tai);
        await SendTextAsync(mini, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        var before = (await LedgerBalancesAsync(host, tai.PlayerId)).Gold;

        await SendTextAsync(mini, Md5Bet(round.Sid, 500_000_000, eid: 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":500000000}]}]""", await ReceiveTextAsync(mini));
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), await ReceiveTextAsync(taiCard));
        Assert.Equal(before - 500_000_000, (await LedgerBalancesAsync(host, tai.PlayerId)).Gold);
        // ⌊1.98 × 500,000,000⌋ − 500,000,000: out of the house's capital, into the escrow beside the stake.
        Assert.Equal(-490_000_000, await CapitalMovedByAsync(host, round.Id));
        Assert.Equal(990_000_000, await host.Db.ScalarAsync<long>(
            $"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.RoundEscrow} AND owner_id = {round.Id}"));

        var clock = Stopwatch.StartNew();
        var playing = PlayOutAsync(host, round);
        var close = await Md5CloseAsync(mini);
        var played = await playing;
        Assert.Equal(set, played.Dice);
        Assert.Equal(990_000_000, Returned(close));

        var pushed = await ReceiveTextAtAsync(taiCard, clock, TimeSpan.FromSeconds(60));
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), pushed.Frame);
        Assert.Equal(before + 490_000_000, (await LedgerBalancesAsync(host, tai.PlayerId)).Gold);
        // The house lost what the player won: its capital's net over the round's transactions.
        Assert.Equal(-490_000_000, await CapitalMovedByAsync(host, round.Id));
        Assert.Equal(0, await host.Db.ScalarAsync<long>(
            $"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.RoundEscrow} AND owner_id = {round.Id}"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>(
            "SELECT count(*) FROM ledger.entry AS e JOIN game.house_fund AS f ON f.account_id = e.account_id"));
    }

    /// <summary>
    /// A round an admin's set result steers at its close (the owner, 2026-12-14, verbatim: "Set kết quả ván hiện tại chấp nhận khi chỉnh md5
    /// không khớp . và auto cũng thế chấp nhận đánh đổi"): the 2006 shows the dice set — those it pays on — and an <c>rs</c> of them that
    /// does NOT hash to the md5 shown before the bets. The steer shows; the commitment keeps the dice drawn.
    /// </summary>
    [Fact]
    public async Task A_tai_xiu_md5_round_steered_by_a_set_result_shows_the_dice_set_and_an_rs_that_no_longer_hashes_to_its_md5()
    {
        await using var host = await Md5HostAsync(LeversOn);
        await host.StartBusAsync();
        var round = await OpenMd5RoundAsync(host);
        var commitment = await Md5CommitmentAsync(host, round.Id);
        var set = commitment.Drawn == new Dice(6, 6, 5) ? new Dice(1, 1, 2) : new Dice(6, 6, 5);
        await using (var insert = host.Db.Admin.CreateCommand(
            $"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuMd5Game.GameId}, {set.First}, {set.Second}, {set.Third}, 'admin:tester')"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var tai = await host.SignUpAsync("md5set01", "md5setshow1");
        using var mini = await GenerationBMiniAsync(host, tai);
        await SendTextAsync(mini, Md5Text(2000));
        Assert.Equal(commitment.Md5, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["md5"]!.GetValue<string>());
        await SendTextAsync(mini, Md5Bet(round.Sid, 10_000, eid: 1));
        Assert.Equal("""[5,{"cmd":2002,"bs":[{"eid":1,"b":10000}]}]""", await ReceiveTextAsync(mini));

        var playing = PlayOutAsync(host, round);
        var close = await Md5CloseAsync(mini);
        var played = await playing;
        Assert.Equal(set, played.Dice);
        var rs = Md5Commitment.ResultString(round.Sid, set, commitment.Key);
        Assert.NotEqual(commitment.Md5, Md5Commitment.Md5Of(rs));
        AssertClosed(close, set, rs, set.Total > 10 ? 19_800 : 0);
        // The commitment still holds what was drawn.
        Assert.Equal(commitment.Drawn, (await Md5CommitmentAsync(host, round.Id)).Drawn);
    }

    /// <summary>
    /// The settlement fails once — its transition waits on the round's row, which the test holds, past the runtime role's lock timeout — and
    /// the one after it pays exactly what each zone's 2006 said, once (the lead's M3b, 2026-12-14). The 2006 is told at the close, before
    /// any settlement: what it says is what the close stored, and no attempt of the settlement may pay anything else.
    /// </summary>
    [Fact]
    public async Task A_tai_xiu_md5_settlement_that_failed_once_pays_the_next_time_exactly_what_the_2006_said_once()
    {
        await using var host = await Md5HostAsync();
        await host.StartBusAsync();
        var round = await OpenMd5RoundAsync(host);
        var tai = await host.SignUpAsync("md5fail01", "md5failshow1");
        var xiu = await host.SignUpAsync("md5fail02", "md5failshow2");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        foreach (var (socket, eid, amount) in new[] { (mini, 1, 30_000L), (other, 2, 20_000L) })
        {
            await SendTextAsync(socket, Md5Text(2000));
            Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(socket))![1]!["cmd"]!.GetValue<long>());
            await SendTextAsync(socket, Md5Bet(round.Sid, amount, eid));
            Assert.Equal(2002, JsonNode.Parse((await UntilCommandAsync(socket, 2002))[^1])![1]!["cmd"]!.GetValue<long>());
        }

        var before = ((await LedgerBalancesAsync(host, tai.PlayerId)).Gold, (await LedgerBalancesAsync(host, xiu.PlayerId)).Gold);
        var world = new TaiXiuWorld(host.Db);
        await world.MakeDueAsync(round.Id, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        var taiSaid = Returned(await Md5CloseAsync(mini));
        var xiuSaid = Returned(await Md5CloseAsync(other));
        Assert.True(taiSaid + xiuSaid > 0, "one side wins every round");

        // Hold the round's row: the settlement's transition waits on it, 9 s after the close, and gives up at the role's lock timeout.
        await using (var locker = await host.Db.Admin.OpenConnectionAsync(Ct))
        {
            await using var hold = await locker.BeginTransactionAsync(Ct);
            int holder;
            await using (var take = new NpgsqlCommand($"SELECT pg_backend_pid() FROM game.round WHERE id = {round.Id} FOR UPDATE", locker, hold))
            {
                holder = (int)(await take.ExecuteScalarAsync(Ct))!;
            }

            var blocked = await UntilAsync(() => BlockedByAsync(host, holder), TimeSpan.FromSeconds(60));
            // The same statement no longer waiting while the row is still held: it failed.
            await UntilAsync(async () => await BlockedByAsync(host, holder) == blocked ? null : "ended", TimeSpan.FromSeconds(30));
            Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
            Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:md5-settle:{round.Id}'"));
            await hold.RollbackAsync(Ct);
        }

        await UntilAsync(
            async () => (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status == RoundStatus.Settled ? "settled" : null, TimeSpan.FromSeconds(60));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:md5-settle:{round.Id}'"));
        Assert.Equal((before.Item1 + taiSaid, before.Item2 + xiuSaid), ((await LedgerBalancesAsync(host, tai.PlayerId)).Gold, (await LedgerBalancesAsync(host, xiu.PlayerId)).Gold));
    }

    /// <summary>
    /// One minigame socket with both windows open: Tài Xỉu 100 and MD5 are watched apart — each narrator counts its zone, each chat stays in its
    /// room, and 2001 stops MD5 alone.
    /// </summary>
    [Fact]
    public async Task One_socket_watches_tai_xiu_100_and_md5_apart_and_2001_stops_md5_alone()
    {
        await using var host = await Md5HostAsync();
        await OpenTaiXiuRoundAsync(host);
        await OpenMd5RoundAsync(host);
        var classic = host.Services.GetRequiredService<TaiXiuNarrator>();
        var md5 = host.Services.GetRequiredKeyedService<TaiXiuNarrator>(TaiXiuMd5Game.GameId);
        var player = await host.SignUpAsync("md5both01", "md5bothshow1");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, TaiXiuText(1005));
        Assert.Equal(1005, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        await SendTextAsync(mini, Md5Text(2000));
        Assert.Equal(2000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        Assert.Equal((1, 1), (classic.Watching, md5.Watching));

        // Each line in its own room: told once, by its own game's frame.
        await SendTextAsync(mini, Md5Text(2008, """ "mgs":"md5" """));
        Assert.Equal("""[5,{"cmd":2008,"c":0,"fu":"md5bothshow1","mgs":"md5"}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(mini, TaiXiuText(1011, """ "mgs":"tx" """));
        Assert.Equal("""[5,{"cmd":1011,"fu":"md5bothshow1","mgs":"tx","c":0}]""", await ReceiveTextAsync(mini));

        await SendTextAsync(mini, Md5Text(2001));
        await SendTextAsync(mini, Md5Text(2010, """ "aid":"1" """));
        Assert.Equal("""[5,{"cmd":2010,"jpL":[]}]""", (await UntilCommandAsync(mini, 2010))[^1]);
        Assert.Equal((1, 0), (classic.Watching, md5.Watching));
    }

    /// <summary>Sunwin's host has no Tài Xỉu MD5: none of its parts is built, its round is never driven, and its plugin is no game's.</summary>
    [Fact]
    public async Task A_sunwin_host_has_no_tai_xiu_md5()
    {
        await using var host = await HostAsync();
        await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("sunmd501", "sunmd5show1");
        await using var mini = await MiniGameAsync(host, player, json: true);

        Assert.Null(host.Services.GetKeyedService<TaiXiuNarrator>(TaiXiuMd5Game.GameId));
        Assert.Null(host.Services.GetKeyedService<RoundDriver>(TaiXiuMd5Game.GameId));
        Assert.Null(host.Services.GetService<TaiXiuMd5Commands>());
        Assert.Single(host.Services.GetServices<IHostedService>().OfType<RoundDriver>());
        // Nobody holds 2100's lease: no driver of it ever ran here.
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {TaiXiuMd5Game.GameId} AND holder_id IS NOT NULL"));

        // One queue, in order: the first answer is the marker's — a routed 2000 would answer a snapshot first.
        await mini.SendAsync(Frame(6, "MiniGame", TaiXiuMd5Plugin, new JsonObject { ["cmd"] = 2000 }));
        await mini.SendAsync(BetHistory());
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await mini.ReceiveAsync()).ToJsonString());
    }

    /// <summary>
    /// A generation-B host with Tài Xỉu MD5's switch opened before the host starts: its driver opens a round at once. Nothing else: the
    /// house pays the game out of its capital (the owner, 2026-12-17), which needs no filling.
    /// </summary>
    private async Task<GameHostOverDatabase> Md5HostAsync(IReadOnlyDictionary<string, string>? settings = null)
    {
        var host = await GenerationBHostAsync(settings: settings);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuMd5Game.GameId, open: true, "the tests", "open for the tests", Ct));
        return host;
    }

    /// <summary><paramref name="amount"/> more on the player's main account, out of the house's capital, in one transfer.</summary>
    private static async Task GiveFromTheHouseAsync(GameHostOverDatabase host, long playerId, long amount)
    {
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, Ct);
        var house = await host.Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From($"test:md5-give:{playerId}"), TransactionKind.Transfer, [new Posting(main, amount), new Posting(house, -amount)]),
            Ct);
    }

    /// <summary>What the round's own transactions (reference: the round) moved the house's capital by, all told.</summary>
    private static Task<long> CapitalMovedByAsync(GameHostOverDatabase host, long roundId) =>
        host.Db.ScalarAsync<long>(
            $"""
            SELECT coalesce(sum(e.amount), 0)::bigint
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {(short)AccountKind.HouseCapital}
             WHERE t.reference_kind = {(short)LedgerReferenceKind.GameRound} AND t.reference_id = {roundId}
            """);

    /// <summary>The round MD5's driver opened when the host started, once the host's view of the game reads it.</summary>
    private static async Task<RoundRecord> OpenMd5RoundAsync(GameHostOverDatabase host)
    {
        var view = host.Services.GetRequiredKeyedService<TaiXiuRoundView>(TaiXiuMd5Game.GameId);
        return (await UntilAsync(() => Task.FromResult(view.Current is { Status: RoundStatus.Open } round ? round : null), TimeSpan.FromSeconds(15)))!;
    }

    /// <summary>The round's commitment as the owner reads it: the dice and key drawn at its open, and its md5.</summary>
    private static async Task<(Dice Drawn, string Key, string Md5)> Md5CommitmentAsync(GameHostOverDatabase host, long roundId)
    {
        await using var read = host.Db.Admin.CreateCommand($"SELECT die1, die2, die3, key, md5 FROM game.taixiu_md5_round WHERE round_id = {roundId}");
        await using var reader = await read.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (new Dice(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2)), reader.GetString(3), reader.GetString(4));
    }

    /// <summary>§6: a frame of a round taking bets has no dice, no <c>rs</c>, and nowhere the round's key.</summary>
    private static void AssertNothingOfTheResult(string frame, string key)
    {
        var body = JsonNode.Parse(frame)![1]!.AsObject();
        Assert.Null(body["d1"]);
        Assert.Null(body["rs"]);
        Assert.DoesNotContain(key, frame, StringComparison.Ordinal);
    }

    /// <summary>
    /// The close as a zone is told it (§3.3): its 2006 — or, the close seen late, the result snapshot (2000, gS 3) its retell pushes in its
    /// place, with the same dice, <c>rs</c> and <c>wm</c>. Totals (2007) before it are passed over.
    /// </summary>
    private static async Task<JsonObject> Md5CloseAsync(System.Net.WebSockets.WebSocket socket)
    {
        for (var i = 0; i < 8; i++)
        {
            var frame = JsonNode.Parse((await ReceiveTextAtAsync(socket, Stopwatch.StartNew(), TimeSpan.FromSeconds(60))).Frame)![1]!.AsObject();
            var command = frame["cmd"]!.GetValue<long>();
            if (command is 2006 || command is 2000 && frame["gS"]!.GetValue<long>() == 3)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(command == 2006 ? "close told live" : "close retold");
                return frame;
            }

            Assert.Equal(2007, command);
        }

        Assert.Fail("No close in eight frames.");
        return null!;
    }

    private static void AssertClosed(JsonObject close, Dice dice, string rs, long back)
    {
        Assert.Equal((dice.First, dice.Second, dice.Third), (close["d1"]!.GetValue<int>(), close["d2"]!.GetValue<int>(), close["d3"]!.GetValue<int>()));
        Assert.Equal((rs, back), (close["rs"]!.GetValue<string>(), close["wm"]!.GetValue<long>()));
        if (close["cmd"]!.GetValue<long>() == 2006)
        {
            Assert.Equal((0L, false, 0L), (close["tJpV"]!.GetValue<long>(), close["iJp"]!.GetValue<bool>(), close["jpV"]!.GetValue<long>()));
            Assert.Null(close["md5"]);
        }
    }

    private static long Returned(JsonObject close) => close["wm"]!.GetValue<long>();

    /// <summary>The statement the backend <paramref name="holder"/> blocks, and since when; null when it blocks none.</summary>
    private static async Task<string?> BlockedByAsync(GameHostOverDatabase host, int holder)
    {
        await using var read = host.Db.Admin.CreateCommand(
            "SELECT pid::text || '@' || query_start::text FROM pg_stat_activity WHERE $1 = ANY (pg_blocking_pids(pid)) ORDER BY query_start LIMIT 1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = holder });
        return await read.ExecuteScalarAsync(Ct) as string;
    }

    /// <summary>The first non-null answer of <paramref name="poll"/>, asked every 50 ms for at most <paramref name="patience"/>.</summary>
    private static async Task<T> UntilAsync<T>(Func<Task<T?>> poll, TimeSpan patience)
        where T : class
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience);
        while (true)
        {
            if (await poll() is { } found)
            {
                return found;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task<string> Md5RefusalAsync(System.Net.WebSockets.WebSocket socket, long sid, long amount, int eid, bool allIn = false)
    {
        await SendTextAsync(socket, Md5Bet(sid, amount, eid, allIn));
        return ErrorWords(await ReceiveTextAsync(socket));
    }

    /// <summary>The words of the MD5 window's error frame, <c>[5,{cmd:1, c:2001, mgs}]</c>.</summary>
    private static string ErrorWords(string frame)
    {
        var body = JsonNode.Parse(frame)![1]!.AsObject();
        Assert.Equal((1L, 2001L), (body["cmd"]!.GetValue<long>(), body["c"]!.GetValue<long>()));
        return body["mgs"]!.GetValue<string>();
    }

    private static string Md5Bet(long sid, long amount, int eid, bool allIn = false) =>
        Md5Text(2002, $$""" "b":{{amount}},"sid":{{sid}},"aid":1,"eid":{{eid}},"sqe":false,"a":{{(allIn ? "true" : "false")}} """);

    /// <summary>A minigame frame of Tài Xỉu MD5 as the generation-B client writes it (TXR:20-73): the type as text.</summary>
    private static string Md5Text(long command, string? fields = null) =>
        $$"""["6","MiniGame","{{TaiXiuMd5Plugin}}",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";
}
