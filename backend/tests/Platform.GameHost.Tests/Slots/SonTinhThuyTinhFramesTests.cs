using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.SonTinhThuyTinh;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md §5): the three sessions the vendor's server played for Sơn Tinh
/// Thuỷ Tinh's tutorial (ktek_slot_9999/_frompack/TutorialData9999b.json, copied byte for byte and the same file in both portals),
/// played again through <see cref="SonTinhThuyTinhGame"/> from their recorded grids and framed by
/// <see cref="SonTinhThuyTinhFrames"/> — which must write every key that server wrote, with the same value, and no other, save:
/// the trial's own keys (<c>isTrialMode</c>, <c>wallet</c>, <c>trialJpl</c>, <c>trialJplWin</c>), the trial's clock (<c>rt</c>:
/// the family's own seat adds it to a trial step alone) and the tutorial's (<c>isJackpotTutorial</c>,
/// <c>isFinishedTutorial</c>). <c>isTrialMode</c> is checked for itself: false on every live frame. The pool keys the recording
/// carries in <c>trialJpl</c> are read on their own below — leaving them unread is what hid the Witcher's one key until a browser
/// run found it.
/// </summary>
public sealed class SonTinhThuyTinhFramesTests
{
    private const string Sha256 = "1f82c2c219d9d74efcc26c21af41bf0a7a7c835e1d729ab883fbbc4ecc8d15da";
    private const string UserId = "game_user2";   // the recording's own player: a frame carries it back

    private static readonly SonTinhThuyTinhFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9999b.json"));

    /// <summary>The recording: three sessions, each a list of the frames the server pushed, each under the service and a <c>data</c>.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9999"]!["data"]!.AsObject()).ToArray())];

