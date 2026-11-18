using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.BiNgo;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.1 step E): the one session the old server played for Bí Ngô's tutorial
/// (TutorialData9801.json, copied byte for byte), played again through <see cref="BiNgoGame"/> from its recorded grids and framed by
/// <see cref="BiNgoFrames"/> — which must write every key the old server wrote, with the same value, and no other, save: the trial's
/// and the tutorial's own keys, the operator's promotion (<c>pro</c>, which the family never gives), and <c>uId</c>, which the client
/// checks on every live frame (gameStateSlot.ts:932) and the tutorial's frames leave out. Two values are compared by what the client
/// reads of them: the lines in any order, a pool's amount as a number ("1.000015E8" is 100,001,500); and <c>sRw</c> by the cells it
/// turns — its sources follow no order of the recording's (BiNgoRecordedTests).
/// </summary>
public sealed class BiNgoFramesTests
{
    private const string Sha256 = "28f214ddebd40653d73f8f9a35bec2e460e9739d557c145c76495de053b07186";
    private const string UserId = "bot_tutorial";

    private static readonly BiNgoFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9801.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9801"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = BiNgoGame.Ladder.Of("70")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl), the tutorial's, and the promotion.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial", "pro" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(14, Recorded.Length);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var paid = Recorded[0];
        var step = BiNgoGame.PaidGame(Bet, PlayCommand.NormalSpin, 2, BiNgoSpin.Read(Grid(paid, "mx"), Grid(paid, "mx"), 0), OutcomeSource.Drawn, false, false, new Never());
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var session = BiNgoGame.Read(step.State);
        for (var at = 1; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var full = frame["jpAmt"] is not null;
            var held = session.Free!.Matrix.Count(cell => cell.IsWild);
            var spin = BiNgoSpin.Read(frame["mx0"] is null ? Grid(frame, "mx") : Grid(frame, "mx0"), Grid(frame, "mx"), held, lines: !full);
            step = BiNgoGame.FreeSpun(Bet, session, spin);
            session = BiNgoGame.Read(step.State);
            var jackpot = full ? frame["jpAmt"]!.GetValue<long>() : 0;
            sessionWon += step.Won + jackpot;
            AssertFramed(frame, Frames.Step(Played(publicId, frame, PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId), $"v {at + 1}");
        }
    }

    [Fact]
    public void The_join_tells_the_ten_bets_keyed_1_to_9_then_a_and_every_levels_moon_after_the_big_wins()
    {
        var extend = Frames.Extend(new Cc30SlotCarries(new Dictionary<int, string>
        {
            [7] = BiNgoGame.Write(new BiNgoCarry(3)),
            [10] = BiNgoGame.Write(new BiNgoCarry(1)),
        }));
        Assert.Equal("1;1500,2;3000,3;6000,4;15000,5;30000,6;60000,7;150000,8;300000,9;600000,a;1500000", extend["mb"]!.GetValue<string>());
        Assert.Null(extend["eb"]);

        // BN:r001/Director9801.ts:84: eData.split("#")[1].split("gp:")[1], unchecked.
        var eData = extend["ed"]!.GetValue<string>();
        Assert.Equal("bw:20;50;80#gp:10:0;20:0;30:0;40:0;50:0;60:0;70:3;80:0;90:0;a0:1", eData);
        Assert.Equal("10:0;20:0;30:0;40:0;50:0;60:0;70:3;80:0;90:0;a0:1", eData.Split('#')[1].Split("gp:")[1]);
    }

