using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.RussianRoulette;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// Cò Quay Nga (611) end to end on the generation-B minigame socket, in JSON as the client writes it
/// (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §5, §6, §7): the real game host — its driver, store, narrator and commands —, a real database and
/// ledger, real frames. Rounds run on a short schedule of the tests' own: bets for 10 s, the payment at 11 s. The show after the payment is
/// the client's animation, 28 s at the shortest, so no test here waits for the next round's 8005 — the driver's own tests do
/// (<see cref="RussianRouletteDriverTests"/>).
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly RoundSchedule QuickRussianRouletteRounds = new(closes: TimeSpan.FromSeconds(10), settles: TimeSpan.FromSeconds(11));

    [Fact]
    public async Task A_russian_roulette_round_is_played_on_the_minigame_socket_and_its_result_told_at_its_payment()
    {
        await using var host = await RussianRouletteHostAsync();
        var player = await host.SignUpAsync("roulette001", "rouletteshow1");
        var watcher = await host.SignUpAsync("roulette002", "rouletteshow2");
        Assert.True(await host.Services.GetRequiredService<IIdentityService>().SetAvatarAsync(watcher.PlayerId, 37, Ct));
        using var mini = await GenerationBMiniAsync(host, player);
        var narrator = host.Services.GetRequiredService<RussianRouletteNarrator>();

        // The player's card socket read as its frames come, each with when it came: the settlement's 317 travels the outbox, the 8006 the
        // narrator's next read — two sockets, their order measured, never assumed (contract §9).
        using var card = await GenerationBCardAsync(host, player);
        await using var consumer = await host.StartLedgerConsumerAsync();
        var clock = Stopwatch.StartNew();
        var pushed = new ConcurrentQueue<(string Frame, TimeSpan At)>();
        using var stopCard = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var cardRead = ReadEveryFrameAtAsync(card, clock, pushed, stopCard.Token);

        // 8000 from a zone before any round: nothing is answered — a table carries the round's hash, and there is none yet (§6.1). The
        // 🔴 switch is opened only once the zone watches: the show after a payment is 28 s at the shortest, so a round that opened before
        // the 8000 would put the next 8005 a whole show away — past a frame's 15 s.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Subscribe));
        await OpenRussianRouletteAsync(host);
        var seen = new List<JsonObject>();
        var sid = await RussianRouletteBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<RussianRouletteRoundView>().Current!;
        Assert.Equal(sid, round.Counter);

        // 8000 with the round there: the countdown's lengths, the phase, the hash the client checks the result against, no result.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Subscribe));
        var table = await RussianRouletteFrameAsync(mini, RussianRouletteWire.Subscribe, seen);
        Assert.Equal((20_000L, 3_000L), (table["tFB"]!.GetValue<long>(), table["tFD"]!.GetValue<long>()));
        Assert.Equal((sid, 2L), (table["sid"]!.GetValue<long>(), table["gS"]!.GetValue<long>()));
        Assert.Equal(round.Md5, table["md5"]!.GetValue<string>());
        Assert.Null(table["rs"]);

        // A zone joining while bets are taken: its countdown to the payment, its gold, the hash, nothing of the round's result (§7).
        using var watching = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(watching, RussianRouletteText(RussianRouletteWire.Subscribe));
        var joined = await RussianRouletteFrameAsync(watching, RussianRouletteWire.Subscribe, []);
        Assert.Equal((sid, 2L), (joined["sid"]!.GetValue<long>(), joined["gS"]!.GetValue<long>()));
        Assert.InRange(joined["rmT"]!.GetValue<long>(), 1, 11_000);
        Assert.Equal(Grant, joined["p"]!["m"]!.GetValue<long>());
        Assert.Equal("Avatar36", joined["p"]!["a"]!.GetValue<string>());
        Assert.Equal(round.Md5, joined["md5"]!.GetValue<string>());
        Assert.Null(joined["rs"]);
        Assert.Equal(2, narrator.Watching);
        var watcherSeen = new List<JsonObject>();

        // 8002: one chip on the green gunman (eid 10), answered with every gate's own and table total, in the wire's order.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":10 """));
        Assert.Equal(
            """[{"eid":10,"b":10000,"v":10000},{"eid":11,"b":0,"v":0},{"eid":1,"b":0,"v":0},{"eid":2,"b":0,"v":0},{"eid":3,"b":0,"v":0},"""
            + """{"eid":4,"b":0,"v":0},{"eid":5,"b":0,"v":0},{"eid":6,"b":0,"v":0}]""",
            (await RussianRouletteFrameAsync(mini, RussianRouletteWire.Bet, seen))["bs"]!.ToJsonString());

        // Refused, each in the error frame without a "c" (§6.10) — nothing moved: an eid that is no gate, a chip under the minimum, a
        // chip that is no whole step of 500.
        foreach (var (fields, words) in new[]
        {
            (""" "b":10000,"aid":1,"eid":7 """, RussianRouletteMessages.InvalidBet),
            (""" "b":400,"aid":1,"eid":10 """, RussianRouletteMessages.BelowMinimum),
            (""" "b":700,"aid":1,"eid":10 """, RussianRouletteMessages.InvalidBet),
        })
        {
            await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Bet, fields));
            var refused = await RussianRouletteFrameAsync(mini, RussianRouletteWire.Error, seen);
            Assert.Equal(words, refused["mgs"]!.GetValue<string>());
            Assert.Equal("cmd,mgs", string.Join(',', refused.Select(field => field.Key)));
        }

        // 🔴 An 8002 carries no sid (§6.2: the client sends its chip alone), so the refusal that names a round is the 8010's: one for a
        // round that is not the one taking bets is "too late", and nothing of it is added.
        await SendTextAsync(
            mini,
            RussianRouletteText(RussianRouletteWire.Rebet, $""" "b":[{RussianRouletteChip(10, 1_000)}],"sid":{sid - 1},"aid":1,"iRB":true """));
        Assert.Equal(
            RussianRouletteMessages.BettingClosed,
            (await RussianRouletteFrameAsync(mini, RussianRouletteWire.Error, seen))["mgs"]!.GetValue<string>());

        // 8010 ("đặt lại" / "x2", on the round it names): the other seven gates at once, each added, answered with ONE 8002 (§6.2).
        await SendTextAsync(
            mini,
            RussianRouletteText(
                RussianRouletteWire.Rebet,
                $""" "b":[{RussianRouletteChip(11, 5_000)},{RussianRouletteChip(1, 1_000)},{RussianRouletteChip(2, 1_500)},{RussianRouletteChip(3, 2_000)},{RussianRouletteChip(4, 2_500)},{RussianRouletteChip(5, 3_000)},{RussianRouletteChip(6, 3_500)}],"sid":{sid},"aid":1,"iRB":true """));
        Assert.Equal(
            """[{"eid":10,"b":10000,"v":10000},{"eid":11,"b":5000,"v":5000},{"eid":1,"b":1000,"v":1000},{"eid":2,"b":1500,"v":1500},"""
            + """{"eid":3,"b":2000,"v":2000},{"eid":4,"b":2500,"v":2500},{"eid":5,"b":3000,"v":3000},{"eid":6,"b":3500,"v":3500}]""",
            (await RussianRouletteFrameAsync(mini, RussianRouletteWire.Bet, seen))["bs"]!.ToJsonString());
        // In the wire's order (§1): green, red, then the chambers.
        long[] stakes = [10_000, 5_000, 1_000, 1_500, 2_000, 2_500, 3_000, 3_500];
        var staked = stakes.Sum();
        Assert.Equal(Grant - staked, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // 8008: told back to every zone at the table, its writer's too, under its writer's id (a string) and name — no "c" (§6.5).
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Chat, """ "mgs":"chao ban" """));
        var line = $$"""{"cmd":8008,"uid":"{{RussianRouletteId(player)}}","fu":"rouletteshow1","mgs":"chao ban"}""";
        Assert.Equal(line, WithoutTime(await RussianRouletteFrameAsync(mini, RussianRouletteWire.Chat, seen)));
        Assert.Equal(line, WithoutTime(await RussianRouletteFrameAsync(watching, RussianRouletteWire.Chat, watcherSeen)));

        // 8016: every player at the table, the most gold first, each with the gold the ledger holds and an avatar of the atlas.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Players, """ "pS":25,"pI":0 """));
        var players = await RussianRouletteFrameAsync(mini, RussianRouletteWire.Players, seen);
        Assert.Equal(2, players["tC"]!.GetValue<long>());
        Assert.Equal(
            $$"""[{{RussianRoulettePlayerJson(watcher, "rouletteshow2", Grant, picked: 37)}},{{RussianRoulettePlayerJson(player, "rouletteshow1", Grant - staked)}}]""",
            players["ps"]!.ToJsonString());

        // 8011 with the jackpot off: an empty list, answered all the same.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.JackpotHistory));
        Assert.Equal("[]", (await RussianRouletteFrameAsync(mini, RussianRouletteWire.JackpotHistory, seen))["jpl"]!.ToJsonString());

        // 8006 once the settlement has committed: the triple the close wrote, its string, and what the player got back by the contract's
        // rule — stake included —, the ledger's balance after it.
        var paid = await RussianRouletteFrameAsync(mini, RussianRouletteWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var paidAt = clock.Elapsed;
        Assert.Equal((short)3, await host.Db.ScalarAsync<short>($"SELECT status FROM game.russianroulette_round WHERE id = {round.Id}"));
        var settled = (await host.Services.GetRequiredService<IRussianRouletteRoundStore>().ReadRoundAsync(round.Id, Ct))!;
        var reveal = settled.Reveal!;
        Assert.Equal(ResultSource.Drawn, reveal.Source);
        Assert.Equal(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));
        var returned = RussianRouletteWire.Eids.Select((eid, at) => Paytable.ReturnOf(eid, stakes[at], reveal.Outcome)).Sum();
        Assert.True(returned > 0);
        Assert.Equal(Grant - staked + returned, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(RussianRouletteTripleJson(reveal.Outcome), paid["rs"]!["d"]!.ToJsonString());
        Assert.Equal(reveal.ResultText(round.Counter), paid["rs"]!["t"]!.GetValue<string>());
        if (paid["cmd"]!.GetValue<long>() == RussianRouletteWire.End)
        {
            Assert.Equal(returned, paid["p"]!["wm"]!.GetValue<long>());
            Assert.Equal(0, paid["p"]!["jpV"]!.GetValue<long>());
            Assert.False(paid["iJp"]!.GetValue<bool>());
            // A round that did not pop still carries three reels off the slot, never three that agree (§8.3).
            Assert.Equal("[" + string.Join(',', reveal.Reels.Values) + "]", paid["jpr"]!.ToJsonString());
            Assert.False(reveal.Reels.AllAgree);
        }

        AssertNothingOfTheRussianRouletteRound(seen);

        // The settlement's 317 on the card socket, its gold the ledger's after the payment: before or after the 8006, as it came — the
        // order is written down, not held (as Bát Môn's; display only).
        var balances = await BalancesPushedAsync(host, player.PlayerId);
        var deadline = clock.Elapsed + TimeSpan.FromSeconds(15);
        while (!pushed.Any(frame => frame.Frame == balances))
        {
            Assert.True(clock.Elapsed < deadline, $"No 317 {balances} on the card socket: {string.Join(" | ", pushed.Select(frame => $"{frame.At.TotalMilliseconds:F0} {frame.Frame}"))}");
            await Task.Delay(50, Ct);
        }

        var balanceAt = pushed.First(frame => frame.Frame == balances).At;
        await stopCard.CancelAsync();
        await cardRead;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Cò Quay Nga: the settlement's 317 at {balanceAt.TotalMilliseconds:F0} ms, the payment at {paidAt.TotalMilliseconds:F0} ms: "
            + (balanceAt < paidAt ? "317 first" : "8006 first"));

        // The watcher who did not bet: the same result, nothing of its own.
        var watcherPaid = await RussianRouletteFrameAsync(watching, RussianRouletteWire.End, watcherSeen, retold: table => table["gS"]!.GetValue<long>() == 3);
        Assert.Equal(paid["rs"]!["d"]!.ToJsonString(), watcherPaid["rs"]!["d"]!.ToJsonString());
        if (watcherPaid["cmd"]!.GetValue<long>() == RussianRouletteWire.End)
        {
            Assert.Equal("""{"wm":0,"jpV":0}""", watcherPaid["p"]!.ToJsonString());
        }

        AssertNothingOfTheRussianRouletteRound(watcherSeen);

        // 8001 and the zone watches no more.
        await SendTextAsync(watching, RussianRouletteText(RussianRouletteWire.Unsubscribe));
        await UntilAsync(() => Task.FromResult(narrator.Watching == 1 ? "left" : null), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task A_russian_roulette_pop_lays_its_three_reels_pays_its_share_and_shows_in_the_history_only_once_paid()
    {
        await using var host = await RussianRouletteHostAsync(new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:611:Enabled"] = "true",
        });
        var player = await host.SignUpAsync("roulette011", "rouletteshow11");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Subscribe));
        await OpenRussianRouletteAsync(host);
        var seen = new List<JsonObject>();
        var sid = await RussianRouletteBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<RussianRouletteRoundView>().Current!;
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Subscribe));
        Assert.Equal(50_000_000L, (await RussianRouletteFrameAsync(mini, RussianRouletteWire.Subscribe, seen))["tJpV"]!.GetValue<long>());

        // Chamber 3 bet, then the operator's ask on it: only a chamber can pop (§8.2).
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":3 """));
        await RussianRouletteFrameAsync(mini, RussianRouletteWire.Bet, seen);
        var asker = new RussianRouletteJackpotAsker(host.Services.GetRequiredService<NpgsqlDataSource>());
        var refused = await asker.AskAsync(RussianRouletteGame.GameId, RussianRouletteWire.Green, "the tests", null, Ct);
        Assert.False(refused.Stands);
        var asked = await asker.AskAsync(RussianRouletteGame.GameId, 3, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // 8006: chamber 3 live, the three reels on its own picture, the pool back at its seed, the share in wm and apart in jpV.
        var paid = await RussianRouletteFrameAsync(mini, RussianRouletteWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        var popped = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        var settled = (await host.Services.GetRequiredService<IRussianRouletteRoundStore>().ReadRoundAsync(round.Id, Ct))!;
        var outcome = settled.Reveal!.Outcome;
        Assert.Equal(ResultSource.Jackpot, settled.Reveal.Source);
        Assert.Equal(3, outcome.Chamber);
        Assert.Equal(RussianRouletteTripleJson(outcome), paid["rs"]!["d"]!.ToJsonString());
        var picture = outcome.JackpotSymbol;
        if (paid["cmd"]!.GetValue<long>() == RussianRouletteWire.End)
        {
            Assert.Equal($"[{picture},{picture},{picture}]", paid["jpr"]!.ToJsonString());
            Assert.Equal((true, 50_000_000L), (paid["iJp"]!.GetValue<bool>(), paid["tJpV"]!.GetValue<long>()));
            Assert.Equal(Paytable.ReturnOf(3, 10_000, outcome) + popped, paid["p"]!["wm"]!.GetValue<long>());
            Assert.Equal(popped, paid["p"]!["jpV"]!.GetValue<long>());
        }

        // 8011 now lists it: the round, how much, its triple and the player's stake and share.
        await SendTextAsync(mini, RussianRouletteText(RussianRouletteWire.JackpotHistory));
        var history = (await RussianRouletteFrameAsync(mini, RussianRouletteWire.JackpotHistory, seen))["jpl"]!.AsArray();
        Assert.Single(history);
        Assert.Equal((round.Counter, popped), (history[0]!["sid"]!.GetValue<long>(), history[0]!["tJpV"]!.GetValue<long>()));
        Assert.Equal(RussianRouletteTripleJson(outcome), history[0]!["rs"]!.ToJsonString());
        Assert.Equal($$"""[{"u":"rouletteshow11","b":10000,"jpV":{{popped}}}]""", history[0]!["us"]!.ToJsonString());
    }

    /// <summary>
    /// The generation-B lobby's 10000 (§11): Cò Quay Nga's row under its client's gid 98 — <c>b</c> 0, the pool at its seed, no
    /// <c>lRs</c> — beside Trên Dưới's, while its jackpot runs and its game is open; its game closed, the row goes at the pump's next
    /// reading.
    /// </summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_russian_roulette_s_jackpot_under_98_while_it_runs_and_its_game_is_open()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:611:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(RussianRouletteGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("roulette021", "rouletteshow21");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(
            $$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}},{"J":50000000,"aid":1,"b":0,"gid":98}]}]""",
            await ReceiveLobbyRowsAsync(mini));

        Assert.NotNull(await switches.SetAsync(RussianRouletteGame.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Its game open, its jackpot off (no switch for it): no row of 98 — one without <c>J</c> would show <c>undefined</c>.</summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_no_russian_roulette_row_while_its_jackpot_is_off()
    {
        await using var host = await GenerationBHostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(RussianRouletteGame.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {RussianRouletteGame.GameId}"));
        var player = await host.SignUpAsync("roulette022", "rouletteshow22");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Sunwin's host has no Cò Quay Nga: none of its parts is built and nobody drives its rounds.</summary>
    [Fact]
    public async Task A_sunwin_host_has_no_russian_roulette()
    {
        await using var host = await HostAsync();

        Assert.Null(host.Services.GetService<RussianRouletteNarrator>());
        Assert.Null(host.Services.GetService<RussianRouletteCommands>());
        Assert.Null(host.Services.GetService<RussianRouletteDriver>());
        Assert.Equal(
            0,
            await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {RussianRouletteGame.GameId} AND holder_id IS NOT NULL"));
    }

    /// <summary>
    /// A generation-B host whose Cò Quay Nga plays on the tests' schedule — its store in place of the host's own (the last registration is
    /// the one resolved) — and on the real clock, as Bát Môn's (its driver waits on its clock, its store decides on the database's), its
    /// switch opened.
    /// </summary>
    private async Task<GameHostOverDatabase> RussianRouletteHostAsync(
        IReadOnlyDictionary<string, string>? settings = null, bool openSwitch = false)
    {
        var host = await GenerationBHostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IRussianRouletteRoundStore>(provider => new RussianRouletteRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetService<ILogger<RussianRouletteRoundStore>>())
            {
                Schedule = QuickRussianRouletteRounds,
            });
        });
        if (openSwitch)
        {
            await OpenRussianRouletteAsync(host);
        }

        return host;
    }

    /// <summary>Opens Cò Quay Nga's switch (closed by V930): its driver opens a round at its next look.</summary>
    private static async Task OpenRussianRouletteAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RussianRouletteGame.GameId, open: true, "the tests", "open for the tests", Ct));

    /// <summary>The round taking bets: its 8005 — or the table a late start pushes in its place, still counting down —, its sid.</summary>
    private static async Task<long> RussianRouletteBettingAsync(WebSocket socket, List<JsonObject> seen)
    {
        var start = await RussianRouletteFrameAsync(
            socket,
            RussianRouletteWire.Start,
            [],
            retold: table => table["gS"]!.GetValue<long>() == 2 && table["rs"] is null && table["rmT"]!.GetValue<long>() >= 5_000);
        seen.Clear();
        return start["sid"]!.GetValue<long>();
    }

    /// <summary>
    /// The body of the next frame of <paramref name="command"/> — or of the table (8000) a late telling pushes in its place, when
    /// <paramref name="retold"/> says it is one —, every frame before it and it kept in <paramref name="seen"/>.
    /// </summary>
    private static async Task<JsonObject> RussianRouletteFrameAsync(
        WebSocket socket, long command, List<JsonObject> seen, Func<JsonObject, bool>? retold = null)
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

            if (cmd == RussianRouletteWire.Subscribe && retold is not null && retold(body))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{command} retold as a table");
                return body;
            }
        }

        Assert.Fail($"No {command} among the next 96 frames.");
        return null!;
    }

    /// <summary>§7 on the frames of a round told up to its 8006: no result anywhere before the one frame that tells it.</summary>
    private static void AssertNothingOfTheRussianRouletteRound(List<JsonObject> seen)
    {
        Assert.NotEmpty(seen);
        foreach (var body in seen.Take(seen.Count - 1))
        {
            Assert.Null(body["rs"]);
            Assert.Null(body["jpr"]);
            Assert.Null(body["ljprs"]);
        }
    }

    /// <summary>The triple on the wire (§6.6): who fired first, who is left standing, the live chamber.</summary>
    private static string RussianRouletteTripleJson(Outcome outcome) => $"[{outcome.Starter},{outcome.Winner},{outcome.Chamber}]";

    private static string RussianRoulettePlayerJson(SignedIn player, string displayName, long gold, short? picked = null) =>
        $$"""{"uid":"{{RussianRouletteId(player)}}","dn":"{{displayName}}","m":{{gold}},"a":"{{RussianRouletteFrames.Avatar(AvatarNames.IdFor(player.PlayerId, picked))}}"}""";

    private static string RussianRouletteId(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static string RussianRouletteChip(int eid, long amount) => $$"""{"eid":{{eid}},"v":{{amount}}}""";

    /// <summary>A minigame frame of Cò Quay Nga as the generation-B client writes it (REQ:15-67): the type as text.</summary>
    private static string RussianRouletteText(long command, string? fields = null) =>
        $$"""["6","MiniGame","{{RussianRouletteWire.Plugin}}",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";
}
