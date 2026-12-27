using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.PitchRhythm;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.PitchRhythm;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md §5): the session the vendor's server played for Nhịp Điệu Sân Cỏ's
/// tutorial (ktek_slotv3_9710/_frompack/9710-Tutorials-VND.json, copied byte for byte — a paid spin and nine free spins, the last of
/// them popping the GRAND), played again through <see cref="PitchRhythmGame"/> from its recorded grids and framed by
/// <see cref="PitchRhythmFrames"/> — which must write every key that server wrote, with the same value, and no other, save the keys
/// trial play adds afterwards (<c>bt</c>, <c>rt</c>, <c>wallet</c>, <c>trialJpl</c>, <c>isTrialMode</c>:
/// <see cref="Cc30SlotTrial"/>) and the tutorial file's own <c>isFinishedTutorial</c>. The pool keys are read on their own below, in
/// the one key the comparison leaves out.
/// </summary>
public sealed class PitchRhythmFramesTests
{
    private const string Sha256 = "7b1c615585f5ba4cae62708013d56ca55f3f8a3fc48ce2cd50a767c780331cbf";
    private const string UserId = "user167";

    private static readonly PitchRhythmFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "9710-Tutorials-VND.json"));

    /// <summary>The recording: one session, its ten steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9710"]!["data"]!.AsObject())];

    /// <summary>Keys no live step sends: the ones trial play adds after the frame, and the tutorial file's own.</summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "bt", "rt", "wallet", "trialJpl", "trialJplWin", "isTrialMode", "isFinishedTutorial",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(10, Recorded.Length);
        Assert.Equal("70", Recorded[0]["bId"]!.GetValue<string>());
    }

    /// <summary>
    /// The whole recorded session, step by step: the paid spin that opened the free round, then its nine free spins, each read from
    /// the grid the recording shows — <c>mx0</c> as the Mascot Wilds left it, <c>mx</c> telling where Clutch's sub wilds fell — and
    /// framed from what the rules made of it.
    /// </summary>
    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var random = new CryptoRandomSource();
        var paid = Recorded[0];
        var bet = PitchRhythmGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var spin = PitchRhythmSpin.Read(Expanded(paid), SubWilds(paid), MascotLevels.Start, free: false);
        var step = PitchRhythmGame.Opened(bet, spin, bar: 0, forced: false, OutcomeSource.Drawn, random);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, bet, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var session = PitchRhythmGame.Read(step.State);
        for (var version = 1; version < Recorded.Length; version++)
        {
            var recorded = Recorded[version];
            var free = PitchRhythmSpin.Read(Expanded(recorded), SubWilds(recorded), session.Levels, free: true);
            step = PitchRhythmGame.FreeSpun(session, free);
            session = PitchRhythmGame.Read(step.State);
            var jackpot = recorded["jpAmt"]?.GetValue<long>() ?? 0;
            Assert.Equal(jackpot > 0, step.Pop is not null);
            sessionWon = checked(sessionWon + step.Won + jackpot);
            AssertFramed(recorded, Frames.Step(Played(publicId, recorded, bet, PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId), $"v {version + 1}");
        }

        // The pop ended the round where the recording ends it: nine free spins of the nine the two Scatters gave.
        Assert.Equal(PitchRhythmPhase.Finished, session.Phase);
        Assert.Equal((9, 0), (session.FreeTotal, session.FreeLeft));
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the key the comparison above leaves out: every <c>trialJpl</c> of the
    /// recording is TEN entries, <c>9710_1_GRAND</c> to <c>9710_a_GRAND</c> — one GRAND a bet level, which is the family's own shape
    /// (<see cref="Cc30SlotFrame.PoolKey"/>), and no other tier. Their amounts are 10,000 coins of each level to the coin, which is the
    /// seed (<see cref="PitchRhythmGame.Pools"/>): the seventh stands at 50,001,000 from the start, a cent over 10,000 × 5,000 because
    /// the session's own spin has fed it 1 % of its 100,000, and falls back to 50,000,000 on the frame that pops it.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_ten_thousand_coins()
    {
        var keys = PitchRhythmGame.Ladder.All.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            ["9710_1_GRAND", "9710_2_GRAND", "9710_3_GRAND", "9710_4_GRAND", "9710_5_GRAND", "9710_6_GRAND", "9710_7_GRAND", "9710_8_GRAND", "9710_9_GRAND", "9710_a_GRAND"],
            keys);
        Assert.All(Recorded, step => Assert.Equal(keys, step["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList()));

        // The seed itself, which the recording's first frame shows before any pop: 10,000 coins of the level.
        Assert.Equal(
            [.. PitchRhythmGame.Ladder.All.Select(level => PitchRhythmGame.Pools.Seed(JackpotTier.Grand, level))],
            Recorded[0]["trialJpl"]!.AsArray()
                .Select(entry => long.Parse(entry!.GetValue<string>().Split(';')[1], System.Globalization.CultureInfo.InvariantCulture))
                .Select((amount, at) => at == 6 ? amount - 1_000 : amount)
                .ToList());

        // The pop takes it back to the seed on the very frame that pays it (the frame's own jpAmt is what it held).
        Assert.Equal("9710_7_GRAND;50000000", Recorded[^1]["trialJpl"]![6]!.GetValue<string>());
        Assert.Equal(50_001_000, Recorded[^1]["jpAmt"]!.GetValue<long>());
    }

    /// <summary>The join: the ten bets keyed 1 to a, and the big win's three rates in total bets — nothing else.</summary>
    [Fact]
    public void The_join_tells_the_ten_bets_and_the_big_wins_rates()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal(
            "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal("bw:10;50;100", extend["ed"]!.GetValue<string>());
    }

    /// <summary>
    /// The big win the server names, read against the recording's four steps that paid: 6.6 total bets no banner, 47 BIG, 136.5 SUPER
    /// and 415.1 SUPER. <c>bwa</c> is what the step paid without the pool of its pop.
    /// </summary>
    [Fact]
    public void The_banner_is_the_one_the_vendors_server_named_on_every_step_that_paid()
    {
        Assert.Equal(
            [(0L, null), (660_000L, null), (0L, null), (13_650_000L, "SUPER"), (0L, null), (4_700_000L, "BIG"), (0L, null), (0L, null), (0L, null), (41_510_000L, "SUPER")],
            Recorded.Select(step => (step["wa"]?.GetValue<long>() ?? 0, step["wt"]?.GetValue<string>())).ToList());
        Assert.All(
            Recorded.Where(step => step.ContainsKey("wt")),
            step => Assert.Equal(step["wa"]!.GetValue<long>(), step["bwa"]!.GetValue<long>()));
    }

    /// <summary>An open session resumed: the free spin played last, the round's standings and the spins left, as the client reads a step.</summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_last_free_spin()
    {
        var (session, step, bet, publicId) = AfterTheFirstFreeSpin();
        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[1]["mx0"]!.ToJsonString(), resumed["mx0"]!.ToJsonString());
        // The paid board the round opened on and the free board played last: the normal mode reads nMx unguarded as it hands the
        // round over, and the free mode prefers fMx (C/T494/NormalGameDirectorModule9710.js:254, FreeGameDirectorModule9710.ts:144).
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), resumed["fMx"]!.ToJsonString());
        Assert.Equal(Recorded[1]["wFi"]!.GetValue<string>(), resumed["wFi"]!.GetValue<string>());
        Assert.Equal((7, 6), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal(Recorded[1]["fa"]!.GetValue<long>(), resumed["fa"]!.GetValue<long>());
        Assert.Equal(Recorded[1]["wat"]!.GetValue<long>(), resumed["wat"]!.GetValue<long>());
        Assert.Equal((2, 2, 2), (resumed["s"]!.GetValue<int>(), resumed["ss"]!.GetValue<int>(), resumed["nm"]!.GetValue<int>()));
        Assert.Equal("1:2", resumed["fm"]!.GetValue<string>());
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
        Assert.Null(resumed["cId"]);
        Assert.Equal(session.Bar, resumed["pCL"]!.GetValue<int>());
    }

    /// <summary>
    /// A round left before any free spin: the board shown is the paid one, which <c>nMx</c> names again, and there is no free board
    /// yet — the free mode falls back to <c>nMx</c> for the Mascots standing (C/T494/FreeGameDirectorModule9710.ts:157-169).
    /// </summary>
    [Fact]
    public void A_round_resumed_before_its_first_free_spin_names_the_paid_board_alone()
    {
        var paid = Recorded[0];
        var bet = PitchRhythmGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = PitchRhythmGame.Opened(
            bet,
            PitchRhythmSpin.Read(Expanded(paid), SubWilds(paid), MascotLevels.Start, free: false),
            bar: 0,
            forced: false,
            OutcomeSource.Drawn,
            new CryptoRandomSource());

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, opened.State, opened.Won),
            UserId);

        Assert.Equal(paid["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal(paid["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Null(resumed["fMx"]);
        Assert.Equal((7, 7), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
    }

    /// <summary>
    /// A step of the history's detail: the grid the lines were read from, their text again, and this version's own
    /// <c>result.metaDataDetail</c> — the scatter bar and the Mascots' standings, which the detail's two progress bars read.
    /// </summary>
    [Fact]
    public void A_step_of_the_history_carries_the_grid_the_lines_and_the_bars()
    {
        var (_, step, bet, publicId) = AfterTheFirstFreeSpin();
        var record = new Cc30SessionRecord(
            publicId,
            PitchRhythmGame.Gid,
            bet.TotalBet,
            step.Won,
            false,
            [Played(publicId, Recorded[1], bet, PlayCommand.FreeSpin, step, step.Won, 0)]);

        var item = Frames.HistoryStep(record, 0, UserId)!;

        Assert.Equal("free", item["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), item["matrixResult"]!.ToJsonString());
        Assert.Equal("[4,4,4,4,4]", item["matrixFormat"]!.ToJsonString());
        Assert.Equal(Recorded[1]["pl"]!.ToJsonString(), item["paylines"]!.ToJsonString());
        Assert.Equal(bet.Coin, item["betDenom"]!.GetValue<long>());
        Assert.Equal(bet.TotalBet, item["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(20, item["bettingLines"]!.GetValue<int>());
        Assert.Equal(Recorded[1]["wa"]!.GetValue<long>(), item["winAmount"]!.GetValue<long>());
        Assert.Equal(Recorded[1]["wFi"]!.GetValue<string>(), item["result"]!["metaDataDetail"]!["wFi"]!.GetValue<string>());
        Assert.Equal(0, item["result"]!["metaDataDetail"]!["pCL"]!.GetValue<int>());
        Assert.Null(Frames.HistoryStep(record, 1, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>The session's own row of the detail, and the list of its steps: "index:mode:option", the paid spin first.</summary>
    [Fact]
    public void A_session_of_the_history_tells_its_totals_and_lists_its_steps()
    {
        var (_, free, bet, publicId) = AfterTheFirstFreeSpin();
        var paid = PitchRhythmGame.Opened(
            bet,
            PitchRhythmSpin.Read(Expanded(Recorded[0]), SubWilds(Recorded[0]), MascotLevels.Start, free: false),
            bar: 0,
            forced: false,
            OutcomeSource.Drawn,
            new CryptoRandomSource());
        var record = new Cc30SessionRecord(
            publicId,
            PitchRhythmGame.Gid,
            bet.TotalBet,
            free.Won,
            false,
            [
                Played(publicId, Recorded[0], bet, PlayCommand.NormalSpin, paid, paid.Won, 0),
                Played(publicId, Recorded[1], bet, PlayCommand.FreeSpin, free, free.Won, 0),
            ]);

        var summary = Frames.HistorySummary(record);

        Assert.Equal(publicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal(bet.TotalBet, summary["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(bet.Coin, summary["betDenom"]!.GetValue<long>());
        Assert.Equal(0, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(free.Won, summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(7, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Empty(summary["jpInfo"]!.AsArray());
        Assert.Equal("""["0:normal:0","1:free:0"]""", Frames.HistoryScroll(record).ToJsonString());
    }

    /// <summary>The paid spin of the recording and the free spin after it, which several of the tests above start from.</summary>
    private static (PitchRhythmSession Session, Cc30SlotStep Step, CoinBet Bet, Guid PublicId) AfterTheFirstFreeSpin()
    {
        var paid = Recorded[0];
        var bet = PitchRhythmGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = PitchRhythmGame.Opened(
            bet,
            PitchRhythmSpin.Read(Expanded(paid), SubWilds(paid), MascotLevels.Start, free: false),
            bar: 0,
            forced: false,
            OutcomeSource.Drawn,
            new CryptoRandomSource());
        var session = PitchRhythmGame.Read(opened.State);
        var step = PitchRhythmGame.FreeSpun(
            session,
            PitchRhythmSpin.Read(Expanded(Recorded[1]), SubWilds(Recorded[1]), session.Levels, free: true));
        return (PitchRhythmGame.Read(step.State), step, bet, publicId);
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            PitchRhythmGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            frame["v"]!.GetValue<int>(),
            frame["cId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            frame["isF"]!.GetValue<string>() == "T");

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal("F", ours["isT"]!.GetValue<string>());
        foreach (var key in expected)
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            // The pool of a pop: the vendor's server wrote the amount in Java's scientific notation ("5.0001E7"), which the client reads
            // with Number() (GameDataStore.getJackpotInfo). The key and the number are what must match, not the spelling.
            var same = key == "jp" ? Pop(want) == Pop(got) : JsonNode.DeepEquals(want, got);
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static (string Key, double Amount) Pop(JsonNode list)
    {
        var entry = Assert.Single(list.AsArray())!.GetValue<string>().Split(';');
        return (entry[0], double.Parse(entry[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The names a frame's grid carries back to the symbols they stand for: <see cref="NameOf"/> read the other way.</summary>
    private static short[] Expanded(JsonObject frame) =>
        [.. frame["mx0"]!.AsArray().Select(cell => Of(cell!.GetValue<string>())!.Value)];

    /// <summary>Where Clutch's sub wilds fell: the cells <c>mx</c> shows as "K" and <c>mx0</c> does not.</summary>
    private static int[] SubWilds(JsonObject frame) =>
        [.. frame["mx"]!.AsArray()
            .Select((cell, at) => (Cell: cell!.GetValue<string>(), At: at))
            .Where(cell => cell.Cell == NameOf(SubWild))
            .Select(cell => cell.At)];
}
