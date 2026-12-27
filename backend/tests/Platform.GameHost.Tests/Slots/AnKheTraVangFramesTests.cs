using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.AnKheTraVang;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md §5): the two sessions the vendor's server played for Ăn Khế Trả Vàng's
/// tutorial (ktek_slot_9998/_frompack/TutorialData9998b.json, copied byte for byte) — a free game of fourteen spins and a mini game
/// of seven coins — played again through <see cref="AnKheTraVangGame"/> from their recorded grids and framed by
/// <see cref="AnKheTraVangFrames"/>, which must write every key that server wrote, with the same value, and no other, save: the
/// trial's own keys (<c>trialJpl</c>, <c>wallet</c>, <c>rt</c>) and the tutorial's (<c>isFinishedTutorial</c>). <c>isTrialMode</c>
/// is told apart and checked for itself, as is <c>userId</c>, the player's rather than the recording's
/// <c>game_user2</c>. The recording is staked at <c>betDenom</c> 4,000, the dearest
/// bet of the ladder, so no bet has to be translated. A pay line is compared in any order.
/// </summary>
public sealed class AnKheTraVangFramesTests
{
    private const string Sha256 = "c9348e3f4375cfa1bc7466c0a244d2453f081c5c7a0f397603b7f9fbb402b56a";
    private const string UserId = "user624";

    private static readonly AnKheTraVangFrames Frames = new();

    /// <summary>The recording's bet: a coin of 4,000, so a spin of 100,000.</summary>
    private static readonly CoinBet Bet = AnKheTraVangGame.Ladder.Of("50")!.Value;

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9998b.json"));

