using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LinhChau;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.LinhChau;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-LINH-CHAU.md §5): the session the vendor's server played for Linh Châu Ất Tỵ's tutorial
/// (ktek_slot_9848/_frompack/TutorialDataVND_9848.json, copied byte for byte — a paid spin that lit the round and its eight free
/// spins, the sixth frame popping the GRAND), played again through <see cref="LinhChauGame"/> from its recorded grids and framed by
/// <see cref="LinhChauFrames"/> — which must write every key that server wrote, with the same value, and no other, save the keys
/// trial play adds afterwards (<c>bt</c>, <c>rt</c>, <c>wallet</c>, <c>trialJpl</c>, <c>isTrialMode</c>:
/// <see cref="Cc30SlotTrial"/>) and the tutorial file's own <c>isFinishedTutorial</c>. The pool keys are read on their own below, in
/// the one key the comparison leaves out.
/// <para>
/// 🔴 The recording's FIRST frame is the tutorial's own prefabricated one, not a frame that server built: its grid is fifteen
/// identical Ingots, which would pay all twenty lines, and it pays nothing. It is read here for what it really tells — the award,
/// the pearl and the bet — and <see cref="The_frame_that_lights_the_round_tells_what_the_recordings_own_first_frame_tells"/> proves
/// both halves of that.
/// </para>
/// </summary>
public sealed class LinhChauFramesTests
{
    private const string Sha256 = "e057df1bb937dc794911ccbdfa8364da611576c56e4a7eca1bbb95d6fb8c6f65";
    private const string UserId = "user623";

    private static readonly LinhChauFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialDataVND_9848.json"));

    /// <summary>The recording: one session, its nine steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9848"]!["data"]!.AsObject())];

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
        Assert.Equal("40", Recorded[0]["bId"]!.GetValue<string>());