    /// <summary>The keys no live step sends: the trial's, its clock, and the tutorial's.</summary>
    private static readonly HashSet<string> NotSent =
        new(StringComparer.Ordinal) { "wallet", "trialJpl", "trialJplWin", "rt", "isJackpotTutorial", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 4, 6], Recorded.Select(session => session.Length));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it(int at)
    {
        var recorded = Recorded[at];
        var paid = recorded[0];
        var bet = BetOf(paid);
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var spin = SonTinhThuyTinhSpin.Read(Grid(paid, "matrix"));
        var step = SonTinhThuyTinhGame.Opened(bet, spin, spin.OpensMiniGame ? Chests : [], OutcomeSource.Drawn);
        var won = Framed(paid, step, publicId, bet, PlayCommand.NormalSpin, 0, $"session {at} v 1");

        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var held = SonTinhThuyTinhGame.Read(step.State);
            var result = frame["lastEvent"]!.AsObject();
            PlayCommand command;
            if (result["miniGameResult"] is not null)
            {
                command = PlayCommand.MiniGame;
                step = SonTinhThuyTinhGame.Picked(held, Opened(recorded[version - 1], frame))
                    ?? throw new InvalidOperationException($"session {at} v {version + 1}: the recorded chest is no chest of this board.");
            }
            else
            {
                command = PlayCommand.FreeSpin;
                var free = SonTinhThuyTinhSpin.Read(Grid(result["freeSpinResult"]!.AsObject(), "matrix"));
                step = SonTinhThuyTinhGame.FreeSpun(held, free, free.OpensMiniGame ? Chests : []);
            }

            won = Framed(frame, step, publicId, bet, command, won, $"session {at} v {version + 1}");
        }

        Assert.Equal(recorded[^1]["isFinished"]!.GetValue<bool>(), step.Next is null);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the key the comparison above leaves out: every frame's <c>trialJpl</c>
    /// holds SIX entries, "STTT_JACKPOT_&lt;coin&gt;;&lt;amount&gt;" — one a bet level, the level's COIN in the key and no tier after
    /// it. That is a pool at every bet level, keyed as <see cref="SonTinhThuyTinhFrames.PoolKeyOf"/> keys it, and it is what the
    /// client reads: Jackpot9999b.js:25 looks up jackpotData[String(currentBetData / 20)], the bet divided by its twenty lines.
    /// <para>
    /// The amounts say the seed and the feed again: 10,000 coins of the level, and 1 % of what a spin really staked — the level-5
    /// pool stood at 25,000,500 after one spin of 50,000 there, and the level-6 one went back to 250,000,000 = 10,000 × 25,000
    /// when it popped.
    /// </para>
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_key_a_bet_level_by_its_coin()
    {
        var keys = SonTinhThuyTinhGame.Ladder.All.Select(level => SonTinhThuyTinhFrames.KeyOf(level.BetLevel)).ToList();
        Assert.Equal(
            ["STTT_JACKPOT_25", "STTT_JACKPOT_50", "STTT_JACKPOT_250", "STTT_JACKPOT_500", "STTT_JACKPOT_2500", "STTT_JACKPOT_25000"],
            keys);

        var frames = Recorded.SelectMany(session => session).ToList();
        Assert.Equal(11, frames.Count);
        Assert.All(frames, frame => Assert.Equal(
            keys,
            frame["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList()));

        // The seed of each level is 10,000 of its coins, which is what every pool but the one the recording staked at still holds.
        Assert.Equal(
            [250_000L, 500_000L, 2_500_000L, 5_000_000L, 25_000_000L, 250_000_000L],
            SonTinhThuyTinhGame.Ladder.All.Select(level => 10_000 * level.Coin).ToList());
        Assert.Equal(
            ["250000", "500000", "2500000", "5000000", "25000500", "250000000"],
            Recorded[0][0]["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[1]).ToList());

        // The one pool that moved: level 5 stood at its seed plus 1 % of the 50,000 that session staked there.
        Assert.Equal(25_000_000 + (50_000 / 100), 25_000_500);

        // The pop: the level-6 pool paid what the frame's jackpot says and went back to its seed. The recording names every pool in
        // trialJplWin and the popped amount in its own entry; the family sends that entry alone, which the client folds into the
        // list by its key (T309/TutorialMgr.js:525-530 getLatestJackpot) — the same numbers either way.
        var popped = Recorded[2][^1];
        Assert.Equal(
            "STTT_JACKPOT_25000;250010000",
            popped["trialJplWin"]!.AsArray().Select(entry => entry!.GetValue<string>()).Last());
        Assert.Equal(250_010_000L, popped["jackpot"]!.GetValue<long>());
        Assert.EndsWith(";250000000", popped["trialJpl"]!.AsArray()[5]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>The join's extendData: the six bet levels as the totals a spin costs, keyed 1 to 6, and no carry.</summary>
    [Fact]
    public void The_join_tells_the_six_bets_keyed_one_to_six_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string>()));
        Assert.Equal(["mBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;500,2;1000,3;5000,4;10000,5;50000,6;500000", extend["mBet"]!.GetValue<string>());
    }

    /// <summary>
    /// An open session resumed: the keys the client's own resume reads (MainGameWriter9999b.js:21-35), and a <c>lastEvent</c>
    /// beside them. 🔴 The resume goes through the family's writer first (T310/Writer.js:10-15 calls <c>formatData</c>), which
    /// reads <c>lastEvent</c> and sorts on <c>miniGameResult</c> / <c>freeSpinResult</c> / <c>normalSpinResult</c>
    /// (DataStore9999b.js:42-68) and throws when the frame carries none. This session stands on a free spin, so the event is its
    /// <c>freeSpinResult</c> with the free grid — never the paid one, and never <c>freeSpin</c>, which would re-open the
    /// cutscene. Taken from the recording's third session, after its second free spin.
    /// </summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_paid_grid_its_free_spins_and_its_last_free_grid()
    {
        var recorded = Recorded[2];
        var bet = BetOf(recorded[0]);
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var step = SonTinhThuyTinhGame.Opened(bet, SonTinhThuyTinhSpin.Read(Grid(recorded[0], "matrix")), [], OutcomeSource.Drawn);
        var free = SonTinhThuyTinhSpin.Read(Grid(recorded[1]["lastEvent"]!["freeSpinResult"]!.AsObject(), "matrix"));
        step = SonTinhThuyTinhGame.FreeSpun(SonTinhThuyTinhGame.Read(step.State), free, []);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, 3_500_000),
            UserId);

        Assert.Equal(
            ["betLines", "betValuePerLine", "freeSpinCount", "freeSpinRemain", "id", "isFinished", "isTrialMode", "lastEvent",
             "matrix", "matrixFreeSpin", "serviceId", "stateType", "userId", "version", "winAmount"],
            resumed.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(recorded[1]["matrix"]!.ToJsonString(), resumed["matrix"]!.ToJsonString());
        Assert.Equal(recorded[1]["matrixFreeSpin"]!.ToJsonString(), resumed["matrixFreeSpin"]!.ToJsonString());
        Assert.Equal((5, 4), (resumed["freeSpinCount"]!.GetValue<int>(), resumed["freeSpinRemain"]!.GetValue<int>()));
        Assert.Equal(recorded[1]["winAmount"]!.GetValue<long>(), resumed["winAmount"]!.GetValue<long>());
        Assert.Equal(25_000L, resumed["betValuePerLine"]!.GetValue<long>());
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.False(resumed["isTrialMode"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The event of the spin the session stands on: the free grid, no freeSpin of its own, and no miniGame while no chest waits.
        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["freeSpinResult"], last.Select(entry => entry.Key));
        var onFree = last["freeSpinResult"]!.AsObject();
        Assert.Equal(resumed["matrixFreeSpin"]!.ToJsonString(), onFree["matrix"]!.ToJsonString());
        Assert.Null(onFree["freeSpin"]);
        Assert.Null(onFree["miniGame"]);
    }

    /// <summary>
    /// 🔴 A session left mid mini game resumes on the spin that OPENED the chests, with <c>miniGame</c> on it: that is the flag
    /// the free game's own resume reads to go back into them (FreeGameWriter9999b.js:10-30). Never <c>miniGameResult</c>, which
    /// would leave <c>lastEvent.matrix</c> undefined for the main writer (MainGameWriter9999b.js:559). The chests the player has
    /// not opened stay out of the frame, as everywhere else.
    /// </summary>
    [Fact]
    public void A_session_left_mid_mini_game_resumes_on_the_spin_that_opened_the_chests()
    {
        var recorded = Recorded[1];
        var bet = BetOf(recorded[0]);
        var opening = SonTinhThuyTinhSpin.Read(Grid(recorded[0], "matrix"));
        var step = SonTinhThuyTinhGame.Opened(bet, opening, Chests, OutcomeSource.Drawn);
        var state = SonTinhThuyTinhGame.Read(step.State);
        Assert.Equal(SonTinhThuyTinhPhase.MiniGame, state.Session.Phase);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, step.State, 0),
            UserId);

        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["normalSpinResult"], last.Select(entry => entry.Key));
        var onPaid = last["normalSpinResult"]!.AsObject();
        Assert.Equal(resumed["matrix"]!.ToJsonString(), onPaid["matrix"]!.ToJsonString());
        Assert.Equal(1, onPaid["miniGame"]!.GetValue<int>());
        Assert.Null(onPaid["miniGameResult"]);
        Assert.Equal(SonTinhThuyTinhMiniGame.Picks, resumed["miniGameRemain"]!.GetValue<int>());
        // Fifteen chests, every one of them still shut: not one holds a number a player has not opened.
        Assert.Equal(
            Enumerable.Repeat(0, SonTinhThuyTinhMiniGame.Boxes).ToList(),
            resumed["miniGameMatrix"]!.AsArray().Select(cell => cell!.GetValue<int>()).ToList());
    }

    /// <summary>
    /// 🔴 The history sends the grid the OTHER way round: <c>matrixResult</c> column-major, as the rules hold it, while the live
    /// <c>matrix</c> is row-major (T328/SlotTableHistory.js:60-72 walks reel by reel; utils.js:533-541 reads the live one
    /// <c>reel + 5 × row</c>). The recording's third session, whose paid grid is not symmetric, tells the two apart.
    /// </summary>
    [Fact]
    public void The_historys_grid_is_column_major_where_the_live_frame_is_row_major()
    {
        var paid = Recorded[2][0];
        var bet = BetOf(paid);
        var spin = SonTinhThuyTinhSpin.Read(Grid(paid, "matrix"));
        var step = SonTinhThuyTinhGame.Opened(bet, spin, [], OutcomeSource.Drawn);
        var played = Played(Guid.NewGuid(), 1, "c", bet, PlayCommand.NormalSpin, step, 1_000_000, 0, finished: false);
        var detail = Frames.HistoryStep(new Cc30SessionRecord(Guid.NewGuid(), SonTinhThuyTinhGame.Gid, bet.TotalBet, 1_000_000, false, [played]), 0, UserId)!;

        Assert.Equal(Cells, paid["matrix"]!.AsArray().Count);
        Assert.NotEqual(paid["matrix"]!.ToJsonString(), detail["matrixResult"]!.ToJsonString());

        // Reel 0 is the first three of the history's grid, and the first column of the live one.
        Assert.Equal(
            [paid["matrix"]![0]!.GetValue<string>(), paid["matrix"]![5]!.GetValue<string>(), paid["matrix"]![10]!.GetValue<string>()],
            detail["matrixResult"]!.AsArray().Take(Rows).Select(cell => cell!.GetValue<string>()).ToList());
        Assert.Equal("normal", detail["mode"]!.GetValue<string>());
        Assert.Equal(20, detail["bettingLines"]!.GetValue<int>());
        Assert.Equal(bet.Coin, detail["betDenom"]!.GetValue<long>());
        Assert.Equal(SonTinhThuyTinhSymbols.Lines, ((ICc30SlotFrames)Frames).BettingLines!.GetValue<int>());
    }

    /// <summary>
    /// 🔴 A chest the player never opened is in no frame, no resume and no history row: the step holds the opened ones alone, and
    /// the client makes the rest up itself when it shows them (TableMiniGame9999b.js:53-78, Math.random). The recording's second
    /// session, whose board the test lays with three different values.
    /// </summary>
    [Fact]
    public void No_frame_of_a_mini_game_holds_a_chest_the_player_has_not_opened()
    {
        // A board of three different values, so that a value leaking out could not be mistaken for the one opened.
        int[] board = [100, 400, 200, 400, 200, 400, 200, 200, 100, 100, 100, 100, 100, 100, 100];
        var paid = Recorded[1][0];
        var bet = BetOf(paid);
        var step = SonTinhThuyTinhGame.Opened(bet, SonTinhThuyTinhSpin.Read(Grid(paid, "matrix")), board, OutcomeSource.Drawn);
        var opened = Frames.Step(Played(Guid.NewGuid(), 1, "c", bet, PlayCommand.NormalSpin, step, 0, 0, finished: false), UserId);
        Assert.Equal(new JsonArray([.. new int[15].Select(value => (JsonNode)value)]).ToJsonString(), opened["miniGameMatrix"]!.ToJsonString());

        step = SonTinhThuyTinhGame.Picked(SonTinhThuyTinhGame.Read(step.State), 1)!;
        var picked = Frames.Step(Played(Guid.NewGuid(), 2, "c", bet, PlayCommand.MiniGame, step, step.Won, 0, finished: false), UserId);
        Assert.Equal("[0,400,0,0,0,0,0,0,0,0,0,0,0,0,0]", picked["miniGameMatrix"]!.ToJsonString());
        Assert.Equal(400, picked["lastEvent"]!["miniGameResult"]!.GetValue<int>());

        // Every other value of the board is in none of the three places a chest can be read: the frame, the step the store keeps,
        // and the history's detail. Each holds the one chest opened and fourteen zeros.
        var record = new Cc30SessionRecord(Guid.NewGuid(), SonTinhThuyTinhGame.Gid, bet.TotalBet, step.Won, false,
            [Played(Guid.NewGuid(), 2, "c", bet, PlayCommand.MiniGame, step, step.Won, 0, finished: false)]);
        int[] onlyOpened = [0, 400, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(onlyOpened, picked["miniGameMatrix"]!.AsArray().Select(value => value!.GetValue<int>()).ToArray());
        Assert.Equal(onlyOpened, SonTinhThuyTinhGame.ReadShown(step.Shown).After.Revealed);
        Assert.Equal(
            onlyOpened,
            Frames.HistoryStep(record, 0, UserId)!["matrixResult"]!.AsArray().Select(value => value!.GetValue<int>()).ToArray());

        // And the chests themselves are in the state the store never shows, whole.
        Assert.Equal(board, SonTinhThuyTinhGame.Read(step.State).Boxes);
    }

    /// <summary>The chests the recorded mini game is replayed with: 100 in the first eight, which is what its three picks paid.</summary>
    private static readonly int[] Chests = [.. SonTinhThuyTinhMiniGame.Values];

    /// <summary>Frames the step, holds it against the recording, and gives back what the session has paid after it.</summary>
    private static long Framed(JsonObject recorded, Cc30SlotStep step, Guid publicId, CoinBet bet, PlayCommand command, long before, string where)
    {
        var jackpot = recorded["jackpot"]?.GetValue<long>() ?? 0;
        Assert.Equal(jackpot > 0, step.Pop is not null);
        var won = checked(before + step.Won + jackpot);
        var played = Played(
            publicId,
            recorded["version"]!.GetValue<int>(),
            recorded["commandId"]!.GetValue<string>(),
            bet,
            command,
            step,
            won,
            jackpot,
            recorded["isFinished"]!.GetValue<bool>());
        AssertFramed(recorded, Frames.Step(played, UserId), where);
        return won;
    }

    private static Cc30SlotPlayed Played(
        Guid publicId, int version, string commandId, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon, bool finished) =>
        new(
            1,
            publicId,
            SonTinhThuyTinhGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            version,
            commandId,
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            finished);

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["userId"]!.GetValue<string>());
        Assert.False(ours["isTrialMode"]!.GetValue<bool>(), $"{where}: a live frame is no trial");
        foreach (var key in expected.Where(key => key != "isTrialMode"))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "payLines" => Lines(want).SequenceEqual(Lines(got)),
                "lastEvent" => Event(want, got),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    /// <summary>The step's own event: its keys and values, its pay lines in any order.</summary>
    private static bool Event(JsonNode want, JsonNode got)
    {
        var theirs = want.AsObject().Single(entry => entry.Key != "commandId");
        var mine = got.AsObject().Single(entry => entry.Key != "commandId");
        if (theirs.Key != mine.Key || !JsonNode.DeepEquals(want["commandId"], got["commandId"]))
        {
            return false;
        }

        if (theirs.Value is not JsonObject left)
        {
            return JsonNode.DeepEquals(theirs.Value, mine.Value);
        }

        var right = mine.Value!.AsObject();
        return left.Select(entry => entry.Key).Order(StringComparer.Ordinal).SequenceEqual(right.Select(entry => entry.Key).Order(StringComparer.Ordinal))
            && left.All(entry => entry.Key is "payLines" or "payLineJackPot"
                ? Lines(entry.Value!).SequenceEqual(Lines(right[entry.Key]!))
                : JsonNode.DeepEquals(entry.Value, right[entry.Key]));
    }

    private static IEnumerable<string> Lines(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>The bet a frame was staked at: the coin it names, at the one extra level this version has.</summary>
    private static CoinBet BetOf(JsonObject frame)
    {
        var coin = frame["betValuePerLine"]!.GetValue<long>();
        return SonTinhThuyTinhGame.Ladder.All.Single(bet => bet.Coin == coin);
    }

    /// <summary>The chest this frame opened that the one before it had not: the index in <c>miniGameMatrix</c> that turned non-zero.</summary>
    private static int Opened(JsonObject before, JsonObject after)
    {
        var was = before["miniGameMatrix"]!.AsArray();
        var now = after["miniGameMatrix"]!.AsArray();
        return Enumerable.Range(0, now.Count).Single(at => was[at]!.GetValue<int>() == 0 && now[at]!.GetValue<int>() != 0);
    }

    /// <summary>
    /// 🔴 A grid as the recording carries it — ROW-major, <c>row × 5 + reel</c> — turned into the column-major the rules hold.
    /// The one place in this test that turns it; the frames turn it back.
    /// </summary>
    private static short[] Grid(JsonObject frame, string key)
    {
        var wire = frame[key]!.AsArray();
        var cells = new short[Cells];
        for (var row = 0; row < Rows; row++)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                cells[(reel * Rows) + row] = SonTinhThuyTinhSymbols.Of(wire[(row * Reels) + reel]!.GetValue<string>());
            }
        }

        return cells;
    }
}