    /// <summary>The recording: two sessions, each a list of the frames the server pushed.</summary>
    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session =>
            session!.AsArray().Select(frame => frame!["9998"]!["data"]!.AsObject()).ToArray())];

    // Keys no live step sends: the trial's and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "trialJpl", "wallet", "rt", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([16, 8], Recorded.Select(session => session.Length));
        Assert.All(Recorded.SelectMany(session => session), frame => Assert.Equal(Bet.Coin, frame["betDenom"]!.GetValue<long>()));
    }

    /// <summary>
    /// Session 1: the paid spin that laid three Scatters, the red bird pressed (twelve spins at ×8), and fourteen free spins — the
    /// two retriggers counted — each framed from the grid the recording holds for it.
    /// </summary>
    [Fact]
    public void The_recorded_free_game_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var recorded = Recorded[0];
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());

        var spin = AnKheTraVangSpin.Read(Grid(recorded[0], "matrix"));
        Assert.True(spin.OpensFreeGame);
        var step = AnKheTraVangGame.Opened(Bet, spin, OutcomeSource.Drawn);
        var won = step.Won;
        AssertFramed(recorded[0], Frames.Step(Played(publicId, recorded[0], PlayCommand.NormalSpin, step, won), UserId), "free game v 1");

        // The bird the recording pressed (sfo 3, the red one) and the ×8 its band's last multiplier gives.
        var option = recorded[1]["sfo"]!.GetValue<int>();
        step = AnKheTraVangGame.Chosen(AnKheTraVangGame.Read(step.State), option, new Fixed(2))!;
        AssertFramed(recorded[1], Frames.Step(Played(publicId, recorded[1], PlayCommand.FreeSpinOption, step, won), UserId), "free game v 2");

        for (var version = 2; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var session = AnKheTraVangGame.Read(step.State);
            var free = AnKheTraVangFreeSpin.Read(Grid(frame, "matrixFreeSpin"), session.Multiplier, session.FreeLeft - 1);
            step = AnKheTraVangGame.FreeSpun(session, free);
            won = checked(won + step.Won);
            AssertFramed(frame, Frames.Step(Played(publicId, frame, PlayCommand.FreeSpin, step, won), UserId), $"free game v {version + 1}");
        }

        Assert.Equal(512_960_000, won);
        Assert.Null(step.Next);
    }

    /// <summary>
    /// Session 2: the paid spin that laid three Bonuses, and the seven coins turned over — Minor, Grand, Grand, Mini, Major, Major,
    /// Grand — the last of them popping level 400's GRAND for 400,000,600.
    /// </summary>
    [Fact]
    public void The_recorded_mini_game_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var recorded = Recorded[1];
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());

        var spin = AnKheTraVangSpin.Read(Grid(recorded[0], "matrix"));
        Assert.True(spin.OpensMiniGame);
        var step = AnKheTraVangGame.Opened(Bet, spin, OutcomeSource.Drawn);
        AssertFramed(recorded[0], Frames.Step(Played(publicId, recorded[0], PlayCommand.NormalSpin, step, 0), UserId), "mini game v 1");

        for (var version = 1; version < recorded.Length; version++)
        {
            var frame = recorded[version];
            var session = AnKheTraVangGame.Read(step.State);
            var tier = (JackpotTier)frame["lastEvent"]!["miniGameResult"]!["symbolMini"]!.GetValue<int>();
            step = AnKheTraVangGame.Picked(session, version - 1, new Fixed(Walk(session.Picks, tier)))!;
            var pop = frame["lastEvent"]!["miniGameResult"]!["jackpot"]?.GetValue<long>() ?? 0;
            Assert.Equal(pop > 0, step.Pop is not null);
            AssertFramed(
                frame,
                Frames.Step(Played(publicId, frame, PlayCommand.MiniGame, step, pop, pop), UserId),
                $"mini game v {version + 1}");
        }

        Assert.Equal(new JackpotPop(JackpotTier.Grand, 0), step.Pop);
        Assert.Null(step.Next);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the one key the comparison above leaves out: every entry of
    /// <c>trialJpl</c> names the spin's COIN, <c>totalBet / 250</c> — 1, 4, 20, 100, 400 and a 1000 of no bet of this ladder — and
    /// not the bet level. Four tiers each, and the same list on every frame of both sessions. The frames' own keys must be those
    /// numbers for the five bets the game has.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_key_a_pool_by_the_spins_coin_and_not_by_its_bet_level()
    {
        var entries = Recorded.SelectMany(session => session)
            .Select(frame => frame["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList())
            .ToList();
        Assert.Equal(24, entries[0].Count);
        Assert.All(entries, list => Assert.Equal(entries[0], list));

        // The five bets of the game, in order, keyed by what a spin of each costs in coins.
        Assert.Equal(
            ["AKTV_JP_1_GRAND", "AKTV_JP_4_GRAND", "AKTV_JP_20_GRAND", "AKTV_JP_100_GRAND", "AKTV_JP_400_GRAND"],
            AnKheTraVangGame.Ladder.All.Select(bet => Frames.PoolKeyOf(bet.BetLevel, JackpotTier.Grand)).ToList());
        Assert.All(
            AnKheTraVangGame.Ladder.All.SelectMany(bet => JackpotTiers.All.Select(tier => Frames.PoolKeyOf(bet.BetLevel, tier))),
            key => Assert.Contains(key, entries[0]));

        // Every key of the game is one the recording holds; the recording's 1000 is the only one the game has no bet for.
        var ours = AnKheTraVangGame.Ladder.All
            .SelectMany(bet => JackpotTiers.All.Select(tier => Frames.PoolKeyOf(bet.BetLevel, tier)))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            ["AKTV_JP_1000_GRAND", "AKTV_JP_1000_MAJOR", "AKTV_JP_1000_MINI", "AKTV_JP_1000_MINOR"],
            entries[0].Where(key => !ours.Contains(key)).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>A bet level the game does not have has no pool key: the lookup throws rather than making one up.</summary>
    [Fact]
    public void No_pool_key_is_made_up_for_a_bet_level_the_game_does_not_have()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Frames.PoolKeyOf(0, JackpotTier.Grand));
        Assert.Throws<ArgumentOutOfRangeException>(() => Frames.PoolKeyOf(6, JackpotTier.Grand));
    }

    /// <summary>The join's extendData: the five bets alone, keyed 1 to 5 — the keys the client takes from the server.</summary>
    [Fact]
    public void The_join_tells_the_five_bets_keyed_one_to_five_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(new Cc30SlotCarries(new Dictionary<int, string>()));
        Assert.Equal(["mBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;250,2;1000,3;5000,4;25000,5;100000", extend["mBet"]!.GetValue<string>());
    }

    /// <summary>
    /// An open session resumed, in each of the three places it can wait: the client reads the paid grid and the frame's own keys and
    /// no lastEvent (A/T526/SlotGameWriter9998b.js:11-33), which is why a resume is a step's frame without its event.
    /// </summary>
    [Fact]
    public void An_open_session_is_resumed_from_the_same_keys_its_steps_carry()
    {
        var recorded = Recorded[0];
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var step = AnKheTraVangGame.Opened(Bet, AnKheTraVangSpin.Read(Grid(recorded[0], "matrix")), OutcomeSource.Drawn);

        // Waiting for a bird: the three on offer, and nothing of a free game yet.
        var waiting = Resumed(publicId, step, PlayCommand.FreeSpinOption, 1);
        Assert.Equal(recorded[0]["matrix"]!.ToJsonString(), waiting["matrix"]!.ToJsonString());
        Assert.Equal("[1,2,3]", waiting["freeSpinOption"]!.ToJsonString());
        Assert.Null(waiting["sfo"]);
        Assert.Null(waiting["commandId"]);
        Assert.False(waiting["isFinished"]!.GetValue<bool>());
        var paid = ResumedOn(waiting, "normalSpinResult");
        Assert.Equal(recorded[0]["matrix"]!.ToJsonString(), paid["matrix"]!.ToJsonString());
        Assert.Equal("[1,2,3]", paid["freeSpinOption"]!.ToJsonString());

        // In the free game, one spin played: the bird, the spins left and given, and the last free grid.
        step = AnKheTraVangGame.Chosen(AnKheTraVangGame.Read(step.State), 3, new Fixed(2))!;
        var session = AnKheTraVangGame.Read(step.State);
        step = AnKheTraVangGame.FreeSpun(session, AnKheTraVangFreeSpin.Read(Grid(recorded[2], "matrixFreeSpin"), session.Multiplier, session.FreeLeft - 1));
        var spinning = Resumed(publicId, step, PlayCommand.FreeSpin, 3);
        Assert.Equal((3, 12, 11), (spinning["sfo"]!.GetValue<int>(), spinning["freeSpinCount"]!.GetValue<int>(), spinning["freeSpinRemain"]!.GetValue<int>()));
        Assert.Equal(recorded[2]["matrixFreeSpin"]!.ToJsonString(), spinning["matrixFreeSpin"]!.ToJsonString());
        Assert.Equal(recorded[2]["winAmount"]!.GetValue<long>(), spinning["winAmount"]!.GetValue<long>());
        Assert.Null(spinning["freeSpinOption"]);
        var free = ResumedOn(spinning, "freeSpinResult");
        Assert.Equal(recorded[2]["matrixFreeSpin"]!.ToJsonString(), free["matrix"]!.ToJsonString());
        Assert.Null(free["freeSpin"]);

        // In the mini game, two coins turned over: the board as far as it has been opened.
        var mini = Recorded[1];
        var opened = AnKheTraVangGame.Opened(Bet, AnKheTraVangSpin.Read(Grid(mini[0], "matrix")), OutcomeSource.Drawn);
        var picked = AnKheTraVangGame.Picked(AnKheTraVangGame.Read(opened.State), 0, new Fixed(Walk([], JackpotTier.Minor)))!;
        picked = AnKheTraVangGame.Picked(AnKheTraVangGame.Read(picked.State), 1, new Fixed(Walk([(short)JackpotTier.Minor], JackpotTier.Grand)))!;
        var picking = Resumed(publicId, picked, PlayCommand.MiniGame, 3);
        Assert.Equal((1, 1), (picking["miniGameCount"]!.GetValue<int>(), picking["miniGameRemain"]!.GetValue<int>()));
        Assert.Equal(mini[2]["miniGameMatrix"]!.ToJsonString(), picking["miniGameMatrix"]!.ToJsonString());
        Assert.Null(picking["winAmount"]);
        Assert.Equal((int)JackpotTier.Grand, ResumedOn(picking, "miniGameResult")["symbolMini"]!.GetValue<int>());
    }

    /// <summary>
    /// The result a resume stands on. 🔴 Its <c>lastEvent</c> names exactly one of the three: the client writes <c>type</c> on whichever
    /// it finds and throws on none (T523/DataStore9998b.js:19-46), and a player who reloads in the mini pick cannot get back to the board.
    /// </summary>
    private static JsonObject ResumedOn(JsonObject frame, string result)
    {
        var last = frame["lastEvent"]!.AsObject();
        Assert.Equal([result], last.Select(entry => entry.Key));
        return last[result]!.AsObject();
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The free game's session in the history: a Normal tab, the bird pressed as <c>free_option</c> — which the client makes no tab of
    /// and pages over — and fourteen Free tabs; the summary splitting what the paid spin and the free spins paid, and naming the bird so
    /// the total lands on its own line.
    /// </summary>
    [Fact]
    public void The_free_games_history_lists_a_tab_a_spin_and_a_summary_that_names_the_bird()
    {
        var record = FreeGameRecord(out var steps);
        var scroll = Frames.HistoryScroll(record).Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(16, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal("1:free_option:0:0:0:0", scroll[1]);
        Assert.Equal("2:free:0:0:0:0", scroll[2]);
        Assert.Equal("15:free:0:0:0:0", scroll[^1]);

        var summary = Frames.HistorySummary(record);
        Assert.Equal(record.PublicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal((100_000L, 4_000L), (summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));
        Assert.Equal(512_960_000, summary["totalWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(512_960_000, summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalBonusWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(14, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Equal(AnKheTraVangFreeOptions.Red, summary["selectedOption"]!.GetValue<int>());
        Assert.Equal("[{\"selectOption\":3,\"winAmount\":512960000}]", summary["freeSummary"]!.ToJsonString());
        Assert.Empty(summary["jpInfo"]!.AsArray());

        // The paid spin: its grid BY REEL, which is the other way round from the frame's.
        var paid = Frames.HistoryStep(record, 0, UserId)!;
        Assert.Equal("normal", paid["mode"]!.GetValue<string>());
        // The wire wrote ["2","5","7","3","2", "3","A","A","A","K", "7","4","7","2","2"] by row; by reel that is this, the three
        // Scatters standing one on each of reels 2, 3 and 4.
        Assert.Equal("[\"2\",\"3\",\"7\",\"5\",\"A\",\"4\",\"7\",\"A\",\"7\",\"3\",\"A\",\"2\",\"2\",\"K\",\"2\"]", paid["matrixResult"]!.ToJsonString());
        Assert.Equal("[3,3,3,3,3]", paid["matrixFormat"]!.ToJsonString());
        Assert.Equal(1, paid["multiplier"]!.GetValue<int>());
        Assert.Equal("[]", paid["paylines"]!.GetValue<string>());
        Assert.Equal(243, paid["bettingLines"]!.GetValue<int>());
        Assert.Null(paid["latestWinJackpotInfo"]);

        // The bird's own step shows the paid grid again under a mode the client pages over.
        Assert.Equal("free_option", Frames.HistoryStep(record, 1, UserId)!["mode"]!.GetValue<string>());

        // The 324-ways free spin: the multiplier it wrote on each wild, and the bird whose wild art it drew.
        var biggest = Frames.HistoryStep(record, 13, UserId)!;
        Assert.Equal("free", biggest["mode"]!.GetValue<string>());
        Assert.Equal(8, biggest["multiplier"]!.GetValue<int>());
        Assert.Equal(AnKheTraVangFreeOptions.Red, biggest["selectedOption"]!.GetValue<int>());
        Assert.Equal("[10;502848000.00;5;324;388]", biggest["paylines"]!.GetValue<string>());
        Assert.Equal(502_848_000, biggest["winAmount"]!.GetValue<long>());
        Assert.Null(Frames.HistoryStep(record, steps.Count, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>
    /// The mini game's session in the history: a Normal tab and seven Bonus tabs, each drawing the board as far as it had been opened —
    /// the client lays twelve coins out in four columns of three — and the last carrying the key of the jackpot that came out, which is
    /// what dims the coins of the other three.
    /// </summary>
    [Fact]
    public void The_mini_games_history_draws_the_board_as_far_as_it_was_opened_and_names_the_pool_that_popped()
    {
        var record = MiniGameRecord();
        var scroll = Frames.HistoryScroll(record).Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(8, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal("1:bonus:0:0:0:0", scroll[1]);
        Assert.Equal("7:bonus:0:0:0:1", scroll[^1]);

        var summary = Frames.HistorySummary(record);
        Assert.Equal(400_000_600, summary["totalWinAmount"]!.GetValue<long>());
        Assert.Equal(400_000_600, summary["totalBonusWinAmount"]!.GetValue<long>());
        Assert.Equal(400_000_600, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Equal(0, summary["selectedOption"]!.GetValue<int>());
        Assert.Null(summary["freeSummary"]);
        Assert.Equal("[{\"mode\":\"bonus\",\"id\":\"AKTV_JP_400_GRAND\",\"amt\":400000600}]", summary["jpInfo"]!.ToJsonString());

        var first = Frames.HistoryStep(record, 1, UserId)!;
        Assert.Equal("bonus", first["mode"]!.GetValue<string>());
        Assert.Equal("[2,0,0,0,0,0,0,0,0,0,0,0]", first["matrixResult"]!.ToJsonString());
        Assert.Equal("[3,3,3,3]", first["matrixFormat"]!.ToJsonString());
        Assert.Null(first["latestWinJackpotInfo"]);

        var last = Frames.HistoryStep(record, 7, UserId)!;
        Assert.Equal("[2,4,4,1,3,3,4,0,0,0,0,0]", last["matrixResult"]!.ToJsonString());
        Assert.Equal("AKTV_JP_400_GRAND", last["latestWinJackpotInfo"]!["jackpotId"]!.GetValue<string>());
        Assert.Equal(400_000_600, last["latestWinJackpotInfo"]!["jackpotAmount"]!.GetValue<long>());
    }

    /// <summary>The recorded free game as the store kept it: the paid spin, the bird, and its fourteen free spins.</summary>
    private static Cc30SessionRecord FreeGameRecord(out List<Cc30SlotPlayed> steps)
    {
        var recorded = Recorded[0];
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var step = AnKheTraVangGame.Opened(Bet, AnKheTraVangSpin.Read(Grid(recorded[0], "matrix")), OutcomeSource.Drawn);
        steps = [Played(publicId, recorded[0], PlayCommand.NormalSpin, step, 0)];
        step = AnKheTraVangGame.Chosen(AnKheTraVangGame.Read(step.State), recorded[1]["sfo"]!.GetValue<int>(), new Fixed(2))!;
        steps.Add(Played(publicId, recorded[1], PlayCommand.FreeSpinOption, step, 0));
        long won = 0;
        for (var version = 2; version < recorded.Length; version++)
        {
            var session = AnKheTraVangGame.Read(step.State);
            step = AnKheTraVangGame.FreeSpun(session, AnKheTraVangFreeSpin.Read(Grid(recorded[version], "matrixFreeSpin"), session.Multiplier, session.FreeLeft - 1));
            won = checked(won + step.Won);
            steps.Add(Played(publicId, recorded[version], PlayCommand.FreeSpin, step, won));
        }

        return new Cc30SessionRecord(publicId, AnKheTraVangGame.Gid, Bet.TotalBet, won, Finished: true, steps);
    }

    /// <summary>The recorded mini game as the store kept it: the paid spin and its seven coins.</summary>
    private static Cc30SessionRecord MiniGameRecord()
    {
        var recorded = Recorded[1];
        var publicId = Guid.Parse(recorded[0]["id"]!.GetValue<string>());
        var step = AnKheTraVangGame.Opened(Bet, AnKheTraVangSpin.Read(Grid(recorded[0], "matrix")), OutcomeSource.Drawn);
        var steps = new List<Cc30SlotPlayed> { Played(publicId, recorded[0], PlayCommand.NormalSpin, step, 0) };
        long won = 0;
        for (var version = 1; version < recorded.Length; version++)
        {
            var session = AnKheTraVangGame.Read(step.State);
            var tier = (JackpotTier)recorded[version]["lastEvent"]!["miniGameResult"]!["symbolMini"]!.GetValue<int>();
            step = AnKheTraVangGame.Picked(session, version - 1, new Fixed(Walk(session.Picks, tier)))!;
            var pop = recorded[version]["lastEvent"]!["miniGameResult"]!["jackpot"]?.GetValue<long>() ?? 0;
            won = checked(won + pop);
            steps.Add(Played(publicId, recorded[version], PlayCommand.MiniGame, step, won, pop));
        }

        return new Cc30SessionRecord(publicId, AnKheTraVangGame.Gid, Bet.TotalBet, won, Finished: true, steps);
    }

    private static JsonObject Resumed(Guid publicId, Cc30SlotStep step, PlayCommand next, int version) =>
        Frames.Resume(new Cc30OpenSession(1, publicId, Bet.BetLevel, Bet.ExtraLevel, version, next, step.State, step.Won), UserId);

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon = 0) =>
        new(
            1,
            publicId,
            AnKheTraVangGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            frame["version"]!.GetValue<int>(),
            frame["commandId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            frame["isFinished"]!.GetValue<bool>());

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["userId"]!.GetValue<string>());
        Assert.False(ours["isTrialMode"]!.GetValue<bool>(), $"{where}: a live frame is no trial");
        // userId is the player's, not the recording's game_user2; isTrialMode is false on every live frame. Both checked just above.
        foreach (var key in expected.Where(key => key is not ("isTrialMode" or "userId")))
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

        var left = theirs.Value!.AsObject();
        var right = mine.Value!.AsObject();
        return left.Select(entry => entry.Key).Order(StringComparer.Ordinal).SequenceEqual(right.Select(entry => entry.Key).Order(StringComparer.Ordinal))
            && left.All(entry => entry.Key == "payLines"
                ? Lines(entry.Value!).SequenceEqual(Lines(right[entry.Key]!))
                : JsonNode.DeepEquals(entry.Value, right[entry.Key]));
    }

    private static IEnumerable<string> Lines(JsonNode list) =>
        list.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal);

    /// <summary>The draw that turns over a coin of this jackpot, with those already out (AnKheTraVangMiniGame.Next).</summary>
    private static int Walk(IReadOnlyList<short> picks, JackpotTier tier)
    {
        var draw = 0;
        foreach (var candidate in JackpotTiers.All)
        {
            if (candidate == tier)
            {
                return draw;
            }

            draw += AnKheTraVangMiniGame.OfEachTier - AnKheTraVangMiniGame.Opened(picks, candidate);
        }

        throw new ArgumentOutOfRangeException(nameof(tier), tier, "Not a jackpot of the game.");
    }

    /// <summary>
    /// The grid a frame holds, laid back out by reel: the wire writes it BY ROW (T249/utils.js:533-542 reads cell (reel, row) out of
    /// <c>t[reel + 5 · row]</c>), and the rules hold it by reel — the one reading the frames would get silently wrong.
    /// </summary>
    private static short[] Grid(JsonObject frame, string key)
    {
        var wire = frame[key]!.AsArray();
        var grid = new short[AnKheTraVangSymbols.Cells];
        for (var reel = 0; reel < AnKheTraVangSymbols.Reels; reel++)
        {
            for (var row = 0; row < AnKheTraVangSymbols.Rows; row++)
            {
                var name = wire[reel + (AnKheTraVangSymbols.Reels * row)]!.GetValue<string>();
                grid[(reel * AnKheTraVangSymbols.Rows) + row] = AnKheTraVangSymbols.Of(name)
                    ?? throw new InvalidOperationException($"No cell of Ăn Khế Trả Vàng is named {name}.");
            }
        }

        return grid;
    }

    /// <summary>Every draw the same: enough for a step whose outcome the recording fixes.</summary>
    private sealed class Fixed(int draw) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => draw < exclusiveMax
            ? draw
            : throw new ArgumentOutOfRangeException(nameof(exclusiveMax), exclusiveMax, $"The rules drew below {exclusiveMax}, which {draw} is not.");
    }
}
