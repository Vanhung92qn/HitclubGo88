using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.ThoNgo;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-THO-NGO.md): the session the vendor's server played for Thỏ Ngố's tutorial
/// (ktek_slotv3_9697/_frompack/9697_TutorialData_VND.json, copied byte for byte — a paid spin whose three Scatters open the free
/// round, then eight free spins that fill five gift boxes, pop the Lucky Box's GRAND and end on the round's ceiling), played again
/// through <see cref="ThoNgoGame"/> from its recorded grids and framed by <see cref="ThoNgoFrames"/> — which must write every key
/// that server wrote, with the same value, and no other, save the keys trial play adds afterwards (<c>bt</c>, <c>rt</c>,
/// <c>wallet</c>, <c>trialJpl</c>, <c>isTrialMode</c>: <see cref="Cc30SlotTrial"/>) and the tutorial file's own
/// <c>isFinishedTutorial</c>.
/// </summary>
public sealed class ThoNgoFramesTests
{
    private const string Sha256 = "b00a7735880d393aafad7ad09afc853fd2f2d26b487087a8c8ba5518e14cd70e";
    private const string UserId = "user632";

    /// <summary>The free round's Lucky Box: the recording's <c>grp</c> "3", reel 4 of the five.</summary>
    private const int LuckyReel = 3;

