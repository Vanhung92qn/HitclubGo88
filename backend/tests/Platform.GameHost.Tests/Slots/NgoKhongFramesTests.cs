using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.NgoKhong;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-NGO-KHONG.md §5): the session the vendor's server played for Hắc Thoại Ngộ Không's
/// tutorial (ktek_slot_9831/_frompack/TutorialData9831.json, copied byte for byte — 43 steps at bet "50", from three Scatters to
/// the jackpot), played again through <see cref="NgoKhongGame"/> from its recorded grids, monsters and blows, and framed by
/// <see cref="NgoKhongFrames"/> — which must write every key that server wrote, with the same value, and no other, save the
/// trial's own (<c>isTrialMode</c>, <c>wallet</c>, <c>trialJpl</c>, <c>bt</c>, <c>rt</c>: <see cref="Cc30SlotWire"/>) and the
/// tutorial's (<c>isFinishedTutorial</c>). <c>trialJpl</c> is left out of that comparison and read on its own below — 🔴 it is
/// the only check that catches a pool key of the wrong case or the wrong bet level (THEM-SLOT-KTEK.md §8).
///
/// The recording is the whole input: a step's cells come from its <c>mx</c>, its monsters and their lives from <c>iCs</c>, and
/// Wukong's blows from <c>rFw</c>. Nothing is drawn here, so the rules are read against the vendor's own arithmetic — the ways
/// it paid (<c>pl</c>), the cells it destroyed (<c>tw</c>), the lives it left (<c>hPs</c>), the free spins it awarded
/// (<c>fg</c>, <c>fta</c>) and the pool it popped (<c>jp</c>, <c>jpAmt</c>, <c>wPs</c>).
/// </summary>
public sealed class NgoKhongFramesTests
{
    private const string Sha256 = "59acf43bb1803e69e502b8dd7dbd2ff675d2e4f1bce694a100162dfd8c664e52";
    private const string UserId = "user167";

    private static readonly NgoKhongFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9831.json"));

    /// <summary>The recording: one session, the frames the server pushed in order. Its outer list is the tutorial file's own.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9831"]!["data"]!.AsObject())];

    /// <summary>Keys no live step sends: the trial's (Cc30SlotWire) and the tutorial's.</summary>
    private static readonly HashSet<string> NotSent =
        new(StringComparer.Ordinal) { "isTrialMode", "wallet", "trialJpl", "bt", "rt", "isFinishedTutorial" };

    private static readonly CoinBet Bet = NgoKhongGame.Ladder.Of("50")!.Value;

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(43, Recorded.Length);
        Assert.All(Recorded, frame => Assert.Equal("50", frame["bId"]!.GetValue<string>()));
        Assert.Equal(10_000, Bet.TotalBet);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var paid = Recorded[0];

        var step = NgoKhongGame.Opened(Bet, Board(paid, 0), OutcomeSource.Drawn);
        var session = NgoKhongGame.Read(step.State);
        var sessionWon = step.Won;
        AssertStep(paid, step, PlayCommand.NormalSpin, publicId, sessionWon, 0, 0, "v 1");

        for (var at = 1; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var sub = frame["ss"]!.GetValue<int>();
            var board = Board(frame, session.BossHp);
            step = sub == 2
                ? NgoKhongGame.FreeSpun(session, board, board.Boss)
                : NgoKhongGame.Respun(session, board, board.Boss);
            session = NgoKhongGame.Read(step.State);
            var pool = frame["jpAmt"]?.GetValue<long>() ?? 0;
            var boost = step.Pop?.Boost ?? 0;
            sessionWon = checked(sessionWon + step.Won + pool + boost);
            AssertStep(frame, step, sub == 2 ? PlayCommand.FreeSpin : PlayCommand.Respin, publicId, sessionWon, pool, boost, $"v {at + 1}");
        }

