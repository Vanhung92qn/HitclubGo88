using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.CungHyPhatTai;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.CungHyPhatTai;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md §4, §5): the free round the vendor's server played for Cung Hỷ Phát
/// Tài's tutorial (ktek_slot_9968/_frompack/TutorialData9968.json, the same file byte for byte in both portals — twelve steps: a
/// paid spin that opened ten free spins, the ten spins, and the turn of the wheel that popped a GRAND), played again through
/// <see cref="CungHyPhatTaiGame"/> from the recorded grids and bars and framed by <see cref="CungHyPhatTaiFrames"/> — which must
/// write every key that server wrote, with the same value, and no other.
/// <para>
/// Four keys are held apart, each for a reason of its own:
/// <list type="bullet">
/// <item>the trial's and the tutorial's (<c>wallet</c>, <c>trialJpl</c>, <c>trialJplWin</c>, <c>bt</c>, <c>rt</c>,
/// <c>isFinishedTutorial</c>): the family's own trial adds them and a live frame has none
/// (<see cref="Platform.GameHost.Games.Slots.Cc30.Cc30SlotTrial"/>).</item>
/// <item><c>betId</c>: the recording says "50", this server says "51". The extra level's key is the client's, not the server's,
/// and THIS client reads its own config (Config9968.js:123-130 EXTRA_BET_STEPS keyed from 1, DEFAULT_EXTRA_BET 1), so
/// MainGameWriter9968.js <c>makeScriptSpinClick</c> sends "&lt;level&gt;1". Checked for itself below.</item>
/// <item><c>nudge</c>: the recording feints a reel now and then (2) or slides it three cells (9); this server stops its reels
/// where it drew them and tells every reel 6, "do not move" (SlotReel9968.js:288-315). Checked for itself below.</item>
/// <item><c>jpInfo</c>: the old server printed the amount as Java prints a double, "1.0000025E9". The client reads it with
/// <c>Number()</c> (MiniGameWriter9968.js:22-26), so the two are one number; compared as numbers below.</item>
/// </list>
/// </para>
/// </summary>
public sealed class CungHyPhatTaiFramesTests
{
    private const string Sha256 = "e72b9d3f449ee18a25742e8c9f952aff5cacc6772230aa3a606aa361be027fe8";
    private const string UserId = "bot_user2000";   // the recording's own player: a frame carries it back

    private static readonly CungHyPhatTaiFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9968.json"));

    /// <summary>The recording: two sessions, each a list of the frames the server pushed, each under the service and a <c>data</c>.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9968"]!["data"]!.AsObject()).ToArray())];

