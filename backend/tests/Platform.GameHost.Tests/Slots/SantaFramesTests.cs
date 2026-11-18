using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Santa;
using Platform.GameHost.Games.Slots.Santa;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-CASCADE.md §9.2 step E): the session the old server played for Santa's tutorial
/// (TutorialData9780.json, copied byte for byte), played again through <see cref="SantaGame"/> from its recorded grids and gifts and framed
/// by <see cref="SantaFrames"/> — which must write every key the old server wrote, with the same value, and no other, save the trial's and
/// the tutorial's own keys, and <c>uId</c>, which a live frame carries. Two things the old server wrote differently and the client never
/// reads differently: the gifts' lists in a Java HashMap's order (cell 16 before cell 4) — compared as sets; and <c>jpAmt</c> on every
/// frame after the pop (SADS:57 drops it; the history reads it on the pop's step only, SlotBetHistoryDetail9780.ts:301-311) — sent on
/// the pop's frame alone.
/// </summary>
public sealed class SantaFramesTests
{
    private const string Sha256 = "61951fa1d59719d968922d7d5e2545685111b5df13393b0d2a9958ad56427e15";

    private const string UserId = "bo_user1";

    private static readonly SantaFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9780.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9780"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = SantaGame.Ladder.Of("40")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl) and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "isFinishedTutorial" };

    // Keys of the paid game's frames and of the free game's: never in the other's (SADS:62; SANW, SAFW).
    private static readonly string[] PaidKeys = ["eMPN", "cna", "iCN", "mulN", "iNA", "eMN", "mx0N"];
    private static readonly string[] FreeKeys = ["eMPF", "cfa", "iCF", "mulF", "iFA", "eMF", "mx0F"];

    // Keys only a spin's last step carries, and the keys the walk over drawn sessions must have seen.
    private static readonly string[] LastStepKeys = ["bwa", "iNA", "iFA"];
    private static readonly string[] Kinds = ["tw", "eMPN", "eMPF", "iCN", "iCF", "mulN", "mulF", "sMP", "jp", "bwa", "fg"];

    // "cell:value" lists the client reads into a map (SADS:269-307).
    private static readonly HashSet<string> Maps = new(StringComparer.Ordinal) { "iCF", "iCN", "mulF", "mulN", "eMPF", "eMPN" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(13, Recorded.Length);
    }

    [Fact]
    public void Every_recorded_frame_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var framed = 0;
        foreach (var (recorded, played) in Replay())
        {
            AssertFramed(recorded, Frames.Step(played, UserId), played.JackpotTier is not null, $"v {played.Version}");
            framed++;
        }