        Assert.Equal(NgoKhongPhase.Finished, session.Phase);
        Assert.Equal(6, session.Killed.Count);
        Assert.True(session.ErlangKilled);
        Assert.True(session.Popped);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the key the comparison above leaves out: every <c>trialJpl</c> of the
    /// recording names ELEVEN pools, <c>9831_1_GRAND</c> … <c>9831_b_GRAND</c> — a key a bet level, lower-case "a" and "b", the
    /// tier upper-case. Our <see cref="ICc30SlotFrames.PoolKeyOf"/> must write each of the eleven the same way, or the client
    /// reads nothing and the game's jackpot label stays at 0 (what The Witcher's levelled keys did, 2026-12-27).
    ///
    /// The amounts say the seed again: 20,000 coins of the level (Config9831.js DEFAULT_TRIAL_JACKPOT, the same eleven numbers),
    /// and the pool of the bet actually staked carries the 1 % of each spin — 4,000,100 until it pops at v38, 4,000,000 after.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_key_a_bet_level_and_our_keys_are_those()
    {
        var keys = Recorded
            .Select(frame => frame["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList())
            .ToList();
        Assert.All(keys, line => Assert.Equal(11, line.Count));
        Assert.Equal(
            ["9831_1_GRAND", "9831_2_GRAND", "9831_3_GRAND", "9831_4_GRAND", "9831_5_GRAND", "9831_6_GRAND", "9831_7_GRAND",
             "9831_8_GRAND", "9831_9_GRAND", "9831_a_GRAND", "9831_b_GRAND"],
            keys[0]);

        var ours = NgoKhongGame.Ladder.All
            .Select(bet => ((ICc30SlotFrames)Frames).PoolKeyOf(bet.BetLevel, JackpotTier.Grand))
            .ToList();
        Assert.Equal(keys[0], ours);

        // The seeds the client starts its trial from are the pools this version declares, level for level.
        var seeds = Recorded[0]["trialJpl"]!.AsArray()
            .Select(entry => long.Parse(entry!.GetValue<string>().Split(';')[1], CultureInfo.InvariantCulture))
            .ToList();
        var declared = NgoKhongGame.Ladder.All.Select(bet => NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet)).ToList();
        Assert.Equal(declared.Count, seeds.Count);
        for (var level = 0; level < seeds.Count; level++)
        {
            // Level 5 is the bet this session stakes: its pool already holds the 1 % of one spin.
            var fed = level == 4 ? 100 : 0;
            Assert.Equal(declared[level] + fed, seeds[level]);
        }

        // It pops at v38 and the file shows the pool back at its seed.
        var popped = Recorded.Single(frame => frame.ContainsKey("jp"));
        Assert.Equal("9831_5_GRAND;4000100.0", popped["jp"]!.AsArray()[0]!.GetValue<string>());
        Assert.Equal(4_000_100, popped["jpAmt"]!.GetValue<long>());
        Assert.Equal(8_000_000, popped["wPs"]!.GetValue<long>());
        Assert.Equal("9831_5_GRAND;4000000", popped["trialJpl"]!.AsArray()[4]!.GetValue<string>());
    }

    /// <summary>The join's extendData: the eleven bet levels and the big-win thresholds the client reads unguarded.</summary>
    [Fact]
    public void The_join_tells_the_eleven_bets_and_the_big_win_thresholds()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal(
            "1;1000,2;2000,3;3000,4;5000,5;10000,6;20000,7;30000,8;50000,9;100000,a;500000,b;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal("bw:20;50;80", extend["ed"]!.GetValue<string>());
    }

    /// <summary>A step rides flat: this client has USE_SHORT_PARAM, so the frame is the step itself and not a nest.</summary>
    [Fact]
    public void The_version_speaks_the_short_dialect()
    {
        Assert.Equal(Cc30SlotDialect.Short, ((ICc30SlotFrames)Frames).Dialect);
        Assert.Equal("9831_", ((ICc30SlotFrames)Frames).PoolPrefix);
    }

    /// <summary>
    /// 🔴 A paid spin that wins the free game AND gives Wukong something to destroy falls first, and the free game opens on the last fall:
    /// the client leaves a frame with <c>tw</c> for the respin and reads <c>fg</c> out of the frame that ends the paid spin, and out of no
    /// other (K/T578/MainGameWriter9831.js:164-245; DataStore9831.js:135 keeps nothing of the frame before). The recording holds no such
    /// spin, and without the second <c>fg</c> the client gives its spin button back while the session waits for a free spin — what 622 did
    /// on 28/12. So: every such spin, however many falls it takes, ends on a frame that announces what its Scatters won.
    /// </summary>
    [Fact]
    public void The_free_game_is_announced_by_the_step_that_ends_the_paid_spin_however_many_falls_it_took()
    {
        var random = new SeededRandom(NgoKhongGame.Gid, 1, new DateOnly(2026, 12, 28), 0);
        var game = new NgoKhongGame();
        var levers = new Cc30SlotLevers(new Cc30SlotOrder(NgoKhongOrders.FreeGame, null), 0);
        var publicId = Guid.Parse("00000000-0000-0000-0000-000000009831");
        var fell = 0;
        for (var spin = 0; spin < 2_000; spin++)
        {
            var step = game.Spin(Bet, levers, random);
            var command = PlayCommand.NormalSpin;
            var frames = new List<JsonObject>();
            while (true)
            {
                frames.Add(Frames.Step(Played(publicId, frames.Count + 1, command, step), UserId));
                if (step.Next != PlayCommand.Respin)
                {
                    break;
                }

                command = PlayCommand.Respin;
                step = game.Advance(step.State, command, 0, random)!;
            }

            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            fell += frames.Count > 1 ? 1 : 0;
            var won = frames[0]["fg"]!.GetValue<int>();
            var last = frames[^1];
            Assert.Null(last["rRe"]);
            Assert.Equal((won, won, won), (last["fg"]!.GetValue<int>(), last["fRe"]!.GetValue<int>(), last["fta"]!.GetValue<int>()));

            // The falls between the two say nothing.
            Assert.All(frames.Skip(1).SkipLast(1), between => Assert.Null(between["fg"]));

            // And the free game announces what its own steps award and nothing else: three on a kill, on the step that killed.
            var free = game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
            Assert.Equal(
                NgoKhongGame.ReadShown(free.Shown).FreeAwarded,
                Frames.Step(Played(publicId, frames.Count + 1, PlayCommand.FreeSpin, free), UserId)["fg"]?.GetValue<int>() ?? 0);
        }

        // The case itself was seen, many times over: a run of spins that never fell would prove nothing.
        Assert.InRange(fell, 20, 2_000);
    }

    private static Cc30SlotPlayed Played(Guid publicId, int version, PlayCommand command, Cc30SlotStep step) =>
        new(
            1,
            publicId,
            NgoKhongGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            version,
            "c",
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            0,
            0,
            step.Won,
            false);

    /// <summary>An open session resumed, from the step the recording stopped the free game at: its grid and what it owes.</summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_grid_its_free_spins_left_and_its_respins_owed()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var step = NgoKhongGame.Opened(Bet, Board(Recorded[0], 0), OutcomeSource.Drawn);
        var session = NgoKhongGame.Read(step.State);
        step = NgoKhongGame.FreeSpun(session, Board(Recorded[1], 3), Board(Recorded[1], 3).Boss);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, Bet.BetLevel, Bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[1]["fRe"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>());
        Assert.Equal(Recorded[1]["fta"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>());
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
        Assert.Null(resumed["cId"]);
    }

    /// <summary>
    /// The history's detail of a session: its summary, the list its scroll shows, and the steps themselves. 🔴 Three things the real
    /// client found (e2e/genb-ngokhong-flow.mjs, 27/12): <c>matrixFormat</c> was built by repeating ONE JsonNode five times, which the
    /// array's constructor refuses ("The node already has a parent"), so every call threw and the detail answered 503; the step carried
    /// no <c>result.metaDataDetail</c>, which this client reads on every step with no check (TypeError, an empty page); and a respin
    /// was named "free", which would list a free game of five as eight rows instead of folding the respins into their spin.
    /// </summary>
    [Fact]
    public void The_detail_of_a_session_answers_with_the_grids_shape()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var step = NgoKhongGame.Opened(Bet, Board(Recorded[0], 0), OutcomeSource.Drawn);
        var played = new Cc30SlotPlayed(
            1,
            publicId,
            NgoKhongGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            1,
            Recorded[0]["cId"]!.GetValue<string>(),
            PlayCommand.NormalSpin,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            0,
            0,
            step.Won,
            false);
        // The same board played again as a RESPIN: what Wukong's blow left, the step the client must not list as a row of its own.
        var respin = played with { Version = 2, Command = PlayCommand.Respin };
        var record = new Cc30SessionRecord(publicId, NgoKhongGame.Gid, Bet.TotalBet, step.Won, true, [played, respin]);

        var summary = Frames.HistorySummary(record);
        Assert.Equal((Bet.TotalBet, Bet.Coin), (summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));
        Assert.Equal(
            ["0:normal:0:0:0:0", "1:respin:0:0:0:0"],
            Frames.HistoryScroll(record).Select(entry => entry!.GetValue<string>()));

        var item = Frames.HistoryStep(record, 0, UserId);
        Assert.NotNull(item);
        Assert.Equal(("normal", Bet.Coin, Bet.TotalBet),
            (item["mode"]!.GetValue<string>(), item["betDenom"]!.GetValue<long>(), item["totalBetAmount"]!.GetValue<long>()));
        Assert.Equal(NgoKhongSymbols.Cells, item["matrixResult"]!.AsArray().Count);
        Assert.Equal("respin", Frames.HistoryStep(record, 1, UserId)!["mode"]!.GetValue<string>());

        // result.metaDataDetail on EVERY step - the client reads wPs out of it before it looks at anything else, so the object has to
        // be there even where the board holds nothing to say (this recorded step has no monster on it, hence no iCs inside).
        Assert.NotNull(item["result"]!["metaDataDetail"]!.AsObject());
        Assert.NotNull(Frames.HistoryStep(record, 1, UserId)!["result"]!["metaDataDetail"]);

        // The ways it paid ride as a LIST, which the client turns into highlights; a string would break convertPayLineAllWays.
        Assert.IsType<JsonArray>(item["paylines"]);

        // [4,4,4,4,4]: five reels, each four rows high (Config9831.js:120 TABLE_FORMAT).
        Assert.Equal(
            Enumerable.Repeat(NgoKhongSymbols.Rows, NgoKhongSymbols.Reels),
            item["matrixFormat"]!.AsArray().Select(rows => rows!.GetValue<int>()));

        // And again: a shape cached as nodes would throw the second time even if it survived the first.
        Assert.NotNull(Frames.HistoryStep(record, 0, UserId));
    }