    [Fact]
    public void A_respin_is_framed_8_81_its_wilds_held_and_rg_while_the_chain_goes_on()
    {
        var publicId = Guid.NewGuid();
        var paidGrid = Grid("8 K 9", "Q 7 J", "9 J Q", "7 8 9", "J Q 7");
        var paid = BiNgoGame.PaidGame(Bet, PlayCommand.NormalSpin, 1, BiNgoSpin.Read(paidGrid, paidGrid, 0), OutcomeSource.Drawn, false, false, new Never());
        var frame = Frames.Step(Played(publicId, null, PlayCommand.NormalSpin, paid, paid.Won, 0, version: 1), UserId);
        Assert.Equal((1, 1, 1, 1, "F"), (frame["s"]!.GetValue<int>(), frame["ss"]!.GetValue<int>(), frame["rg"]!.GetValue<int>(), frame["tFp"]!.GetValue<int>(), frame["isF"]!.GetValue<string>()));

        // The respin brings a Wild (reel 3) and goes on; the next brings none and ends the chain: no rg.
        var respin = Grid("8 K 9", "Q 7 J", "K J Q", "7 8 9", "J Q 7");
        var second = BiNgoGame.PaidGame(Bet, PlayCommand.Respin, 1, BiNgoSpin.Read(respin, respin, 1), OutcomeSource.Drawn, false, false, new Never());
        var secondFrame = Frames.Step(Played(publicId, null, PlayCommand.Respin, second, second.Won, 0, version: 2), UserId);
        Assert.Equal((8, 81, 1), (secondFrame["s"]!.GetValue<int>(), secondFrame["ss"]!.GetValue<int>(), secondFrame["rg"]!.GetValue<int>()));
        Assert.Equal(["8", "K", "9", "Q", "7", "J", "K", "J", "Q", "7", "8", "9", "J", "Q", "7"], secondFrame["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()));

        var last = Grid("8 K 9", "Q 7 J", "K J Q", "7 9 8", "J Q 7");
        var third = BiNgoGame.PaidGame(Bet, PlayCommand.Respin, 1, BiNgoSpin.Read(last, last, 2), OutcomeSource.Drawn, false, false, new Never());
        frame = Frames.Step(Played(publicId, null, PlayCommand.Respin, third, third.Won, 0, version: 3), UserId);
        Assert.Null(frame["rg"]);
        Assert.Equal("T", frame["isF"]!.GetValue<string>());

        // Resumed while it waits: the paid game's grid, its Wilds held by the client, and rg.
        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, 7, 0, 2, PlayCommand.Respin, second.State, second.Won), UserId);
        Assert.Equal((8, 1, 1), (resumed["s"]!.GetValue<int>(), resumed["rg"]!.GetValue<int>(), resumed["tFp"]!.GetValue<int>()));
        Assert.Equal(secondFrame["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Null(resumed["fRe"]);
    }

    [Fact]
    public void A_step_of_20_total_bets_or_more_is_a_big_win_mega_from_50_and_super_from_80()
    {
        Assert.Null(Platform.GameHost.Games.Slots.Cc30.Cc30SlotFrame.WinType((20 * 150_000) - 1, 150_000));
        Assert.Equal("BIG", Platform.GameHost.Games.Slots.Cc30.Cc30SlotFrame.WinType(20 * 150_000, 150_000));
        Assert.Equal("MEGA", Platform.GameHost.Games.Slots.Cc30.Cc30SlotFrame.WinType(50 * 150_000, 150_000));
        Assert.Equal("SUPER", Platform.GameHost.Games.Slots.Cc30.Cc30SlotFrame.WinType(80 * 150_000, 150_000));
    }

    [Fact]
    public void The_history_lists_the_paid_spin_its_respins_and_its_free_spins_by_mode()
    {
        var publicId = Guid.NewGuid();
        var grid = Grid("8 K 9", "Q 7 J", "9 J Q", "7 8 9", "J Q 7");
        var paid = BiNgoGame.PaidGame(Bet, PlayCommand.NormalSpin, 1, BiNgoSpin.Read(grid, grid, 0), OutcomeSource.Drawn, false, false, new Never());
        var respin = BiNgoGame.PaidGame(Bet, PlayCommand.Respin, 1, BiNgoSpin.Read(grid, grid, 1), OutcomeSource.Drawn, false, false, new Never());
        var steps = new[]
        {
            Played(publicId, null, PlayCommand.NormalSpin, paid, paid.Won, 0, version: 1),
            Played(publicId, null, PlayCommand.Respin, respin, paid.Won + respin.Won, 0, version: 2, finished: true),
        };
        var session = new Cc30SessionRecord(publicId, BiNgoGame.Gid, Bet.TotalBet, paid.Won + respin.Won, true, steps);

        Assert.Equal(["0:normal:0:0:0:0", "1:respin:0:0:0:0"], Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(session);
        Assert.Equal((paid.Won + respin.Won, 0L, 0L), (summary["totalNormalWinAmount"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>(), summary["totalJpWinAmount"]!.GetValue<long>()));
        var item = Frames.HistoryStep(session, 1, UserId)!;
        Assert.Equal(("respin", 81, 1), (item["mode"]!.GetValue<string>(), item["result"]!["metaDataDetail"]!["ss"]!.GetValue<int>(), item["result"]!["metaDataDetail"]!["tFp"]!.GetValue<int>()));
        Assert.Equal(15, item["matrixResult"]!.AsArray().Count);
        Assert.Null(Frames.HistoryStep(session, 2, UserId));
    }

    private static Cc30SlotPlayed Played(
        Guid publicId, JsonObject? frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon, int? version = null, bool? finished = null) =>
        new(
            1,
            publicId,
            BiNgoGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            version ?? frame!["v"]!.GetValue<int>(),
            frame?["cId"]!.GetValue<string>() ?? "9801---" + Guid.NewGuid().ToString("D"),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            finished ?? step.Next is null);

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Append("uId").Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["uId"]!.GetValue<string>());
        foreach (var key in expected.Where(key => key != "uId"))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "pl" => Strings(want).Order(StringComparer.Ordinal).SequenceEqual(Strings(got).Order(StringComparer.Ordinal)),
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                "sRw" => Turned(want.GetValue<string>()).SequenceEqual(Turned(got.GetValue<string>())),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static IEnumerable<int> Turned(string srw) =>
        srw.Split(';').SelectMany(part => part.Split(':')[1].Split(',')).Select(cell => int.Parse(cell, CultureInfo.InvariantCulture)).Order();

    private static BiNgoCell[] Grid(JsonObject frame, string key) => [.. frame[key]!.AsArray().Select(cell => BiNgoCell.Parse(cell!.GetValue<string>()))];

    // A grid by its reels, each top to bottom.
    private static BiNgoCell[] Grid(params string[] reels) => [.. reels.SelectMany(reel => reel.Split(' ')).Select(BiNgoCell.Parse)];

    /// <summary>A source no recorded step draws from: the free game the paid spin opens has no jackpot ordered.</summary>
    private sealed class Never : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => throw new InvalidOperationException("The recorded steps draw nothing.");
    }
}