        Assert.Equal(13, framed);
    }

    [Fact]
    public void The_join_tells_the_ten_bets_by_their_totals_the_bought_free_game_and_an_empty_ec()
    {
        var extend = Frames.Extend(Cc30SlotCarries.None);
        Assert.Equal(
            "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000",
            extend["mb"]!.GetValue<string>());

        // "0;1" first: without key 0 the client's extra key is the first, and every paid spin would be a bought one (Bet.ts:38-47).
        Assert.Equal("0;1,1;100", extend["eb"]!.GetValue<string>());
        Assert.Equal("", extend["ec"]!.GetValue<string>());
        Assert.Null(extend["ed"]);
    }

    [Fact]
    public void A_session_resumed_tells_the_paid_grid_the_free_game_and_mid_tumble_the_cells_about_to_go()
    {
        var replayed = Replay().ToList();
        var paidGrid = replayed[0].Recorded["mx"]!.ToJsonString();

        // After v 1: the free game opened, no free spin played — fg, no fRe, no fMx.
        var opened = Frames.Resume(Open(replayed[0].Played), UserId);
        Assert.Equal((2, 2, 8, 8), (opened["s"]!.GetValue<int>(), opened["ss"]!.GetValue<int>(), opened["fg"]!.GetValue<int>(), opened["fta"]!.GetValue<int>()));
        Assert.Equal(paidGrid, opened["nMx"]!.ToJsonString());
        Assert.Null(opened["fRe"]);
        Assert.Null(opened["fMx"]);
        Assert.Null(opened["rRe"]);

        // After v 3: a free spin's win about to tumble — its cells, its lines, the spin's win so far, the paid grid still under it.
        var (atWin, win) = replayed[2];
        var tumbling = Frames.Resume(Open(win), UserId);
        Assert.Equal((2, 2, 1, 6), (tumbling["s"]!.GetValue<int>(), tumbling["ss"]!.GetValue<int>(), tumbling["rRe"]!.GetValue<int>(), tumbling["fRe"]!.GetValue<int>()));
        Assert.Equal(paidGrid, tumbling["nMx"]!.ToJsonString());
        Assert.Equal(atWin["mx"]!.ToJsonString(), tumbling["fMx"]!.ToJsonString());
        Assert.Equal(atWin["tw"]!.GetValue<string>(), tumbling["tw"]!.GetValue<string>());
        Assert.Equal(atWin["pl"]!.ToJsonString(), tumbling["rLn"]!.ToJsonString());
        Assert.Equal((25_000L, 25_000L, 1), (tumbling["cfa"]!.GetValue<long>(), tumbling["wat"]!.GetValue<long>(), tumbling["rta"]!.GetValue<int>()));
        Assert.Equal("F", tumbling["isF"]!.GetValue<string>());

        // After v 6: the Elves about to go, the game's multiplier.
        var elves = Frames.Resume(Open(replayed[5].Played), UserId);
        Assert.Equal(("6:3,13:5", 8, 1), (elves["eMPF"]!.GetValue<string>(), elves["eMF"]!.GetValue<int>(), elves["rRe"]!.GetValue<int>()));
        Assert.Null(elves["tw"]);

        // After v 11: a tumble's frame — s 8, ss 82.
        var fallen = Frames.Resume(Open(replayed[10].Played), UserId);
        Assert.Equal((8, 82, 14_000L), (fallen["s"]!.GetValue<int>(), fallen["ss"]!.GetValue<int>(), fallen["cfa"]!.GetValue<long>()));
    }

    [Fact]
    public void The_history_lists_every_step_by_its_mode_and_draws_each_with_its_short_keys()
    {
        var steps = Replay().Select(pair => pair.Played).ToList();
        var session = new Cc30SessionRecord(steps[0].PublicId, SantaGame.Gid, Bet.TotalBet, steps[^1].SessionWon, true, steps);

        var scroll = Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(13, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal(["normal", "free", "free", "respin", "free", "free", "respin", "free", "free", "free", "respin", "respin", "free"], scroll.Select(entry => entry.Split(':')[1]));
        Assert.Equal(Enumerable.Range(0, 13), scroll.Select(entry => int.Parse(entry.Split(':')[0], CultureInfo.InvariantCulture)));
        Assert.Equal("7:free:0:0:0:5000100", scroll[7]);

        var summary = Frames.HistorySummary(session);
        Assert.Equal((8_007_100L, 0L, 3_007_000L, 5_000_100L, 1), (
            summary["totalWinAmount"]!.GetValue<long>(),
            summary["totalNormalWinAmount"]!.GetValue<long>(),
            summary["totalFreeWinAmount"]!.GetValue<long>(),
            summary["totalJpWinAmount"]!.GetValue<long>(),
            summary["metaData"]!["eb"]!.GetValue<int>()));

        var gifts = Frames.HistoryStep(session, 4, UserId)!;
        Assert.Equal(("free", 2), (gifts["mode"]!.GetValue<string>(), gifts["result"]!["subState"]!.GetValue<int>()));
        Assert.Equal([4, 4, 4, 4, 4], gifts["matrixFormat"]!.AsArray().Select(size => size!.GetValue<int>()));
        var detail = gifts["result"]!["metaDataDetail"]!;
        Assert.Equal((2, "14:5", 1_190_000L), (detail["ss"]!.GetValue<int>(), detail["mulF"]!.GetValue<string>(), detail["cfa"]!.GetValue<long>()));
        Assert.Equal(Recorded[4]["mx"]!.ToJsonString(), gifts["matrixResult"]!.ToJsonString());
        Assert.Empty(gifts["paylines"]!.AsArray());

        var win = Frames.HistoryStep(session, 2, UserId)!;
        Assert.Equal(Recorded[2]["pl"]!.ToJsonString(), win["paylines"]!.ToJsonString());
        Assert.Equal(Recorded[2]["ctw"]!.GetValue<string>(), win["result"]!["metaDataDetail"]!["ctw"]!.GetValue<string>());
        Assert.Equal(82, Frames.HistoryStep(session, 3, UserId)!["result"]!["subState"]!.GetValue<int>());

        var pop = Frames.HistoryStep(session, 7, UserId)!;
        Assert.Equal(5_000_100L, pop["latestWinJackpotInfo"]![0]!["jackpotAmount"]!.GetValue<long>());
        Assert.Equal(5_000_100L, pop["result"]!["metaDataDetail"]!["jpAmt"]!.GetValue<long>());
        Assert.NotNull(pop["result"]!["lastJPLine"]);
        Assert.Null(Frames.HistoryStep(session, 4, UserId)!["result"]!["lastJPLine"]);
        Assert.Null(Frames.HistoryStep(session, 13, UserId));
    }

    [Fact]
    public void A_bought_free_game_tells_its_price_in_the_historys_meta_data()
    {
        var bought = SantaGame.Ladder.Of("41")!.Value;
        var played = Replay().First().Played with { BetLevel = bought.BetLevel, ExtraLevel = bought.ExtraLevel };
        var session = new Cc30SessionRecord(played.PublicId, SantaGame.Gid, bought.TotalBet, 0, false, [played]);
        Assert.Equal(1_000_000L, bought.TotalBet);
        Assert.Equal(100, Frames.HistorySummary(session)["metaData"]!["eb"]!.GetValue<int>());
        Assert.Equal(100, Frames.HistoryStep(session, 0, UserId)!["result"]!["metaData"]!["eb"]!.GetValue<int>());
        Assert.Equal(1_000_000L, Frames.HistoryStep(session, 0, UserId)!["totalBetAmount"]!.GetValue<long>());

        // Its frames name the bet as the client bought it: "<bet key>1" (Director9780.ts:359-373).
        Assert.Equal("41", Frames.Step(played, UserId)["bId"]!.GetValue<string>());
    }

    /// <summary>
    /// Thousands of drawn sessions — paid, bought, ordered to the GRAND — framed: every frame keeps the client's hard rules (§3.18): never
    /// the Elves and the wins in one frame (SANW:227 would blow the Elves and keep the wins), and every Elf on a grid listed in its frame; a pay line of six fields (DSC:75 splits the
    /// fifth); a pop with its JP cell, and none without (SAGW:534-548); every gift in exactly one list (SADS:190-220); the gifts' grid
    /// (<c>mx0*</c>), the big win and the gifts only on a spin's last step; the sleigh only on a free spin's first; a tumble's subState 81
    /// in the paid game and 82 in the free one; a big win from 20 of the spin's own total bets — a bought one's too, not of its price.
    /// </summary>
    [Fact]
    public void Every_frame_of_drawn_sessions_keeps_the_clients_rules()
    {
        var game = new SantaGame();
        var random = new SeededRandom(SantaGame.Gid, 0, new DateOnly(2026, 11, 19), 1);
        var bets = new[] { SantaGame.Ladder.Of("10")!.Value, SantaGame.Ladder.Of("a0")!.Value, SantaGame.Ladder.Of("41")!.Value };
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < 3_000; at++)
        {
            var bet = bets[at % 3];
            var levers = at % 30 == 1 ? new Cc30SlotLevers(new Cc30SlotOrder(SantaOrders.FreeGame, JackpotTier.Grand), 0) : Cc30SlotLevers.None;
            var step = game.Spin(bet, Cc30SlotCarries.None, levers, random);
            var command = PlayCommand.NormalSpin;
            long won = 0;
            for (var version = 1; ; version++)
            {
                won += step.Won + (step.Pop is null ? 0 : 1);
                var played = new Cc30SlotPlayed(1, Guid.Empty, SantaGame.Gid, bet.BetLevel, bet.ExtraLevel, version, "c", command, step.Shown, step.Won, step.Pop?.Tier, step.Pop is null ? 0 : 1, 0, won, step.Next is null);
                AssertKept(Frames.Step(played, UserId), bet, seen);
                if (step.Next is not { } next)
                {
                    break;
                }

                AssertResumed(Frames.Resume(new Cc30OpenSession(1, Guid.Empty, bet.BetLevel, bet.ExtraLevel, version, next, step.State, won), UserId), seen);

                command = next;
                step = game.Advance(step.State, next, 0, random)!;
            }
        }

        // Every kind of frame was seen: a walk that saw none of them would prove nothing.
        foreach (var kind in Kinds.Append("81").Append("82").Append("resumed"))
        {
            Assert.True(seen.GetValueOrDefault(kind) > 0, $"no {kind} in 3,000 sessions");
        }
    }

    /// <summary>The recorded session played again by the rules from its grids: each frame with the step the store would keep of it.</summary>
    private static IEnumerable<(JsonObject Recorded, Cc30SlotPlayed Played)> Replay()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var session = SantaGame.Starting(Bet, false);
        long won = 0;
        for (var at = 0; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var command = at == 0 ? PlayCommand.NormalSpin : frame["s"]!.GetValue<int>() == 8 ? PlayCommand.Respin : PlayCommand.FreeSpin;
            var sleigh = frame["sMP"]?.GetValue<string>() is { Length: > 0 } text ? text.Split(':').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture)).ToList() : [];
            if (command == PlayCommand.FreeSpin)
            {
                session = SantaGame.Begun(session, sleigh.Count > 0);
            }

            var grid = Grid(frame, frame["mx0F"] is not null ? "mx0F" : frame["mx0N"] is not null ? "mx0N" : "mx");
            IReadOnlyList<SantaCell>? gifts = frame["rRe"] is null ? [.. SantaGame.GiftCells(grid).Select(cell => Grid(frame, "mx")[cell])] : null;
            var step = SantaGame.Played(Bet, session, command, grid, sleigh, gifts, null);
            session = SantaGame.Read(step.State);
            var jackpot = step.Pop is null ? 0 : (long)double.Parse(frame["jp"]![0]!.GetValue<string>().Split(';')[1], CultureInfo.InvariantCulture);
            won += step.Won + jackpot;
            yield return (frame, new Cc30SlotPlayed(
                1,
                publicId,
                SantaGame.Gid,
                Bet.BetLevel,
                Bet.ExtraLevel,
                frame["v"]!.GetValue<int>(),
                frame["cId"]!.GetValue<string>(),
                command,
                step.Shown,
                step.Won,
                step.Pop?.Tier,
                jackpot,
                0,
                won,
                step.Next is null));
        }
    }

    private static Cc30OpenSession Open(Cc30SlotPlayed played)
    {
        var after = SantaGame.ReadShown(played.Shown).After;
        return new(played.SessionId, played.PublicId, played.BetLevel, played.ExtraLevel, played.Version, after.Next!.Value, StateOf(after), played.SessionWon);
    }

    private static string StateOf(SantaSession session) => System.Text.Json.JsonSerializer.Serialize(session, Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static void AssertFramed(JsonObject recorded, JsonObject ours, bool popped, string where)
    {
        var expected = recorded.Select(entry => entry.Key)
            .Where(key => !NotSent.Contains(key) && (key != "jpAmt" || popped))
            .Append("uId")
            .Order(StringComparer.Ordinal)
            .ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["uId"]!.GetValue<string>());
        foreach (var key in expected.Where(key => key != "uId"))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                _ when Maps.Contains(key) => Pairs(want).SetEquals(Pairs(got)),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static void AssertKept(JsonObject frame, CoinBet bet, Dictionary<string, int> seen)
    {
        var where = frame.ToJsonString();
        var removes = frame["rRe"] is not null;
        var elves = frame["eMPN"] ?? frame["eMPF"];
        Assert.False(frame["tw"] is not null && elves is not null, where);
        Assert.Equal(removes, frame["tw"] is not null || elves is not null);
        Assert.Equal(!removes, frame["mx0N"] is not null || frame["mx0F"] is not null);
        Assert.All(frame["pl"]?.AsArray() ?? [], line => Assert.Equal(6, line!.GetValue<string>().Split(';').Length));

        var mx = frame["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
        Assert.Equal(20, mx.Count);

        // Every Elf on the grid is in the frame's eMP*: an Elf landing takes its number from there alone (SlotReel9780.ts:65-69), and the
        // history draws no win line on a grid holding one (SlotBetTableHistoryDetail9780.ts:71).
        Assert.Equal(Enumerable.Range(0, 20).Where(cell => mx[cell] == "R2"), Cells(elves));
        Assert.Equal(frame["jp"] is not null, mx.Contains("JP"));
        var money = Cells(frame["iCN"] ?? frame["iCF"]);
        var times = Cells(frame["mulN"] ?? frame["mulF"]);
        Assert.Empty(money.Intersect(times));
        Assert.Equal(
            Enumerable.Range(0, 20).Where(cell => mx[cell] is "R3" or "R4"),
            money.Concat(times).Order());
        if (removes)
        {
            Assert.Empty(money.Concat(times));
            Assert.All(LastStepKeys, key => Assert.Null(frame[key]));
        }

        // The free game's keys in the free game's frames, the paid game's in the paid game's (SADS:62, SANW / SAFW).
        var state = frame["s"]!.GetValue<int>();
        var subState = frame["ss"]!.GetValue<int>();
        var free = frame["fm"] is not null;
        Assert.Equal(state == 8 ? (free ? 82 : 81) : state, subState);
        Assert.True(state != 2 || free, where);
        Assert.All(free ? PaidKeys : FreeKeys, key => Assert.Null(frame[key]));
        Assert.True(frame["sMP"] is null || state == 2, where);
        if (frame["bwa"] is { } big)
        {
            Assert.True(big.GetValue<long>() >= 20 * bet.Pay(20), where);
            Assert.Equal(big.GetValue<long>(), (frame["cna"] ?? frame["cfa"])!.GetValue<long>());
        }

        foreach (var key in Kinds.Where(key => frame[key] is not null))
        {
            seen[key] = seen.GetValueOrDefault(key) + 1;
        }

        if (state == 8)
        {
            var key = subState.ToString(CultureInfo.InvariantCulture);
            seen[key] = seen.GetValueOrDefault(key) + 1;
        }
    }

    // A session resumed mid-tumble shows the cells about to go as the step that left them read them: the Elves, every one, or else the wins.
    private static void AssertResumed(JsonObject frame, Dictionary<string, int> seen)
    {
        Assert.Equal(20, frame["nMx"]!.AsArray().Count);
        if (frame["rRe"] is null)
        {
            return;
        }

        var grid = (frame["fMx"] ?? frame["nMx"])!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
        var elves = Cells(frame["eMPF"] ?? frame["eMPN"]);
        Assert.Equal(Enumerable.Range(0, 20).Where(cell => grid[cell] == "R2"), elves);
        Assert.Equal(elves.Count == 0, frame["tw"] is not null);
        seen["resumed"] = seen.GetValueOrDefault("resumed") + 1;
    }

    private static List<int> Cells(JsonNode? list) =>
        list?.GetValue<string>() is { Length: > 0 } text ? [.. text.Split(',').Select(pair => int.Parse(pair.Split(':')[0], CultureInfo.InvariantCulture))] : [];

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static HashSet<(int, decimal)> Pairs(JsonNode text) =>
        [.. text.GetValue<string>().Split(',').Select(pair => (int.Parse(pair.Split(':')[0], CultureInfo.InvariantCulture), decimal.Parse(pair.Split(':')[1], CultureInfo.InvariantCulture)))];

    /// <summary>A recorded grid with what its cells carry: an Elf its multiplier, a gift its coins or its multiplier.</summary>
    private static SantaCell[] Grid(JsonObject frame, string key)
    {
        var free = frame["s"]!.GetValue<int>() != 1;
        var elves = Values(frame, free ? "eMPF" : "eMPN");
        var coins = Values(frame, free ? "iCF" : "iCN");
        var times = Values(frame, free ? "mulF" : "mulN");
        return
        [
            .. frame[key]!.AsArray().Select((name, cell) => SantaSymbols.Parse(name!.GetValue<string>()) switch
            {
                SantaSymbols.Elf => new SantaCell(SantaSymbols.Elf, (int)elves[cell]),
                SantaSymbols.Coin => new SantaCell(SantaSymbols.Coin, (int)(coins[cell] / Bet.Coin)),
                SantaSymbols.Reindeer when times.TryGetValue(cell, out var by) => new SantaCell(SantaSymbols.Multiplier, (int)by),
                SantaSymbols.Reindeer when key == "mx" && coins.ContainsKey(cell) => new SantaCell(SantaSymbols.Reindeer, (int)(coins[cell] / Bet.Coin)),
                var symbol => new SantaCell(symbol),
            }),
        ];
    }

    private static Dictionary<int, decimal> Values(JsonObject frame, string key) =>
        frame[key]?.GetValue<string>() is { Length: > 0 } text
            ? text.Split(',').ToDictionary(pair => int.Parse(pair.Split(':')[0], CultureInfo.InvariantCulture), pair => decimal.Parse(pair.Split(':')[1], CultureInfo.InvariantCulture))
            : [];
}