    // The board a recorded step shows: its cells, the monsters standing on it with their lives and credits, and Wukong's blows.
    private static NgoKhongBoard Board(JsonObject frame, int carriedBossHp)
    {
        var cells = Cells(frame);
        var credits = new Dictionary<int, long>();
        var bossHp = 0;
        foreach (var entry in frame["iCs"]?.AsArray() ?? [])
        {
            var parts = entry!.GetValue<string>().Split(':');
            var at = int.Parse(parts[0], CultureInfo.InvariantCulture);
            var hp = int.Parse(parts[1], CultureInfo.InvariantCulture);
            var money = (long)double.Parse(parts[2], CultureInfo.InvariantCulture);
            if (NgoKhongSymbols.IsBoss(cells[at]))
            {
                bossHp = hp;
            }
            else
            {
                credits[at] = money / Bet.Coin;
            }
        }

        // A board whose boss is not in its own iCs is one the step carried: its lives are the session's.
        if (bossHp == 0 && Array.Exists(cells, cell => NgoKhongSymbols.IsBoss(cell)))
        {
            bossHp = carriedBossHp > 0 ? carriedBossHp : NgoKhongReels.BossHp;
        }

        var strikes = new List<NgoKhongStrike>();
        var lands = Lands(frame, cells, bossHp);
        foreach (var entry in frame["rFw"]?.AsArray() ?? [])
        {
            var parts = entry!.GetValue<string>().Split(':');
            strikes.Add(new NgoKhongStrike(
                int.Parse(parts[0], CultureInfo.InvariantCulture),
                int.Parse(parts[1], CultureInfo.InvariantCulture),
                lands));
        }

        return NgoKhongBoard.Read(cells, credits, strikes, bossHp);
    }