    /// <summary>The keys no live step sends: the trial's, its clock, and the tutorial's.</summary>
    private static readonly HashSet<string> NotSent =
        new(StringComparer.Ordinal) { "wallet", "trialJpl", "trialJplWin", "bt", "rt", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 12], Recorded.Select(session => session.Length));
    }

    /// <summary>
    /// The whole free round, step by step: the paid spin whose Gong opened ten free spins, the ten spins — four of them taking
    /// credits off the bar, one of them at a multiplier of 4 — and the turn of the wheel that popped the GRAND of bet level 5.
    /// </summary>
    [Fact]
    public void The_recorded_free_round_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var recorded = Recorded[1];
        var paid = recorded[0];
        var bet = BetOf(paid);
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var opening = Spun(paid["lastEvent"]!["normalGameResult"]!.AsObject(), free: false);
        var step = CungHyPhatTaiGame.Opened(bet, opening, forced: null, OutcomeSource.Drawn);
        var won = Framed(paid, step, publicId, bet, PlayCommand.NormalSpin, 0, "v 1");

        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var held = CungHyPhatTaiGame.Read(step.State);
            var result = frame["lastEvent"]!.AsObject();
            PlayCommand command;
            if (result["bonusGameResult"] is not null)
            {
                command = PlayCommand.MiniGame;

                // The tier the recording's wheel stopped on, laid on as an operator's order would be: the rules draw one
                // otherwise, and a drawn tier is not the recording's.
                step = CungHyPhatTaiGame.Turned(held with { Forced = TierOf(result["bonusGameResult"]!["jpInfo"]!.GetValue<string>()) }, Nowhere);
            }
            else
            {
                command = PlayCommand.FreeSpin;
                step = CungHyPhatTaiGame.FreeSpun(held, Spun(result["freeGameResult"]!.AsObject(), free: true));
            }

            won = Framed(frame, step, publicId, bet, command, won, $"v {version + 1}");
        }

        Assert.Equal(recorded[^1]["isFinished"]!.GetValue<bool>(), step.Next is null);
        Assert.Equal(1_054_802_500L, won);
    }

    /// <summary>
    /// 🔴 <c>betId</c>: the one key of a live frame this server spells otherwise than the recording. The extra level's key comes
    /// from the CLIENT, which reads its own config and never the server's <c>eb</c> (T245/MoneyDataStore.js:11-37 takes
    /// <c>extraSteps</c> from <c>EXTRA_BET_STEPS</c>, Config9968.js:123-129, keyed 1 to 5), and Bet9968.js pins the extra bet to
    /// the value 1, whose key there is "1". So this client sends "51" where the vendor's old server wrote "50", and a frame must
    /// answer with what the client sent or its resume splits the bet back wrong (MainGameWriter9968.js:46-48).
    /// </summary>
    [Fact]
    public void The_bet_id_of_a_frame_is_the_one_this_client_sends_not_the_one_the_old_server_wrote()
    {
        var recorded = Recorded[1][0];
        Assert.Equal("50", recorded["betId"]!.GetValue<string>());

        var bet = BetOf(recorded);
        Assert.Equal((5, 1), (bet.BetLevel, bet.ExtraLevel));
        Assert.Equal("51", bet.Id);
        Assert.Equal(500_000L, bet.TotalBet);

        var step = CungHyPhatTaiGame.Opened(bet, Spun(recorded["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        var frame = Frames.Step(Played(Guid.NewGuid(), 1, "c", bet, PlayCommand.NormalSpin, step, 0, 0, finished: false), UserId);
        Assert.Equal("51", frame["betId"]!.GetValue<string>());
    }

    /// <summary>
    /// 🔴 Every reel is told nudge 6, "do not move": this server stops a reel where it drew it. The recording nudges for the eye
    /// (2 feints, 9 slides three cells, SlotReel9968.js:288-315), and those two steps are the only ones whose nudge is not all
    /// sixes — the grid they report is the grid they report either way.
    /// </summary>
    [Fact]
    public void Every_reel_is_told_to_stop_where_it_was_drawn()
    {
        var nudged = Recorded[1]
            .Select(frame => frame["lastEvent"]!.AsObject().Single(entry => entry.Key != "commandId").Value!["nudge"])
            .Where(nudge => nudge is not null && nudge.AsArray().Any(reel => reel!.GetValue<int>() != 6))
            .ToList();
        Assert.Equal(2, nudged.Count);

        var bet = BetOf(Recorded[1][0]);
        var step = CungHyPhatTaiGame.Opened(bet, Spun(Recorded[1][0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        var frame = Frames.Step(Played(Guid.NewGuid(), 1, "c", bet, PlayCommand.NormalSpin, step, 0, 0, finished: false), UserId);
        Assert.Equal("[6,6,6,6,6]", frame["lastEvent"]!["normalGameResult"]!["nudge"]!.ToJsonString());
    }

    /// <summary>
    /// 🔴 The one recorded bar that does not say "JP" over the two locked cells is the tutorial's first demo step, where the
    /// client has not unlocked them yet ("Bảng thưởng khi vào vòng quay miễn phí sẽ kích hoạt ở cột 2 và 4",
    /// TutorialText9968.json UN_LOCK_JACKPOT). All thirty-four other recorded bars hold "JP" there, and so does every bar this
    /// server draws (<see cref="CungHyPhatTaiBar.IsLocked"/>): the two cells are the jackpot, which only the free round reaches.
    /// </summary>
    [Fact]
    public void The_two_locked_cells_of_every_bar_this_server_sends_are_the_jackpot()
    {
        var bars = Recorded
            .SelectMany(session => session)
            .SelectMany(frame => new[] { frame["extend"]!["bRoll"], frame["extend"]!["nbRoll"] })
            .Select(bar => string.Join(',', bar!.AsArray().Select(cell => cell!.GetValue<string>())))
            .ToList();
        Assert.Equal(26, bars.Count);
        Assert.Equal(2, bars.Count(bar => bar == "FR,0,100,0,100"));
        Assert.All(
            bars.Where(bar => bar != "FR,0,100,0,100"),
            bar => Assert.Equal(["JP", "JP"], bar.Split(',').Where((_, at) => at is 1 or 3).ToArray()));

        var bet = BetOf(Recorded[1][0]);
        var step = CungHyPhatTaiGame.Opened(bet, Spun(Recorded[1][0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        var extend = Frames.Step(Played(Guid.NewGuid(), 1, "c", bet, PlayCommand.NormalSpin, step, 0, 0, finished: false), UserId)["extend"]!;
        Assert.Equal(["JP", "JP"], extend["nbRoll"]!.AsArray().Where((_, at) => at is 1 or 3).Select(cell => cell!.GetValue<string>()).ToArray());
    }

    /// <summary>The join's extendData: the six bet levels as the totals a spin costs, keyed 1 to 6, and nothing else.</summary>
    [Fact]
    public void The_join_tells_the_six_bets_keyed_one_to_six_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string>()));
        Assert.Equal(["mBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;1000,2;5000,3;25000,4;100000,5;500000,6;1000000", extend["mBet"]!.GetValue<string>());
    }

    /// <summary>
    /// A session left in the middle of its free round, resumed: the keys the client's own resume reads
    /// (MainGameWriter9968.js:20-293), and a <c>lastEvent</c> beside them. 🔴 The resume goes through the family's writer first
    /// (T310/Writer.js:10-15 calls <c>formatData</c>), which reads <c>lastEvent</c> and sorts on <c>bonusGameResult</c> /
    /// <c>freeGameResult</c> / <c>normalGameResult</c> (T310/DataStorev2.js:56-104) and throws when the frame carries none. This
    /// session stands on a free spin, so the event is its <c>freeGameResult</c> with the free grid — and never <c>fg</c>, which
    /// would open the cutscene a second time.
    /// </summary>
    [Fact]
    public void A_session_left_in_its_free_round_resumes_on_its_last_free_spin()
    {
        var recorded = Recorded[1];
        var bet = BetOf(recorded[0]);
        var step = CungHyPhatTaiGame.Opened(bet, Spun(recorded[0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        for (var version = 1; version <= 4; version++)
        {
            step = CungHyPhatTaiGame.FreeSpun(
                CungHyPhatTaiGame.Read(step.State),
                Spun(recorded[version]["lastEvent"]!["freeGameResult"]!.AsObject(), free: true));
        }

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 5, PlayCommand.FreeSpin, step.State, 32_250_000),
            UserId);

        Assert.Equal(
            ["betId", "extend", "freeGameMatrix", "freeGamePayLines", "freeGameRemain", "freeGameTableFormat", "freeGameTotal",
             "freeGameWinAmount", "id", "isFinished", "isTrialMode", "lastEvent", "normalGameMatrix", "normalGameTableFormat",
             "serviceId", "stateType", "userId", "version", "winAmount"],
            resumed.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(recorded[4]["normalGameMatrix"]!.ToJsonString(), resumed["normalGameMatrix"]!.ToJsonString());
        Assert.Equal(recorded[4]["freeGameMatrix"]!.ToJsonString(), resumed["freeGameMatrix"]!.ToJsonString());
        Assert.Equal((10, 6), (resumed["freeGameTotal"]!.GetValue<int>(), resumed["freeGameRemain"]!.GetValue<int>()));
        Assert.Equal(32_250_000L, resumed["winAmount"]!.GetValue<long>());
        Assert.Equal(32_250_000L, resumed["freeGameWinAmount"]!.GetValue<long>());
        Assert.Null(resumed["winJackpotAmount"]);
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The five fields of extend the resume reads, the paid bar frozen in nbRoll and the last free spin's in bRoll.
        var extend = resumed["extend"]!.AsObject();
        Assert.Equal(["bRoll", "crAmt", "fswf", "mul", "nbRoll", "nswf"], extend.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(recorded[4]["extend"]!["nbRoll"]!.ToJsonString(), extend["nbRoll"]!.ToJsonString());
        Assert.Equal(recorded[4]["extend"]!["bRoll"]!.ToJsonString(), extend["bRoll"]!.ToJsonString());
        Assert.Equal(recorded[4]["extend"]!["nswf"]!.ToJsonString(), extend["nswf"]!.ToJsonString());
        Assert.Equal(recorded[4]["extend"]!["fswf"]!.ToJsonString(), extend["fswf"]!.ToJsonString());
        Assert.Equal(4, extend["mul"]!.GetValue<int>());

        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["freeGameResult"], last.Select(entry => entry.Key));
        var onFree = last["freeGameResult"]!.AsObject();
        Assert.Equal(resumed["freeGameMatrix"]!.ToJsonString(), onFree["matrix"]!.ToJsonString());
        Assert.Null(onFree["fg"]);
        Assert.Null(onFree["bg"]);
        Assert.Null(onFree["feature"]);
    }

    /// <summary>
    /// 🔴 A session that owes the wheel resumes on its last FREE spin too — never on <c>bonusGameResult</c>, whose branch of
    /// <c>formatData</c> keeps the jackpot string alone and leaves <c>lastEvent.matrix</c> undefined for every reader after it.
    /// The frame says a wheel is owed in <c>bonusGameRemain</c>, which is what sends the client back into it
    /// (MainGameWriter9968.js:136-170 with FreeGameDirector9968.js:55-85).
    /// </summary>
    [Fact]
    public void A_session_that_owes_the_wheel_resumes_on_its_last_free_spin_and_says_the_wheel_is_owed()
    {
        var recorded = Recorded[1];
        var bet = BetOf(recorded[0]);
        var step = CungHyPhatTaiGame.Opened(bet, Spun(recorded[0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        for (var version = 1; version <= 10; version++)
        {
            step = CungHyPhatTaiGame.FreeSpun(
                CungHyPhatTaiGame.Read(step.State),
                Spun(recorded[version]["lastEvent"]!["freeGameResult"]!.AsObject(), free: true));
        }

        Assert.Equal(CungHyPhatTaiPhase.Wheel, CungHyPhatTaiGame.Read(step.State).Session.Phase);
        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 11, PlayCommand.MiniGame, step.State, 54_800_000),
            UserId);

        Assert.Equal(["freeGameResult"], resumed["lastEvent"]!.AsObject().Select(entry => entry.Key));
        Assert.Equal(recorded[10]["freeGameMatrix"]!.ToJsonString(), resumed["lastEvent"]!["freeGameResult"]!["matrix"]!.ToJsonString());
        Assert.Equal(1, resumed["bonusGameRemain"]!.GetValue<int>());
        Assert.Equal(1, resumed["bonusPlayRemain"]!.GetValue<int>());
        Assert.Equal(1, resumed["bonusGameTotal"]!.GetValue<int>());
        Assert.Null(resumed["freeGameRemain"]);
    }

    /// <summary>
    /// 🔴 The wheel is told only once the free round is OVER, however early the Gong locked it in. The recording cannot prove
    /// the order by itself — its own wheel is won on the LAST free spin — so this one wins it on the FIRST and reads every frame
    /// after it. The client is built on that order: MiniGameWriter9968.js:49-83 opens the wheel's board the moment a frame
    /// carries <c>bonusGameRemain</c> and from there asks for no more free spins; it sends <c>client-mini-game-request</c>, which
    /// the server refuses because what it owes is a free spin, and the round stands on a board that cannot turn. The play-through
    /// on the real client hit exactly that before this was put right (docs/NHAT-KY.md 2026-12-28).
    /// </summary>
    [Fact]
    public void A_wheel_won_early_in_the_free_round_is_not_told_until_the_round_is_over()
    {
        var recorded = Recorded[1];
        var bet = BetOf(recorded[0]);
        var step = CungHyPhatTaiGame.Opened(bet, Spun(recorded[0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);

        // The recording's wheel-winning free spin, played FIRST instead of tenth.
        step = CungHyPhatTaiGame.FreeSpun(CungHyPhatTaiGame.Read(step.State), Spun(recorded[10]["lastEvent"]!["freeGameResult"]!.AsObject(), free: true));
        var held = CungHyPhatTaiGame.Read(step.State).Session;
        Assert.Equal((CungHyPhatTaiPhase.FreeRound, 9, 1), (held.Phase, held.FreeLeft, held.WheelsLeft));

        var publicId = Guid.NewGuid();
        var onWire = Frames.Step(Played(publicId, 2, "11111111111111111111111111111111", bet, PlayCommand.FreeSpin, step, step.Won, 0, finished: false), UserId);
        var resumed = Frames.Resume(
            new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won),
            UserId);
        foreach (var frame in new[] { onWire, resumed })
        {
            Assert.Equal(9, frame["freeGameRemain"]!.GetValue<int>());
            Assert.Null(frame["bonusGameRemain"]);
            Assert.Null(frame["bonusPlayRemain"]);
            Assert.Null(frame["bonusGameTotal"]);
        }

        // 🔴 And no bg on the spin that won it either: S/T531/FreeGameWriter9968.js:255-288 reads bg alone to push
        // _newGameMode "bonusGame", so bg mid-round takes the client out of the free spins just as surely. feature stays - that
        // Gong did collect the jackpot cell, and the animation is its own.
        var won = onWire["lastEvent"]!["freeGameResult"]!.AsObject();
        Assert.Null(won["bg"]);
        Assert.Equal(1, won["feature"]!.GetValue<int>());
        Assert.Null(resumed["lastEvent"]!["freeGameResult"]!["bg"]);

        // The nine spins the round still owes; then the three keys arrive together, on the step that has no freeGameRemain left.
        for (var version = 1; version <= 9; version++)
        {
            step = CungHyPhatTaiGame.FreeSpun(
                CungHyPhatTaiGame.Read(step.State),
                Spun(recorded[version]["lastEvent"]!["freeGameResult"]!.AsObject(), free: true));
        }

        Assert.Equal(CungHyPhatTaiPhase.Wheel, CungHyPhatTaiGame.Read(step.State).Session.Phase);
        var over = Frames.Step(Played(publicId, 11, "22222222222222222222222222222222", bet, PlayCommand.FreeSpin, step, step.Won, 0, finished: false), UserId);
        Assert.Null(over["freeGameRemain"]);
        Assert.Equal(
            (1, 1, 1),
            (over["bonusGameRemain"]!.GetValue<int>(), over["bonusPlayRemain"]!.GetValue<int>(), over["bonusGameTotal"]!.GetValue<int>()));

        // The wheel the SESSION owes, told on the step the round ran out on, though that spin's own Gong won nothing: nine spins
        // earlier is where it was locked, and this key is the only thing that opens the board.
        var ending = over["lastEvent"]!["freeGameResult"]!.AsObject();
        Assert.Equal(1, ending["bg"]!.GetValue<int>());
        Assert.Null(ending["fg"]);
    }

    /// <summary>
    /// The history's detail of the free spin that reached the jackpot and of the turn that paid it: the grid BY REEL, as the
    /// live frame sends it too (SlotTableHistory9968.js:40-52 cuts it in threes, the same order the rules keep), the bar in
    /// <c>extraData.bonusRoll</c> with the spin's multiplier beside it (MiniTableBetHistory9968.js:17-38), and the wheel's step
    /// carrying its pool alone — this version draws no board for a turn (SlotTableHistory9968.js:138 renderBonusTable is empty).
    /// </summary>
    [Fact]
    public void The_history_shows_the_grid_by_reel_the_bar_beside_it_and_the_wheels_pool()
    {
        var recorded = Recorded[1];
        var bet = BetOf(recorded[0]);
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var steps = new List<Cc30SlotPlayed>();
        var step = CungHyPhatTaiGame.Opened(bet, Spun(recorded[0]["lastEvent"]!["normalGameResult"]!.AsObject(), free: false), null, OutcomeSource.Drawn);
        steps.Add(Played(publicId, 1, "c1", bet, PlayCommand.NormalSpin, step, 0, 0, finished: false));
        long won = 0;
        for (var version = 1; version <= 10; version++)
        {
            step = CungHyPhatTaiGame.FreeSpun(
                CungHyPhatTaiGame.Read(step.State),
                Spun(recorded[version]["lastEvent"]!["freeGameResult"]!.AsObject(), free: true));
            won += step.Won;
            steps.Add(Played(publicId, version + 1, $"c{version + 1}", bet, PlayCommand.FreeSpin, step, won, 0, finished: false));
        }

        const long Pool = 1_000_002_500;
        step = CungHyPhatTaiGame.Turned(CungHyPhatTaiGame.Read(step.State) with { Forced = JackpotTier.Grand }, Nowhere);
        steps.Add(Played(publicId, 12, "c12", bet, PlayCommand.MiniGame, step, won + Pool, Pool, finished: true));
        var session = new Cc30SessionRecord(publicId, CungHyPhatTaiGame.Gid, bet.TotalBet, won + Pool, true, steps);

        // The free spin that reached the jackpot: its grid is the recording's own array, untouched.
        var reached = Frames.HistoryStep(session, 10, UserId)!;
        Assert.Equal("free", reached["mode"]!.GetValue<string>());
        Assert.Equal(recorded[10]["freeGameMatrix"]!.ToJsonString(), reached["matrixResult"]!.ToJsonString());
        Assert.Equal("[3,3,3,3,3]", reached["matrixFormat"]!.ToJsonString());
        Assert.Equal(10_000L, reached["betDenom"]!.GetValue<long>());
        Assert.Equal(Lines, reached["bettingLines"]!.GetValue<int>());
        Assert.Equal(recorded[10]["lastEvent"]!["freeGameResult"]!["bRoll"]!.ToJsonString(), reached["extraData"]!["bonusRoll"]!.ToJsonString());
        Assert.Equal(1, reached["extraData"]!["luckyMultiplier"]!.GetValue<int>());
        Assert.Equal(500_000L, reached["winAmount"]!.GetValue<long>());
        Assert.Null(reached["latestWinJackpotInfo"]);

        // The turn of the wheel: no grid, and the pool it popped.
        var turn = Frames.HistoryStep(session, 11, UserId)!;
        Assert.Equal("bonus", turn["mode"]!.GetValue<string>());
        Assert.Equal("[]", turn["matrixResult"]!.ToJsonString());
        Assert.Equal(0L, turn["winAmount"]!.GetValue<long>());
        Assert.Equal("FTGONG_JP_5_GRAND", turn["latestWinJackpotInfo"]!["jackpotId"]!.GetValue<string>());
        Assert.Equal(Pool, turn["latestWinJackpotInfo"]!["jackpotAmount"]!.GetValue<long>());
        Assert.Null(Frames.HistoryStep(session, 12, UserId));

        // The scroll: one entry a step, "index:mode", the jackpot marked on the turn alone.
        var scroll = Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(12, scroll.Count);
        Assert.Equal("0:normal:1:0:0:0", scroll[0]);
        Assert.Equal("1:free:1:0:0:0", scroll[1]);
        Assert.Equal("11:bonus:1:0:0:1", scroll[11]);

        // The summary, whose "Quay thường" line is the total less the free round and less the jackpots: the paid spin paid
        // nothing in this session, and the free round paid 54,800,000 of the 1,054,802,500.
        var summary = Frames.HistorySummary(session);
        Assert.Equal(500_000L, summary["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(10_000L, summary["betDenom"]!.GetValue<long>());
        Assert.Equal(1_054_802_500L, summary["totalWinAmount"]!.GetValue<long>());
        Assert.Equal(0L, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(54_800_000L, summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(Pool, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(10, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Equal("FTGONG_JP_5_GRAND", summary["jpInfo"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(Pool, summary["jpInfo"]![0]!["amt"]!.GetValue<long>());
    }

    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>A source no step of these tests may draw from: every outcome here is the recording's.</summary>
    private static readonly IRandomSource Nowhere = new NoDraw();

    /// <summary>Frames the step, holds it against the recording, and gives back what the session has paid after it.</summary>
    private static long Framed(JsonObject recorded, Cc30SlotStep step, Guid publicId, CoinBet bet, PlayCommand command, long before, string where)
    {
        var jackpot = recorded["lastEvent"]!["bonusGameResult"] is { } turn
            ? (long)double.Parse(turn["jpInfo"]!.GetValue<string>().Split(';')[1], CultureInfo.InvariantCulture)
            : 0;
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
            CungHyPhatTaiGame.Gid,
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
        foreach (var key in expected.Where(key => key is not ("isTrialMode" or "betId")))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "normalGamePayLines" or "freeGamePayLines" => Sorted(want).SequenceEqual(Sorted(got)),
                "lastEvent" => Event(want, got),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    /// <summary>The step's own event: its keys and values, its pay lines in any order, its nudge and its jackpot held apart.</summary>
    private static bool Event(JsonNode want, JsonNode got)
    {
        var theirs = want.AsObject().Single(entry => entry.Key != "commandId");
        var mine = got.AsObject().Single(entry => entry.Key != "commandId");
        if (theirs.Key != mine.Key || !JsonNode.DeepEquals(want["commandId"], got["commandId"]))
        {
            return false;
        }

        var left = theirs.Value!.AsObject();
        var right = mine.Value!.AsObject();
        return left.Select(entry => entry.Key).Order(StringComparer.Ordinal).SequenceEqual(right.Select(entry => entry.Key).Order(StringComparer.Ordinal))
            && left.All(entry => entry.Key switch
            {
                "pLines" => Sorted(entry.Value!).SequenceEqual(Sorted(right[entry.Key]!)),

                // Told as "do not move" on every reel; the recording's feints are the old server's eye candy.
                "nudge" => right[entry.Key]!.AsArray().All(reel => reel!.GetValue<int>() == 6),

                // "FTGONG_JP_5_GRAND;1.0000025E9" and "FTGONG_JP_5_GRAND;1000002500" are one key and one number.
                "jpInfo" => Jackpot(entry.Value!) == Jackpot(right[entry.Key]!),
                _ => JsonNode.DeepEquals(entry.Value, right[entry.Key]),
            });
    }

    private static (string Key, double Amount) Jackpot(JsonNode info)
    {
        var fields = info.GetValue<string>().Split(';');
        return (fields[0], double.Parse(fields[1], CultureInfo.InvariantCulture));
    }

    private static IEnumerable<string> Sorted(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>The tier a recorded <c>jpInfo</c> names.</summary>
    private static JackpotTier TierOf(string info) =>
        CungHyPhatTaiGame.Pools.Tiers.Single(tier => info.Split(';')[0].EndsWith('_' + JackpotTiers.Name(tier), StringComparison.Ordinal));

    /// <summary>
    /// The spin a recorded result stands for: its grid as the rules keep it — BY REEL, which is how the wire carries it here, so
    /// nothing is turned — its bar, and its multiplier.
    /// </summary>
    private static CungHyPhatTaiSpin Spun(JsonObject result, bool free) => CungHyPhatTaiSpin.Read(
        [.. result["matrix"]!.AsArray().Select(cell => CungHyPhatTaiSymbols.Of(cell!.GetValue<string>()))],
        [.. result["bRoll"]!.AsArray().Select(cell => CungHyPhatTaiBar.Of(cell!.GetValue<string>()))],
        result["mul"]!.GetValue<int>(),
        free);

    /// <summary>The bet a frame was staked at: the bet level its <c>betId</c> names, at the one extra level this client offers.</summary>
    private static CoinBet BetOf(JsonObject frame)
    {
        var level = BetLadder.LevelOf(frame["betId"]!.GetValue<string>()[0])!.Value;
        return CungHyPhatTaiGame.Ladder.At(level, CungHyPhatTaiGame.Ladder.FirstExtraKey)!.Value;
    }

    private sealed class NoDraw : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => throw new InvalidOperationException("A recorded step draws nothing.");
    }
}