        // One paid spin and eight free spins of the one round it lit: s is 1 then 2, and fta says eight all through.
        Assert.Equal([1, 2, 2, 2, 2, 2, 2, 2, 2], Recorded.Select(step => step["s"]!.GetValue<int>()).ToList());
        Assert.All(Recorded, step => Assert.Equal(LinhChauPearl.FreeSpins, step["fta"]!.GetValue<int>()));
    }

    /// <summary>
    /// The eight free spins of the recorded round, each read from the grid and the multipliers the recording shows and framed from
    /// what the rules made of it: the lines and their money, the running totals, the banner, the upgrade of the scroll, the pop, and
    /// the two teasers the vendor's server played (<c>nWw</c> at v3, <c>nWm</c> at v5), which are the one thing a grid cannot say.
    /// </summary>
    [Fact]
    public void The_recorded_free_spins_are_framed_key_for_key_as_the_vendors_server_framed_them()
    {
        var bet = LinhChauGame.Ladder.Of(Recorded[0]["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var opened = Lit(bet);
        var session = LinhChauGame.Read(opened.State);
        long sessionWon = 0;

        for (var version = 1; version < Recorded.Length; version++)
        {
            var recorded = Recorded[version];
            var step = LinhChauGame.FreeSpun(session, Spin(recorded, free: true), Teased(recorded));
            session = LinhChauGame.Read(step.State);
            var jackpot = recorded["jpAmt"]?.GetValue<long>() ?? 0;
            Assert.Equal(jackpot > 0, step.Pop is not null);
            sessionWon = checked(sessionWon + step.Won + jackpot);
            AssertFramed(recorded, Frames.Step(Played(publicId, recorded, bet, PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId), $"v {version + 1}");
        }

        // The round ended where the recording ends it, eight spins of the eight the pearl gave, and it had popped on its way.
        Assert.Equal(LinhChauPhase.Finished, session.Phase);
        Assert.Equal((LinhChauPearl.FreeSpins, 0, true), (session.FreeTotal, session.FreeLeft, session.Popped));
    }

    /// <summary>
    /// The frame that lights the round, against the recording's own first one. Both halves: that first frame is the tutorial's
    /// prefabricated one — its fifteen Ingots WOULD pay all twenty lines and it pays nothing, so its grid is no rule — and what it
    /// does tell of the server (the award of eight, the pearl back at its first level, the bet, and no line at all) is what the
    /// frames write for a paid spin that lights the round, key for key.
    /// </summary>
    [Fact]
    public void The_frame_that_lights_the_round_tells_what_the_recordings_own_first_frame_tells()
    {
        var first = Recorded[0];
        var bet = LinhChauGame.Ladder.Of(first["bId"]!.GetValue<string>())!.Value;

        // Its grid is a picture, not an outcome: read as a spin it pays every line, and the frame carries neither pl nor wa.
        var pictured = Spin(first, free: false);
        Assert.Equal(LinhChauSymbols.Lines, pictured.Wins.Count);
        Assert.True(bet.Pay(pictured.WonCoins) > 0);
        Assert.False(first.ContainsKey("pl"));
        Assert.False(first.ContainsKey("wa"));
        Assert.False(first.ContainsKey("wat"));

        var opened = Lit(bet);
        var framed = Frames.Step(
            Played(Guid.Parse(first["id"]!.GetValue<string>()), first, bet, PlayCommand.NormalSpin, opened, 0, 0),
            UserId);

        AssertFramed(first, framed, "v 1");
        Assert.Equal(LinhChauPearl.FreeSpins, framed["fg"]!.GetValue<int>());
        Assert.Equal(LinhChauPearl.FirstLevel, framed["tFl"]!.GetValue<int>());
        Assert.Equal("[1]", framed["mul"]!.ToJsonString());
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the one key the comparison leaves out: every <c>trialJpl</c> of the
    /// recording is TEN entries, <c>9848_1_GRAND</c> to <c>9848_a_GRAND</c> — one GRAND a bet level, the family's own shape
    /// (<see cref="Cc30SlotFrame.PoolKey"/>), and no other tier. Their amounts are the seeds to the coin, 10,000 coins of each
    /// level (<see cref="LinhChauGame.Pools"/>): 500,000 at bet level 1 up to 500,000,000 at level 10. The pop of the fourth pays
    /// 100 MORE than that list ever shows — the seed and 1 % of the one paid spin that opened the session, which the trial's own
    /// figures never add in.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_ten_thousand_coins()
    {
        var keys = LinhChauGame.Ladder.All.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            ["9848_1_GRAND", "9848_2_GRAND", "9848_3_GRAND", "9848_4_GRAND", "9848_5_GRAND", "9848_6_GRAND", "9848_7_GRAND", "9848_8_GRAND", "9848_9_GRAND", "9848_a_GRAND"],
            keys);
        Assert.All(Recorded, step => Assert.Equal(keys, step["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList()));

        Assert.Equal(
            [.. LinhChauGame.Ladder.All.Select(level => LinhChauGame.Pools.Seed(JackpotTier.Grand, level))],
            Recorded[0]["trialJpl"]!.AsArray()
                .Select(entry => long.Parse(entry!.GetValue<string>().Split(';')[1], System.Globalization.CultureInfo.InvariantCulture))
                .ToList());

        // The pop pays what the pool really held — the seed and that one spin's 1 % — and the key is the bet level's own.
        Assert.Equal("9848_4_GRAND;5000100.0", Recorded[5]["jp"]![0]!.GetValue<string>());
        Assert.Equal(5_000_100, Recorded[5]["jpAmt"]!.GetValue<long>());
        Assert.Equal(
            LinhChauGame.Pools.Seed(JackpotTier.Grand, LinhChauGame.Ladder.At(4, 0)!.Value) + LinhChauGame.Pools.Contribution(JackpotTier.Grand, LinhChauGame.Ladder.At(4, 0)!.Value),
            Recorded[5]["jpAmt"]!.GetValue<long>());
    }

    /// <summary>The join: the ten bets keyed 1 to a, the big win's three rates, and where the pearl of the FIRST bet level stands.</summary>
    [Fact]
    public void The_join_tells_the_ten_bets_the_big_wins_rates_and_where_the_pearl_stands()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal(
            "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal("bw:20;50;80#lt:1", extend["ed"]!.GetValue<string>());

        // A player who carries a pearl of the first level is told that level, and one of another level is not: the client opens on
        // the first bet of mb and never asks again (T245/MoneyDataStore.js:11-38, Director.js:334-340).
        var carried = new Cc30SlotCarries(new Dictionary<int, string> { [1] = """{"Pearl":3}""", [4] = """{"Pearl":2}""" });
        Assert.Equal("bw:20;50;80#lt:3", ((ICc30SlotFrames)Frames).Extend(carried)["ed"]!.GetValue<string>());
    }

    /// <summary>
    /// A round resumed on the free spin it stands on: the board it shows, the paid board under it, the award and what is left, the
    /// multipliers of that spin and what the session has paid. The pearl is the top one the vendor's server told inside a round, and
    /// there is no <c>cId</c>, because a resume answers no command.
    /// </summary>
    [Fact]
    public void An_open_session_is_resumed_from_the_free_spin_it_stands_on()
    {
        var bet = LinhChauGame.Ladder.Of(Recorded[0]["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var opened = Lit(bet);
        var session = LinhChauGame.Read(opened.State);

        // Two free spins played: the second is the one the recording's v3 shows, and it left the scroll shut.
        var step = LinhChauGame.FreeSpun(session, Spin(Recorded[1], free: true), Teased(Recorded[1]));
        step = LinhChauGame.FreeSpun(LinhChauGame.Read(step.State), Spin(Recorded[2], free: true), Teased(Recorded[2]));
        var won = Recorded[2]["wat"]!.GetValue<long>();

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 3, PlayCommand.FreeSpin, step.State, won), UserId);

        Assert.Equal(Recorded[2]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[2]["mx"]!.ToJsonString(), resumed["fMx"]!.ToJsonString());
        Assert.Equal(Names(LinhChauGame.Read(opened.State).Matrix).ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal(Recorded[2]["mul"]!.ToJsonString(), resumed["mul"]!.ToJsonString());
        Assert.Equal(LinhChauPearl.Levels, resumed["tFl"]!.GetValue<int>());
        Assert.Equal((LinhChauPearl.FreeSpins, 6, LinhChauPearl.FreeSpins), (resumed["fg"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>()));
        Assert.Equal(won, resumed["wat"]!.GetValue<long>());
        Assert.Equal((2, "40", "F"), (resumed["s"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>(), resumed["isF"]!.GetValue<string>()));
        Assert.Null(resumed["cId"]);
        Assert.Null(resumed["neMl"]);
    }

    /// <summary>
    /// A round resumed before its first free spin: there is no free board yet, so the client draws the paid one
    /// (K/T565/NormalGameWriter9848.js:27 <c>fMx || nMx</c>, and <c>!fMx</c> is how it knows the round has not been spun), and the
    /// scroll of a round that HAS been left open says so, so the writer plays its opening again on the way back in.
    /// </summary>
    [Fact]
    public void A_round_resumed_before_its_first_free_spin_names_the_paid_board_alone()
    {
        var bet = LinhChauGame.Ladder.Of(Recorded[0]["bId"]!.GetValue<string>())!.Value;
        var opened = Lit(bet);
        var paid = Names(LinhChauGame.Read(opened.State).Matrix).ToJsonString();

        var resumed = Frames.Resume(new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.FreeSpin, opened.State, 0), UserId);

        Assert.Equal(paid, resumed["nMx"]!.ToJsonString());
        Assert.Equal(paid, resumed["mx"]!.ToJsonString());
        Assert.Null(resumed["fMx"]);
        Assert.Null(resumed["wat"]);
        Assert.Equal((LinhChauPearl.FreeSpins, LinhChauPearl.FreeSpins), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));

        // Seven spins in, the scroll stands open (v7 of the recording earned it), and the resume says so with neMl.
        var session = LinhChauGame.Read(opened.State);
        Cc30SlotStep step = opened;
        for (var version = 1; version <= 6; version++)
        {
            step = LinhChauGame.FreeSpun(session, Spin(Recorded[version], free: true), Teased(Recorded[version]));
            session = LinhChauGame.Read(step.State);
        }

        var open = Frames.Resume(new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 7, PlayCommand.FreeSpin, step.State, 1), UserId);
        Assert.Equal(1, open["neMl"]!.GetValue<int>());
        Assert.Equal(Recorded[6]["mx"]!.ToJsonString(), open["fMx"]!.ToJsonString());
    }

    /// <summary>
    /// The history's detail: the session's totals, the list of its steps, and one step's page — the grid, its shape, the lines
    /// again, the pearl's multipliers under <c>result.metaDataDetail</c>, and the pop as an ARRAY.
    /// </summary>
    [Fact]
    public void The_history_tells_the_session_its_steps_and_the_pop_of_the_one_that_popped()
    {
        var bet = LinhChauGame.Ladder.Of(Recorded[0]["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var opened = Lit(bet);
        var session = LinhChauGame.Read(opened.State);
        var steps = new List<Cc30SlotPlayed> { Played(publicId, Recorded[0], bet, PlayCommand.NormalSpin, opened, 0, 0) };
        long sessionWon = 0;
        for (var version = 1; version < Recorded.Length; version++)
        {
            var step = LinhChauGame.FreeSpun(session, Spin(Recorded[version], free: true), Teased(Recorded[version]));
            session = LinhChauGame.Read(step.State);
            var jackpot = Recorded[version]["jpAmt"]?.GetValue<long>() ?? 0;
            sessionWon = checked(sessionWon + step.Won + jackpot);
            steps.Add(Played(publicId, Recorded[version], bet, PlayCommand.FreeSpin, step, sessionWon, jackpot));
        }

        var record = new Cc30SessionRecord(publicId, LinhChauGame.Gid, bet.TotalBet, sessionWon, true, steps);

        var summary = Frames.HistorySummary(record);
        Assert.Equal(publicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal((bet.TotalBet, bet.Coin), (summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));
        Assert.Equal(Recorded[^1]["wat"]!.GetValue<long>(), summary["totalWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(Recorded[^1]["wa"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(5_000_100, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(LinhChauPearl.FreeSpins, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Equal("""[{"id":"9848_4_GRAND","amt":5000100}]""", summary["jpInfo"]!.ToJsonString());

        Assert.Equal(
            """["0:normal","1:free","2:free","3:free","4:free","5:free","6:free","7:free","8:free"]""",
            Frames.HistoryScroll(record).ToJsonString());

        // 🔴 The ROW of getHistoryUserSpins spells its twenty lines as TEXT, alone in the family: T568/BetCellHistory9848.js:8 hands the
        // row to the old cc-common cell before writing its own label, and that one counts the commas of a list
        // (t.bettingLines.match(/,/g), T244/BetCellHistory.js:59). A JSON number there is "match is not a function" and the popup draws
        // no row at all — which is what a run on the real client showed (28/12). The step's own page keeps the number, asserted below.
        Assert.Equal("\"20\"", Frames.BettingLines!.ToJsonString());

        // The step that popped: its own page shows the pool as a list, which is what this client reads (BetDetailHistory9848.js:95-97).
        var popped = Frames.HistoryStep(record, 5, UserId)!;
        Assert.Equal("free", popped["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[5]["mx"]!.ToJsonString(), popped["matrixResult"]!.ToJsonString());
        Assert.Equal("[3,3,3,3,3]", popped["matrixFormat"]!.ToJsonString());
        Assert.Equal(LinhChauSymbols.Lines, popped["bettingLines"]!.GetValue<int>());
        Assert.Equal("[]", popped["paylines"]!.ToJsonString());
        Assert.Equal(0, popped["winAmount"]!.GetValue<long>());
        Assert.Equal(Recorded[5]["mul"]!.ToJsonString(), popped["result"]!["metaDataDetail"]!["mul"]!.ToJsonString());
        Assert.Equal(
            """[{"jackpotId":"9848_4_GRAND","jackpotAmount":5000100}]""",
            popped["latestWinJackpotInfo"]!.ToJsonString());

        // The paid spin's page is "normal" and carries no pop; the one that spent the upgraded scroll says eMl, as the live step did.
        var opening = Frames.HistoryStep(record, 0, UserId)!;
        Assert.Equal("normal", opening["mode"]!.GetValue<string>());
        Assert.Null(opening["latestWinJackpotInfo"]);
        Assert.Equal(1, Frames.HistoryStep(record, 7, UserId)!["result"]!["metaDataDetail"]!["eMl"]!.GetValue<int>());
        Assert.Equal(Recorded[7]["pl"]!.ToJsonString(), Frames.HistoryStep(record, 7, UserId)!["paylines"]!.ToJsonString());
        Assert.Null(Frames.HistoryStep(record, 9, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>
    /// The paid spin that lights the round, built from a grid that pays nothing — which is what the recording's own first frame
    /// tells (no <c>pl</c>, no <c>wa</c>), and not what its prefabricated grid shows.
    /// </summary>
    private static Cc30SlotStep Lit(CoinBet bet) =>
        LinhChauGame.Opened(
            bet,
            LinhChauSpin.DrawBlank(new CryptoRandomSource()),
            LinhChauPearl.FirstLevel,
            lights: true,
            missed: false,
            forced: false,
            OutcomeSource.Drawn);

    /// <summary>A recorded frame read back as a spin: its grid and the multipliers the pearl gave it.</summary>
    private static LinhChauSpin Spin(JsonObject frame, bool free) => LinhChauSpin.Read(
        [.. frame["mx"]!.AsArray().Select(cell => Of(cell!.GetValue<string>()))],
        [.. frame["mul"]!.AsArray().Select(value => value!.GetValue<int>())],
        free);

    /// <summary>The teaser the vendor's server played on a free spin: the one thing of a frame that a grid cannot say.</summary>
    private static LinhChauTease Teased(JsonObject frame) => frame.ContainsKey("nWw")
        ? LinhChauTease.Hit
        : frame.ContainsKey("nWm") ? LinhChauTease.Miss : LinhChauTease.None;

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            LinhChauGame.Gid,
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
            // The grid of the recording's prefabricated first frame is a picture, read on its own above; every other key of it,
            // and every key of every real frame, must match to the character.
            if (where == "v 1" && key == "mx")
            {
                continue;
            }

            var want = recorded[key]!;
            var got = ours[key]!;
            Assert.True(JsonNode.DeepEquals(want, got), $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }
}
