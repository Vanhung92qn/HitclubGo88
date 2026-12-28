using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TamHoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.TamHoa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa (602) end to end on the generation-B minigame socket, in JSON as the client writes it (docs/cong/go88/HOP-DONG-TAM-HOA.md §5,
/// §6, §7): the real game host — its driver, store, narrator and commands —, a real database and ledger, real frames. Rounds run on a
/// short schedule of the tests' own: bets for 6 s, the payment at 7 s, the next round at 9 s.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly RoundSchedule QuickTamHoaRounds =
        new(closes: TimeSpan.FromSeconds(6), settles: TimeSpan.FromSeconds(7), ends: TimeSpan.FromSeconds(9));

    /// <summary>The same bets for 6 s, then a payment 34 s after the close: a closed round that stays unpaid while a test looks at it.</summary>
    private static readonly RoundSchedule SlowPaymentTamHoaRounds =
        new(closes: TimeSpan.FromSeconds(6), settles: TimeSpan.FromSeconds(40), ends: TimeSpan.FromSeconds(42));

    [Fact]
    public async Task A_tam_hoa_round_is_played_on_the_minigame_socket_its_hash_told_at_its_open_and_its_result_only_at_its_payment()
    {
        await using var host = await TamHoaHostAsync();
        var player = await host.SignUpAsync("tamhoa001", "tamhoashow1");
        var watcher = await host.SignUpAsync("tamhoa002", "tamhoashow2");
        using var mini = await GenerationBMiniAsync(host, player);
        var narrator = host.Services.GetRequiredService<TamHoaNarrator>();

        // 11000: the table, whatever its phase — its timings, its pool (the jackpot off: the seed, told all the same, §8.4) —, then the next
        // round's bets opening (11005, or the table a late start pushes in its place).
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var first = await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, []);
        Assert.Equal((15_000L, 5_000L), (first["tFB"]!.GetValue<long>(), first["tFD"]!.GetValue<long>()));
        Assert.Equal(5_000_000L, first["tJpV"]!.GetValue<long>());
        Assert.Equal("""{"b":[{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0}]}""", first["p"]!.ToJsonString());
        Assert.NotNull(first["cH"]);
        var seen = new List<JsonObject>();
        var (sid, md5) = await TamHoaBettingAsync(host, mini, first, seen);
        var round = host.Services.GetRequiredService<TamHoaRoundView>().Current!;
        Assert.Equal((sid, round.Md5), (round.Counter, md5));
        Assert.Matches("^[0-9a-f]{64}$", md5);

        // A zone joining while bets are taken: its countdown to the end of tFB, the round's hash, nothing of its result (§7).
        using var watching = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(watching, TamHoaText(TamHoaWire.Subscribe));
        var joined = await TamHoaFrameAsync(watching, TamHoaWire.Subscribe, []);
        Assert.Equal((sid, 2L, md5), (joined["sid"]!.GetValue<long>(), joined["gS"]!.GetValue<long>(), joined["md5"]!.GetValue<string>()));
        Assert.InRange(joined["rmT"]!.GetValue<long>(), 1, 7_000);
        Assert.Equal(2, narrator.Watching);
        var watcherSeen = new List<JsonObject> { joined };

        // 11002 {b, aid, eid}, no sid: one chip on gate 2, answered with the player's own on each of the three gates.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Bet, """ "b":10000,"aid":1,"eid":2 """));
        Assert.Equal(
            """[{"eid":1,"b":0},{"eid":2,"b":10000},{"eid":3,"b":0}]""",
            (await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen))["bs"]!.ToJsonString());

        // Refused, each in the error frame without a "c" (§6.9) — nothing moved: an eid that is no gate, a chip under the minimum, a chip
        // not whole thousands, an 11010 for a round not this one, an 11010 naming a gate twice. That last names a round not this one too: its
        // shape is refused before its round is looked up — "invalid", not "too late" (the rules refuse a gate twice as well, but only once the
        // request reaches the store, on the round taking bets).
        foreach (var (command, fields, words) in new[]
        {
            (TamHoaWire.Bet, """ "b":10000,"aid":1,"eid":4 """, TamHoaMessages.InvalidBet),
            (TamHoaWire.Bet, """ "b":500,"aid":1,"eid":1 """, TamHoaMessages.BelowMinimum),
            (TamHoaWire.Bet, """ "b":1500,"aid":1,"eid":1 """, TamHoaMessages.InvalidBet),
            (TamHoaWire.Rebet, $""" "b":[{TamHoaChip(1, 1_000)}],"sid":{sid - 1},"aid":1,"iRB":false """, TamHoaMessages.BettingClosed),
            (TamHoaWire.Rebet, $""" "b":[{TamHoaChip(1, 1_000)},{TamHoaChip(1, 1_000)}],"sid":{sid - 1},"aid":1,"iRB":false """, TamHoaMessages.InvalidBet),
        })
        {
            await SendTextAsync(mini, TamHoaText(command, fields));
            var refused = await TamHoaFrameAsync(mini, TamHoaWire.Error, seen);
            Assert.Equal(words, refused["mgs"]!.GetValue<string>());
            Assert.Equal("cmd,mgs", string.Join(',', refused.Select(field => field.Key)));
        }

        // 11010 (its sid the round's): the three gates at once, each added, answered with ONE 11002 of the running totals (§6.2, question 8).
        await SendTextAsync(
            mini,
            TamHoaText(TamHoaWire.Rebet, $""" "b":[{TamHoaChip(1, 5_000)},{TamHoaChip(2, 3_000)},{TamHoaChip(3, 2_000)}],"sid":{sid},"aid":1,"iRB":false """));
        Assert.Equal(
            """[{"eid":1,"b":5000},{"eid":2,"b":13000},{"eid":3,"b":2000}]""",
            (await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen))["bs"]!.ToJsonString());
        long[] stakes = [5_000, 13_000, 2_000];
        var staked = stakes.Sum();
        Assert.Equal(Grant - staked, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // 11008: told back to every zone at the table, its writer's too, under its writer's id (a string) and name.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Chat, """ "mgs":"chao ban" """));
        var line = $$"""{"cmd":11008,"uid":"{{TamHoaId(player)}}","fu":"tamhoashow1","mgs":"chao ban"}""";
        Assert.Equal(line, (await TamHoaFrameAsync(mini, TamHoaWire.Chat, seen)).ToJsonString());
        Assert.Equal(line, (await TamHoaFrameAsync(watching, TamHoaWire.Chat, watcherSeen)).ToJsonString());

        // 11016 {pS, pI}: every player at the table, the most gold first, each with the gold the ledger holds and an avatar of the atlas.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Players, """ "pS":25,"pI":0 """));
        var players = await TamHoaFrameAsync(mini, TamHoaWire.Players, seen);
        Assert.Equal(2, players["tC"]!.GetValue<long>());
        Assert.Equal(
            $$"""[{{TamHoaPlayerJson(watcher, "tamhoashow2", Grant)}},{{TamHoaPlayerJson(player, "tamhoashow1", Grant - staked)}}]""",
            players["ps"]!.ToJsonString());
        // A page of one, the second: the poorer.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Players, """ "pS":1,"pI":1 """));
        players = await TamHoaFrameAsync(mini, TamHoaWire.Players, seen);
        Assert.Equal($$"""[{{TamHoaPlayerJson(player, "tamhoashow1", Grant - staked)}}]""", players["ps"]!.ToJsonString());

        // 11011 with no pop yet: an empty list, answered all the same.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.JackpotHistory));
        Assert.Equal("[]", (await TamHoaFrameAsync(mini, TamHoaWire.JackpotHistory, seen))["jpl"]!.ToJsonString());

        // The watcher joins again after the close and before the payment — or after it: betting still, the hash, no result; or the result
        // phase, rs and all.
        var view = host.Services.GetRequiredService<TamHoaRoundView>();
        await UntilAsync(() => Task.FromResult(view.Current is { Status: not TamHoaRoundStatus.Open } ? "closed" : null), TimeSpan.FromSeconds(15));
        await SendTextAsync(watching, TamHoaText(TamHoaWire.Subscribe));
        var rejoined = await TamHoaFrameAsync(watching, TamHoaWire.Subscribe, watcherSeen);
        JsonObject? watcherPaid = null;
        if (rejoined["gS"]!.GetValue<long>() == 2)
        {
            Assert.Equal(md5, rejoined["md5"]!.GetValue<string>());
            Assert.InRange(rejoined["rmT"]!.GetValue<long>(), 0, 1_000);
        }
        else
        {
            Assert.Equal(3, rejoined["gS"]!.GetValue<long>());
            watcherPaid = rejoined;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Tam Hoa: the table after the close came in gS {rejoined["gS"]}");

        // 11006 once the settlement has committed: the result the round's row shows, its string hashing to the hash told at the open (a
        // round no lever chose), the stake back times 2.94 on the gate shown — stake included —, the ledger's balance after it.
        var paid = await TamHoaFrameAsync(mini, TamHoaWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var settled = (await host.Services.GetRequiredService<ITamHoaRoundStore>().ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(TamHoaRoundStatus.Settled, settled.Status);
        var reveal = settled.Reveal!;
        Assert.Equal(ResultSource.Drawn, reveal.Source);
        var returned = stakes[reveal.Result - 1] * 294 / 100;
        Assert.Equal(Grant - staked + returned, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        var text = reveal.ResultText(sid);
        Assert.Equal(md5, Commitment.HashOf(text));
        Assert.Equal((reveal.Result, text), (paid["rs"]!["rs"]!.GetValue<int>(), paid["rs"]!["t"]!.GetValue<string>()));
        Assert.Equal("[" + string.Join(',', reveal.Reels.Symbols) + "]", paid["jpR"]!.ToJsonString());
        // The jackpot off: the pool neither grows nor pops, and is told all the same (§8.4).
        Assert.Equal(5_000_000L, paid["JNV"]!.GetValue<long>());
        if (paid["cmd"]!.GetValue<long>() == TamHoaWire.End)
        {
            Assert.Equal($$"""{"wm":{{returned}},"jpV":0}""", paid["p"]!.ToJsonString());
            Assert.Equal(28_000L, paid["tFP"]!.GetValue<long>());
            Assert.Equal(md5, paid["md5"]!.GetValue<string>());
            // Every gate: the odds of the one shown, the table's stake and one player on each.
            Assert.Equal(
                "[" + string.Join(',', Enumerable.Range(1, 3).Select(gate =>
                    $$"""{"eid":{{gate}},"od":{{(gate == reveal.Result ? "2.94" : "0")}},"v":{{stakes[gate - 1]}},"pc":1}""")) + "]",
                paid["rs"]!["b"]!.ToJsonString());
        }

        AssertNothingOfTheTamHoaRound(seen, reveal.Key, sid);

        // 11007 while bets were taken, each time the table changed, the last after the close: one player, the table's stake — no number of a
        // gate before the 11006 (§6.3).
        var told = seen.Where(body => body["cmd"]!.GetValue<long>() == TamHoaWire.UpdateBetting).ToList();
        Assert.NotEmpty(told);
        Assert.Equal($$"""{"cmd":11007,"tbU":1,"tbM":{{staked}}}""", told[^1].ToJsonString());

        // The watcher who did not bet: the same result, nothing of its own.
        watcherPaid ??= await TamHoaFrameAsync(watching, TamHoaWire.End, watcherSeen, retold: table => table["gS"]!.GetValue<long>() == 3);
        Assert.Equal(paid["rs"]!["t"]!.ToJsonString(), watcherPaid["rs"]!["t"]!.ToJsonString());
        Assert.Equal("""{"wm":0,"jpV":0}""", new JsonObject { ["wm"] = watcherPaid["p"]!["wm"]!.GetValue<long>(), ["jpV"] = watcherPaid["p"]!["jpV"]!.GetValue<long>() }.ToJsonString());
        AssertNothingOfTheTamHoaRound(watcherSeen, reveal.Key, sid);

        // The next round: its 11005, its sid one more (the client's "đặt lại" sends it back, §6), a hash of its own; its table's road ends
        // with the round just paid. 11001 and the zone watches no more.
        var next = await TamHoaFrameAsync(mini, TamHoaWire.Start, seen, retold: table => table["gS"]!.GetValue<long>() == 2);
        Assert.Equal(sid + 1, next["sid"]!.GetValue<long>());
        Assert.NotEqual(md5, next["md5"]!.GetValue<string>());
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var road = (await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, seen))["htr"]!.AsArray();
        Assert.Equal($$"""{"rs":{{reveal.Result}},"sid":{{sid}}}""", road[^1]!.ToJsonString());
        await SendTextAsync(watching, TamHoaText(TamHoaWire.Unsubscribe));
        await UntilAsync(() => Task.FromResult(narrator.Watching == 1 ? "left" : null), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task A_tam_hoa_pop_lays_its_gate_and_four_coins_pays_its_share_apart_and_shows_in_the_history_only_once_paid()
    {
        await using var host = await TamHoaHostAsync(new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:602:Enabled"] = "true",
        });
        var player = await host.SignUpAsync("tamhoa011", "tamhoashow11");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var subscribed = await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, []);
        var seen = new List<JsonObject>();
        var (sid, md5) = await TamHoaBettingAsync(host, mini, subscribed, seen);
        var round = host.Services.GetRequiredService<TamHoaRoundView>().Current!;

        // Gate 2 bet, then the operator's ask on it.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Bet, """ "b":10000,"aid":1,"eid":2 """));
        await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen);
        var asked = await new TamHoaJackpotAsker(host.Services.GetRequiredService<NpgsqlDataSource>()).AskAsync(TamHoaGame.GameId, 2, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // Closed: the pop is decided and written — and still neither its gate nor its winners are told before the payment.
        var view = host.Services.GetRequiredService<TamHoaRoundView>();
        await UntilAsync(() => Task.FromResult(view.Current is { Status: not TamHoaRoundStatus.Open } ? "closed" : null), TimeSpan.FromSeconds(15));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2"));
        await SendTextAsync(mini, TamHoaText(TamHoaWire.JackpotHistory));
        var before = await TamHoaFrameAsync(mini, TamHoaWire.JackpotHistory, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        if (before["cmd"]!.GetValue<long>() == TamHoaWire.JackpotHistory)
        {
            Assert.Equal("[]", before["jpl"]!.ToJsonString());
        }

        // 11006: gate 2 and its four coins, the round's 2.94 in wm and the share apart in jpV, the pool back at its seed.
        var paid = await TamHoaFrameAsync(mini, TamHoaWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var popped = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        Assert.Equal(5_000_100L, popped);
        Assert.Equal((2, "[2,2,2,2]", 5_000_000L), (paid["rs"]!["rs"]!.GetValue<int>(), paid["jpR"]!.ToJsonString(), paid["JNV"]!.GetValue<long>()));
        Assert.Equal($$"""{"wm":29400,"jpV":{{popped}}}""", WinOf(paid));
        Assert.Equal(Grant - 10_000 + 29_400 + popped, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        // A round the jackpot chose, and its row says so: its string is the one its hash was made of only when the jackpot's gate is the one
        // drawn at the open (§7) — one round in three.
        var drawn = await host.Db.ScalarAsync<short>($"SELECT drawn FROM game.tamhoa_round WHERE id = {round.Id}");
        Assert.Equal(drawn == 2, md5 == Commitment.HashOf(paid["rs"]!["t"]!.GetValue<string>()));
        Assert.Equal((short)ResultSource.Jackpot, await host.Db.ScalarAsync<short>($"SELECT result_source FROM game.tamhoa_round WHERE id = {round.Id}"));

        // 11011 now lists it: its round, when, how much, the four coins, the player's share and stake.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.JackpotHistory));
        var history = (await TamHoaFrameAsync(mini, TamHoaWire.JackpotHistory, seen))["jpl"]!.AsArray();
        Assert.Single(history);
        Assert.Equal((sid, popped), (history[0]!["sid"]!.GetValue<long>(), history[0]!["tJpV"]!.GetValue<long>()));
        Assert.Equal("[2,2,2,2]", history[0]!["rs"]!.ToJsonString());
        Assert.Equal($$"""[{"u":"tamhoashow11","jpV":{{popped}},"tB":10000}]""", history[0]!["us"]!.ToJsonString());
    }

    /// <summary>
    /// A narrator that starts between a pop's close and its payment — a host started mid-round (Bát Môn's lesson, contract §8.4) — tells the
    /// amount popped, never the seed the pool is already back at: that would tell the pop before the 11006. A second narrator from the host's
    /// own services, started while the popped round waits 34 s for its payment: its table's pool (tJpV) is what the round popped, and its
    /// table is still the betting phase's — the hash, no result.
    /// </summary>
    [Fact]
    public async Task A_tam_hoa_narrator_started_between_a_pops_close_and_its_payment_shows_what_it_popped_and_no_result()
    {
        await using var host = await TamHoaHostAsync(
            new Dictionary<string, string> { ["Identity:RegistrationOpen"] = "false", ["Jackpot:Games:602:Enabled"] = "true" },
            SlowPaymentTamHoaRounds);
        var player = await host.SignUpAsync("tamhoa012", "tamhoashow12");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var subscribed = await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, []);
        var seen = new List<JsonObject>();
        var (_, md5) = await TamHoaBettingAsync(host, mini, subscribed, seen);
        var round = host.Services.GetRequiredService<TamHoaRoundView>().Current!;
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Bet, """ "b":10000,"aid":1,"eid":3 """));
        await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen);
        var asked = await new TamHoaJackpotAsker(host.Services.GetRequiredService<NpgsqlDataSource>()).AskAsync(TamHoaGame.GameId, 3, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        var store = host.Services.GetRequiredService<ITamHoaRoundStore>();
        await UntilAsync(async () => (await store.ReadRoundAsync(round.Id, Ct))!.Status == TamHoaRoundStatus.Closed ? "closed" : null, TimeSpan.FromSeconds(15));
        var popped = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        Assert.Equal(5_000_100L, popped);
        Assert.Equal(5_000_000L, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {TamHoaGame.GameId}"));

        await using var late = ActivatorUtilities.CreateInstance<TamHoaNarrator>(host.Services);
        await late.StartAsync(Ct);
        var watcher = late.Watch(player.PlayerId, "tamhoashow12", null, new InlineZone());
        SocketConnection.Outgoing[]? table = null;
        await UntilAsync(async () => (table = await late.TableAsync(watcher, WebSocketMessageType.Text, Ct)) is null ? null : "told", TimeSpan.FromSeconds(15));

        var body = JsonNode.Parse(Assert.Single(table!).Bytes)!.AsArray()[1]!.AsObject();
        Assert.Equal(TamHoaWire.Subscribe, body["cmd"]!.GetValue<long>());
        Assert.Equal(popped, body["tJpV"]!.GetValue<long>());
        Assert.Equal((2L, md5), (body["gS"]!.GetValue<long>(), body["md5"]!.GetValue<string>()));
        foreach (var name in new[] { "rs", "jpR", "JNV" })
        {
            Assert.Null(body[name]);
        }

        Assert.Equal("""{"b":[{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":10000}]}""", body["p"]!.ToJsonString());
        // Read while the round still waited for its payment.
        Assert.Equal(TamHoaRoundStatus.Closed, (await store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>A round refunded whole: its bettor is told why, in the error frame, the stake back in the ledger (§4, §6.9).</summary>
    [Fact]
    public async Task A_tam_hoa_round_refunded_whole_tells_its_bettor_why()
    {
        await using var host = await TamHoaHostAsync();
        var player = await host.SignUpAsync("tamhoa013", "tamhoashow13");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var subscribed = await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, []);
        var seen = new List<JsonObject>();
        var (sid, _) = await TamHoaBettingAsync(host, mini, subscribed, seen);
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Bet, """ "b":7000,"aid":1,"eid":1 """));
        await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen);
        var round = host.Services.GetRequiredService<TamHoaRoundView>().Current!;

        // The round frozen as a driver that finds it past its close would (the host's own driver holds the lease: the test steps in as the
        // database's owner), then refunded by that driver.
        Assert.Equal(1, await host.Db.ScalarAsync<int>(
            $"UPDATE game.tamhoa_round SET status = 5, closed_at = clock_timestamp() WHERE id = {round.Id} AND status = 1 RETURNING 1"));
        var notice = await TamHoaFrameAsync(mini, TamHoaWire.Error, seen);
        Assert.Equal(TamHoaMessages.Voided(sid), notice["mgs"]!.GetValue<string>());
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// Tam Hoa's row of the lobby's 10000 (docs/cong/go88/HOP-DONG-TAM-HOA.md §11), as Bát Môn's: its pool under the client's gid 89 at the
    /// stake 0 while the jackpot runs, the seed of V790 here; no row once the game is closed.
    /// </summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_tam_hoa_s_jackpot_under_89_while_it_runs_and_its_game_is_open()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:602:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(TamHoaGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("tamhoa021", "tamhoashow21");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(
            $$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}},{"J":5000000,"aid":1,"b":0,"gid":89}]}]""",
            await ReceiveLobbyRowsAsync(mini));

        Assert.NotNull(await switches.SetAsync(TamHoaGame.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Sunwin's host has no Tam Hoa: none of its parts is built and nobody drives its rounds.</summary>
    [Fact]
    public async Task A_sunwin_host_has_no_tam_hoa()
    {
        await using var host = await HostAsync();

        Assert.Null(host.Services.GetService<TamHoaNarrator>());
        Assert.Null(host.Services.GetService<TamHoaCommands>());
        Assert.Null(host.Services.GetService<TamHoaDriver>());
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {TamHoaGame.GameId} AND holder_id IS NOT NULL"));
    }

    /// <summary>
    /// A generation-B host whose Tam Hoa plays on the tests' schedule — its store in place of the host's own (the last registration is the
    /// one resolved) — and on the real clock, as Bát Môn's, its switch opened.
    /// </summary>
    private async Task<GameHostOverDatabase> TamHoaHostAsync(IReadOnlyDictionary<string, string>? settings = null, RoundSchedule? schedule = null)
    {
        var host = await GenerationBHostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ITamHoaRoundStore>(provider => new TamHoaRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetService<ILogger<TamHoaRoundStore>>())
            {
                Schedule = schedule ?? QuickTamHoaRounds,
            });
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TamHoaGame.GameId, open: true, "the tests", "open for the tests", Ct));
        return host;
    }

    /// <summary>
    /// The round taking bets, with 5 s of bets left at least, its sid and hash: the one the zone's table (<paramref name="subscribed"/>)
    /// shows when it is — a round opened a moment before the 11000 sends its zone no 11005 —, else the next one's 11005, or the table a late
    /// start pushes in its place, still counting down. That next round is waited for once it is 10 s away at most — on a slow schedule it
    /// can be 36 s away, past a frame's 15 s —, and known by its sid: the frames queued meanwhile, a table of the round before among them,
    /// are passed over.
    /// </summary>
    private static async Task<(long Sid, string Md5)> TamHoaBettingAsync(
        GameHostOverDatabase host, WebSocket socket, JsonObject subscribed, List<JsonObject> seen)
    {
        var view = host.Services.GetRequiredService<TamHoaRoundView>();
        if (subscribed["gS"]!.GetValue<long>() == 2 && view.Current is { Status: TamHoaRoundStatus.Open } open
            && open.Counter == subscribed["sid"]!.GetValue<long>() && view.DatabaseNow is { } now && open.ClosesAt - now >= TimeSpan.FromSeconds(5))
        {
            seen.Clear();
            seen.Add(subscribed);
            return (open.Counter, subscribed["md5"]!.GetValue<string>());
        }

        var before = await UntilAsync(
            () => Task.FromResult(
                view.Current is { Status: not TamHoaRoundStatus.Open } round && view.DatabaseNow is { } at && round.EndsAt - at <= TimeSpan.FromSeconds(10)
                    ? round
                    : null),
            TimeSpan.FromSeconds(60));
        var next = before.Counter + 1;
        for (var frames = 0; frames < 96; frames++)
        {
            var frame = JsonNode.Parse(await ReceiveTextAsync(socket))!.AsArray();
            Assert.Equal(5, frame[0]!.GetValue<long>());
            var body = frame[1]!.AsObject();
            if (body["sid"]?.GetValue<long>() != next)
            {
                continue;
            }

            var cmd = body["cmd"]!.GetValue<long>();
            var retold = cmd == TamHoaWire.Subscribe && body["gS"]!.GetValue<long>() == 2 && body["rmT"]!.GetValue<long>() >= 5_000;
            if (cmd == TamHoaWire.Start || retold)
            {
                if (retold)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine($"{TamHoaWire.Start} retold as a table");
                }

                seen.Clear();
                seen.Add(body);
                return (next, body["md5"]!.GetValue<string>());
            }
        }

        Assert.Fail($"No {TamHoaWire.Start} of round {next} among the next 96 frames.");
        return default;
    }

    /// <summary>
    /// The body of the next frame of <paramref name="command"/> — or of the table (11000) a late telling pushes in its place, when
    /// <paramref name="retold"/> says it is one —, every frame before it and it kept in <paramref name="seen"/>.
    /// </summary>
    private static async Task<JsonObject> TamHoaFrameAsync(WebSocket socket, long command, List<JsonObject> seen, Func<JsonObject, bool>? retold = null)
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

            if (cmd == TamHoaWire.Subscribe && retold is not null && retold(body))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{command} retold as a table");
                return body;
            }
        }

        Assert.Fail($"No {command} among the next 96 frames.");
        return null!;
    }

    /// <summary>
    /// §7 on the frames of a round told up to its 11006 (the last seen): none carries its result — no <c>rs</c>, no reels, no pool after it —,
    /// and none its key or its string, anywhere in the frame.
    /// </summary>
    private static void AssertNothingOfTheTamHoaRound(List<JsonObject> seen, string key, long sid)
    {
        Assert.True(seen.Count >= 2, "The frames before the 11006 are what is looked at: there must be some.");
        foreach (var body in seen.Take(seen.Count - 1))
        {
            foreach (var name in new[] { "rs", "jpR", "JNV" })
            {
                Assert.Null(body[name]);
            }

            var json = body.ToJsonString();
            Assert.DoesNotContain(key, json, StringComparison.Ordinal);
            Assert.DoesNotContain("#" + sid.ToString(CultureInfo.InvariantCulture) + "{", json, StringComparison.Ordinal);
        }
    }

    private static string WinOf(JsonObject paid) => paid["cmd"]!.GetValue<long>() == TamHoaWire.End
        ? paid["p"]!.ToJsonString()
        : new JsonObject { ["wm"] = paid["p"]!["wm"]!.GetValue<long>(), ["jpV"] = paid["p"]!["jpV"]!.GetValue<long>() }.ToJsonString();

    private static string TamHoaPlayerJson(SignedIn player, string displayName, long gold) =>
        $$"""{"dn":"{{displayName}}","m":{{gold}},"a":"{{TamHoaFrames.Avatar(AvatarNames.IdFor(player.PlayerId, null))}}"}""";

    private static string TamHoaId(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static string TamHoaChip(int eid, long amount) => $$"""{"eid":{{eid}},"v":{{amount}}}""";

    /// <summary>A minigame frame of Tam Hoa as the generation-B client writes it (DRH:19-71): the type as text.</summary>
    private static string TamHoaText(long command, string? fields = null) =>
        $$"""["6","MiniGame","{{TamHoaWire.Plugin}}",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";
}
