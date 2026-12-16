using System.Globalization;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator end to end on the gateway (docs/HOP-DONG-AVIATOR.md): the real game host, its driver and narrator, a real database and ledger, real frames in both codecs, and
/// the client's own zone "XGame". Rounds run on a short schedule, and the crash point comes from a scripted source: what a test asserts is known to it, not to the socket.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly RoundSchedule QuickAviatorRounds = new(
        betting: TimeSpan.FromSeconds(2),
        takeOff: TimeSpan.FromMilliseconds(300),
        crashToEnd: TimeSpan.FromMilliseconds(200),
        rest: TimeSpan.FromMilliseconds(300));

    /// <param name="late">
    /// How late the narrator looks at the flight, as a loaded run makes it (<see cref="LateNarration"/>): its first look in the air, or
    /// its first after the take-off, comes only once the automatic rate is paid.
    /// </param>
    [Theory]
    [InlineData(false, AviatorLateLook.None)]
    [InlineData(true, AviatorLateLook.None)]
    [InlineData(false, AviatorLateLook.FirstClosed)]
    [InlineData(false, AviatorLateLook.FirstFlying)]
    public async Task An_aviator_round_is_played_from_its_start_to_its_end(bool json, AviatorLateLook late)
    {
        // 1.30: about 4.6 s of flight.
        await using var host = await AviatorHostAsync(crashRate: 130, services: LateNarration.For(late));
        var player = await host.SignUpAsync("aviator001", "aviatorshow1");
        await using var socket = await XGameAsync(host, player, json);

        var table = await AviatorJoinAsync(socket);
        Assert.Contains(table["gS"]!.GetValue<long>(), new long[] { 3, 4, 5, 6 });
        Assert.Equal(0.058, table["gsr"]!.GetValue<double>());
        Assert.NotNull(table["gr"]);
        Assert.NotNull(table["r"]);

        // Its own numbers, right after the table.
        var own = await ReceiveUntilAsync(socket, 100);
        Assert.Equal(player.PlayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), own["uid"]!.GetValue<string>());
        Assert.Equal(Grant, own["As"]!["gold"]!.GetValue<long>());

        var start = await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        var sid = start["sid"]!.GetValue<long>();

        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        var taken = await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        Assert.Equal($$"""{"cmd":900,"eid":1,"b":10000,"m":{{Grant - 10_000}},"gid":506}""", taken.ToJsonString());
        await socket.SendAsync(AviatorBet(2, 20_000, 1.05));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);

        var list = await ReceiveUntilAsync(socket, AviatorSunPhungWire.TotalsAndBets);
        Assert.Equal(1, list["uC"]!.GetValue<long>());

        // The take-off, then the first moment of the sky, which starts the client's rate: at 1.00, nothing passing. And the
        // automatic rate, paid by the server to its own player, unasked, after both, however late the look; the hand's at about 1.10.
        var (takeOff, first, auto) = await AviatorTakeOffAsync(socket);
        Assert.Equal("""{"cmd":912,"isR":0,"gid":506}""", takeOff.ToJsonString());
        if (late != AviatorLateLook.None)
        {
            Assert.True(host.Services.GetRequiredKeyedService<IAviatorRoundStore>(AviatorSunPhungGame.GameId) is LateNarration { Late: true });
        }

        Assert.Equal($$"""{"cmd":914,"sid":{{sid}},"cL":2,"aL":2,"bId":0,"aM":1,"aId":0,"gid":506}""", first.ToJsonString());
        Assert.Equal(2, auto["eid"]!.GetValue<long>());
        Assert.Equal(1.05, auto["rs"]!.GetValue<double>());
        Assert.Equal(21_000, auto["wm"]!.GetValue<long>());
        Assert.Equal(Grant - 30_000 + 21_000, auto["m"]!.GetValue<long>());

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
        var cashed = await ReceiveUntilAsync(socket, AviatorSunPhungWire.CashOut);
        var rate = cashed["rs"]!.GetValue<double>();
        Assert.InRange(rate, 1.05, 1.29);
        var won = cashed["wm"]!.GetValue<long>();
        Assert.Equal((long)(10_000 * (decimal)rate), won);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(gold, cashed["m"]!.GetValue<long>());
        Assert.Equal(Grant - 30_000 + 21_000 + won, gold);

        // The bird dies only after the commit, at its crash point; the end follows.
        var crash = await ReceiveUntilCrashAsync(socket);
        Assert.Equal(1.3, crash["aM"]!.GetValue<double>());
        Assert.Contains(crash["bId"]!.GetValue<long>(), new long[] { 3, 5 });
        Assert.Equal("""{"cmd":907,"gid":506}""", (await ReceiveUntilAsync(socket, AviatorSunPhungWire.EndGame)).ToJsonString());

        // A second cash-out of the panel: not paid twice and not answered, the client would draw a second win.
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1954, ["limit"] = 6, ["skip"] = 0 }));
        JsonObject page;
        while (true)
        {
            page = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            Assert.NotEqual(AviatorSunPhungWire.CashOut, page["cmd"]!.GetValue<long>());
            if (page["cmd"]!.GetValue<long>() == 1954)
            {
                break;
            }
        }

        Assert.Equal(gold, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(2, page["count"]!.GetValue<long>());
        Assert.Equal(1.3, page["items"]![0]!["mul"]!.GetValue<double>());
    }

    /// <summary>
    /// 🔴 A narrator that saw nothing of the flight (<see cref="AviatorLateLook.NoFlight"/>): its first look after the betting finds the round
    /// settled. The client takes a payment only in the air, which 912 then a 914 put it in (AviatorGamePlay.ts:153-165,
    /// AviatorGamePlayBetDefault.ts:537-538): the take-off, the sky up to the moment before the crash, the payment, then the crash and the
    /// end. At 1.00 nothing is paid: the take-off, then the crash.
    /// </summary>
    [Theory]
    [InlineData(130)]
    [InlineData(100)]
    public async Task Aviator_A_narrator_that_saw_nothing_of_the_flight_tells_the_take_off_and_the_sky_before_the_payment(int crashRate)
    {
        await using var host = await AviatorHostAsync(crashRate, services: LateNarration.For(AviatorLateLook.NoFlight));
        var player = await host.SignUpAsync("aviator016", "aviatorlate1");
        await using var socket = await XGameAsync(host, player, json: false);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 20_000, 1.05));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);

        // What of the round the client goes by, in the order it came, up to the end. Every frame heard is kept for a failure's message, by its
        // cmd when it is none of those (a 202 is a table in place of what the zone fell behind on; a 904, the next round's start).
        var told = new List<string>();
        var heard = new List<string>();
        for (var frames = 0; told.LastOrDefault() != "end"; frames++)
        {
            Assert.True(frames < 2_000, "No end among 2,000 frames: " + string.Join(' ', heard));
            var frame = await socket.ReceiveAsync();
            if (frame.Count > 1 && frame[1] is JsonObject body)
            {
                var cmd = body["cmd"]?.GetValue<long>();
                var moment = cmd switch
                {
                    AviatorSunPhungWire.StartFlying => "take-off",
                    AviatorSunPhungWire.Flying => body["bId"]!.GetValue<long>() is 3 or 5 ? "crash" : "sky",
                    AviatorSunPhungWire.CashOut => "paid",
                    AviatorSunPhungWire.EndGame => "end",
                    _ => null,
                };
                if (moment is not null)
                {
                    told.Add(moment);
                }

                heard.Add(moment ?? cmd?.ToString(CultureInfo.InvariantCulture) ?? "?");
            }
        }

        Assert.True(host.Services.GetRequiredKeyedService<IAviatorRoundStore>(AviatorSunPhungGame.GameId) is LateNarration { Late: true });
        var sky = told.Count(moment => moment == "sky");
        string[] expected = crashRate == 130 ? ["take-off", .. Enumerable.Repeat("sky", sky), "paid", "crash", "end"] : ["take-off", "crash", "end"];
        Assert.True(crashRate != 130 || sky >= 1, string.Join(' ', heard));
        Assert.True(expected.SequenceEqual(told), $"Expected: {string.Join(' ', expected)}. Heard: {string.Join(' ', heard)}");
        if (crashRate == 130)
        {
            Assert.Equal(Grant - 20_000 + 21_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        }
        else
        {
            Assert.Equal(Grant - 20_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        }
    }

    [Fact]
    public async Task Aviator_A_crash_with_a_bet_still_in_the_air_takes_it_and_says_nothing_but_the_crash()
    {
        await using var host = await AviatorHostAsync(crashRate: 110);
        var player = await host.SignUpAsync("aviator002", "aviatorshow2");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);

        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);

        // On the ground: words, no money.
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
        Assert.Equal(AviatorSunPhungMessages.NotFlying, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());

        await ReceiveUntilCrashAsync(socket);
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
        Assert.Equal(AviatorSunPhungMessages.Dead, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task Aviator_An_automatic_rate_is_paid_with_its_socket_gone()
    {
        await using var host = await AviatorHostAsync(crashRate: 130);
        var player = await host.SignUpAsync("aviator003", "aviatorshow3");
        var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 1.1));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await socket.DisposeAsync();

        var paid = false;
        for (var look = 0; look < 300 && !paid; look++)
        {
            paid = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct) == Grant - 10_000 + 11_000;
            await Task.Delay(50, Ct);
        }

        Assert.True(paid, "The automatic rate was not paid with its player gone.");
    }

    [Fact]
    public async Task Aviator_Nothing_told_before_the_crash_says_where_it_is()
    {
        // 1.37 is a rate no frame of a flight says by chance before it: the first moments are at 1.00 and beyond, but the crash frame alone may say it.
        await using var host = await AviatorHostAsync(crashRate: 137);
        var player = await host.SignUpAsync("aviator004", "aviatorshow4");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);

        var seen = 0;
        while (true)
        {
            var frame = (await socket.ReceiveAsync()).AsArray()[1]!.AsObject();
            var text = frame.ToJsonString();
            if (frame["cmd"]!.GetValue<long>() == AviatorSunPhungWire.Flying && frame["bId"]!.GetValue<long>() is 3 or 5)
            {
                Assert.Equal(1.37, frame["aM"]!.GetValue<double>());
                break;
            }

            seen++;
            Assert.DoesNotContain("crash", text, StringComparison.OrdinalIgnoreCase);
            if (frame["cmd"]!.GetValue<long>() == AviatorSunPhungWire.Flying)
            {
                Assert.True(frame["aM"]!.GetValue<double>() < 1.37, text);
            }

            Assert.False(frame.ContainsKey("cR"), text);
            Assert.NotEqual(666, frame["cmd"]!.GetValue<long>());
        }

        // It saw frames: a look that saw none proves nothing.
        Assert.True(seen >= 3, $"{seen} frames before the crash");
    }

    [Fact]
    public async Task Aviator_A_table_joined_in_flight_says_how_long_it_has_flown_and_gives_back_the_open_bets()
    {
        await using var host = await AviatorHostAsync(crashRate: 500);
        var player = await host.SignUpAsync("aviator005", "aviatorshow5");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(2, 5_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);

        await using var again = await XGameAsync(host, player, json: true);
        var table = await AviatorJoinAsync(again);

        Assert.Equal(6, table["gS"]!.GetValue<long>());
        Assert.True(table["T"]!.GetValue<double>() >= 0);
        Assert.Equal("""[{"eid":2,"v":5000}]""", table["ps"]!.ToJsonString());
        Assert.DoesNotContain("5\"", table["rs"]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Aviator_money_frames_go_to_their_own_player_and_the_others_get_a_nameless_bubble()
    {
        await using var host = await AviatorHostAsync(crashRate: 130);
        var owner = await host.SignUpAsync("aviator011", "aviatorshow11");
        var other = await host.SignUpAsync("aviator012", "aviatorshow12");
        await using var ownerSocket = await XGameAsync(host, owner, json: true);
        await using var otherSocket = await XGameAsync(host, other, json: true);
        await AviatorJoinAsync(ownerSocket);
        await AviatorJoinAsync(otherSocket);
        await ReceiveUntilAsync(ownerSocket, AviatorSunPhungWire.StartGame);

        // From the same round on: what came before its start may hold the last round's end.
        await ReceiveUntilAsync(otherSocket, AviatorSunPhungWire.StartGame);
        await ownerSocket.SendAsync(AviatorBet(1, 10_000, 1.05));
        await ReceiveUntilAsync(ownerSocket, AviatorSunPhungWire.Bet);
        var paid = await ReceiveUntilAsync(ownerSocket, AviatorSunPhungWire.CashOut);
        Assert.Equal(10_500, paid["wm"]!.GetValue<long>());

        // 🔴 900 and 1952 set the gold on whoever reads them, uid unread (AviatorDataManager.ts:147-157).
        var bubbles = 0;
        for (var frames = 0; frames < 64; frames++)
        {
            var body = (await otherSocket.ReceiveAsync()).AsArray()[1]!.AsObject();
            var cmd = body["cmd"]!.GetValue<long>();
            Assert.NotEqual(AviatorSunPhungWire.Bet, cmd);
            Assert.NotEqual(AviatorSunPhungWire.CashOut, cmd);
            if (cmd == AviatorSunPhungWire.OtherCashOut)
            {
                Assert.Equal("""{"cmd":1955,"rt":1.05,"wm":10500,"gid":506}""", body.ToJsonString());
                bubbles++;
            }
            else if (cmd == AviatorSunPhungWire.EndGame)
            {
                break;
            }
        }

        Assert.Equal(1, bubbles);
    }

    /// <summary>§8.4: a cash-out from the socket to its answer, with a full table watching the sky. The figure goes to the journal.</summary>
    [Fact]
    public async Task Aviator_latency_of_a_cash_out_through_the_socket_is_measured()
    {
        await using var host = await AviatorHostAsync(crashRate: 500);
        const int Players = 30;
        var sockets = new List<TestSocket>();
        try
        {
            for (var i = 0; i < Players; i++)
            {
                var player = await host.SignUpAsync($"avlat{i:000}", $"avlatshow{i}");
                var socket = await XGameAsync(host, player, json: true);
                await AviatorJoinAsync(socket);
                sockets.Add(socket);
            }

            await ReceiveUntilAsync(sockets[0], AviatorSunPhungWire.StartGame);
            foreach (var socket in sockets)
            {
                await socket.SendAsync(AviatorBet(1, 10_000, 0));
                await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
            }

            await ReceiveUntilAsync(sockets[0], AviatorSunPhungWire.Flying);
            var clock = System.Diagnostics.Stopwatch.StartNew();

            // One after another first, a hand at a time, the sky going on: what one player feels.
            var alone = new List<double>();
            foreach (var socket in sockets.Take(15))
            {
                var at = clock.Elapsed;
                await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
                await ReceiveUntilAsync(socket, AviatorSunPhungWire.CashOut);
                alone.Add((clock.Elapsed - at).TotalMilliseconds);
            }

            // Then all the others at once, the moment everybody runs.
            var together = await Task.WhenAll(sockets.Skip(15).Select(async socket =>
            {
                var at = clock.Elapsed;
                await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.CashOut, ["eid"] = 1 }));
                await ReceiveUntilAsync(socket, AviatorSunPhungWire.CashOut);
                return (clock.Elapsed - at).TotalMilliseconds;
            }));

            alone.Sort();
            Array.Sort(together);
            Console.WriteLine($"AVIATOR-LATENCY socket, {Players} watching: one at a time p50 {alone[7]:F1} ms, max {alone[^1]:F1} ms; 15 at once p50 {together[7]:F1} ms, max {together[^1]:F1} ms");
            Assert.True(alone[7] < 1_000, $"A lone cash-out took {alone[7]} ms.");
        }
        finally
        {
            foreach (var socket in sockets)
            {
                await socket.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Aviator_a_refund_is_told_to_its_bettors_with_the_table_and_the_balance_back()
    {
        await using var host = await AviatorHostAsync(crashRate: 900);
        var player = await host.SignUpAsync("aviator013", "aviatorshow13");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);

        // The round frozen as a driver that lost it would: its next step is the refund.
        await using (var freeze = host.Db.Admin.CreateCommand("UPDATE game.aviator_round SET status = 5 WHERE game_id = 506 AND status = 2"))
        {
            Assert.Equal(1, await freeze.ExecuteNonQueryAsync(Ct));
        }

        // The table first, its balance read after the refund; then the words no table says, kept through it.
        await ReceiveUntilAsync(socket, 202);
        Assert.Equal(Grant, (await ReceiveUntilAsync(socket, 100))["As"]!["gold"]!.GetValue<long>());
        Assert.Equal(AviatorSunPhungMessages.Voided, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
    }

    /// <summary>
    /// The refund's words come after the table on every run: told as an Offer then a Stale, a turn of the zone run between the two
    /// sent the words alone and the table after them; a socket's loop was only usually too slow to get there. Here a second zone of the
    /// bettor takes each turn on the narrator's own thread the moment it is queued, so that turn runs whenever it can.
    /// </summary>
    [Fact]
    public async Task Aviator_a_refunds_words_follow_its_table_whatever_turn_runs_in_between()
    {
        await using var host = await AviatorHostAsync(crashRate: 900);
        var player = await host.SignUpAsync("aviator014", "aviatorshow14");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);

        // Its 1950's table first, as a socket's loop answers it: from then on the zone follows the narration turn by turn.
        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<AviatorSunPhungNarrator>().Watch(player.PlayerId, "aviatorshow14", zone);
        await zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct));
        var since = zone.Frames.Count;
        Assert.Equal(202, InlineZone.Cmd(zone.Frames[0]));

        await using (var freeze = host.Db.Admin.CreateCommand("UPDATE game.aviator_round SET status = 5 WHERE game_id = 506 AND status = 2"))
        {
            Assert.Equal(1, await freeze.ExecuteNonQueryAsync(Ct));
        }

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var frames = await zone.UntilAsync(seen => seen.Skip(since).Any(IsVoided), wait.Token);
        var told = InlineZone.AssertAfterTable(frames, since, 202, IsVoided);
        Assert.Equal(Grant, told.Single(frame => InlineZone.Cmd(frame) == 100)[1]!["As"]!["gold"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) => InlineZone.Cmd(frame) == 1 && frame[1]!["mgs"]?.GetValue<string>() == AviatorSunPhungMessages.Voided;
    }

    /// <summary>
    /// A refund told while a stale zone's table is being read waits for the next table: the table read before it shows the round before
    /// it, and the words between that table and the next one came before the table that shows the refund. The zone's 1950 table is held
    /// in its first store read, its version taken; the round is refunded and told meanwhile (two loop-head reads of the narrator after
    /// the refund's commit: the step that told it is over); then the held table goes, alone, and the next one brings the words.
    /// </summary>
    [Fact]
    public async Task Aviator_a_refund_told_while_a_stale_table_is_read_waits_for_the_next_table()
    {
        var hold = new StoreHold(nameof(IAviatorRoundStore.ReadLatestViewAsync));
        await using var host = await AviatorHostAsync(crashRate: 900, hold: hold);
        var player = await host.SignUpAsync("aviator015", "aviatorshow15");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        var zone = new InlineZone();
        using var watcher = host.Services.GetRequiredService<AviatorSunPhungNarrator>().Watch(player.PlayerId, "aviatorshow15", zone);
        Task held;
        try
        {
            held = hold.Run(() => zone.Turn(() => watcher.AnswerAsync(zone.PushCodec, Ct)));
            await hold.Reached.WaitAsync(wait.Token);

            long round;
            await using (var freeze = host.Db.Admin.CreateCommand("UPDATE game.aviator_round SET status = 5 WHERE game_id = 506 AND status = 2 RETURNING id"))
            {
                round = (long)(await freeze.ExecuteScalarAsync(wait.Token))!;
            }

            // Refunded and committed: the narrator's next look tells it.
            while (await host.Db.ScalarAsync<int>($"SELECT status::int FROM game.aviator_round WHERE id = {round}") != (int)AviatorRoundStatus.Voided)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), wait.Token);
            }

            var refunded = hold.HeadReads;
            await hold.UntilHeadReadsAsync(refunded + 2, wait.Token);
            Assert.True(hold.HeadReads >= refunded + 2);
        }
        finally
        {
            hold.Release();
        }

        await held.WaitAsync(wait.Token);
        Assert.Equal(1, hold.Held);
        var frames = await zone.UntilAsync(seen => seen.Any(IsVoided), wait.Token);
        var told = InlineZone.AssertAfterNextTable(frames, 202, IsVoided);
        Assert.Equal(Grant, told.Single(frame => InlineZone.Cmd(frame) == 100)[1]!["As"]!["gold"]!.GetValue<long>());

        static bool IsVoided(JsonArray frame) => InlineZone.Cmd(frame) == 1 && frame[1]!["mgs"]?.GetValue<string>() == AviatorSunPhungMessages.Voided;
    }

    [Fact]
    public async Task A_closed_aviator_is_answered_with_its_maintenance_screen()
    {
        await using var host = await AviatorHostAsync(crashRate: 200);
        await new GameSwitchStore(host.Db.App).SetAsync(AviatorSunPhungGame.GameId, open: false, "the tests", "closed", Ct);
        var player = await host.SignUpAsync("aviator006", "aviatorshow6");
        await using var socket = await XGameAsync(host, player, json: true);

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1950 }));

        Assert.Equal("""[5,{"cmd":1950,"gid":506}]""", (await socket.ReceiveAsync()).ToJsonString());
        Assert.Equal("""[5,{"cmd":369,"gid":506}]""", (await socket.ReceiveAsync()).ToJsonString());
    }

    [Fact]
    public async Task Aviator_Leaving_is_answered_for_the_client_goes_back_on_the_answer()
    {
        await using var host = await AviatorHostAsync(crashRate: 200);
        var player = await host.SignUpAsync("aviator007", "aviatorshow7");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1951 }));

        Assert.Equal("""{"cmd":1951,"gid":506}""", (await ReceiveUntilAsync(socket, 1951)).ToJsonString());
    }

    [Fact]
    public async Task Aviator_A_chat_line_comes_back_a_typed_brag_does_not_and_a_won_panel_brags()
    {
        await using var host = await AviatorHostAsync(crashRate: 300);
        var player = await host.SignUpAsync("aviator008", "aviatorshow8");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 102, ["mgs"] = "Ě 99 99999" }));
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 102, ["mgs"] = "len di" }));
        Assert.Equal("""{"cmd":102,"dn":"aviatorshow8","mgs":"len di","gid":506}""", (await ReceiveUntilAsync(socket, 102)).ToJsonString());

        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 1.02));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.CashOut);
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 103, ["eid"] = 1 }));

        var brag = await ReceiveUntilAsync(socket, 102);
        Assert.Equal("Ě 1.02 10200", brag["mgs"]!.GetValue<string>());
    }

    [Fact]
    public async Task Aviator_The_pages_answer_what_the_client_reads()
    {
        await using var host = await AviatorHostAsync(crashRate: 200);
        var player = await host.SignUpAsync("aviator009", "aviatorshow9");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        Assert.NotNull((await ReceiveUntilAsync(socket, 1960))["d"]);
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1963, ["limit"] = 6, ["skip"] = 0 }));
        Assert.Equal(0, (await ReceiveUntilAsync(socket, 1963))["count"]!.GetValue<long>());
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1969 }));
        Assert.NotNull((await ReceiveUntilAsync(socket, 1969))["d"]);
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1106, ["L"] = 9, ["S"] = 0 }));
        var players = await ReceiveUntilAsync(socket, 1106);
        var line = players["ps"]![0]!;
        Assert.Equal("aviatorshow9", line["dn"]!.GetValue<string>());
        Assert.Equal(Grant, line["m"]!.GetValue<long>());
        Assert.NotEmpty(line["a"]!.GetValue<string>());
        Assert.Equal(0, line["r"]!.GetValue<long>());
    }

    [Fact]
    public async Task Aviator_A_bet_the_client_could_not_have_sent_is_refused_in_words_with_no_money_moved()
    {
        await using var host = await AviatorHostAsync(crashRate: 200);
        var player = await host.SignUpAsync("aviator010", "aviatorshow10");
        await using var socket = await XGameAsync(host, player, json: true);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);

        await socket.SendAsync(AviatorBet(3, 1_000, 0));
        Assert.Equal(AviatorSunPhungMessages.BadData, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        await socket.SendAsync(AviatorBet(1, 500, 0));
        Assert.Equal(AviatorSunPhungMessages.BadStake, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        await socket.SendAsync(AviatorBet(1, 1_000, 1.005));
        Assert.Equal(AviatorSunPhungMessages.BadData, (await ReceiveUntilAsync(socket, 1))["mgs"]!.GetValue<string>());
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// 🔴 The virtual table end to end: the guests in the list, the bubbles, the room, the top and the chat, none of them above the crash; and in the database not one row or entry of theirs, the
    /// player's own bet alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task An_aviator_virtual_table_shows_its_guests_and_the_database_holds_only_the_players_own(bool json)
    {
        await using var host = await AviatorHostAsync(crashRate: 150, settings: AviatorSmallCrowd);
        var names = await CrowdNamesAsync(host, json ? "avcrj" : "avcrm", SmallCrowdNames);
        var uids = names.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync(json ? "aviator901" : "aviator902", "aviatorshow9");
        var playerUid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var socket = await XGameAsync(host, player, json);
        await AviatorJoinAsync(socket);

        // Rounds until the guests were seen betting and leaving: their names are read when a round opens.
        var guestLines = 0;
        var guestsLeft = 0;
        var bubbles = 0;
        var betsTaken = 0;
        var betSent = false;
        for (var round = 0; round < 6 && (guestsLeft == 0 || bubbles == 0 || !betSent); round++)
        {
            var ended = false;
            var started = false;
            for (var frames = 0; !ended; frames++)
            {
                Assert.True(frames < 2_000, "a round that does not end");
                var frame = await socket.ReceiveAsync();
                if (frame.Count < 2 || frame[1] is not JsonObject body || body["cmd"] is null)
                {
                    continue;
                }

                switch (body["cmd"]!.GetValue<long>())
                {
                    case AviatorSunPhungWire.StartGame:
                        started = true;
                        if (!betSent && guestLines > 0)
                        {
                            await socket.SendAsync(AviatorBet(1, 10_000, 0));
                            betSent = true;
                        }

                        break;
                    case AviatorSunPhungWire.TotalsAndBets:
                        foreach (var line in body["r"]!.AsArray())
                        {
                            var uid = line!["uid"]!.GetValue<string>();
                            Assert.True(uids.Contains(uid) || uid == playerUid, uid);
                            var mul = AviatorRateOf(line["mul"]!);
                            Assert.True(mul <= 1.5, $"out at {mul}, the crash at 1.50: {body.ToJsonString()}");
                            if (uids.Contains(uid))
                            {
                                guestLines++;
                                guestsLeft += mul > 0 ? 1 : 0;
                            }
                        }

                        break;
                    case AviatorSunPhungWire.OtherCashOut:
                        Assert.True(AviatorRateOf(body["rt"]!) <= 1.5, body.ToJsonString());
                        bubbles++;
                        break;

                    // 🔴 Frames that set the gold on whoever reads them: this player's own alone.
                    case AviatorSunPhungWire.Bet:
                        betsTaken++;
                        Assert.Equal(Grant - 10_000, body["m"]!.GetValue<long>());
                        break;
                    case AviatorSunPhungWire.CashOut:
                        Assert.Fail($"A cash-out told to a player that did not cash out: {body.ToJsonString()}");
                        break;
                    case AviatorSunPhungWire.EndGame:
                        ended = started;
                        break;
                }
            }
        }

        Assert.True(guestLines > 0 && guestsLeft > 0 && bubbles > 0, $"lines {guestLines}, left {guestsLeft}, bubbles {bubbles}");
        Assert.True(betSent);
        Assert.Equal(1, betsTaken);

        // Who is in the room: the player first, the guests with money of theirs; the count says as many.
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.Players, ["L"] = 9, ["S"] = 0 }));
        var room = (await ReceiveFrameAsync(socket, AviatorSunPhungWire.Players))["ps"]!.AsArray();
        Assert.Equal(playerUid, room[0]!["uid"]!.GetValue<string>());
        Assert.True(room.Count > 1, room.ToJsonString());
        Assert.All(room.Skip(1), line =>
        {
            Assert.Contains(line!["uid"]!.GetValue<string>(), uids);
            Assert.True(line["m"]!.GetValue<long>() > 0);
            Assert.Contains("/", line["a"]!.GetValue<string>(), StringComparison.Ordinal);
        });

        // A table lists the guests with their totals, and counts them in the room.
        await using var other = await XGameAsync(host, player, json);
        var table = await AviatorJoinAsync(other);
        Assert.True(table["ruc"]!.GetValue<long>() > 1, table.ToJsonString());

        // The day's top has racers, and only its answer does.
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1960, ["t"] = "BET" }));
        var top = (await ReceiveFrameAsync(socket, 1960))["d"]!.AsArray();
        Assert.True(top.Count > 0, "no racer on the day's top");
        Assert.Equal(1, top[0]!["r"]!.GetValue<long>());

        // The guests talked: what the next table's history shows.
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.ChatHistory }));
        Assert.NotEmpty((await ReceiveFrameAsync(socket, AviatorSunPhungWire.ChatHistory))["d"]!.AsArray());

        // 🔴 Not one row, nor one entry, of a guest: its money is the host's memory.
        var crowd = string.Join(',', names);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_bet WHERE player_id IN ({crowd})"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_bet WHERE player_id = {player.PlayerId}"));
        string Entries(string owners) =>
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({owners}) AND t.reference_kind = {LedgerReferenceKind.AviatorRound}
            """;
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(Entries(crowd)));

        // The same question sees the player's own bet: it does look at the right rows.
        Assert.True(await host.Db.ScalarAsync<long>(Entries(player.PlayerId.ToString(CultureInfo.InvariantCulture))) > 0);
    }

    /// <summary>
    /// 🔴 The admin's levers through a real host and a real socket: an order, told at the crash and never before; then a crash moved in flight. The frame
    /// says the point the round settled on; the money follows it; the lab gate is what lets them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_aviator_round_crashes_where_the_admin_set_it_and_where_the_admin_moved_it(bool json)
    {
        await using var host = await AviatorHostAsync(crashRate: 900, settings: new Dictionary<string, string> { ["Identity:RegistrationOpen"] = "false" });
        var player = await host.SignUpAsync("aviator009", "aviatorshow9");
        await using var socket = await XGameAsync(host, player, json);
        await AviatorJoinAsync(socket);

        // An order for the round taking bets: 1.25, against the 9.00 drawn.
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        Assert.Equal("ground", await AviatorSetCrashAsync(host, 125));
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        var crash = await ReceiveUntilCrashAsync(socket);
        Assert.Equal(1.25, AviatorRateOf(crash["aM"]!));
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The next: 9.00 drawn, moved in flight, 3 s ahead of the bird.
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartFlying);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);
        var flown = await host.Db.ScalarAsync<long>("SELECT floor(extract(epoch FROM clock_timestamp() - flying_at) * 1000)::bigint FROM game.aviator_round ORDER BY gn DESC LIMIT 1");
        var moved = SunPhungRules.Curve.AtMs(flown + 3_000);
        Assert.Equal("flight", await AviatorSetCrashAsync(host, moved));

        var second = await ReceiveUntilCrashAsync(socket);
        Assert.Equal(moved / 100.0, AviatorRateOf(second["aM"]!));
        Assert.Equal(Grant - 20_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(moved, await host.Db.ScalarAsync<int>("SELECT crash_rate FROM game.aviator_round WHERE status = 3 ORDER BY gn DESC LIMIT 1"));
        Assert.Equal(2, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order WHERE status = 2"));
    }

    /// <summary>
    /// 🔴 The jackpot through a real host and a real socket (docs/THIET-KE-AVIATOR.md §17, docs/HOP-DONG-AVIATOR.md §12): the meter after the table, an
    /// ask of the round taking bets, five feathers before the crash, the bet that did not cash out won at the crash, then 908 — the share, and the
    /// balance with it in, which only the settlement's commit can have written — the meter back at its seed, and the pop in the history.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task An_aviator_round_pops_the_jackpot_over_five_feathers_and_pays_its_player(bool json)
    {
        await using var host = await AviatorHostAsync(crashRate: 120, settings: new Dictionary<string, string>
        {
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:506:Enabled"] = "true",
        });
        var player = await host.SignUpAsync(json ? "aviator011" : "aviator010", "aviatorpops1");
        await using var socket = await XGameAsync(host, player, json);
        await AviatorJoinAsync(socket);
        Assert.Equal(50_000_000, (await ReceiveFrameAsync(socket, AviatorSunPhungWire.JackpotMeter))["ba"]!.GetValue<long>());

        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);
        Assert.True((await new AviatorJackpotAsker(host.Db.App, AviatorSunPhungGame.GameId).AskAsync(AviatorSunPhungGame.GameId, 0, "admin:owner", null, Ct)).Stands);

        // Five feathers, then the crash: past the floor the fifth feather sets, above the 1.20 drawn. The take-off before them all.
        var (tookOff, feathers) = (false, 0);
        JsonObject crash;
        while (true)
        {
            var moment = await ReceiveFrameAsync(socket, AviatorSunPhungWire.Flying, AviatorSunPhungWire.StartFlying);
            if (moment["cmd"]!.GetValue<long>() == AviatorSunPhungWire.StartFlying)
            {
                tookOff = true;
                continue;
            }

            Assert.True(tookOff, "A moment of the sky came before the take-off: " + moment.ToJsonString());
            if (moment["bId"]!.GetValue<long>() is 3 or 5)
            {
                crash = moment;
                break;
            }

            feathers += moment["bId"]!.GetValue<long>() == 1 ? 1 : 0;
        }

        Assert.Equal(5, feathers);
        var rate = await host.Db.ScalarAsync<int>("SELECT crash_rate FROM game.aviator_round WHERE jackpot ORDER BY gn DESC LIMIT 1");
        Assert.True(rate > 120);
        Assert.Equal(rate / 100.0, AviatorRateOf(crash["aM"]!));

        await ReceiveFrameAsync(socket, AviatorSunPhungWire.EndGame);
        var popped = await ReceiveFrameAsync(socket, AviatorSunPhungWire.Jackpot);
        var pool = 50_000_000 + (10_000L * 650 / 10_000);
        var uid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        var balance = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - 10_000 + Payout.Won(10_000, rate, SunPhungRules.Version) + pool, balance);
        Assert.Equal($$"""[{"uid":"{{uid}}","jW":{{pool}}}]""", popped["Jws"]!.ToJsonString());
        Assert.Equal($$"""[{"uid":"{{uid}}","m":{{balance}}}]""", popped["ps"]!.ToJsonString());
        Assert.Equal(50_000_000, (await ReceiveFrameAsync(socket, AviatorSunPhungWire.JackpotMeter))["ba"]!.GetValue<long>());

        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1963, ["limit"] = 5, ["skip"] = 0 }));
        var history = await ReceiveFrameAsync(socket, 1963);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var item = history["items"]![0]!.AsObject();
        Assert.Equal((pool, rate / 100.0), (item["jackpotValue"]!.GetValue<long>(), AviatorRateOf(item["jackpotResult"]!)));
        Assert.Equal("[10000]", new JsonArray([.. item["wns"]!.AsArray().Select(winner => (JsonNode)JsonValue.Create(winner!["bA"]!.GetValue<long>()))]).ToJsonString());
        Assert.Equal("t|2|t", await host.Db.ScalarAsync<string>(
            "SELECT (CASE WHEN r.jackpot THEN 't' ELSE 'f' END) || '|' || b.status || '|' || (CASE WHEN b.jackpot THEN 't' ELSE 'f' END) FROM game.aviator_bet AS b JOIN game.aviator_round AS r ON r.id = b.round_id"));
    }

    private static Task<string?> AviatorSetCrashAsync(GameHostOverDatabase host, int rate) =>
        host.Db.ScalarAsync<string?>($"SELECT game.admin_set_aviator_crash(506::smallint, {rate}, {SunPhungRules.Curve.MsOf(rate)}, 'admin:owner', NULL) ->> 'phase'");

    private static readonly IReadOnlyDictionary<string, string> AviatorSmallCrowd = new Dictionary<string, string>
    {
        [AviatorSunPhungBotOptions.EnabledKey] = "true",
        [AviatorSunPhungBotOptions.ChatEnabledKey] = "true",
        [AviatorSunPhungBotOptions.VirtualTopEnabledKey] = "true",
        ["Crowd:Reserve"] = SmallCrowdNames.ToString(CultureInfo.InvariantCulture),
        ["Crowd:Uses:506:Seats:Size"] = "6",
        ["Crowd:Uses:506:Seats:StayMinutes"] = "20",
        ["Crowd:Uses:506:Guests:Size"] = "12",
        ["Crowd:Uses:506:Guests:StayMinutes"] = "20",
        ["Crowd:Uses:506:Racers:Size"] = "12",
    };

    // A rate as either codec brings it: -1 is a whole number, on MessagePack too.
    private static double AviatorRateOf(JsonNode rate) => double.Parse(rate.ToJsonString(), CultureInfo.InvariantCulture);

    // The next frame of these cmds, however many the table told meanwhile (ReceiveUntilAsync gives up after 64).
    private static async Task<JsonObject> ReceiveFrameAsync(TestSocket socket, params long[] cmds)
    {
        for (var frames = 0; frames < 2_000; frames++)
        {
            var frame = await socket.ReceiveAsync();
            if (frame.Count > 1 && frame[1] is JsonObject body && body["cmd"]?.GetValue<long>() is { } cmd && cmds.Contains(cmd))
            {
                return body;
            }
        }

        throw new InvalidOperationException($"No frame of cmd {string.Join(" or ", cmds)}.");
    }

    /// <summary>
    /// 🔴 The Sunwin wire is Sun Phung's alone (docs/cong/SO-LUAT-NHOM-A.md §23). Classic (2506) open and played beside it on the same host —
    /// another player's bet of 77,777 in a Classic round, through Classic's own store, paid at its automatic rate — and a Sunwin socket
    /// watching Aviator from the bet until that round is paid, then through a whole round of its own begun after: every gid it reads is
    /// 506, and nothing of the other player, their stake or their win reaches it. Its own bet is in a round of game 506.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Aviator_the_sunwin_wire_never_tells_a_classic_round(bool json)
    {
        await using var host = await AviatorHostAsync(crashRate: 130, services: registered =>
        {
            registered.AddKeyedSingleton(AviatorVersions.ClassicGameId, AviatorOptions.Of(AviatorVersions.ClassicGameId) with { Schedule = QuickAviatorRounds });
            registered.AddKeyedSingleton<IRandomSource>(AviatorVersions.ClassicGameId, (_, _) => new CrashAt(130));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(AviatorVersions.ClassicGameId, open: true, "the tests", "open for the tests", Ct));
        var watcher = await host.SignUpAsync("aviator017", "aviatorwire1");
        var other = await host.SignUpAsync("aviator018", "aviatorwire2");
        var session = (await host.Identity.AuthenticateAccessTokenAsync(other.Tokens.AccessToken, Ct))!;
        await using var socket = await XGameAsync(host, watcher, json);
        await AviatorJoinAsync(socket);
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.StartGame);
        await socket.SendAsync(AviatorBet(1, 10_000, 0));
        await ReceiveUntilAsync(socket, AviatorSunPhungWire.Bet);

        // The other player's bet, in Classic's betting round, through Classic's own store.
        var classic = host.Services.GetRequiredKeyedService<IAviatorRoundStore>(AviatorVersions.ClassicGameId);
        long classicRound = 0;
        for (var tries = 0; classicRound == 0; tries++)
        {
            Assert.True(tries < 1_200, "Classic never took the bet.");
            if (await classic.ReadBettingRoundAsync(Ct) is { } betting
                && (await classic.PlaceBetAsync(new AviatorBetRequest(session.PlayerId, session.LoginId, 1, 77_777, 105), betting, Ct)).Refusal is null)
            {
                classicRound = betting;
            }
            else
            {
                await Task.Delay(25, Ct);
            }
        }

        var paid = Task.Run(
            async () =>
            {
                while ((await classic.ReadRoundAsync(classicRound, Ct))?.Status != AviatorRoundStatus.Settled)
                {
                    await Task.Delay(25, Ct);
                }
            },
            Ct);

        // Everything the socket is told while Classic's round runs to its payment, then a whole round of its own begun after that: its
        // start to its end. (Classic's round is paid early, at its automatic rate: up to the next end comes only the rest of the round in the air.)
        var told = new List<JsonArray>();
        var toldBeforeClassicPaid = 0;
        for (var (startedAfter, ended) = (false, false); !ended;)
        {
            Assert.True(told.Count < 5_000, "No whole round after Classic's among 5,000 frames.");
            var wasPaid = paid.IsCompleted;
            var frame = await socket.ReceiveAsync();
            told.Add(frame);
            toldBeforeClassicPaid += wasPaid ? 0 : 1;
            var cmd = frame.Count > 1 && frame[1] is JsonObject body ? body["cmd"]?.GetValue<long>() : null;
            startedAfter |= wasPaid && cmd == AviatorSunPhungWire.StartGame;
            ended = startedAfter && cmd == AviatorSunPhungWire.EndGame;
        }

        await paid;
        var won = Assert.Single(await classic.ReadRoundBetsAsync(classicRound, Ct));
        Assert.Equal((AviatorBetStatus.CashedOut, 105, session.PlayerId), (won.Status, won.CashRate, won.PlayerId));
        var gids = 0;
        foreach (var frame in told)
        {
            gids += AssertNothingOf(frame, session.PlayerId, "aviatorwire2", "aviator018", [77_777, won.Won!.Value], frame.ToJsonString());
        }

        // A check that looked at nothing proves nothing: frames came between Classic's bet and its payment, and a whole round was told
        // after it, each of its frames naming the game.
        Assert.True(toldBeforeClassicPaid > 0 && gids > 10, $"{gids} gids among {told.Count} frames, {toldBeforeClassicPaid} of them before Classic's round was paid");
        Assert.Equal(1L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.aviator_bet b JOIN game.aviator_round r ON r.id = b.round_id WHERE b.player_id = {watcher.PlayerId} AND r.game_id = 506"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.aviator_bet b JOIN game.aviator_round r ON r.id = b.round_id WHERE b.player_id = {watcher.PlayerId} AND r.game_id = 2506"));
    }

    /// <summary>Every gid in <paramref name="node"/> is 506, and no uid, name or amount is the other player's; returns how many gids it read.</summary>
    private static int AssertNothingOf(JsonNode? node, long otherId, string otherName, string otherUsername, long[] otherAmounts, string frame)
    {
        var gids = 0;
        switch (node)
        {
            case JsonObject body:
                foreach (var (key, value) in body)
                {
                    if (key == "gid")
                    {
                        Assert.True(value?.ToJsonString() == "506", "A gid that is not 506: " + frame);
                        gids++;
                    }

                    if (key == "uid")
                    {
                        Assert.True(value?.ToJsonString().Trim('"') != otherId.ToString(CultureInfo.InvariantCulture), "The other player's uid: " + frame);
                    }

                    gids += AssertNothingOf(value, otherId, otherName, otherUsername, otherAmounts, frame);
                }

                break;
            case JsonArray items:
                foreach (var item in items)
                {
                    gids += AssertNothingOf(item, otherId, otherName, otherUsername, otherAmounts, frame);
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                Assert.True(!text.Contains(otherName, StringComparison.Ordinal) && !text.Contains(otherUsername, StringComparison.Ordinal), "The other player's name: " + frame);
                break;
            case JsonValue value:
                Assert.True(!otherAmounts.Any(amount => value.ToJsonString() == amount.ToString(CultureInfo.InvariantCulture)), "The other player's stake or win: " + frame);
                break;
        }

        return gids;
    }

    /// <param name="services">More registrations, after the test's own options.</param>
    private async Task<GameHostOverDatabase> AviatorHostAsync(
        int crashRate, IReadOnlyDictionary<string, string>? settings = null, StoreHold? hold = null, Action<IServiceCollection>? services = null)
    {
        var host = await HostAsync(settings: settings, services: registered =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            registered.AddKeyedSingleton(AviatorSunPhungGame.GameId, new AviatorOptions(AviatorSunPhungGame.GameId, QuickAviatorRounds, CrashPoint.DefaultEdgeBp, SunPhungRules.Version));
            registered.AddKeyedSingleton<IRandomSource>(AviatorSunPhungGame.GameId, (_, _) => new CrashAt(crashRate));
            hold?.Wrap<IAviatorRoundStore>(registered, AviatorSunPhungGame.GameId);
            services?.Invoke(registered);
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(AviatorSunPhungGame.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    private static async Task<TestSocket> XGameAsync(GameHostOverDatabase host, SignedIn player, bool json)
    {
        var socket = await host.ConnectAsync("dual", player.Tokens.WsToken, json);
        // The client's own LogIn (AviatorNetWorkHandler.ts:157-167).
        await socket.SendAsync(Frame(1, "XGame", "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
            ["slom"] = false,
        }));
        Assert.Equal("[1,true]", (await socket.ReceiveAsync()).ToJsonString());

        // A ping names the zone too (AviatorNetWorkHandler.ts:116-118).
        await socket.SendAsync(Frame(7, "XGame", 2, 0));
        Assert.Equal("[6,2]", (await socket.ReceiveAsync()).ToJsonString());
        return socket;
    }

    private static JsonArray AviatorFrame(JsonObject body) => Frame(6, "XGame", "SunPhungPlugin", body);

    private static JsonArray AviatorBet(int panel, long stake, double rate) =>
        AviatorFrame(new JsonObject { ["cmd"] = AviatorSunPhungWire.Bet, ["eid"] = panel, ["v"] = stake, ["mul"] = rate });

    /// <summary>1950: answered 1950, then the table (202), returned.</summary>
    private static async Task<JsonObject> AviatorJoinAsync(TestSocket socket)
    {
        await socket.SendAsync(AviatorFrame(new JsonObject { ["cmd"] = 1950 }));
        Assert.Equal("""[5,{"cmd":1950,"gid":506}]""", (await socket.ReceiveAsync()).ToJsonString());
        return await ReceiveUntilAsync(socket, 202);
    }

    /// <summary>
    /// The take-off (912), the first moment of the sky (914) and the automatic rate's payment (1952), each the first of its command, in
    /// the order the client needs: it takes a payment only in the air, which 912 then a 914 put it in (AviatorGamePlay.ts:153-165,
    /// AviatorGamePlayBetDefault.ts:537-538) — however late the narrator looked, it tells the sky it catches up on before the bets it
    /// reads (AviatorSunPhungNarrator.StepAsync).
    /// </summary>
    private static async Task<(JsonObject TakeOff, JsonObject First, JsonObject Auto)> AviatorTakeOffAsync(TestSocket socket)
    {
        JsonObject? takeOff = null;
        JsonObject? first = null;
        JsonObject? auto = null;
        for (var frames = 0; frames < 64 && (takeOff is null || first is null || auto is null); frames++)
        {
            var frame = await socket.ReceiveAsync();
            if (frame.Count < 2 || frame[1] is not JsonObject body)
            {
                continue;
            }

            switch (body["cmd"]?.GetValue<long>())
            {
                case AviatorSunPhungWire.StartFlying:
                    takeOff ??= body;
                    break;
                case AviatorSunPhungWire.Flying when first is null:
                    Assert.True(takeOff is not null, "A moment of the sky came before the take-off: " + body.ToJsonString());
                    first = body;
                    break;
                case AviatorSunPhungWire.CashOut when auto is null:
                    Assert.True(first is not null, $"The payment came before the bird was in the air (take-off {takeOff}): " + body.ToJsonString());
                    auto = body;
                    break;
            }
        }

        Assert.True(takeOff is not null && first is not null && auto is not null, $"Among 64 frames: take-off {takeOff}, first moment {first}, payment {auto}.");
        return (takeOff, first, auto);
    }

    /// <summary>How late the narrator looks at a flying round somebody bet in (<see cref="LateNarration"/>).</summary>
    public enum AviatorLateLook
    {
        /// <summary>As it is scheduled to.</summary>
        None,

        /// <summary>Its first look in the air waits until the automatic rate is paid: one look tells the take-off, the flight up to 1.05 and the payment.</summary>
        FirstClosed,

        /// <summary>It sees the take-off; its next look waits until the automatic rate is paid: one look tells the flight up to 1.05 and the payment.</summary>
        FirstFlying,

        /// <summary>It sees nothing of the flight: its first look after the betting finds the round settled, and tells all of it.</summary>
        NoFlight,
    }

    /// <summary>
    /// The round store as the host has it, the narrator's looks at a flying round somebody bet in made late (the narrator is the only
    /// reader of the round's view) — waiting for the automatic rate's payment within the narrator's budget for a read
    /// (DatabaseWork.DatabaseBudget, 5 s), or not seeing the flight at all.
    /// </summary>
    private sealed class LateNarration(IAviatorRoundStore store, AviatorLateLook mode) : IAviatorRoundStore
    {
        private const int Waiting = 0;
        private const int TookOff = 1;
        private const int Released = 2;
        private int _state;

        /// <summary>The look came late, as asked: what the test is about happened.</summary>
        public bool Late { get; private set; }

        public static Action<IServiceCollection>? For(AviatorLateLook mode) =>
            mode == AviatorLateLook.None ? null : services =>
            {
                var own = services.Last(service => service.ServiceType == typeof(IAviatorRoundStore) && Equals(service.ServiceKey, AviatorSunPhungGame.GameId));
                services.AddKeyedSingleton<IAviatorRoundStore>(
                    AviatorSunPhungGame.GameId,
                    (provider, key) => new LateNarration((IAviatorRoundStore)own.KeyedImplementationFactory!(provider, key), mode));
            };

        public short GameId => store.GameId;

        public async Task<AviatorRoundView?> ReadLatestViewAsync(CancellationToken cancellationToken)
        {
            var view = await store.ReadLatestViewAsync(cancellationToken);
            if (mode == AviatorLateLook.NoFlight)
            {
                // Nothing of the round in the air; its settlement seen, of a round somebody bet in: the look that tells all of it.
                if (view is { Status: AviatorRoundStatus.Closed })
                {
                    return null;
                }

                if (view is { Status: AviatorRoundStatus.Settled } && !Late && (await store.ReadRoundBetsAsync(view.Id, cancellationToken)).Count > 0)
                {
                    Late = true;
                }

                return view;
            }

            if (view is not { Status: AviatorRoundStatus.Closed } || Volatile.Read(ref _state) == Released
                || (await store.ReadRoundBetsAsync(view.Id, cancellationToken)).Count == 0)
            {
                return view;
            }

            if (mode == AviatorLateLook.FirstFlying && Volatile.Read(ref _state) == Waiting)
            {
                // The take-off look, the bird on the ground whatever the database says: no payment can come before it is over (below).
                Volatile.Write(ref _state, TookOff);
                return view with { FlyingAt = null };
            }

            Volatile.Write(ref _state, Released);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            while (!(await store.ReadRoundBetsAsync(view.Id, timeout.Token)).Any(bet => bet is { Auto: true, Status: AviatorBetStatus.CashedOut }))
            {
                await Task.Delay(20, timeout.Token);
            }

            // The bets the take-off look read are old enough to be read again, as a late look's are (the narrator reads them every BetsTold, on
            // real time): the payment is told in this look, not the next.
            await Task.Delay(AviatorSunPhungNarrator.BetsTold, cancellationToken);
            Late = true;
            return await store.ReadLatestViewAsync(cancellationToken);
        }

        public Task<AviatorLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
            store.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);

        public Task<bool> RenewLeaseAsync(AviatorLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
            store.RenewLeaseAsync(lease, lifetime, cancellationToken);

        public Task<bool> OfferLeaseAsync(AviatorLease lease, CancellationToken cancellationToken) => store.OfferLeaseAsync(lease, cancellationToken);

        public Task<AviatorRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) => store.ReadLatestRoundAsync(cancellationToken);

        public Task<AviatorRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => store.ReadRoundAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<AviatorBetRow>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
            store.ReadRoundBetsAsync(roundId, cancellationToken);

        public Task<IReadOnlyList<AviatorOwnBet>> ReadOwnBetsAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
            store.ReadOwnBetsAsync(roundId, playerId, cancellationToken);

        public Task<AviatorRoundRecord?> OpenAsync(AviatorLease lease, RoundSchedule schedule, long scriptSeed, CancellationToken cancellationToken) =>
            store.OpenAsync(lease, schedule, scriptSeed, cancellationToken);

        public Task<bool> CloseAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken) => store.CloseAsync(lease, roundId, cancellationToken);

        public Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, CancellationToken cancellationToken) =>
            store.FlyAsync(lease, roundId, draw, cancellationToken);

        public Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, Platform.Infrastructure.Games.Jackpot.JackpotClose? jackpot, CancellationToken cancellationToken) =>
            store.FlyAsync(lease, roundId, draw, jackpot, cancellationToken);

        public Task<bool> FreezeAbsentAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken) =>
            store.FreezeAbsentAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeForDrainAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken) =>
            store.FreezeForDrainAsync(lease, roundId, cancellationToken);

        public Task<bool> SettleAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken) => store.SettleAsync(lease, roundId, cancellationToken);

        public Task<bool> VoidAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken) => store.VoidAsync(lease, roundId, cancellationToken);

        public Task<long?> ReadBettingRoundAsync(CancellationToken cancellationToken) => store.ReadBettingRoundAsync(cancellationToken);

        public Task<AviatorBetOutcome> PlaceBetAsync(AviatorBetRequest request, long roundId, CancellationToken cancellationToken) =>
            store.PlaceBetAsync(request, roundId, cancellationToken);

        public Task<AviatorCashOutOutcome> CashOutAsync(long playerId, int panel, CancellationToken cancellationToken) =>
            store.CashOutAsync(playerId, panel, cancellationToken);

        // Held while the take-off look is not over, a narrator that sees the take-off seeing no payment yet: the next look is the late one.
        public Task<IReadOnlyList<AviatorAutoPaid>> PayDueAutoCashOutsAsync(long roundId, CancellationToken cancellationToken) =>
            mode == AviatorLateLook.FirstFlying && Volatile.Read(ref _state) != Released
                ? Task.FromResult<IReadOnlyList<AviatorAutoPaid>>([])
                : store.PayDueAutoCashOutsAsync(roundId, cancellationToken);

        public Task<AviatorAutoFate> SetAutoRateAsync(long playerId, int panel, int? rate, CancellationToken cancellationToken) =>
            store.SetAutoRateAsync(playerId, panel, rate, cancellationToken);
    }

    private static async Task<JsonObject> ReceiveUntilCrashAsync(TestSocket socket)
    {
        while (true)
        {
            var moment = await ReceiveUntilAsync(socket, AviatorSunPhungWire.Flying);
            if (moment["bId"]!.GetValue<long>() is 3 or 5)
            {
                return moment;
            }
        }
    }

    /// <summary>The source of a test's crash points: every crash the rate asked, whatever else is drawn from it being a draw like any other.</summary>
    private sealed class CrashAt(int rate) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();
        private int _draws;

        // A round draws: seed (two below int.MaxValue), crash (two below 2^26). Only the crash's are answered with the point's draw.
        public int NextBelow(int exclusiveMax)
        {
            if (exclusiveMax != 1 << 26)
            {
                return _others.NextBelow(exclusiveMax);
            }

            var draw = DrawFor(rate);
            return _draws++ % 2 == 0 ? (int)(draw >> 26) : (int)(draw & ((1L << 26) - 1));
        }

        private static long DrawFor(int rate)
        {
            var (below, above) = (-1L, CrashPoint.Draws - 1);
            while (above - below > 1)
            {
                var middle = below + ((above - below) / 2);
                if (CrashPoint.FromDraw(middle, CrashPoint.DefaultEdgeBp, SunPhungRules.Curve.Cap) >= rate)
                {
                    above = middle;
                }
                else
                {
                    below = middle;
                }
            }

            return above;
        }
    }
}
