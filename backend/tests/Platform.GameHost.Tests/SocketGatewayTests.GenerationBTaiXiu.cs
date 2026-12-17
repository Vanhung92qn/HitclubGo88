using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3 step 4a on the real database (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4; HOP-DONG-TAI-XIU.md §2-§5): Tài Xỉu on a
/// generation-B host, framed as its client writes and reads them — the type <c>"6"</c> as text, 1007's cmd, sid and aid as strings
/// (TRH:54-61) — through a whole round: 1005 with the jackpot label (its seed, the owner's numbers of V577), the bet's 1000, the totals' 1008, 1004 BEFORE 1003
/// (HDTX §3.3), 1003 with <c>tJpV</c> (TXC:729), and the card socket's 317 of the settlement after the 1003 (measured). 1006 stops the
/// pushes. The next round's 1002 is the narrator's test on the database (TaiXiuNarrationTests): this host's clock runs ahead once a
/// round is played out here, and an opening seen late is retold as a snapshot — as a close is on a loaded machine, which both
/// close tests take either way (CloseResultAsync). Sunwin's host still routes no cmd written as a string.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string TaiXiuPlugin = "taixiuPlugin";

    [Fact]
    public async Task A_generation_b_tai_xiu_round_is_told_1005_1000_1008_1004_before_1003_with_every_name_its_client_reads_and_1006_stops_it()
    {
        await using var host = await GenerationBHostAsync();
        await host.StartBusAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var narrator = host.Services.GetRequiredService<TaiXiuNarrator>();
        var tai = await host.SignUpAsync("genbtx01", "genbtxshow1");
        var xiu = await host.SignUpAsync("genbtx02", "genbtxshow2");
        var asker = await host.SignUpAsync("genbtx03", "genbtxshow3");
        using var card = await GenerationBCardAsync(host, tai);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var peek = await GenerationBMiniAsync(host, asker);

        // TRH:34-39: the window opens. HDTX §3.1: every name of Sunwin's snapshot, and tJpV — the pool, at its seed (V577).
        await SendTextAsync(mini, TaiXiuText(1005));
        var snapshot = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!.AsObject();
        Assert.Equal(1005, snapshot["cmd"]!.GetValue<long>());
        Assert.Equal(round.Sid, snapshot["sid"]!.GetValue<long>());
        Assert.Equal(2, snapshot["gS"]!.GetValue<long>());
        Assert.InRange(snapshot["rmT"]!.GetValue<long>(), 1, 50_000);
        Assert.Equal((50_000L, 15_000L), (snapshot["tFB"]!.GetValue<long>(), snapshot["tFP"]!.GetValue<long>()));
        Assert.Equal("[]", snapshot["htr"]!.ToJsonString());
        Assert.Equal("""[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}]""", snapshot["gi"]!.ToJsonString());
        Assert.Equal("[]", snapshot["cH"]!.ToJsonString());
        Assert.Equal(50_000_000, snapshot["tJpV"]!.GetValue<long>());
        Assert.Null(snapshot["d1"]);
        Assert.Equal(1, narrator.Watching);

        // HDTX §3.6: a line told live is a player's line (c:0); one too long is refused in the window's toast (c:1005).
        await SendTextAsync(mini, TaiXiuText(1011, """ "mgs":"tai" """));
        Assert.Equal("""[5,{"cmd":1011,"fu":"genbtxshow1","mgs":"tai","c":0}]""", await ReceiveTextAsync(mini));
        await SendTextAsync(mini, TaiXiuText(1011, $$""" "mgs":"{{new string('x', TaiXiuChatCommand.MaxLength + 1)}}" """));
        Assert.Equal("""[5,{"cmd":1,"mgs":"Tin nhắn tối đa 50 ký tự.","c":1005}]""", Unescape(await ReceiveTextAsync(mini)));

        // HDTX §2: the bet as TRH:22-33 writes it. Its 1000 (§3.5), and cmd 317 on the card socket once the ledger moved (§5).
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), await ReceiveTextAsync(card));
        // A bet refused unlocks the client's bet button: c:1001 (TXC:213-214).
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":1000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1,"mgs":"Mỗi phiên chỉ được đặt một cửa.","c":1001}]""", Unescape(await ReceiveTextAsync(mini)));
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));

        host.Clock.Advance(TaiXiuNarrator.TotalsInterval);
        Assert.Equal("""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":20000,"tU":1}}]}]""", await ReceiveTextAsync(mini));

        // HDTX §3.7: 1007 written as TRH:54-61 writes it — cmd, sid and aid strings —, of the round still running (the client asks
        // the one before the one it shows): not ended, under the session it shows (TXC:800-814), bs empty.
        await SendTextAsync(peek, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid - 1}}","aid":"1" """));
        Assert.Equal($$"""[5,{"cmd":1007,"ended":false,"sid":{{round.Sid}},"bs":[]}]""", await ReceiveTextAsync(peek));

        // The close: 1004 then 1003 (HDTX §3.3) — or, the close seen late, 1004 then its retell's 1005 (CloseResultAsync) —, on the
        // database's settlement 9 s later the card socket's 317 — measured.
        var clock = Stopwatch.StartNew();
        var pushed = ReceiveTextAtAsync(card, clock, TimeSpan.FromSeconds(60));
        var playing = PlayOutAsync(host, round);
        var settlement = await ReceiveTextAsync(mini);
        var result = await CloseResultAsync(mini, clock);
        var played = await playing;
        var dice = played.Dice!.Value;
        var position = (await new TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct)).Single(p => p.PlayerId == tai.PlayerId);
        var returned = position.Refund!.Value + position.Payout!.Value;
        Assert.Equal(10_000L, position.Refund!.Value);
        Assert.Equal($$"""[5,{"cmd":1004,"G":0,"GX":{{returned}},"gR":10000,"gB":30000,"gBB":20000}]""", settlement);
        if (result.Retold)
        {
            AssertRetold(result.Frame, (dice.First, dice.Second, dice.Third), pool: 50_000_000);
        }
        else
        {
            Assert.Equal($$"""[5,{"cmd":1003,"d1":{{dice.First}},"d2":{{dice.Second}},"d3":{{dice.Third}},"tJpV":50000000,"iJp":false,"jpV":0}]""", result.Frame);
        }

        // The window opened in the result phase (HDTX §3.1): the dice at its root, the player's own bet with what the round returned.
        await SendTextAsync(mini, TaiXiuText(1005));
        var shown = JsonNode.Parse(await ReceiveTextAsync(mini))![1]!.AsObject();
        Assert.Equal(1005, shown["cmd"]!.GetValue<long>());
        Assert.Equal(3, shown["gS"]!.GetValue<long>());
        Assert.Equal((dice.First, dice.Second, dice.Third), (shown["d1"]!.GetValue<int>(), shown["d2"]!.GetValue<int>(), shown["d3"]!.GetValue<int>()));
        Assert.Equal($$"""{"eid":1,"v":20000,"GX":{{returned}}}""", shown["gi"]![0]!["b"]!.ToJsonString());
        Assert.Equal(50_000_000, shown["tJpV"]!.GetValue<long>());

        var balance = await pushed;
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), balance.Frame);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{(result.Retold ? "1005" : "1003")} at {result.At.TotalMilliseconds:F0} ms, the settlement's 317 at {balance.At.TotalMilliseconds:F0} ms after the close was asked");
        // The settlement is RoundDriver.SettleDelay after the close on the database's clock: its 317 comes after the 1003, or the 1005
        // told in its place.
        Assert.True(balance.At > result.At, $"317 at {balance.At}, the close's frame at {result.At}");

        // The session, ended, asked with strings: its detail.
        await SendTextAsync(peek, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        var detail = JsonNode.Parse(await ReceiveTextAsync(peek))![1]!.AsObject();
        Assert.True(detail["ended"]!.GetValue<bool>());
        Assert.Equal(round.Sid, detail["sid"]!.GetValue<long>());
        Assert.Equal(2, detail["bs"]!.AsArray().Count);

        // 1006 (TRH:40-43): the zone stops watching, answered nothing. A chat line pushed to every zone watching — the other
        // player's, who opens the window now — reaches it no more: the 1007 after it is its next frame.
        await SendTextAsync(other, TaiXiuText(1005));
        Assert.Equal(1005, JsonNode.Parse((await UntilCommandAsync(other, 1005))[^1])![1]!["cmd"]!.GetValue<long>());
        Assert.Equal(2, narrator.Watching);
        await SendTextAsync(mini, TaiXiuText(1006));
        await SendTextAsync(mini, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        Assert.True(JsonNode.Parse((await UntilCommandAsync(mini, 1007))[^1])![1]!["ended"]!.GetValue<bool>());
        Assert.Equal(1, narrator.Watching);
        await SendTextAsync(other, TaiXiuText(1011, """ "mgs":"xiu" """));
        Assert.Equal("""[5,{"cmd":1011,"fu":"genbtxshow2","mgs":"xiu","c":0}]""", (await UntilCommandAsync(other, 1011))[^1]);
        await SendTextAsync(mini, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        Assert.Equal(1007, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
    }

    /// <summary>
    /// Pha 3 C4b on the real database, the jackpot on (docs/THIET-KE-HU.md §13.8; HOP-DONG-TAI-XIU.md §3.4, §3.8, §5): an ask on Tài, a
    /// player 30,000 there against 20,000 on Xỉu — 10,000 back, 20,000 matched a side, 400 into the pool. The 1003 lays 6-6-6 with
    /// <c>iJp</c> true and what popped, the label at the seed. A 1013 before the settlement lists nothing (the round has not ended); the
    /// card socket's 317 come after the 1003 and the last one holds the share; the 1013 after lists the pop, the player's match as the
    /// 1007 of the session shows it. A close the narrator saw late is retold, as on a loaded machine: the 1004 then a 1005 in place of
    /// the 1003 (<see cref="CloseResultAsync"/>), and the rest holds the same.
    /// </summary>
    [Fact]
    public async Task A_generation_b_tai_xiu_pop_is_told_in_its_1003_paid_in_a_317_after_it_and_listed_by_1013_once_its_round_ended()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:100:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        await host.StartBusAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("genbjp01", "genbjpshow1");
        var xiu = await host.SignUpAsync("genbjp02", "genbjpshow2");
        var asker = await host.SignUpAsync("genbjp03", "genbjpshow3");
        using var card = await GenerationBCardAsync(host, tai);
        await using var consumer = await host.StartLedgerConsumerAsync();
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var peek = await GenerationBMiniAsync(host, asker);

        await SendTextAsync(mini, TaiXiuText(1005));
        Assert.Equal(50_000_000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["tJpV"]!.GetValue<long>());
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":30000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":30000,"tEB":30000,"tU":1}]""", await ReceiveTextAsync(mini));
        var afterBet = await ReceiveTextAsync(card);
        Assert.Equal(await BalancesPushedAsync(host, tai.PlayerId), afterBet);
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", await ReceiveTextAsync(other));
        Assert.True((await new TaiXiuClassicJackpotAsker(host.Db.App).AskAsync(TaiXiuClassicGame.GameId, TaiXiuClassicWire.Tai, "the tests", null, Ct)).Stands);

        var clock = Stopwatch.StartNew();
        var playing = PlayOutAsync(host, round);
        var settlement = (await UntilCommandAsync(mini, 1004))[^1];
        var result = await CloseResultAsync(mini, clock);
        if (result.Retold)
        {
            // Told late: the 1005 shows the dice and the pool the pop left — at its seed —, never the pop (no iJp, no jpV in a snapshot).
            AssertRetold(result.Frame, (6, 6, 6), pool: 50_000_000);
        }
        else
        {
            Assert.Equal("""[5,{"cmd":1003,"d1":6,"d2":6,"d3":6,"tJpV":50000000,"iJp":true,"jpV":50000400}]""", result.Frame);
        }

        var position = (await new TaiXiuWorld(host.Db).Store.ReadPositionsAsync(round.Id, Ct)).Single(p => p.PlayerId == tai.PlayerId);
        var returned = position.Refund!.Value + position.Payout!.Value;
        Assert.Equal($$"""[5,{"cmd":1004,"G":0,"GX":{{returned}},"gR":10000,"gB":30000,"gBB":20000}]""", settlement);

        // TXC:815-817: the history, asked before the round is settled, lists nothing — its pop waits for the round to end.
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        Assert.Equal("""[5,{"cmd":1013,"jpL":[]}]""", await ReceiveTextAsync(peek));
        Assert.True(
            (await new TaiXiuWorld(host.Db).Store.ReadRoundAsync(round.Id, Ct))!.Status == RoundStatus.Closed,
            "The round was settled before the 1013 was answered (the machine stalled for seconds): nothing was shown. Run it again.");

        var settled = await playing;
        Assert.Equal(RoundStatus.Settled, settled.Status);
        // HDTX §5: every 317 of the round comes after its 1003 — or the 1005 told in its place —, the pop's transfer, then the
        // settlement; the last holds both.
        var expected = await BalancesPushedAsync(host, tai.PlayerId);
        var pushes = new List<(string Frame, TimeSpan At)>();
        while (pushes.Count == 0 || pushes[^1].Frame != expected)
        {
            Assert.True(pushes.Count < 3, $"No 317 of the settled balance in {string.Join(" ", pushes.Select(p => p.Frame))}");
            pushes.Add(await ReceiveTextAtAsync(card, clock, TimeSpan.FromSeconds(60)));
        }

        Assert.All(pushes, push => Assert.True(push.At > result.At, $"317 at {push.At}, the close's frame at {result.At}"));
        Assert.All(pushes, push => Assert.Equal(317, JsonNode.Parse(push.Frame)![1]!["cmd"]!.GetValue<long>()));
        Assert.Equal(
            Gold(afterBet) + returned + 50_000_400,
            Gold(expected));

        // The history now: the pop, its time on the business clock.
        var decidedAt = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>($"SELECT decided_at FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
        var at = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).LocalTimeOf(decidedAt).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        Assert.Equal(
            $$"""[5,{"cmd":1013,"jpL":[{"sid":{{round.Sid}},"eid":"Tài","tB":20000,"tJpV":50000400,"us":[{"u":"genbjpshow1","jpV":50000400,"tB":20000}],"T":"{{at}}"}],"pBig":100,"pSl":0}]""",
            Unescape(await ReceiveTextAsync(peek)));
        // The next page: none.
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":1 """));
        Assert.Equal("""[5,{"cmd":1013,"jpL":[]}]""", await ReceiveTextAsync(peek));
        // The same session's 1007: the player's bet on Tài, less what balancing gave back, is the share's tB.
        await SendTextAsync(peek, TaiXiuText("\"1007\"", $$""" "sid":"{{round.Sid}}","aid":"1" """));
        var bets = JsonNode.Parse(await ReceiveTextAsync(peek))![1]!["bs"]!.AsArray();
        var own = Assert.Single(bets, bet => bet!["eid"]!.GetValue<int>() == TaiXiuClassicWire.Tai)!;
        Assert.Equal(20_000, own["b"]!.GetValue<long>() - own["rf"]!.GetValue<long>());
    }

    /// <summary>
    /// Phiếu B M3 on the real database, the jackpot on (docs/THIET-KE-HU.md §13.8, the client's rules image): no ask, a set result of
    /// 6-6-6 (the rule reads the round's last dice, whoever laid them — lead 17/12, Q3) and two bets on Tài — an even count — by one
    /// player, 10,000 each, against 20,000 on Xỉu: everything matched, 400 into the pool. The round pops by the game's rule (origin 2),
    /// and is told as an operator's pop is: the 1003 with <c>iJp</c> true and what popped, the label at the seed; once settled, 1013
    /// lists it with the player's 20,000 matched; the player is paid from the house (the pop's one transfer).
    /// </summary>
    [Fact]
    public async Task A_generation_b_tai_xiu_round_popped_by_the_rule_is_told_in_its_1003_and_listed_by_1013_as_an_operators_pop_is()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:100:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        await host.StartBusAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("genbrule01", "genbruleshow1");
        var xiu = await host.SignUpAsync("genbrule02", "genbruleshow2");
        var peeker = await host.SignUpAsync("genbrule03", "genbruleshow3");
        using var mini = await GenerationBMiniAsync(host, tai);
        using var other = await GenerationBMiniAsync(host, xiu);
        using var peek = await GenerationBMiniAsync(host, peeker);
        await using (var insert = host.Db.Admin.CreateCommand(
            $"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({TaiXiuClassicGame.GameId}, 6, 6, 6, 'admin:tester')"))
        {
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
        }

        // Watching the game (its 1005): the close's 1004 and 1003 come to it.
        await SendTextAsync(mini, TaiXiuText(1005));
        Assert.Equal(50_000_000, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["tJpV"]!.GetValue<long>());
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":10000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":10000,"tEB":10000,"tU":1}]""", (await UntilCommandAsync(mini, 1000))[^1]);
        await SendTextAsync(mini, TaiXiuText(1000, $$""" "b":10000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal(20_000, JsonNode.Parse((await UntilCommandAsync(mini, 1000))[^1])![1]!["tB"]!.GetValue<long>());
        await SendTextAsync(other, TaiXiuText(1000, $$""" "b":20000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":20000,"tEB":20000,"tU":1}]""", (await UntilCommandAsync(other, 1000))[^1]);

        var clock = Stopwatch.StartNew();
        var playing = PlayOutAsync(host, round);
        await UntilCommandAsync(mini, 1004);
        var result = await CloseResultAsync(mini, clock);
        if (result.Retold)
        {
            AssertRetold(result.Frame, (6, 6, 6), pool: 50_000_000);
        }
        else
        {
            Assert.Equal("""[5,{"cmd":1003,"d1":6,"d2":6,"d3":6,"tJpV":50000000,"iJp":true,"jpV":50000400}]""", result.Frame);
        }

        Assert.Equal(RoundStatus.Settled, (await playing).Status);
        Assert.Equal("1:2:rule:50000400", await host.Db.ScalarAsync<string>(
            $"SELECT gate || ':' || origin || ':' || asked_by || ':' || amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
        Assert.Equal($"{tai.PlayerId}:50000400", await host.Db.ScalarAsync<string>(
            $"""
            SELECT string_agg(a.owner_id || ':' || e.amount, ',')
              FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE t.idempotency_key = 'jackpot:pop:' || (SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id}) AND e.amount > 0
            """));

        var decidedAt = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>($"SELECT decided_at FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
        var at = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).LocalTimeOf(decidedAt).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        Assert.Equal(
            $$"""[5,{"cmd":1013,"jpL":[{"sid":{{round.Sid}},"eid":"Tài","tB":20000,"tJpV":50000400,"us":[{"u":"genbruleshow1","jpV":50000400,"tB":20000}],"T":"{{at}}"}],"pBig":100,"pSl":0}]""",
            Unescape(await ReceiveTextAsync(peek)));
    }

    /// <summary>
    /// The owner's 18/12 (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.8): the popup prints Tài's share as 100·pBig/(pBig+pSl) unrounded, so a
    /// history of one Tài and two Xỉu sent as counts printed "33.333333333333336%" over "Nổ Xỉu:". On the real database and the JSON wire:
    /// no pop ⇒ jpL empty and nothing else; one Tài ⇒ 100 and 0; then two Xỉu ⇒ 33 and 67, which the popup prints "33%" and "67%". The pops
    /// are written whole, of rounds compacted away (no round row: they ended), as a migrator would; the history counts every one.
    /// </summary>
    [Fact]
    public async Task A_generation_b_jackpot_history_tells_each_sides_share_of_the_pops_in_whole_percents_adding_up_to_100()
    {
        await using var host = await GenerationBHostAsync();
        var peeker = await host.SignUpAsync("genbpct01", "genbpctshow1");
        using var peek = await GenerationBMiniAsync(host, peeker);

        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        Assert.Equal("""[5,{"cmd":1013,"jpL":[]}]""", await ReceiveTextAsync(peek));

        await PopOfAnEndedRoundAsync(host, 900_001, TaiXiuClassicWire.Tai);
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        var tai = JsonNode.Parse(await ReceiveTextAsync(peek))![1]!.AsObject();
        Assert.Equal(["cmd", "jpL", "pBig", "pSl"], tai.Select(field => field.Key));
        Assert.Equal(900_001, Assert.Single(tai["jpL"]!.AsArray())!["sid"]!.GetValue<long>());
        Assert.Equal((100, 0), (tai["pBig"]!.GetValue<long>(), tai["pSl"]!.GetValue<long>()));

        await PopOfAnEndedRoundAsync(host, 900_002, TaiXiuClassicWire.Xiu);
        await PopOfAnEndedRoundAsync(host, 900_003, TaiXiuClassicWire.Xiu);
        await SendTextAsync(peek, TaiXiuText("\"1013\"", """ "aid":"1","L":1,"S":0 """));
        var mixed = JsonNode.Parse(await ReceiveTextAsync(peek))![1]!.AsObject();
        Assert.Equal(900_003, Assert.Single(mixed["jpL"]!.AsArray())!["sid"]!.GetValue<long>());
        var (big, small) = (mixed["pBig"]!.GetValue<long>(), mixed["pSl"]!.GetValue<long>());
        Assert.Equal((33, 67), (big, small));
        // LSH:42-44 as the popup computes it: Tài's share, then 100 less it, each printed as it is.
        var shown = 100.0 * big / (big + small);
        Assert.Equal("33%", shown.ToString(CultureInfo.InvariantCulture) + "%");
        Assert.Equal("67%", (100 - shown).ToString(CultureInfo.InvariantCulture) + "%");
    }

    /// <summary>
    /// A popped pop of Tài Xỉu 100's jackpot on <paramref name="gate"/>, of a round that is no longer there (compacted, P7b: it ended), its
    /// session <paramref name="sid"/>: written whole by the table's owner, as a migrator would.
    /// </summary>
    private static async Task PopOfAnEndedRoundAsync(GameHostOverDatabase host, long sid, int gate)
    {
        await using var insert = host.Db.Admin.CreateCommand(
            $"""
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES ({TaiXiuClassicGame.GameId}, {sid}, {sid}, {gate}, '2026-12-14T01:00:30Z', 'the tests', 2, '2026-12-14T01:00:50Z', 50000000,
                    ARRAY[6, 6, 6]::smallint[])
            """);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The <c>gold</c> of a 317 frame.</summary>
    private static long Gold(string frame) => JsonNode.Parse(frame)![1]!["As"]!["gold"]!.GetValue<long>();

    /// <summary>
    /// The frame after a bettor's 1004 at the close, and when it came on <paramref name="clock"/>: the 1003, the close told as it
    /// happened — or the 1005 of its retell, the close seen later than <see cref="TaiXiuNarrator.RetoldAfter"/> on the database's
    /// clock, as on a loaded machine. A retold close is no 1003 at all: the narrator retells it and tells nothing else of it
    /// (TaiXiuNarrator.CloseAsync), and the snapshot it pushes has the bettor's own 1004 first. The test's output says which.
    /// </summary>
    private static async Task<(string Frame, TimeSpan At, bool Retold)> CloseResultAsync(WebSocket mini, Stopwatch clock)
    {
        var (frame, at) = await ReceiveTextAtAsync(mini, clock, TimeSpan.FromSeconds(60));
        var command = JsonNode.Parse(frame)![1]!["cmd"]!.GetValue<long>();
        Assert.True(command is 1003 or 1005, $"Neither the close's 1003 nor its retell's 1005: {frame}");
        var retold = command == 1005;
        TestContext.Current.TestOutputHelper?.WriteLine(retold ? "close retold, 1003 unchecked this run" : "close told live, 1003 checked");
        return (frame, at, retold);
    }

    /// <summary>A retell's 1005 at the close (HDTX §3.1): the result phase, the round's dice at its root, the pool's label.</summary>
    private static void AssertRetold(string frame, (int First, int Second, int Third) dice, long pool)
    {
        var snapshot = JsonNode.Parse(frame)![1]!.AsObject();
        Assert.Equal(1005, snapshot["cmd"]!.GetValue<long>());
        Assert.Equal(3, snapshot["gS"]!.GetValue<long>());
        Assert.Equal(dice, (snapshot["d1"]!.GetValue<int>(), snapshot["d2"]!.GetValue<int>(), snapshot["d3"]!.GetValue<int>()));
        Assert.Equal(pool, snapshot["tJpV"]!.GetValue<long>());
    }

    /// <summary>Sunwin's client writes every cmd as a number: on its host a cmd written as a string is no command — nothing answers it.</summary>
    [Fact]
    public async Task A_sunwin_host_routes_no_cmd_written_as_a_string()
    {
        await using var host = await HostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var player = await host.SignUpAsync("sunstr01", "sunstrshow1");
        await using var mini = await MiniGameAsync(host, player, json: true);

        await mini.SendAsync(Frame(6, "MiniGame", TaiXiuPlugin, new JsonObject { ["cmd"] = "1007", ["sid"] = round.Sid, ["aid"] = 1 }));
        await mini.SendAsync(Frame(6, "MiniGame", TaiXiuPlugin, new JsonObject { ["cmd"] = "1005" }));
        await mini.SendAsync(BetHistory());

        // One queue, in order: the first answer is the marker's, a command neither string could be read as — a routed "1007" would
        // answer {cmd:1007,…} first, a routed "1005" a snapshot. And by then both strings were handled: neither made a watcher.
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal(0, host.Services.GetRequiredService<TaiXiuNarrator>().Watching);
    }

    /// <summary>A minigame frame of Tài Xỉu as the generation-B client writes it: the type as text (WHB:270-282).</summary>
    private static string TaiXiuText(long command, string? fields = null) =>
        TaiXiuText(command.ToString(CultureInfo.InvariantCulture), fields);

    private static string TaiXiuText(string command, string? fields = null) =>
        $$"""["6","MiniGame","{{TaiXiuPlugin}}",{"cmd":{{command}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";

    /// <summary>The card socket of a generation-B login, its lobby frames read: 100, 104 and the login's 317.</summary>
    private static async Task<WebSocket> GenerationBCardAsync(GameHostOverDatabase host, SignedIn player)
    {
        var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        return card;
    }

    /// <summary>The frames up to and including the first of <paramref name="command"/>, at most a few: what came before it is kept.</summary>
    private static async Task<List<string>> UntilCommandAsync(WebSocket socket, long command)
    {
        var frames = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            var frame = await ReceiveTextAtAsync(socket, Stopwatch.StartNew(), TimeSpan.FromSeconds(60));
            frames.Add(frame.Frame);
            if (JsonNode.Parse(frame.Frame)![1]?["cmd"]?.GetValue<long>() == command)
            {
                return frames;
            }
        }

        Assert.Fail($"No {command} in {string.Join(" ", frames)}");
        return frames;
    }

    /// <summary>The next text frame, and when it came on <paramref name="clock"/>; patient for <paramref name="patience"/>.</summary>
    private static async Task<(string Frame, TimeSpan At)> ReceiveTextAtAsync(WebSocket socket, Stopwatch clock, TimeSpan patience)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience);
        var buffer = new byte[64 * 1024];
        var length = 0;
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            length += received.Count;
            if (received.EndOfMessage)
            {
                return (System.Text.Encoding.UTF8.GetString(buffer, 0, length), clock.Elapsed);
            }
        }
    }
}
