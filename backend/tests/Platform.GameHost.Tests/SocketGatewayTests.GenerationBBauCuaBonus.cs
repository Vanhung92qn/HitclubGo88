using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Bonus (3012) end to end on the generation-B minigame socket, in JSON as the client writes it (docs/cong/go88/
/// HOP-DONG-BAU-CUA-BONUS.md §5, §6, §7): the real game host — its driver, store, bet writer, narrator and commands —, a real database and
/// ledger, real frames. Rounds run on a short schedule and a bonus table of the tests' own (the owner has approved none yet, A16): six
/// cells a round, each asking one die and paying 9 — so the table's every animal has a cell and every round tells all six.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const string BonusPlugin = "bauCuaBonusPlugin";

    private static readonly BonusSetting TestBonus = new(new BonusTable(cellsPerRound: 6, [new BonusRow(Dice: 1, Payout: 9, Weight: 1)]));

    private static BauCuaOptions QuickBonusRounds => BauCuaBonusOptions.Production with
    {
        Schedule = new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(6),
            locked: TimeSpan.FromSeconds(1),
            reveal: TimeSpan.FromMilliseconds(500),
            finish: TimeSpan.FromSeconds(1)),
        Limits = new GateLimits([.. Enumerable.Repeat(BauCuaBonusOptions.GateLimit, Gates.Count)], TestBonus.HighestReturn),
        Bonus = TestBonus,
    };

    [Fact]
    public async Task A_bonus_round_is_played_on_the_minigame_socket_its_cells_told_at_its_close_and_its_dice_at_its_payment()
    {
        await using var host = await BonusHostAsync();
        var player = await host.SignUpAsync("bonus001", "bonusshow1");
        var watcher = await host.SignUpAsync("bonus002", "bonusshow2");
        using var mini = await GenerationBMiniAsync(host, player);
        var narrator = host.Services.GetRequiredService<BauCuaBonusNarrator>();

        // 23000: the table, whatever its phase — then the next round's bets opening (23005, or the table a late start pushes in its place).
        await SendTextAsync(mini, BonusText(BauCuaBonusWire.Subscribe));
        var first = await BonusFrameAsync(mini, BauCuaBonusWire.Subscribe, []);
        Assert.Equal((15_000L, 3_000L), (first["tFB"]!.GetValue<long>(), first["tFD"]!.GetValue<long>()));
        var seen = new List<JsonObject>();
        var sid = await BonusBettingAsync(mini, seen);
        var round = host.Services.GetRequiredKeyedService<BauCuaRoundView>(BauCuaBonusOptions.GameId).Current!;
        Assert.Equal(sid, round.Gn);

        // A zone joining while bets are taken: its countdown, and nothing of the round's cells or dice (§7).
        using var watching = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(watching, BonusText(BauCuaBonusWire.Subscribe));
        var joined = await BonusFrameAsync(watching, BauCuaBonusWire.Subscribe, []);
        Assert.Equal((sid, 2L), (joined["sid"]!.GetValue<long>(), joined["gS"]!.GetValue<long>()));
        Assert.InRange(joined["rmT"]!.GetValue<long>(), 1, 6_000);
        Assert.Null(joined["bse"]);
        Assert.Null(joined["rs"]);
        Assert.Equal(2, narrator.Watching);
        var watcherSeen = new List<JsonObject>();

        // 23002: one chip on eid 0 (Bầu — the family's Gourd), answered with every gate's own and table total.
        await SendTextAsync(mini, BonusText(BauCuaBonusWire.Bet, $""" "eid":0,"b":10000,"aid":1,"sid":{sid} """));
        Assert.Equal(
            """[{"eid":0,"b":10000,"v":10000},{"eid":1,"b":0,"v":0},{"eid":2,"b":0,"v":0},{"eid":3,"b":0,"v":0},{"eid":4,"b":0,"v":0},{"eid":5,"b":0,"v":0}]""",
            (await BonusFrameAsync(mini, BauCuaBonusWire.Bet, seen))["bs"]!.ToJsonString());

        // 23010 of another round: refused "too late", in the error frame without a "c" (§6.8) — nothing moved.
        await SendTextAsync(mini, BonusText(BauCuaBonusWire.Rebet, $""" "b":[{Chip(1, 5_000)}],"sid":{sid - 1},"aid":1,"iRB":true """));
        var refused = await BonusFrameAsync(mini, BauCuaBonusWire.Error, seen);
        Assert.Equal(BauCuaMessages.BettingClosed, refused["mgs"]!.GetValue<string>());
        Assert.Equal("cmd,mgs", string.Join(',', refused.Select(field => field.Key)));

        // 23010 of this round: the other five gates at once, each added.
        await SendTextAsync(
            mini,
            BonusText(BauCuaBonusWire.Rebet, $""" "b":[{Chip(1, 5_000)},{Chip(2, 4_000)},{Chip(3, 3_000)},{Chip(4, 2_000)},{Chip(5, 1_000)}],"sid":{sid},"aid":1,"iRB":true """));
        var everyGate = """[{"eid":0,"b":10000,"v":10000},{"eid":1,"b":5000,"v":5000},{"eid":2,"b":4000,"v":4000},{"eid":3,"b":3000,"v":3000},{"eid":4,"b":2000,"v":2000},{"eid":5,"b":1000,"v":1000}]""";
        Assert.Equal(everyGate, (await BonusFrameAsync(mini, BauCuaBonusWire.Rebet, seen))["bs"]!.ToJsonString());
        const long staked = 25_000;
        Assert.Equal(Grant - staked, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // 23008: told back to every zone at the table, its writer's too, under its writer's id and name.
        await SendTextAsync(mini, BonusText(BauCuaBonusWire.Chat, """ "mgs":"chao ban" """));
        var line = $$"""{"cmd":23008,"uid":"{{Id(player)}}","fu":"bonusshow1","mgs":"chao ban"}""";
        Assert.Equal(line, (await BonusFrameAsync(mini, BauCuaBonusWire.Chat, seen)).ToJsonString());
        Assert.Equal(line, (await BonusFrameAsync(watching, BauCuaBonusWire.Chat, watcherSeen)).ToJsonString());

        // 23016: the asker first, then the other player at the table, each with the gold the ledger holds and an avatar of the atlas.
        await SendTextAsync(mini, BonusText(BauCuaBonusWire.Players, """ "pS":200,"pI":1 """));
        var players = (await BonusFrameAsync(mini, BauCuaBonusWire.Players, seen))["ps"]!.AsArray();
        Assert.Equal(
            $$"""[{{SeatJson(player, "bonusshow1", Grant - staked)}},{{SeatJson(watcher, "bonusshow2", Grant)}}]""",
            players.ToJsonString());

        // 23026 once the close has drawn the cells — after the bets' last 23007 — and the round's six cells as its row holds them.
        var bonus = await BonusFrameAsync(mini, BauCuaBonusWire.BonusInfo, seen, retold: table => table["bse"] is not null);
        var cells = await host.Services.GetRequiredKeyedService<IBauCuaBonusCells>(BauCuaBonusOptions.GameId).ReadBonusAsync(round.Id, Ct);
        Assert.Equal(6, cells.Count);
        Assert.Equal(CellsJson(cells), bonus["bse"]!.ToJsonString());
        var told = seen.LastOrDefault(frame => frame["cmd"]!.GetValue<long>() == BauCuaBonusWire.UpdateBetting);
        if (bonus["cmd"]!.GetValue<long>() == BauCuaBonusWire.BonusInfo)
        {
            Assert.NotNull(told);
            Assert.Equal(
                """[{"eid":0,"v":10000},{"eid":1,"v":5000},{"eid":2,"v":4000},{"eid":3,"v":3000},{"eid":4,"v":2000},{"eid":5,"v":1000}]""",
                told["bs"]!.ToJsonString());
        }

        // Nothing of the round's cells before its 23026, nothing of its dice before its 23006 — on either socket.
        AssertNothingOfTheRound(seen, cellsToo: true);
        var watcherBonus = await BonusFrameAsync(watching, BauCuaBonusWire.BonusInfo, watcherSeen, retold: table => table["bse"] is not null);
        Assert.Equal(CellsJson(cells), watcherBonus["bse"]!.ToJsonString());
        AssertNothingOfTheRound(watcherSeen, cellsToo: true);

        // 23006 once the settlement has committed: the dice the round was opened with, its cells, and what the player got back by the
        // game's rule — stake included —, the ledger's balance after it.
        var paid = await BonusFrameAsync(mini, BauCuaBonusWire.End, seen, retold: table => table["gS"]!.GetValue<long>() == 3);
        Assert.Equal((short)3, await host.Db.ScalarAsync<short>($"SELECT status FROM game.baucua_round WHERE id = {round.Id}"));
        var dice = (await host.Services.GetRequiredKeyedService<IBauCuaRoundStore>(BauCuaBonusOptions.GameId).ReadRoundAsync(round.Id, Ct))!.Dice;
        long[] stakes = [0, 0, 0, 0, 0, 0];
        foreach (var (eid, amount) in new[] { (0, 10_000L), (1, 5_000L), (2, 4_000L), (3, 3_000L), (4, 2_000L), (5, 1_000L) })
        {
            Assert.True(BauCuaBonusWire.TryGateOf(eid, out var gate));
            stakes[gate] = amount;
        }

        var returned = Enumerable.Range(0, Gates.Count).Sum(gate => stakes[gate] * Paytable.ReturnMultiple((Animal)gate, dice, cells));
        Assert.True(returned > 0);
        var gold = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(Grant - staked + returned, gold);
        Assert.Equal(
            $"[{BauCuaBonusWire.EidOf((int)dice.First)},{BauCuaBonusWire.EidOf((int)dice.Second)},{BauCuaBonusWire.EidOf((int)dice.Third)}]",
            paid["rs"]!["d"]!.ToJsonString());
        Assert.Equal(CellsJson(cells), paid["rs"]!["bse"]!.ToJsonString());
        Assert.Equal(returned, paid["p"]!["wm"]!.GetValue<long>());
        if (paid["cmd"]!.GetValue<long>() == BauCuaBonusWire.End)
        {
            Assert.Equal($$"""[{"uid":"{{Id(player)}}","m":{{gold}},"wm":{{returned}}}]""", paid["ps"]!.ToJsonString());
        }

        AssertNothingOfTheRound(seen, cellsToo: false);

        // The watcher who did not bet: the same result, nothing of its own, the bettor's payment.
        var watcherPaid = await BonusFrameAsync(watching, BauCuaBonusWire.End, watcherSeen, retold: table => table["gS"]!.GetValue<long>() == 3);
        Assert.Equal(paid["rs"]!.ToJsonString(), watcherPaid["rs"]!.ToJsonString());
        Assert.Equal("""{"wm":0,"ews":[]}""", watcherPaid["p"]!.ToJsonString());
        AssertNothingOfTheRound(watcherSeen, cellsToo: false);

        // 23022 at the round's end; 23001 and the zone watches no more.
        await BonusFrameAsync(mini, BauCuaBonusWire.Waiting, seen, retold: table => table["gS"]!.GetValue<long>() == 1);
        await SendTextAsync(watching, BonusText(BauCuaBonusWire.Unsubscribe));
        await UntilAsync(() => Task.FromResult(narrator.Watching == 1 ? "left" : null), TimeSpan.FromSeconds(15));
    }

    /// <summary>Sunwin's host has no Bầu Cua Bonus: none of its parts is built and nobody drives its rounds.</summary>
    [Fact]
    public async Task A_sunwin_host_has_no_bau_cua_bonus()
    {
        await using var host = await HostAsync();

        Assert.Null(host.Services.GetService<BauCuaBonusNarrator>());
        Assert.Null(host.Services.GetService<BauCuaBonusCommands>());
        Assert.Null(host.Services.GetKeyedService<BauCuaDriver>(BauCuaBonusOptions.GameId));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {BauCuaBonusOptions.GameId} AND holder_id IS NOT NULL"));
    }

    /// <summary>
    /// A generation-B host whose Bầu Cua Bonus plays on the tests' schedule and bonus table — its options and its store in place of the host's
    /// own (the last registration is the one resolved) — its switch opened, and its clock moved ahead so its driver never waits on it.
    /// </summary>
    private async Task<GameHostOverDatabase> BonusHostAsync(IReadOnlyDictionary<string, string>? settings = null)
    {
        var host = await GenerationBHostAsync(settings: settings, services: services =>
        {
            services.AddKeyedSingleton(BauCuaBonusOptions.GameId, QuickBonusRounds);
            services.AddKeyedSingleton<IBauCuaRoundStore>(BauCuaBonusOptions.GameId, (provider, _) => new BauCuaRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                BauCuaBonusOptions.GameId,
                provider.GetRequiredService<IConfiguration>(),
                TestBonus));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaBonusOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>The round taking bets: its 23005 — or the table a late start pushes in its place, still counting down —, its sid.</summary>
    private static async Task<long> BonusBettingAsync(WebSocket socket, List<JsonObject> seen)
    {
        var start = await BonusFrameAsync(
            socket,
            BauCuaBonusWire.Start,
            [],
            retold: table => table["gS"]!.GetValue<long>() == 2 && table["bse"] is null && table["rmT"]!.GetValue<long>() >= 4_000);
        seen.Clear();
        return start["sid"]!.GetValue<long>();
    }

    /// <summary>
    /// The body of the next frame of <paramref name="command"/> — or of the table (23000) a late telling pushes in its place, when
    /// <paramref name="retold"/> says it is one —, every frame before it and it kept in <paramref name="seen"/>.
    /// </summary>
    private static async Task<JsonObject> BonusFrameAsync(WebSocket socket, long command, List<JsonObject> seen, Func<JsonObject, bool>? retold = null)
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

            if (cmd == BauCuaBonusWire.Subscribe && retold is not null && retold(body))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{command} retold as a table");
                return body;
            }
        }

        Assert.Fail($"No {command} among the next 96 frames.");
        return null!;
    }

    /// <summary>
    /// §7 on the frames of a round told up to its 23026 (<paramref name="cellsToo"/>) or its 23006: no die anywhere at its top, and no cell
    /// before the one frame that tells them.
    /// </summary>
    private static void AssertNothingOfTheRound(List<JsonObject> seen, bool cellsToo)
    {
        Assert.NotEmpty(seen);
        foreach (var body in seen.Take(seen.Count - 1))
        {
            Assert.Null(body["rs"]);
            Assert.Null(body["d"]);
            Assert.Null(body["eW"]);
            if (cellsToo)
            {
                Assert.Null(body["bse"]);
            }
        }
    }

    private static string CellsJson(IReadOnlyList<BonusCell> cells) =>
        "[" + string.Join(',', cells.Select(cell => $$"""{"eid":{{BauCuaBonusWire.EidOf((int)cell.Gate)}},"mc":{{cell.Dice}},"pm":{{cell.Payout}}}""")) + "]";

    private static string SeatJson(SignedIn player, string displayName, long gold) =>
        $$"""{"uid":"{{Id(player)}}","dn":"{{displayName}}","m":{{gold}},"a":"{{BauCuaBonusFrames.Avatar(AvatarNames.IdFor(player.PlayerId, null))}}"}""";

    private static string Id(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static string Chip(int eid, long amount) => $$"""{"eid":{{eid}},"v":{{amount}}}""";

    /// <summary>A minigame frame of Bầu Cua Bonus as the generation-B client writes it (BRH:14-68): the type as text.</summary>
    private static string BonusText(long command, string? fields = null) =>
        $$"""["6","MiniGame","{{BonusPlugin}}",{"cmd":{{command.ToString(CultureInfo.InvariantCulture)}}{{(string.IsNullOrWhiteSpace(fields) ? "" : "," + fields.Trim())}}}]""";
}
