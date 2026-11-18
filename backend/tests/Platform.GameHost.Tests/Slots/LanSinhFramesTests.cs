using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using Platform.GameHost.Games.Slots.LanSinh;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-WAYS.md §7.2 step LE): the one session the old server played for Lân Sinh's tutorial
/// (TutorialData9738.json, copied byte for byte), played again through <see cref="LanSinhGame"/> from its recorded grids, golden strips,
/// turned Wild and reveals, and framed by <see cref="LanSinhFrames"/> — which must write every key the old server wrote, with the same
/// value, and no other, save the trial's and the tutorial's own keys, and <c>uId</c>, which the client checks on every live frame and the
/// tutorial's frames leave out. Values compared by what the client reads of them: the lines in any order, a pool's amount as a number
/// ("1000000.0" is 1,000,000), the extras (<c>bic</c>) as the map the client makes of them (DataStore9738.ts:276-283).
/// </summary>
public sealed class LanSinhFramesTests
{
    private const string Sha256 = "ba6a2088204f17f374002903cbc029e3c05f33332fe991c383c4568a1927596e";
    private const string UserId = "bot_tutorial";

    private static readonly LanSinhFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9738.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9738"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = LanSinhGame.Ladder.Of("50")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl) and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(16, Recorded.Length);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var random = new CryptoRandomSource();
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var paid = Recorded[0];
        var step = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, Spin(paid, free: false), null, OutcomeSource.Drawn, random);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var session = LanSinhGame.Read(step.State);
        for (var at = 1; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            long jackpot = 0;
            PlayCommand command;
            if (frame["s"]!.GetValue<int>() == 4)
            {
                command = PlayCommand.MiniGame;
                var opened = frame["lreu"]!.AsArray();
                var cell = int.Parse(opened[^1]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);
                step = LanSinhGame.Picked(session, LuckyEnvelopes.Pick(session.Envelopes!, cell)!);
                jackpot = step.Pop is null ? 0 : LanSinhGame.Pools.Seed(step.Pop.Tier, Bet);
            }
            else
            {
                command = PlayCommand.FreeSpin;
                step = LanSinhGame.Played(session, Spin(frame, free: true), random);
            }

            session = LanSinhGame.Read(step.State);
            if (frame["bg"] is not null)
            {
                // The recorded board (frames 8-14: GRAND, MAJOR, MINOR, MINI, MINI, MINOR, MINI) in place of the one drawn.
                session = session with { Envelopes = LuckyEnvelopes.Open(new EnvelopeBoard(JackpotTier.Mini, [.. Reveals()])) };
                step = step with { State = System.Text.Json.JsonSerializer.Serialize(session, Json), Shown = Rewritten(step.Shown, session) };
            }

            sessionWon += step.Won + jackpot + (step.Pop?.Boost ?? 0);
            AssertFramed(frame, Frames.Step(Played(publicId, frame, command, step, sessionWon, jackpot), UserId), $"v {at + 1}");
        }

        Assert.Equal(3_880_000, sessionWon);
    }

    [Fact]
    public void The_join_tells_the_ten_bets_by_their_totals_the_big_wins_and_every_levels_lan()
    {
        var extend = Frames.Extend(new Cc30SlotCarries(new Dictionary<int, string>
        {
            [5] = LanSinhGame.Write(new LanSinhCarry(120)),
            [10] = LanSinhGame.Write(new LanSinhCarry(7)),
        }));
        Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", extend["mb"]!.GetValue<string>());
        Assert.Null(extend["eb"]);

        // Director.ts:342-357 finds "bw", Director9738.ts:37-50 "amc", each among the '#'s; DataStore9738.ts:284-292 reads "bId-x-level".
        var eData = extend["ed"]!.GetValue<string>();
        Assert.Equal("bw:10;20;30#amc:10-0-0;20-0-0;30-0-0;40-0-0;50-120-2;60-0-0;70-0-0;80-0-0;90-0-0;a0-7-0", eData);
        Assert.Equal([10d, 20, 30], eData.Split('#').Single(part => part.StartsWith("bw", StringComparison.Ordinal)).Split(':')[1].Split(';').Select(double.Parse));
    }

    [Fact]
    public void A_win_of_10_total_bets_or_more_is_told_mega_from_20_and_super_from_30()
    {
        var publicId = Guid.NewGuid();
        foreach (var (coins, type) in new[] { (199L, (string?)null), (200L, "BIG"), (400L, "MEGA"), (600L, "SUPER") })
        {
            var spin = LanSinhSpin.Read([.. Enumerable.Repeat(LanSinhSymbols.Nine, 20)], null, [], free: false, envelopes: false);
            var step = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, spin, null, OutcomeSource.Drawn, new CryptoRandomSource()) with { Won = Bet.Pay(coins) };
            var frame = Frames.Step(Played(publicId, null, PlayCommand.NormalSpin, step, step.Won, 0, version: 1), UserId);
            Assert.Equal(type, frame["wt"]?.GetValue<string>());
            Assert.Equal(type is null ? null : Bet.Pay(coins), frame["bwa"]?.GetValue<long>());
        }
    }

    [Fact]
    public void A_session_waiting_in_li_xi_or_the_free_game_is_resumed_with_what_the_client_reads()
    {
        var publicId = Guid.NewGuid();
        var random = new CryptoRandomSource();
        var run = LanSinhSpin.DrawScatterRun(3, free: false, random);
        var spin = LanSinhSpin.Read(run.Stopped, new GoldenStrip(LanSinhSymbols.Horse, [4]), run.Turns, free: false, envelopes: true);
        var step = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, spin, JackpotTier.Major, OutcomeSource.Forced, random);
        var session = LanSinhGame.Read(step.State);
        step = LanSinhGame.Picked(session, LuckyEnvelopes.Pick(session.Envelopes!, 6)!);

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, 5, 0, 2, PlayCommand.MiniGame, step.State, 0), UserId);
        Assert.Equal((4, 1, 10), (resumed["s"]!.GetValue<int>(), resumed["bRe"]!.GetValue<int>(), resumed["bpRe"]!.GetValue<int>()));
        Assert.Equal(["6:" + JackpotTiers.Name(session.Envelopes!.Board.Reveals[0])], resumed["lreu"]!.AsArray().Select(cell => cell!.GetValue<string>()));
        Assert.Equal((8, 8), (resumed["fRe"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>()));
        Assert.Equal(20, resumed["nMx"]!.AsArray().Count);
        Assert.Equal("2:4", resumed["ngsi"]!.GetValue<string>());
        Assert.Null(resumed["fMx"]);                                          // no free spin played: Lì Xì resumes from the paid game
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
    }

    [Fact]
    public void The_history_lists_the_paid_spin_its_free_spins_and_its_picks_by_mode()
    {
        var publicId = Guid.NewGuid();
        var random = new CryptoRandomSource();
        var paid = LanSinhGame.Opened(Bet, LanSinhCarry.Starting, Spin(Recorded[0], free: false), null, OutcomeSource.Drawn, random);
        var session = LanSinhGame.Read(paid.State) with { Envelopes = null };
        var free = LanSinhGame.Played(session, Spin(Recorded[3], free: true), random);
        var steps = new[]
        {
            Played(publicId, Recorded[0], PlayCommand.NormalSpin, paid, paid.Won, 0),
            Played(publicId, Recorded[3], PlayCommand.FreeSpin, free, paid.Won + free.Won, 0, version: 2, finished: true),
        };
        var record = new Cc30SessionRecord(publicId, LanSinhGame.Gid, Bet.TotalBet, paid.Won + free.Won, true, steps);

        Assert.Equal(["0:normal:0:0:0:0", "1:free:0:0:0:0"], Frames.HistoryScroll(record).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(record);
        Assert.Equal((2_000L, 128_000L), (summary["totalNormalWinAmount"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>()));
        Assert.Equal((0L, 0L), (summary["totalJpWinAmount"]!.GetValue<long>(), summary["metaData"]!["totalJpBonusWinAmount"]!.GetValue<long>()));
        var item = Frames.HistoryStep(record, 1, UserId)!;
        Assert.Equal(("free", "2:2,3", 20), (item["mode"]!.GetValue<string>(), item["result"]!["metaDataDetail"]!["gsi"]!.GetValue<string>(), item["matrixResult"]!.AsArray().Count));
        Assert.Equal(["C;128000.0000;4;64;2"], item["paylines"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Null(Frames.HistoryStep(record, 2, UserId));
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    private static IEnumerable<JackpotTier> Reveals() =>
        Recorded.Where(frame => frame["s"]!.GetValue<int>() == 4).Select(frame =>
            Enum.Parse<JackpotTier>(frame["lreu"]!.AsArray()[^1]!.GetValue<string>().Split(':')[1], ignoreCase: true));

    // The trigger's frame with the recorded board's session after it (bRe, bpRe, lrea are the board's, not its tiers').
    private static string Rewritten(string shown, LanSinhSession after) =>
        System.Text.Json.JsonSerializer.Serialize(LanSinhGame.ReadShown(shown) with { After = after }, Json);

    // A recorded spin: its stopped grid (mx0's first), its strip (gsi) and its turned Wild (tfw).
    private static LanSinhSpin Spin(JsonObject frame, bool free)
    {
        var stopped = Grid(frame["mx0"]!.AsArray()[0]!.GetValue<string>().Split(':'));
        GoldenStrip? strip = null;
        if (frame["gsi"] is { } gsi)
        {
            var parts = gsi.GetValue<string>().Split(':');
            strip = new GoldenStrip(LanSinhSymbols.Parse(parts[0])!.Value, [.. parts[1].Split(',').Select(reel => int.Parse(reel, CultureInfo.InvariantCulture))]);
        }

        WildTurn[] turns = frame["tfw"] is { } tfw
            ? [.. tfw.GetValue<string>().Split(',').Select(turn => new WildTurn(int.Parse(turn.Split(':')[0], CultureInfo.InvariantCulture), turn.Split(':')[1] == "1"))]
            : [];
        return LanSinhSpin.Read(stopped, strip, turns, free, envelopes: frame["bg"] is not null);
    }

    private static short[] Grid(IEnumerable<string> names) => [.. names.Select(name => LanSinhSymbols.Parse(name) ?? throw new FormatException(name))];

    private static Cc30SlotPlayed Played(
        Guid publicId, JsonObject? frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon, int? version = null, bool? finished = null) =>
        new(
            1,
            publicId,
            LanSinhGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            version ?? frame!["v"]!.GetValue<int>(),
            frame?["cId"]!.GetValue<string>() ?? "9738---" + Guid.NewGuid().ToString("D"),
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
                "bic" => Extras(want.GetValue<string>()).SequenceEqual(Extras(got.GetValue<string>())),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static IEnumerable<string> Extras(string bic) => bic.Split(';').Order(StringComparer.Ordinal);
}
