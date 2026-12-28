using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BatMon;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BatMon;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn (601) end to end on the generation-B minigame socket, in JSON as the client writes it (docs/cong/go88/HOP-DONG-BAT-MON.md §5,
/// §6, §7): the real game host — its driver, store, narrator and commands —, a real database and ledger, real frames. Rounds run on a
/// short schedule of the tests' own: bets for 6 s, the payment at 7 s, the next round at 9 s.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly RoundSchedule QuickBatMonRounds =
        new(closes: TimeSpan.FromSeconds(6), settles: TimeSpan.FromSeconds(7), ends: TimeSpan.FromSeconds(9), jackpotExtra: TimeSpan.FromSeconds(1));

    /// <summary>The same bets for 6 s, then a payment 34 s after the close: a closed round that stays unpaid while a test looks at it.</summary>
    private static readonly RoundSchedule SlowPaymentBatMonRounds =
        new(closes: TimeSpan.FromSeconds(6), settles: TimeSpan.FromSeconds(40), ends: TimeSpan.FromSeconds(42), jackpotExtra: TimeSpan.FromSeconds(1));

    [Fact]
    public async Task A_bat_mon_round_is_played_on_the_minigame_socket_its_X2_told_at_its_close_and_its_result_at_its_payment()
    {
        await using var host = await BatMonHostAsync();
        var player = await host.SignUpAsync("batmon001", "batmonshow1");
        var watcher = await host.SignUpAsync("batmon002", "batmonshow2");
        using var mini = await GenerationBMiniAsync(host, player);
        var narrator = host.Services.GetRequiredService<BatMonNarrator>();

        // The player's card socket read as its frames come, each with when it came: the settlement's 317 travels the outbox (the worker's
        // consumer, then the bus), the 6006 the narrator's next read — two sockets, their order measured, never assumed (contract §9).
        using var card = await GenerationBCardAsync(host, player);
        await using var consumer = await host.StartLedgerConsumerAsync();
        var clock = Stopwatch.StartNew();
        var pushed = new ConcurrentQueue<(string Frame, TimeSpan At)>();
        using var stopCard = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var cardRead = ReadEveryFrameAtAsync(card, clock, pushed, stopCard.Token);

        // 6000: the table, whatever its phase — then the next round's bets opening (6005, or the table a late start pushes in its place).
        await SendTextAsync(mini, BatMonText(BatMonWire.Subscribe));
        var first = await BatMonFrameAsync(mini, BatMonWire.Subscribe, []);
        Assert.Equal((25_000L, 3_000L), (first["tFB"]!.GetValue<long>(), first["tFD"]!.GetValue<long>()));
        var seen = new List<JsonObject>();
        var sid = await BatMonBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<BatMonRoundView>().Current!;
        Assert.Equal(sid, round.Counter);

        // A zone joining while bets are taken: its countdown to the payment, its gold, nothing of the round's X2 or result (§7).
        using var watching = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(watching, BatMonText(BatMonWire.Subscribe));
        var joined = await BatMonFrameAsync(watching, BatMonWire.Subscribe, []);
        Assert.Equal((sid, 2L), (joined["sid"]!.GetValue<long>(), joined["gS"]!.GetValue<long>()));
        Assert.InRange(joined["rmT"]!.GetValue<long>(), 1, 7_000);
        Assert.Equal(Grant, joined["p"]!["m"]!.GetValue<long>());
        Assert.Null(joined["bse"]);
        Assert.Null(joined["rs"]);
        Assert.Equal(2, narrator.Watching);
        var watcherSeen = new List<JsonObject>();

        // 6002: one chip on eid 101, answered with every gate's own and table total.
        await SendTextAsync(mini, BatMonText(BatMonWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":101 """));
        Assert.Equal(
            """[{"eid":100,"b":0,"v":0},{"eid":101,"b":10000,"v":10000},{"eid":102,"b":0,"v":0},{"eid":103,"b":0,"v":0},{"eid":104,"b":0,"v":0},"""
            + """{"eid":105,"b":0,"v":0},{"eid":106,"b":0,"v":0},{"eid":107,"b":0,"v":0}]""",
            (await BatMonFrameAsync(mini, BatMonWire.Bet, seen))["bs"]!.ToJsonString());

        // Refused, each in the error frame without a "c" (§6.10) — nothing moved: an eid that is no gate, a chip under the minimum, a
        // round not this one.
        foreach (var (fields, words) in new[]
        {
            ($""" "b":10000,"sid":{sid},"aid":1,"eid":99 """, BatMonMessages.InvalidBet),
            ($""" "b":500,"sid":{sid},"aid":1,"eid":100 """, BatMonMessages.BelowMinimum),
            ($""" "b":10000,"sid":{sid - 1},"aid":1,"eid":100 """, BatMonMessages.BettingClosed),
        })
        {
            await SendTextAsync(mini, BatMonText(BatMonWire.Bet, fields));
            var refused = await BatMonFrameAsync(mini, BatMonWire.Error, seen);
            Assert.Equal(words, refused["mgs"]!.GetValue<string>());
            Assert.Equal("cmd,mgs", string.Join(',', refused.Select(field => field.Key)));
        }

        // 6010 ("đặt lại", no sid): the other seven gates at once, each added, answered with ONE 6002 (§6.2, question 5).
        await SendTextAsync(
            mini,
            BatMonText(
                BatMonWire.Rebet,
                $""" "b":[{BatMonChip(100, 5_000)},{BatMonChip(102, 4_000)},{BatMonChip(103, 3_000)},{BatMonChip(104, 2_000)},{BatMonChip(105, 1_000)},{BatMonChip(106, 1_000)},{BatMonChip(107, 2_000)}],"aid":1,"iRB":true """));
        Assert.Equal(
            """[{"eid":100,"b":5000,"v":5000},{"eid":101,"b":10000,"v":10000},{"eid":102,"b":4000,"v":4000},{"eid":103,"b":3000,"v":3000},"""
            + """{"eid":104,"b":2000,"v":2000},{"eid":105,"b":1000,"v":1000},{"eid":106,"b":1000,"v":1000},{"eid":107,"b":2000,"v":2000}]""",
            (await BatMonFrameAsync(mini, BatMonWire.Bet, seen))["bs"]!.ToJsonString());
        long[] stakes = [5_000, 10_000, 4_000, 3_000, 2_000, 1_000, 1_000, 2_000];
        var staked = stakes.Sum();
        Assert.Equal(Grant - staked, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // 6008: told back to every zone at the table, its writer's too, under its writer's id (a string) and name, c 0.
        await SendTextAsync(mini, BatMonText(BatMonWire.Chat, """ "mgs":"chao ban" """));
        var line = $$"""{"cmd":6008,"uid":"{{BatMonId(player)}}","fu":"batmonshow1","mgs":"chao ban","c":0}""";
        Assert.Equal(line, WithoutTime(await BatMonFrameAsync(mini, BatMonWire.Chat, seen)));
        Assert.Equal(line, WithoutTime(await BatMonFrameAsync(watching, BatMonWire.Chat, watcherSeen)));

        // 6016: every player at the table, the most gold first, each with the gold the ledger holds and an avatar of the atlas.
        await SendTextAsync(mini, BatMonText(BatMonWire.Players, """ "pS":25,"pI":0 """));
        var players = await BatMonFrameAsync(mini, BatMonWire.Players, seen);
        Assert.Equal(2, players["tC"]!.GetValue<long>());
        Assert.Equal(
            $$"""[{{BatMonPlayerJson(watcher, "batmonshow2", Grant)}},{{BatMonPlayerJson(player, "batmonshow1", Grant - staked)}}]""",
            players["ps"]!.ToJsonString());

        // 6011 with the jackpot off: an empty list, answered all the same.
        await SendTextAsync(mini, BatMonText(BatMonWire.JackpotHistory));
        Assert.Equal("[]", (await BatMonFrameAsync(mini, BatMonWire.JackpotHistory, seen))["jpl"]!.ToJsonString());

        // 6026 once the close has drawn the X2 cells — and the four cells as the round's row holds them.
        var bonus = await BatMonFrameAsync(mini, BatMonWire.BonusEntries, seen, retold: table => table["bse"] is not null);
        var closed = (await host.Services.GetRequiredService<IBatMonRoundStore>().ReadRoundAsync(round.Id, Ct))!;
        Assert.NotNull(closed.Bonus);
        Assert.Equal(BatMonCellsJson(closed.Bonus.Cells), bonus["bse"]!.ToJsonString());

        // Nothing of the round's X2 before its 6026, nothing of its result before its 6006 — on either socket.
        AssertNothingOfTheBatMonRound(seen, bonusToo: true);
        var watcherBonus = await BatMonFrameAsync(watching, BatMonWire.BonusEntries, watcherSeen, retold: table => table["bse"] is not null);
        Assert.Equal(BatMonCellsJson(closed.Bonus.Cells), watcherBonus["bse"]!.ToJsonString());
        AssertNothingOfTheBatMonRound(watcherSeen, bonusToo: true);

        // The watcher joins again between the close and the payment: its table shows the X2 cells and still no result (§6.1, §7) — or,
        // the payment come first, the result phase, rs and all.
        await SendTextAsync(watching, BatMonText(BatMonWire.Subscribe));
        var rejoined = await BatMonFrameAsync(watching, BatMonWire.Subscribe, watcherSeen);
        JsonObject? watcherPaid = null;
        if (rejoined["gS"]!.GetValue<long>() == 2)
        {
            Assert.Equal(BatMonCellsJson(closed.Bonus.Cells), rejoined["bse"]!.ToJsonString());
            Assert.Null(rejoined["rs"]);
        }
        else
        {
            // The payment told first: the table is the result phase's, the 6006 maybe read on the way to it.
            Assert.Equal(3, rejoined["gS"]!.GetValue<long>());
            watcherPaid = rejoined;
            watcherSeen.Clear();
            watcherSeen.Add(rejoined);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Bát Môn: the table between the close and the payment came in gS {rejoined["gS"]}");

        // 6006 once the settlement has committed: the four cells the close wrote and what the player got back by the contract's rule —
        // stake included —, the ledger's balance after it.
        var paid = await BatMonFrameAsync(mini, BatMonWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var paidAt = clock.Elapsed;
        Assert.Equal((short)3, await host.Db.ScalarAsync<short>($"SELECT status FROM game.batmon_round WHERE id = {round.Id}"));
        var outcome = closed.Outcome!.Cells;
        var returned = Enumerable.Range(0, Wheels.Gates).Sum(gate => BatMonReturnOf(stakes[gate], gate, outcome, closed.Bonus.Cells));
        Assert.True(returned > 0);
        Assert.Equal(Grant - staked + returned, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(BatMonCellsJson(outcome), paid["rs"]!["d"]!.ToJsonString());
        if (paid["cmd"]!.GetValue<long>() == BatMonWire.End)
        {
            Assert.Equal(returned, paid["p"]!["wm"]!.GetValue<long>());
            Assert.Equal((18_000L, false), (paid["tFP"]!.GetValue<long>(), paid["iJp"]!.GetValue<bool>()));
            Assert.Null(paid["tfjpA"]);
            Assert.Null(paid["tJpV"]);
        }

        AssertNothingOfTheBatMonRound(seen, bonusToo: false);

        // The settlement's 317 on the card socket, its gold the ledger's after the payment: before or after the 6006, as it came — the
        // order is written down, not held (the lead, 17/12: a client without V-BM-4 moves its balance label early; display only).
        var settled = await BalancesPushedAsync(host, player.PlayerId);
        var deadline = clock.Elapsed + TimeSpan.FromSeconds(15);
        while (!pushed.Any(frame => frame.Frame == settled))
        {
            Assert.True(clock.Elapsed < deadline, $"No 317 {settled} on the card socket: {string.Join(" | ", pushed.Select(frame => $"{frame.At.TotalMilliseconds:F0} {frame.Frame}"))}");
            await Task.Delay(50, Ct);
        }

        var balanceAt = pushed.First(frame => frame.Frame == settled).At;
        await stopCard.CancelAsync();
        await cardRead;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Bát Môn: the settlement's 317 at {balanceAt.TotalMilliseconds:F0} ms, the {(paid["cmd"]!.GetValue<long>() == BatMonWire.End ? "6006" : "6000 told in its place")} "
            + $"at {paidAt.TotalMilliseconds:F0} ms: {(balanceAt < paidAt ? "317 first" : "6006 first")}");

        // The watcher who did not bet: the same result, nothing of its own.
        watcherPaid ??= await BatMonFrameAsync(watching, BatMonWire.End, watcherSeen, retold: table => table["gS"]!.GetValue<long>() == 3);
        Assert.Equal(paid["rs"]!.ToJsonString(), watcherPaid["rs"]!.ToJsonString());
        if (watcherPaid["cmd"]!.GetValue<long>() == BatMonWire.End)
        {
            Assert.Equal("""{"wm":0}""", watcherPaid["p"]!.ToJsonString());
        }

        AssertNothingOfTheBatMonRound(watcherSeen, bonusToo: false);

        // The next round: its 6005, its sid one more (the client's "đặt lại" needs it, §6); 6001 and the zone watches no more.
        var next = await BatMonFrameAsync(mini, BatMonWire.Start, seen, retold: table => table["gS"]!.GetValue<long>() == 2 && table["bse"] is null);
        Assert.Equal(sid + 1, next["sid"]!.GetValue<long>());
        await SendTextAsync(watching, BatMonText(BatMonWire.Unsubscribe));
        await UntilAsync(() => Task.FromResult(narrator.Watching == 1 ? "left" : null), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task A_bat_mon_pop_lays_its_pattern_tells_its_dragon_and_shows_in_the_history_only_once_paid()
    {
        await using var host = await BatMonHostAsync(new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:601:Enabled"] = "true",
        });
        var player = await host.SignUpAsync("batmon011", "batmonshow11");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, BatMonText(BatMonWire.Subscribe));
        var first = await BatMonFrameAsync(mini, BatMonWire.Subscribe, []);
        Assert.NotNull(first["tJpV"]);
        var seen = new List<JsonObject>();
        var sid = await BatMonBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<BatMonRoundView>().Current!;

        // Gate 3 (eid 103) bet, then the operator's ask on it.
        await SendTextAsync(mini, BatMonText(BatMonWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":103 """));
        await BatMonFrameAsync(mini, BatMonWire.Bet, seen);
        var asked = await new BatMonJackpotAsker(host.Services.GetRequiredService<NpgsqlDataSource>()).AskAsync(BatMonGame.GameId, 3, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // Closed: the pop is decided and written — and still neither its pattern nor its winners are told before the payment.
        await BatMonFrameAsync(mini, BatMonWire.BonusEntries, seen, retold: table => table["bse"] is not null);
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
        await SendTextAsync(mini, BatMonText(BatMonWire.JackpotHistory));
        var before = await BatMonFrameAsync(mini, BatMonWire.JackpotHistory, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        if (before["cmd"]!.GetValue<long>() == BatMonWire.JackpotHistory)
        {
            Assert.Equal("[]", before["jpl"]!.ToJsonString());
        }

        // 6006: the four wheels on gate 3, the dragon, the pool back at its seed, the share in wm.
        var paid = await BatMonFrameAsync(mini, BatMonWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var popped = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        var bonus = (await host.Services.GetRequiredService<IBatMonRoundStore>().ReadRoundAsync(round.Id, Ct))!.Bonus!.Cells;
        Assert.Equal("[3,11,19,27]", paid["rs"]!["d"]!.ToJsonString());
        if (paid["cmd"]!.GetValue<long>() == BatMonWire.End)
        {
            Assert.Equal((true, 5_000L, 50_000_000L), (paid["iJp"]!.GetValue<bool>(), paid["tfjpA"]!.GetValue<long>(), paid["tJpV"]!.GetValue<long>()));
            Assert.Equal(BatMonReturnOf(10_000, 3, [3, 11, 19, 27], bonus) + popped, paid["p"]!["wm"]!.GetValue<long>());
        }

        // 6011 now lists it: when, how much, the four cells — bare —, the player's stake and share.
        await SendTextAsync(mini, BatMonText(BatMonWire.JackpotHistory));
        var history = (await BatMonFrameAsync(mini, BatMonWire.JackpotHistory, seen))["jpl"]!.AsArray();
        Assert.Single(history);
        Assert.Equal(popped, history[0]!["tJpV"]!.GetValue<long>());
        Assert.Equal("[3,11,19,27]", history[0]!["rs"]!.ToJsonString());
        Assert.Equal($$"""[{"u":"batmonshow11","b":10000,"jpV":{{popped}}}]""", history[0]!["us"]!.ToJsonString());
    }

    /// <summary>
    /// A narrator that starts between a pop's close and its payment — a host started mid-round (the lead's review of 2026-12-17, point 3) —
    /// tells the amount popped, never the seed the pool is already back at: that would tell the pop before the 6006. A second narrator from the
    /// host's own services, started while the popped round waits 34 s for its payment: its table's pool (tJpV) is what the round popped.
    /// </summary>
    [Fact]
    public async Task A_bat_mon_narrator_started_between_a_pops_close_and_its_payment_shows_what_it_popped()
    {
        await using var host = await BatMonHostAsync(
            new Dictionary<string, string> { ["Identity:RegistrationOpen"] = "false", ["Jackpot:Games:601:Enabled"] = "true" },
            SlowPaymentBatMonRounds,
            openSwitch: false);
        var player = await host.SignUpAsync("batmon012", "batmonshow12");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, BatMonText(BatMonWire.Subscribe));
        await BatMonFrameAsync(mini, BatMonWire.Subscribe, []);
        // The switch opened once the zone watches: the first round's 6005 comes to it. Opened before, the round could open first — its table
        // then the answer to the 6000, and the next 6005 a whole slow round (42 s) away, past a frame's 15 s.
        await OpenBatMonAsync(host);
        var seen = new List<JsonObject>();
        var sid = await BatMonBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<BatMonRoundView>().Current!;
        await SendTextAsync(mini, BatMonText(BatMonWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":103 """));
        await BatMonFrameAsync(mini, BatMonWire.Bet, seen);
        var asked = await new BatMonJackpotAsker(host.Services.GetRequiredService<NpgsqlDataSource>()).AskAsync(BatMonGame.GameId, 3, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        await BatMonFrameAsync(mini, BatMonWire.BonusEntries, seen, retold: table => table["bse"] is not null);
        var popped = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        Assert.Equal(50_000_100L, popped);
        Assert.Equal(50_000_000L, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {BatMonGame.GameId}"));

        await using var late = ActivatorUtilities.CreateInstance<BatMonNarrator>(host.Services);
        await late.StartAsync(Ct);
        var watcher = late.Watch(player.PlayerId, "batmonshow12", null, new InlineZone());
        SocketConnection.Outgoing[]? table = null;
        await UntilAsync(async () => (table = await late.TableAsync(watcher, WebSocketMessageType.Text, Ct)) is null ? null : "told", TimeSpan.FromSeconds(15));

        var body = JsonNode.Parse(Assert.Single(table!).Bytes)!.AsArray()[1]!.AsObject();
        Assert.Equal(BatMonWire.Subscribe, body["cmd"]!.GetValue<long>());
        Assert.Equal(popped, body["tJpV"]!.GetValue<long>());
        // Read while the round still waited for its payment.
        Assert.Equal(BatMonRoundStatus.Closed, (await host.Services.GetRequiredService<IBatMonRoundStore>().ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The generation-B lobby's 10000 (§11): Bát Môn's row under its client's gid 99 — <c>b</c> 0, the pool at its seed, no <c>lRs</c> —
    /// beside Trên Dưới's, while its jackpot runs and its game is open; its game closed, the row goes at the pump's next reading.
    /// </summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_bat_mon_s_jackpot_under_99_while_it_runs_and_its_game_is_open()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:601:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(BatMonGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("batmon021", "batmonshow21");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(
            $$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}},{"J":50000000,"aid":1,"b":0,"gid":99}]}]""",
            await ReceiveLobbyRowsAsync(mini));

        Assert.NotNull(await switches.SetAsync(BatMonGame.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Its game open, its jackpot off (no switch for it): no row of 99 — one without <c>J</c> would show <c>undefined</c>.</summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_no_bat_mon_row_while_its_jackpot_is_off()
    {
        await using var host = await GenerationBHostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(BatMonGame.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {BatMonGame.GameId}"));
        var player = await host.SignUpAsync("batmon022", "batmonshow22");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Sunwin's host has no Bát Môn: none of its parts is built and nobody drives its rounds.</summary>
    [Fact]
    public async Task A_sunwin_host_has_no_bat_mon()
    {
        await using var host = await HostAsync();

        Assert.Null(host.Services.GetService<BatMonNarrator>());
        Assert.Null(host.Services.GetService<BatMonCommands>());
        Assert.Null(host.Services.GetService<BatMonDriver>());
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {BatMonGame.GameId} AND holder_id IS NOT NULL"));
    }

    /// <summary>
    /// A generation-B host whose Bát Môn plays on the tests' schedule — its store in place of the host's own (the last registration is the
    /// one resolved) — and on the real clock, as Keno 2415's (its driver waits on its clock, its store decides on the database's), its
    /// switch opened unless <paramref name="openSwitch"/> is false: a test that must watch before the first round opens opens it then
    /// (<see cref="OpenBatMonAsync"/>).
    /// </summary>
    private async Task<GameHostOverDatabase> BatMonHostAsync(
        IReadOnlyDictionary<string, string>? settings = null, RoundSchedule? schedule = null, bool openSwitch = true)
    {
        var host = await GenerationBHostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IBatMonRoundStore>(provider => new BatMonRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetService<ILogger<BatMonRoundStore>>())
            {
                Schedule = schedule ?? QuickBatMonRounds,
            });
        });
        if (openSwitch)
        {
            await OpenBatMonAsync(host);
        }

        return host;
    }

    /// <summary>Opens Bát Môn's switch (closed by V750): its driver opens a round at its next look.</summary>
    private static async Task OpenBatMonAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BatMonGame.GameId, open: true, "the tests", "open for the tests", Ct));

    /// <summary>The round taking bets: its 6005 — or the table a late start pushes in its place, still counting down —, its sid.</summary>
    private static async Task<long> BatMonBettingAsync(WebSocket socket, List<JsonObject> seen)
    {
        var start = await BatMonFrameAsync(
            socket,
            BatMonWire.Start,
            [],
            retold: table => table["gS"]!.GetValue<long>() == 2 && table["bse"] is null && table["rmT"]!.GetValue<long>() >= 5_000);
        seen.Clear();
        return start["sid"]!.GetValue<long>();
    }

    /// <summary>
    /// The body of the next frame of <paramref name="command"/> — or of the table (6000) a late telling pushes in its place, when
    /// <paramref name="retold"/> says it is one —, every frame before it and it kept in <paramref name="seen"/>.
    /// </summary>
    private static async Task<JsonObject> BatMonFrameAsync(WebSocket socket, long command, List<JsonObject> seen, Func<JsonObject, bool>? retold = null)
    {
        for (var frames = 0; frames < 96; frames++)
        {
            var frame = JsonNode.Parse(await ReceiveTextAsync(socket))!.AsArray();
            Assert.Equal(5, frame[0]!.GetValue<long>());
            var body = frame[1]!.AsObject();
            seen.Add(body);
            var cmd = body["cmd"]!.GetValue<long>();
            if (cmd == command)
            {
                return body;
            }

            if (cmd == BatMonWire.Subscribe && retold is not null && retold(body))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{command} retold as a table");
                return body;
            }
        }

        Assert.Fail($"No {command} among the next 96 frames.");
        return null!;
    }

    /// <summary>
    /// §7 on the frames of a round told up to its 6026 (<paramref name="bonusToo"/>) or its 6006: no result anywhere, and no X2 cell before
    /// the one frame that tells them.
    /// </summary>
    private static void AssertNothingOfTheBatMonRound(List<JsonObject> seen, bool bonusToo)
    {
        Assert.NotEmpty(seen);
        foreach (var body in seen.Take(seen.Count - 1))
        {
            Assert.Null(body["rs"]);
            if (bonusToo)
            {
                Assert.Null(body["bse"]);
            }
        }
    }

    /// <summary>The contract's rule (§2, §8.1), written out here: 0, or the stake times 1 + the wheels on the gate, an X2 cell counting 2.</summary>
    private static long BatMonReturnOf(long stake, int gate, IReadOnlyList<int> cells, IReadOnlyList<int> bonus)
    {
        var counted = 0;
        for (var wheel = 0; wheel < 4; wheel++)
        {
            if (cells[wheel] % 8 == gate)
            {
                counted += cells[wheel] == bonus[wheel] ? 2 : 1;
            }
        }

        return counted == 0 ? 0 : stake * (1 + counted);
    }

    /// <summary>
    /// Every text frame of <paramref name="socket"/> into <paramref name="into"/> as it comes, with when it came on <paramref name="clock"/>,
    /// until <paramref name="stop"/> — the socket aborted then, the test done with it.
    /// </summary>
    private static async Task ReadEveryFrameAtAsync(WebSocket socket, Stopwatch clock, ConcurrentQueue<(string Frame, TimeSpan At)> into, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var length = 0;
                while (true)
                {
                    var received = await socket.ReceiveAsync(buffer.AsMemory(length), stop);
                    Assert.Equal(WebSocketMessageType.Text, received.MessageType);
                    length += received.Count;
                    if (received.EndOfMessage)
                    {
                        break;
                    }
                }

                into.Enqueue((System.Text.Encoding.UTF8.GetString(buffer, 0, length), clock.Elapsed));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    private static string BatMonCellsJson(IReadOnlyList<int> cells) => "[" + string.Join(',', cells) + "]";

    private static string WithoutTime(JsonObject line)
    {
        Assert.True(line["tst"]!.GetValue<long>() > 0);
        var copy = line.DeepClone().AsObject();
        copy.Remove("tst");
        return copy.ToJsonString();
    }

    private static string BatMonPlayerJson(SignedIn player, string displayName, long gold) =>
        $$"""{"dn":"{{displayName}}","m":{{gold}},"a":"{{BatMonFrames.Avatar(AvatarNames.IdFor(player.PlayerId, null))}}"}""";

    private static string BatMonId(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static string BatMonChip(int eid, long amount) => $$"""{"eid":{{eid}},"v":{{amount}}}""";

    /// <summary>A minigame frame of Bát Môn as the generation-B client writes it (EGR:28-85): the type as text.</summary>
    private static string BatMonText(long command, string? fields = null) =>
        $$"""["6","MiniGame","{{BatMonWire.Plugin}}",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";
}