    private static readonly ThoNgoFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "9697_TutorialData_VND.json"));

    /// <summary>The recording: one session, its nine steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9697"]!["data"]!.AsObject())];

    /// <summary>
    /// The six arrays a step's <c>metaDataDetail</c> must carry at EVERY step: the client reads each without a guard
    /// (C/T470/GameDataStore9697.ts saveBetDataResume), so a missing one is a crash, not an empty board.
    /// </summary>
    private static readonly string[] DetailArrays = ["sPN", "sPF", "iCLN", "iCLF", "cRPN", "cRPF"];

    /// <summary>Keys no live step sends: the ones trial play adds after the frame, and the tutorial file's own.</summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "bt", "rt", "wallet", "trialJpl", "trialJplWin", "isTrialMode", "isFinishedTutorial",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(9, Recorded.Length);
        Assert.Equal("70", Recorded[0]["bId"]!.GetValue<string>());
        Assert.Equal("3", Recorded[0]["grp"]!.GetValue<string>());
    }

    /// <summary>
    /// The whole recorded session, step by step: the paid spin that opened the round, then its eight free spins, each read from the
    /// grid the recording shows — <c>mx0</c> as the WILD columns and the held Khoai Môn left it, <c>mx</c> telling where the rabbit's
    /// mooncakes fell — and framed from what the rules made of it.
    /// </summary>
    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var paid = Recorded[0];
        var bet = ThoNgoGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var step = Opened(bet, paid);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, bet, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var session = ThoNgoGame.Read(step.State);
        for (var version = 1; version < Recorded.Length; version++)
        {
            var recorded = Recorded[version];
            step = ThoNgoGame.FreeSpun(session, FreeSpin(bet, session, recorded));
            session = ThoNgoGame.Read(step.State);
            var jackpot = step.Pop is null ? 0 : recorded["jpAmt"]!.GetValue<long>();
            Assert.Equal(recorded.ContainsKey("jp"), step.Pop is not null);
            sessionWon = checked(sessionWon + step.Won + jackpot);
            AssertFramed(recorded, Frames.Step(Played(publicId, recorded, bet, PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId), $"v {version + 1}");
        }

        // The ceiling ended the round where the recording ends it: eleven free spins given, none left, a thousand million paid.
        Assert.Equal(ThoNgoPhase.Finished, session.Phase);
        Assert.Equal((11, 0, true), (session.FreeTotal, session.FreeLeft, session.Maxed));
        Assert.Equal(1_050_001_000, sessionWon);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the one key the comparison above leaves out: every <c>trialJpl</c> of the
    /// recording is TEN entries, <c>9697_1_GRAND</c> to <c>9697_a_GRAND</c> — one GRAND a bet level, the family's own shape
    /// (<see cref="Cc30SlotFrame.PoolKey"/>), and no other tier. Their amounts are 12,500 coins of each level to the coin, which is
    /// the seed (<see cref="ThoNgoGame.Pools"/>): the seventh stands a thousand over it, the 1 % the session's own 100,000 spin fed.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_twelve_thousand_five_hundred_coins()
    {
        var keys = ThoNgoGame.Ladder.All.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            ["9697_1_GRAND", "9697_2_GRAND", "9697_3_GRAND", "9697_4_GRAND", "9697_5_GRAND", "9697_6_GRAND", "9697_7_GRAND", "9697_8_GRAND", "9697_9_GRAND", "9697_a_GRAND"],
            keys);
        Assert.All(Recorded, step => Assert.Equal(keys, step["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList()));
        Assert.Equal(
            [.. ThoNgoGame.Ladder.All.Select(level => ThoNgoGame.Pools.Seed(JackpotTier.Grand, level))],
            Recorded[0]["trialJpl"]!.AsArray()
                .Select(entry => long.Parse(entry!.GetValue<string>().Split(';')[1], CultureInfo.InvariantCulture))
                .Select((amount, at) => at == 6 ? amount - 1_000 : amount)
                .ToList());
    }

    /// <summary>
    /// The join of a player who carries nothing: the ten bets keyed 1 to a, and <c>ed</c> with the big win's three rates alone. The
    /// leading "#" is the version's own regex (Utils9697.regexExtra), which finds no field without it.
    /// </summary>
    [Fact]
    public void The_join_tells_the_ten_bets_and_the_big_wins_rates()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal(
            "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal("#bw:20;50;80", extend["ed"]!.GetValue<string>());
    }

    /// <summary>
    /// The join of a player who carries a board at one level: <c>gp</c> names that level alone, as
    /// <c>betId|reelProgress|stickySymbols|matrix</c> — the gift boxes joined by "$", the cells that hold by ";", and the grid the
    /// paid spin stopped on (C/T473/NormalGameDirectorModule9697.ts:80-161 saveToStorage → processBetPart). A level the player has
    /// not played is not named, and a player who carries nothing gets no <c>gp</c> at all.
    /// </summary>
    [Fact]
    public void The_join_tells_the_board_the_player_carries_at_each_bet_level()
    {
        var bet = ThoNgoGame.Ladder.Of("70")!.Value;

        // A paid spin that throws a Khoai Môn at cell 6 and a Thập Cẩm at cell 13, and grows a gift box under reel 2.
        var grid = Plain();
        var spin = ThoNgoSpin.Read(
            bet,
            ThoNgoBoard.Empty,
            free: false,
            luckyReel: -1,
            grid,
            [],
            [new ThoNgoCake(6, Taro, Carried: false), new ThoNgoCake(13, Mixed, Carried: false)],
            [2]);
        var carry = ThoNgoGame.Opened(bet, ThoNgoBoard.Empty, spin, forced: false, OutcomeSource.Drawn, -1).Carry;
        Assert.NotNull(carry);

        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string> { [bet.BetLevel] = carry! }));
        var fields = extend["ed"]!.GetValue<string>().Split('#', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["bw:20;50;80", "gp:" + string.Join('|', "70", "2_", "6-1", string.Join(';', Wire(spin)))], fields);
    }

    /// <summary>
    /// 🔴 An open session resumed after the Lucky Box has popped — the frame that can KILL the table. <c>parseDataPS</c> reads
    /// <c>var Z = fMx.indexOf("K-10")</c> UNGUARDED the moment <c>grp</c> and <c>gWM</c> are both there and the frame is a resume
    /// (C/T470/GameDataStore9697.ts), so a resume naming the pop must name the free grid too; and <c>hasNearWinJackpot</c> does
    /// <c>cRPF.find(reel =&gt; reel.reelIndex === grp).cakeInfos</c>, so <c>cRPF</c> must list EVERY reel. Both hold here.
    /// </summary>
    [Fact]
    public void A_session_resumed_after_the_pop_names_the_free_grid_and_every_reels_box()
    {
        var (session, state, bet, publicId, won) = Through(7);
        Assert.Contains(session.LastFree!.Slide.Standing, column => column.Lucky);

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 8, PlayCommand.FreeSpin, state, won), UserId);

        Assert.Equal("3", resumed["grp"]!.GetValue<string>());
        Assert.Equal(ThoNgoBoard.LuckyMultiplier, resumed["gWM"]!.GetValue<int>());
        Assert.Equal(50_001_000, resumed["jpAmt"]!.GetValue<long>());
        Assert.NotNull(resumed["fMx"]);
        Assert.Contains("K-10", resumed["fMx"]!.AsArray().Select(cell => cell!.GetValue<string>()));
        Assert.Equal(Recorded[7]["mx"]!.ToJsonString(), resumed["fMx"]!.ToJsonString());
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal(Recorded[7]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[7]["mx0"]!.ToJsonString(), resumed["mx0"]!.ToJsonString());

        // Every reel, in order, so the client's unguarded find always lands — the Lucky Box's reel above all.
        var boxes = resumed["cRPF"]!.AsArray().Select(box => box!.GetValue<string>()).ToList();
        Assert.Equal(Reels, boxes.Count);
        Assert.Equal([.. Enumerable.Range(0, Reels).Select(reel => reel.ToString(CultureInfo.InvariantCulture))], boxes.Select(box => box.Split('_')[0]));
        Assert.Equal(Recorded[7]["cRPF"]!.ToJsonString(), resumed["cRPF"]!.ToJsonString());
        Assert.Equal(Recorded[7]["sPF"]!.ToJsonString(), resumed["sPF"]!.ToJsonString());
        Assert.Equal(Recorded[7]["wrInfo"]!.ToJsonString(), resumed["wrInfo"]!.ToJsonString());
        Assert.Equal((2, 2, 2), (resumed["s"]!.GetValue<int>(), resumed["ss"]!.GetValue<int>(), resumed["nm"]!.GetValue<int>()));
        Assert.Equal("1:2", resumed["fm"]!.GetValue<string>());
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
        Assert.Null(resumed["cId"]);
        Assert.Equal((8, 1), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal(Recorded[7]["fa"]!.GetValue<long>(), resumed["fa"]!.GetValue<long>());
        Assert.Equal(Recorded[7]["wat"]!.GetValue<long>(), resumed["wat"]!.GetValue<long>());
    }

    /// <summary>
    /// A round left before any free spin: the board shown is the paid one, which <c>nMx</c> names again, there is no free grid yet —
    /// and no <c>gWM</c> either, so the unguarded read of <c>fMx</c> is never reached. Its <c>cRPF</c> is the five empty boxes a free
    /// round opens with, which keeps <c>hasNearWinJackpot</c> safe whatever it is asked.
    /// </summary>
    [Fact]
    public void A_round_resumed_before_its_first_free_spin_names_the_paid_board_and_five_empty_boxes()
    {
        var paid = Recorded[0];
        var bet = ThoNgoGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = Opened(bet, paid);

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, opened.State, opened.Won), UserId);

        Assert.Equal(paid["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal(paid["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Null(resumed["fMx"]);
        Assert.Null(resumed["gWM"]);
        Assert.Null(resumed["jpAmt"]);
        Assert.Equal("""["0_","1_","2_","3_","4_"]""", resumed["cRPF"]!.ToJsonString());
        Assert.Equal((6, 6), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal("3", resumed["grp"]!.GetValue<string>());
    }

    /// <summary>
    /// 🔴 A step of the history's detail: its <c>result.metaDataDetail</c> carries all six of the board's arrays whether the step had
    /// anything on them or not — C/T478/BetHistoryGameMode9697.ts renderExtendData hands each straight to formatStickyList /
    /// formatInstantCashList / renderBoxes with no null check — and a step that popped carries
    /// <c>customData.latestWinJackpotInfo</c> as an ARRAY, which BetHistoryDetailModule9697.ts:22 reads as <c>i[0].jackpotAmount</c>.
    /// </summary>
    [Fact]
    public void A_step_of_the_history_carries_every_array_the_detail_reads_unguarded()
    {
        var (_, _, bet, publicId, won) = Through(7);
        var record = Record(bet, publicId, won);

        var popped = Frames.HistoryStep(record, 7, UserId)!;
        var meta = popped["result"]!["metaDataDetail"]!.AsObject();
        Assert.All(DetailArrays, key => Assert.IsType<JsonArray>(meta[key]));
        Assert.Equal(Recorded[7]["cRPF"]!.ToJsonString(), meta["cRPF"]!.ToJsonString());
        Assert.Empty(meta["cRPN"]!.AsArray());
        Assert.Equal(2, meta["ss"]!.GetValue<int>());
        Assert.Equal("3", meta["grp"]!.GetValue<string>());
        Assert.Equal(ThoNgoBoard.LuckyMultiplier, meta["gWM"]!.GetValue<int>());

        var jackpot = popped["customData"]!["latestWinJackpotInfo"]!.AsArray();
        Assert.Equal("9697_7_GRAND", Assert.Single(jackpot)!["jackpotId"]!.GetValue<string>());
        Assert.Equal(50_001_000, jackpot[0]!["jackpotAmount"]!.GetValue<long>());

        // The paid spin: the same six arrays, the paid side's filled and the free side's empty, and no jackpot block.
        var first = Frames.HistoryStep(record, 0, UserId)!;
        var firstMeta = first["result"]!["metaDataDetail"]!.AsObject();
        Assert.All(DetailArrays, key => Assert.IsType<JsonArray>(firstMeta[key]));
        Assert.Null(first["customData"]);
        Assert.Equal("normal", first["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), first["matrixResult"]!.ToJsonString());
        Assert.Equal("[4,4,4,4,4]", first["matrixFormat"]!.ToJsonString());
        Assert.Equal(25, first["bettingLines"]!.GetValue<int>());
        Assert.Null(Frames.HistoryStep(record, 8, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>The session's own row of the detail, and the list of its steps: "index:mode:option", the paid spin first.</summary>
    [Fact]
    public void A_session_of_the_history_tells_its_totals_and_lists_its_steps()
    {
        var (_, _, bet, publicId, won) = Through(7);
        var record = Record(bet, publicId, won);

        var summary = Frames.HistorySummary(record);

        Assert.Equal(publicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal((100_000L, 4_000L), (summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));
        Assert.Equal(0, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(Recorded[7]["fa"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(50_001_000, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(8, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Equal("9697_7_GRAND", Assert.Single(summary["jpInfo"]!.AsArray())!["id"]!.GetValue<string>());
        Assert.Equal(
            """["0:normal:0","1:free:0","2:free:0","3:free:0","4:free:0","5:free:0","6:free:0","7:free:0"]""",
            Frames.HistoryScroll(record).ToJsonString());
    }

    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>The session played through the recording's first <paramref name="steps"/> free spins.</summary>
    private static (ThoNgoSession Session, string State, CoinBet Bet, Guid PublicId, long Won) Through(int steps)
    {
        var paid = Recorded[0];
        var bet = ThoNgoGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var step = Opened(bet, paid);
        var won = step.Won;
        var session = ThoNgoGame.Read(step.State);
        for (var version = 1; version <= steps; version++)
        {
            step = ThoNgoGame.FreeSpun(session, FreeSpin(bet, session, Recorded[version]));
            session = ThoNgoGame.Read(step.State);
            won = checked(won + step.Won + (step.Pop is null ? 0 : Recorded[version]["jpAmt"]!.GetValue<long>()));
        }

        return (session, step.State, bet, publicId, won);
    }

    /// <summary>The whole session as the history store would give it: every step of the recording, in order.</summary>
    private static Cc30SessionRecord Record(CoinBet bet, Guid publicId, long won)
    {
        var step = Opened(bet, Recorded[0]);
        var session = ThoNgoGame.Read(step.State);
        long running = step.Won;
        var steps = new List<Cc30SlotPlayed> { Played(publicId, Recorded[0], bet, PlayCommand.NormalSpin, step, running, 0) };
        for (var version = 1; version < 8; version++)
        {
            step = ThoNgoGame.FreeSpun(session, FreeSpin(bet, session, Recorded[version]));
            session = ThoNgoGame.Read(step.State);
            var jackpot = step.Pop is null ? 0 : Recorded[version]["jpAmt"]!.GetValue<long>();
            running = checked(running + step.Won + jackpot);
            steps.Add(Played(publicId, Recorded[version], bet, PlayCommand.FreeSpin, step, running, jackpot));
        }

        return new Cc30SessionRecord(publicId, ThoNgoGame.Gid, bet.TotalBet, won, false, steps);
    }

    private static Cc30SlotStep Opened(CoinBet bet, JsonObject paid)
    {
        var grid = CellsOf(paid, "mx");
        return ThoNgoGame.Opened(
            bet,
            ThoNgoBoard.Empty,
            ThoNgoSpin.Read(bet, ThoNgoBoard.Empty, free: false, luckyReel: -1, Paying(grid), Scatters(grid), [], []),
            forced: false,
            OutcomeSource.Drawn,
            LuckyReel);
    }

    private static ThoNgoSpin FreeSpin(CoinBet bet, ThoNgoSession session, JsonObject recorded)
    {
        var expanded = CellsOf(recorded, "mx0");
        return ThoNgoSpin.Read(bet, session.Free, free: true, LuckyReel, Paying(expanded), [], Thrown(expanded, CellsOf(recorded, "mx")), []);
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            ThoNgoGame.Gid,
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
            // The pool of a pop: the vendor's server wrote the amount in Java's scientific notation ("5.0001E7"), which the client
            // reads with Number() (GameDataStore.getJackpotInfo). The key and the number must match, not the spelling.
            var same = key == "jp" ? Pop(want) == Pop(got) : JsonNode.DeepEquals(want, got);
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static (string Key, double Amount) Pop(JsonNode list)
    {
        var entry = Assert.Single(list.AsArray())!.GetValue<string>().Split(';');
        return (entry[0], double.Parse(entry[1], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private static string[] CellsOf(JsonObject frame, string key) =>
        [.. (frame[key] ?? frame["mx"])!.AsArray().Select(cell => cell!.GetValue<string>())];

    /// <summary>The paying symbols under a grid: what a WILD column, a held Khoai Môn or a Scatter stands on never shows, so any will do.</summary>
    private static short[] Paying(string[] wire)
    {
        var cells = new short[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            var symbol = Of(wire[cell]) ?? throw new InvalidOperationException($"The recording names a cell \"{wire[cell]}\".");
            cells[cell] = PaysAlone(symbol) ? symbol : Jack;
        }

        return cells;
    }

    private static int[] Scatters(string[] wire) => [.. Enumerable.Range(0, Cells).Where(cell => wire[cell] == NameOf(Scatter))];

    /// <summary>The mooncakes the rabbit threw: every cell where the recorded <c>mx</c> differs from its <c>mx0</c>.</summary>
    private static ThoNgoCake[] Thrown(string[] expanded, string[] matrix) =>
    [
        .. Enumerable.Range(0, Cells)
            .Where(cell => expanded[cell] != matrix[cell])
            .Select(cell => new ThoNgoCake(cell, Of(matrix[cell])!.Value, Carried: false)),
    ];

    /// <summary>A grid that pays nothing: a different symbol on each reel, so no run reaches three.</summary>
    private static short[] Plain()
    {
        short[] reels = [Jack, Queen, King, Ace, Teapot];
        var cells = new short[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            cells[cell] = reels[ReelOf(cell)];
        }

        return cells;
    }

    /// <summary>A spin's grid as the wire spells it.</summary>
    private static string[] Wire(ThoNgoSpin spin)
    {
        var wire = new string[spin.Matrix.Count];
        for (var cell = 0; cell < wire.Length; cell++)
        {
            var multiplier = MultiplierAt(spin.Matrix[cell], ReelOf(cell), spin.Slide.Multipliers);
            wire[cell] = multiplier > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{NameOf(spin.Matrix[cell])}-{multiplier}")
                : NameOf(spin.Matrix[cell]);
        }

        return wire;
    }
}