    // Whether Wukong's blow took anything, read off the recording: it did when the boss is among the cells destroyed, or when
    // the lives it has left are fewer than the lives it began with. A board with no boss has nothing to miss.
    private static bool Lands(JsonObject frame, short[] cells, int bossHp)
    {
        if (bossHp == 0)
        {
            return true;
        }

        var bossAt = Array.FindIndex(cells, cell => NgoKhongSymbols.IsBoss(cell));
        foreach (var gone in frame["tw"]?.AsArray() ?? [])
        {
            if (gone!.GetValue<int>() == bossAt)
            {
                return true;
            }
        }

        foreach (var entry in frame["hPs"]?.AsArray() ?? [])
        {
            var parts = entry!.GetValue<string>().Split(':');
            if (int.Parse(parts[0], CultureInfo.InvariantCulture) == bossAt)
            {
                return int.Parse(parts[1], CultureInfo.InvariantCulture) < bossHp;
            }
        }

        return false;
    }

    private static short[] Cells(JsonObject frame) =>
        [.. frame["mx"]!.AsArray().Select(cell => NgoKhongSymbols.Of(cell!.GetValue<string>()))];

    private static void AssertStep(
        JsonObject recorded, Cc30SlotStep step, PlayCommand command, Guid publicId, long sessionWon, long pool, long boost, string where)
    {
        var played = new Cc30SlotPlayed(
            1,
            publicId,
            NgoKhongGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            recorded["v"]!.GetValue<int>(),
            recorded["cId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            pool,
            boost,
            sessionWon,
            recorded["isF"]!.GetValue<string>() == "T");
        AssertFramed(recorded, Frames.Step(played, UserId), where);
    }

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        foreach (var key in expected)
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key is "pl" or "tw" or "iCs" or "rFw" or "hPs"
                ? Unordered(want).SequenceEqual(Unordered(got))
                : JsonNode.DeepEquals(want, got);
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    /// <summary>
    /// A step's lists of cells, read as sets: the vendor's server writes each in an order of its own that nothing on the board
    /// explains, and the client never reads the order back.
    ///
    /// For tw the recording contradicts itself four times over: v 5 lists two Tiểu Yêu of one kind cheapest first and v 24
    /// lists them dearest first; v 35 climbs C1, C1, C2, C3 while v 6 and v 28 fall C3 → C1; v 7 and v 19 put the Yêu Vương
    /// last where v 11 and v 38 put it first. The client's own 9831 payline component takes wonSymbols and never reads it
    /// again (T581/SlotTablePayline9831.js:80), and its free-game director asks only whether the list is non-empty
    /// (T578/FreeGameDirector9831.js:27), so the order is the vendor's bookkeeping, not a contract. We send cells in order.
    /// </summary>
    private static List<string> Unordered(JsonNode node) =>
        [.. node.AsArray().Select(line => line!.ToJsonString()).Order(StringComparer.Ordinal)];
}
