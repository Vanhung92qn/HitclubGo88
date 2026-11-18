using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;
using Platform.GameHost.Games.Slots.TuThanThu;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-CASCADE.md §9.1 step E): the three sessions the old server played for Tứ Thần Thú's tutorial
/// (TutorialData9948.json, copied byte for byte), played again through <see cref="TuThanThuGame"/> from their recorded grids and framed by
/// <see cref="TuThanThuFrames"/> — which must write every key the old server wrote, with the same value, and no other, save the trial's and
/// the tutorial's own keys and the operator's promotion (<c>pro</c>, which the family never gives). The clusters are compared in order,
/// a pool's amount as a number ("2.00002E7" is 20,000,200).
/// </summary>
public sealed class TuThanThuFramesTests
{
    private const string Sha256 = "004afe6769bfa3e8e265f947a64560b2209633841a70dfdadbb46cde37e2285e";

    // The recording's player: its frames carry uId as every live frame does.
    private const string UserId = "bo_user1";

    private static readonly TuThanThuFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9948.json"));

    private static readonly JsonObject[][] Sessions =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session => session!.AsArray().Select(frame => frame!["9966"]!["data"]!.AsObject()).ToArray())];

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl), the tutorial's, and the promotion.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial", "pro" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(23, Sessions.Sum(session => session.Length));
    }

    [Fact]
    public void Every_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var framed = 0;
        foreach (var frames in Sessions)
        {
            foreach (var (recorded, played) in Replay(frames))
            {
                AssertFramed(recorded, Frames.Step(played, UserId), $"session {frames[0]["id"]} v {played.Version}");
                framed++;
            }
        }

        Assert.Equal(23, framed);
    }

    [Fact]
    public void The_join_tells_the_eight_bets_by_their_totals_and_the_bars_thresholds_alone()
    {
        var extend = Frames.Extend(Cc30SlotCarries.None);
        Assert.Equal("1;1000,2;5000,3;10000,4;20000,5;50000,6;100000,7;200000,8;500000", extend["mb"]!.GetValue<string>());
        Assert.Null(extend["eb"]);

        // ProgressBarFeature9948.ts:264-277 splits by ',' then ';' and sets each level's max: all five, or the GRAND's bar stays at 500.
        Assert.Equal("1;10,2;30,3;50,4;70,5;350", extend["ed"]!.GetValue<string>());
    }

    [Fact]
    public void A_session_resumed_mid_chain_tells_its_grid_its_bar_the_guardian_waiting_and_the_guardians_that_acted()
    {
        var frames = Sessions[1];
        var replayed = Replay(frames).ToList();

        // After v 5 (s1f4): the grid holds no cluster, Bạch Hổ waits, two guardians have acted.
        var (atTiger, tiger) = replayed[4];
        var resumed = Frames.Resume(Open(tiger), UserId);
        Assert.Equal((2, 3, 2, 1), (resumed["s"]!.GetValue<int>(), resumed["uf"]!.GetValue<int>(), resumed["rf"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal(atTiger["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(atTiger["wst"]!.GetValue<int>(), resumed["wst"]!.GetValue<int>());
        Assert.Null(resumed["fr"]);
        Assert.Null(resumed["pl"]);
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());

        // After v 10 (s1f9): Chu Tước acts at every step, the grid pays — its clusters, fr 4 and rf 4.
        var (atPhoenix, phoenix) = replayed[9];
        resumed = Frames.Resume(Open(phoenix), UserId);
        Assert.Equal((2, 4, 1), (resumed["s"]!.GetValue<int>(), resumed["rf"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal(atPhoenix["fr"]!.GetValue<string>(), resumed["fr"]!.GetValue<string>());
        Assert.Equal(atPhoenix["pl"]!.ToJsonString(), resumed["pl"]!.ToJsonString());
        Assert.Null(resumed["uf"]);

        // After the paid spin: s 1, the clusters about to tumble.
        resumed = Frames.Resume(Open(replayed[0].Played), UserId);
        Assert.Equal((1, 0, 3), (resumed["s"]!.GetValue<int>(), resumed["rf"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
    }

    [Fact]
    public void The_history_lists_every_step_and_draws_each_with_its_clusters_as_one_string_and_the_bars_thresholds()
    {
        var frames = Sessions[1];
        var steps = Replay(frames).Select(pair => pair.Played).ToList();
        var session = new Cc30SessionRecord(steps[0].PublicId, TuThanThuGame.Gid, 20_000, steps[^1].SessionWon, true, steps);

        var scroll = Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(20, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal(Enumerable.Range(1, 19), scroll.Skip(1).Select(entry => int.Parse(entry.Split(':')[0], CultureInfo.InvariantCulture)));
        Assert.All(scroll.Skip(1), entry => Assert.Equal("free", entry.Split(':')[1]));
        Assert.Equal("17:free:0:0:0:1", scroll[17]);

        var paid = Frames.HistoryStep(session, 0, UserId)!;
        Assert.Equal("normal", paid["mode"]!.GetValue<string>());
        Assert.Equal("[" + string.Join(", ", frames[0]["pl"]!.AsArray().Select(line => line!.GetValue<string>())) + "]", paid["paylines"]!.GetValue<string>());
        Assert.Equal(["1;10", "2;30", "3;50", "4;70", "5;350"], paid["result"]!["configFeature"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Equal((2, 0, 30), (paid["result"]!["numberWinFeatures"]!.GetValue<int>(), paid["result"]!["usingFeature"]!.GetValue<int>(), paid["result"]!["totalWinSymbol"]!.GetValue<int>()));
        Assert.Equal([5, 5, 5, 5, 5], paid["matrixFormat"]!.AsArray().Select(size => size!.GetValue<int>()));

        // The client splits the clusters at the spaces and drops each one's trailing comma (SlotBetTableHistoryDetail9948.ts:191, 217-226).
        var told = paid["paylines"]!.GetValue<string>().Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Split(' ');
        Assert.Equal(4, told.Length);
        Assert.Equal("30", told.Select(line => line.Split(';')[3].Replace(",", "", StringComparison.Ordinal)).Sum(int.Parse).ToString(CultureInfo.InvariantCulture));

        var waiting = Frames.HistoryStep(session, 1, UserId)!;
        Assert.Equal(("free", 1, "[]"), (waiting["mode"]!.GetValue<string>(), waiting["result"]!["usingFeature"]!.GetValue<int>(), waiting["paylines"]!.GetValue<string>()));
        var pop = Frames.HistoryStep(session, 17, UserId)!;
        Assert.Equal(20_000_200L, pop["latestWinJackpotInfo"]![0]!["jackpotAmount"]!.GetValue<long>());
        Assert.Null(Frames.HistoryStep(session, 20, UserId));
    }

    /// <summary>A recorded session played again by the rules from its grids: each frame with the step the store would keep of it.</summary>
    private static IEnumerable<(JsonObject Recorded, Cc30SlotPlayed Played)> Replay(JsonObject[] frames)
    {
        var bet = TuThanThuGame.Ladder.Of(frames[0]["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(frames[0]["id"]!.GetValue<string>());
        var session = TuThanThuGame.Starting(bet, null);
        long won = 0;
        for (var at = 0; at < frames.Length; at++)
        {
            var frame = frames[at];
            var grid = Grid(frame, "mx");
            IReadOnlyList<short>? before = frame["mx0"] is null ? null : Grid(frame, "mx0");
            Cc30SlotStep step;
            PlayCommand command;
            if (at == 0)
            {
                command = PlayCommand.NormalSpin;
                step = TuThanThuGame.Played(bet, session, command, null, grid, 0, 0, OutcomeSource.Drawn);
            }
            else
            {
                command = PlayCommand.FreeSpin;
                var guardian = TuThanThuClusters.Read([.. session.Grid]).Count > 0 ? 0 : session.Ran + 1;
                step = TuThanThuGame.Played(bet, session, command, before, grid, guardian == 0 ? session.Ran : guardian, guardian, OutcomeSource.Drawn);
            }

            session = TuThanThuGame.Read(step.State);
            var jackpot = step.Pop is null ? 0 : (long)double.Parse(frame["jp"]![0]!.GetValue<string>().Split(';')[1], CultureInfo.InvariantCulture);
            won += step.Won + jackpot;
            yield return (frame, new Cc30SlotPlayed(
                1,
                publicId,
                TuThanThuGame.Gid,
                bet.BetLevel,
                bet.ExtraLevel,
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

    private static Cc30OpenSession Open(Cc30SlotPlayed played) =>
        new(played.SessionId, played.PublicId, played.BetLevel, played.ExtraLevel, played.Version, PlayCommand.FreeSpin, StateOf(played), played.SessionWon);

    // The session after a step, as its state holds it: the shown step carries it.
    private static string StateOf(Cc30SlotPlayed played) => System.Text.Json.JsonSerializer.Serialize(TuThanThuGame.ReadShown(played.Shown).After, Json);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        foreach (var key in expected)
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static short[] Grid(JsonObject frame, string key) => [.. frame[key]!.AsArray().Select(cell => TuThanThuSymbols.Parse(cell!.GetValue<string>()))];
}
