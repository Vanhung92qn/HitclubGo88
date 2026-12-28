using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.SacXuanChoTet;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md §5): the session the vendor's server played for Sắc Xuân Chợ Tết's
/// tutorial (ktek_slot_9906/_frompack/TutorialData9906.json, copied byte for byte — one paid spin that opens the free game and
/// sixteen steps of that game, six of them falls, the fifteenth popping the GRAND), played again through
/// <see cref="SacXuanChoTetGame"/> from its recorded grids and framed by <see cref="SacXuanChoTetFrames"/> — which must write
/// every key that server wrote, with the same value, and no other, save the keys trial play adds afterwards (<c>bt</c>,
/// <c>rt</c>, <c>wallet</c>, <c>trialJpl</c>, <c>isTrialMode</c>: <see cref="Cc30SlotTrial"/>), the tutorial file's own
/// <c>isFinishedTutorial</c>, and <c>pro</c>.
///
/// 🔴 <c>pro</c> is the family's promotion (MsgKeyMapping.js:221-223 <c>pro</c> → <c>promotion</c>), which this line does not
/// run: the recording's first frame carries the text "0;0" and the client reads it behind
/// <c>true === promotion &amp;&amp; promotionRemain &amp;&amp; promotionTotal &amp;&amp; promotionRemain > 0</c>
/// (K/T544/MainGameWriter9906.js:34-36, :122), which a text never passes. Nothing is sent, as the other versions send nothing.
/// </summary>
public sealed class SacXuanChoTetFramesTests
{
    private const string Sha256 = "a10063c2586c84b7e120d819bce8655f800a624fcb4423252d0aab75988d8e47";
    private const string UserId = "user622";

    private static readonly SacXuanChoTetFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9906.json"));

    /// <summary>The recording: one session, its seventeen steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9906"]!["data"]!.AsObject())];

    /// <summary>Keys no live step sends: the ones trial play adds after the frame, the tutorial file's own, and the promotion.</summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "bt", "rt", "wallet", "trialJpl", "trialJplWin", "isTrialMode", "isFinishedTutorial", "pro",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(17, Recorded.Length);
        Assert.Equal("70", Recorded[0]["bId"]!.GetValue<string>());
    }

    /// <summary>
    /// The whole recorded session, step by step: the paid spin that opened the free game, then its free spins and the falls
    /// those wins set off, each read from the grid the recording shows and framed from what the rules made of it. The command
    /// of each step is the recording's own <c>s</c>: 1 a paid spin, 2 a free one, 8 a fall.
    /// </summary>
    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var paid = Recorded[0];
        var bet = SacXuanChoTetGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var step = SacXuanChoTetGame.Opened(bet, SacXuanChoTetGame.Board(Grid(paid), carried: null), OutcomeSource.Drawn);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, bet, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var falls = 0;
        for (var version = 1; version < Recorded.Length; version++)
        {
            var recorded = Recorded[version];
            var session = SacXuanChoTetGame.Read(step.State);
            var respin = recorded["s"]!.GetValue<int>() == 8;
            if (respin)
            {
                falls++;
                step = SacXuanChoTetGame.Respun(
                    session, SacXuanChoTetGame.Board(Grid(recorded), session.Free ? session : null, session.Fell));
            }
            else
            {
                step = SacXuanChoTetGame.FreeSpun(session, SacXuanChoTetGame.Board(Grid(recorded), session));
            }

            // What the pool held is the store's to say, and here the recording's: this version writes it in jp alone, with no
            // jpAmt beside it (TutorialData9906.json v15, "9906_7_GRAND;8.0001E8").
            var jackpot = recorded["jp"] is { } pool ? (long)Pop(pool).Amount : 0;
            Assert.Equal(jackpot > 0, step.Pop is not null);
            sessionWon = checked(sessionWon + step.Won + jackpot);
            AssertFramed(
                recorded,
                Frames.Step(Played(publicId, recorded, bet, respin ? PlayCommand.Respin : PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId),
                $"v {version + 1}");
        }

        // Six of the sixteen steps after the paid spin were falls, and the session ended where the recording ends it.
        Assert.Equal(6, falls);
        var last = SacXuanChoTetGame.Read(step.State);
        Assert.Equal((10, 0), (last.FreeTotal, last.FreeLeft));
        Assert.Equal(SacXuanChoTetPhase.Finished, last.Phase);
        Assert.Equal(857_930_000L, sessionWon);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in a key the comparison above leaves out: every <c>trialJpl</c> of the
    /// recording holds the seven of this line beside seven "USD" keys the line does not keep, and the seven are
    /// <c>9906_1_GRAND</c> to <c>9906_7_GRAND</c> — one GRAND a bet level, the family's own shape
    /// (<see cref="Cc30SlotFrame.PoolKey"/>), and no other tier. Their amounts are 20,000 coins of each level to the coin,
    /// which is the seed (<see cref="SacXuanChoTetGame.Pools"/>): the seventh stands at 800,010,000 from the start, 10,000 over
    /// 20,000 × 40,000 because the session's own paid spin has fed it 1 % of its 1,000,000, and falls back to 800,000,000 on
    /// the frame that pops it. The seed and the rate are read nowhere else: these two numbers are where they come from.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_twenty_thousand_coins()
    {
        var keys = SacXuanChoTetGame.Ladder.All.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            ["9906_1_GRAND", "9906_2_GRAND", "9906_3_GRAND", "9906_4_GRAND", "9906_5_GRAND", "9906_6_GRAND", "9906_7_GRAND"],
            keys);

        var first = Pools(Recorded[0]);
        Assert.Equal(keys, [.. first.Keys]);
        Assert.Equal(
            [.. SacXuanChoTetGame.Ladder.All.Select(level => SacXuanChoTetGame.Pools.Seed(JackpotTier.Grand, level))],
            [.. keys.Select(key => key == "9906_7_GRAND" ? first[key] - 10_000 : first[key])]);

        // The pop takes it back to the seed on the very frame that pays it, and what it paid is what it held.
        Assert.Equal(800_000_000L, Pools(Recorded[14])["9906_7_GRAND"]);
        Assert.Equal(
            800_010_000d,
            double.Parse(
                Recorded[14]["jp"]![0]!.GetValue<string>().Split(';')[1],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The join: the seven bets keyed 1 to 7, and the big win's three rates in total bets — nothing else.</summary>
    [Fact]
    public void The_join_tells_the_seven_bets_and_the_big_wins_rates()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal("1;1000,2;5000,3;10000,4;50000,5;100000,6;500000,7;1000000", extend["mb"]!.GetValue<string>());
        Assert.Equal("bw:20;50;80", extend["ed"]!.GetValue<string>());
    }

    /// <summary>
    /// The banner, read against the recording: it names a win when the FALL is over and the whole of that fall is twenty total
    /// bets or more. The recording names exactly one — v10, the empty board that ends the fall of 26,880,000 (26.88 bets) — and
    /// the fall of 19,200,000 that ends on v5 goes unnamed, which is the 20 and not the 19.2.
    /// </summary>
    [Fact]
    public void The_banner_is_the_one_the_vendors_server_named_and_the_only_one()
    {
        Assert.Equal(
            [(10, "BIG", "20,50,80", 26_880_000L)],
            [.. Recorded
                .Select((step, at) => (At: at + 1, Type: step["wt"]?.GetValue<string>(), Config: step["bwc"]?.GetValue<string>(), Amount: step["bwa"]?.GetValue<long>() ?? 0))
                .Where(step => step.Type is not null)]);
        Assert.Equal(19_200_000L, Recorded[4]["cfa"]!.GetValue<long>());
        Assert.Null(Recorded[4]["wt"]);
    }

    /// <summary>
    /// 🔴 <c>ss</c> rides a step of a FALL and no other. K/T544/MainGameWriter9906.js:140-147 reads
    /// <c>isDropSymbols: subState >= 1</c>, so a fresh spin given one would drop its symbols into place instead of spinning its
    /// reels — which is why the recording's eleven fresh spins carry none and its six falls all carry 82.
    /// </summary>
    [Fact]
    public void A_sub_state_rides_a_step_of_a_fall_and_no_other()
    {
        Assert.Equal(
            [.. Recorded.Select(step => step["s"]!.GetValue<int>() == 8 ? 82 : (int?)null)],
            [.. Recorded.Select(step => step["ss"]?.GetValue<int>())]);
        Assert.Equal(6, Recorded.Count(step => step.ContainsKey("ss")));
    }

    /// <summary>
    /// 🔴 A paid spin that wins the free game AND something else falls first, and the free game opens on the last fall: the client reads
    /// <c>fg</c> out of the frame that ends the paid spin and out of no other (K/T544/MainGameWriter9906.js:189-262). No recording holds
    /// such a spin — v1 won nothing but its ten — and without the second <c>fg</c> the client gave its spin button back while the session
    /// waited for a free spin (28/12). So: every such spin, however many falls it takes, ends on a frame that announces the ten.
    /// </summary>
    [Fact]
    public void The_free_game_is_announced_by_the_step_that_ends_the_paid_spin_however_many_falls_it_took()
    {
        var random = new SeededRandom(SacXuanChoTetGame.Gid, 1, new DateOnly(2026, 12, 28), 0);
        var game = new SacXuanChoTetGame();
        var bet = SacXuanChoTetGame.Ladder.Of("10")!.Value;
        var levers = new Cc30SlotLevers(new Cc30SlotOrder(SacXuanChoTetOrders.FreeGame, null), 0);
        var publicId = Guid.Parse("00000000-0000-0000-0000-000000009906");
        var fell = 0;
        for (var spin = 0; spin < 200; spin++)
        {
            var step = game.Spin(bet, levers, random);
            var command = PlayCommand.NormalSpin;
            var frames = new List<JsonObject>();
            for (var version = 1; ; version++)
            {
                var frame = new JsonObject { ["v"] = version, ["cId"] = "c", ["isF"] = "F" };
                frames.Add(Frames.Step(Played(publicId, frame, bet, command, step, step.Won, 0), UserId));
                if (step.Next != PlayCommand.Respin)
                {
                    break;
                }

                command = PlayCommand.Respin;
                step = game.Advance(step.State, command, 0, random)!;
            }

            Assert.Equal(PlayCommand.FreeSpin, step.Next);
            fell += frames.Count > 1 ? 1 : 0;
            var last = frames[^1];
            Assert.Null(last["rRe"]);
            Assert.Equal((10, 10, 10), (last["fg"]!.GetValue<int>(), last["fRe"]!.GetValue<int>(), last["fta"]!.GetValue<int>()));
            Assert.Equal((2, 2), (last["flmul"]!.GetValue<int>(), last["frmul"]!.GetValue<int>()));

            // The spin that won it says so as well; the falls between the two say nothing.
            Assert.Equal(10, frames[0]["fg"]!.GetValue<int>());
            Assert.All(frames.Skip(1).SkipLast(1), between => Assert.Null(between["fg"]));

            // And the free game itself announces nothing its spins did not award: its writer counts by fRe.
            var free = game.Advance(step.State, PlayCommand.FreeSpin, 0, random)!;
            var opened = Frames.Step(Played(publicId, new JsonObject { ["v"] = 9, ["cId"] = "c", ["isF"] = "F" }, bet, PlayCommand.FreeSpin, free, free.Won, 0), UserId);
            Assert.Equal(SacXuanChoTetGame.ReadShown(free.Shown).FreeAwarded, opened["fg"]?.GetValue<int>() ?? 0);
        }

        // The case itself was seen, many times over: a run of spins that never fell would prove nothing.
        Assert.InRange(fell, 20, 200);
    }

    /// <summary>An open session resumed inside the free game: the board as it stands, the paid board it opened on, and the standings.</summary>
    [Fact]
    public void An_open_session_is_resumed_from_the_free_spin_it_stands_on()
    {
        var (step, bet, publicId) = AfterTheFirstFreeSpin();
        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), resumed["nMx"]!.ToJsonString());
        Assert.Equal((2, 2), (resumed["lmul"]!.GetValue<int>(), resumed["rmul"]!.GetValue<int>()));
        Assert.Equal((2, 2), (resumed["flmul"]!.GetValue<int>(), resumed["frmul"]!.GetValue<int>()));
        Assert.Equal((10, 9), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));
        Assert.Equal(2, resumed["s"]!.GetValue<int>());
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
        Assert.Null(resumed["ss"]);
        Assert.Null(resumed["cId"]);
        Assert.Null(resumed["rMx"]);
        Assert.Null(resumed["wat"]);
    }

    /// <summary>
    /// A session resumed with a fall owed: the board the fall drops from is named twice — <c>mx</c> for the free mode and
    /// <c>rMx</c> for the paid one (K/T544/MainGameWriter9906.js:50-54 draws <c>respinGameMatrix</c> over <c>nMx</c>) — and the
    /// wins that owe the fall go out as <c>rLn</c> and <c>rrLn</c>, which the same writer reads in place of <c>pl</c>.
    /// </summary>
    [Fact]
    public void A_session_resumed_with_a_fall_owed_names_the_board_the_fall_drops_from()
    {
        // v4 of the recording: the Q over all six reels, which pays from both ends and owes the first fall.
        var (step, bet, publicId) = AfterTheFirstFreeSpin();
        for (var version = 2; version <= 3; version++)
        {
            step = SacXuanChoTetGame.FreeSpun(SacXuanChoTetGame.Read(step.State), SacXuanChoTetGame.Board(Grid(Recorded[version]), SacXuanChoTetGame.Read(step.State)));
        }

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 4, PlayCommand.Respin, step.State, step.Won), UserId);
        Assert.Equal(8, resumed["s"]!.GetValue<int>());
        Assert.Equal(82, resumed["ss"]!.GetValue<int>());
        Assert.Equal(Recorded[3]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[3]["mx"]!.ToJsonString(), resumed["rMx"]!.ToJsonString());
        Assert.Equal(Recorded[3]["pl"]!.ToJsonString(), resumed["rLn"]!.ToJsonString());
        Assert.Equal(Recorded[3]["rpl"]!.ToJsonString(), resumed["rrLn"]!.ToJsonString());
        Assert.Equal(1, resumed["rRe"]!.GetValue<int>());
        Assert.Equal(1, resumed["rta"]!.GetValue<int>());
        Assert.Equal(Recorded[3]["wat"]!.GetValue<long>(), resumed["wat"]!.GetValue<long>());
        Assert.Equal(Recorded[3]["fa"]!.GetValue<long>(), resumed["fa"]!.GetValue<long>());
    }

    /// <summary>
    /// A step of the history's detail: the grid the runs were read from, their text again, and this version's own four under
    /// <c>result</c> — the two multipliers the detail's mascots show, the runs from the right, and, on a step of a fall, the
    /// sub state that tells the page whether to call itself a Normal Respin or a Free one.
    /// </summary>
    [Fact]
    public void A_step_of_the_history_carries_the_grid_the_runs_and_the_two_multipliers()
    {
        var (step, bet, publicId) = AfterTheFirstFreeSpin();
        var played = Played(publicId, Recorded[1], bet, PlayCommand.FreeSpin, step, step.Won, 0);
        var record = new Cc30SessionRecord(publicId, SacXuanChoTetGame.Gid, bet.TotalBet, step.Won, false, [played]);

        var item = Frames.HistoryStep(record, 0, UserId)!;
        Assert.Equal("free", item["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), item["matrixResult"]!.ToJsonString());
        Assert.Equal("[2,3,4,4,3,2]", item["matrixFormat"]!.ToJsonString());
        Assert.Equal(bet.Coin, item["betDenom"]!.GetValue<long>());
        Assert.Equal(bet.TotalBet, item["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(1, item["bettingLines"]!.GetValue<int>());
        Assert.Empty(item["paylines"]!.AsArray());
        Assert.Equal(9, item["remainingFreeSpins"]!.GetValue<int>());
        var result = item["result"]!.AsObject();
        Assert.Equal((2, 2), (result["leftMul"]!.GetValue<int>(), result["rightMul"]!.GetValue<int>()));
        Assert.Null(result["subState"]);
        Assert.Null(result["payLineRight"]);
        Assert.Null(item["latestWinJackpotInfo"]);

        Assert.Null(Frames.HistoryStep(record, 1, UserId));

        // The scroll names each step by the v the client knew it as, less one; the record built here holds the SECOND step of
        // the session alone, so its one line is 1 and not 0.
        Assert.Equal("""["1:free:0:0:0:0"]""", Frames.HistoryScroll(record).ToJsonString());

        var summary = Frames.HistorySummary(record);
        Assert.Equal(publicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal(bet.TotalBet, summary["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(10, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Empty(summary["jpInfo"]!.AsArray());
    }

    /// <summary>The paid spin of the recording and the free spin after it, which the tests above start from.</summary>
    private static (Cc30SlotStep Step, CoinBet Bet, Guid PublicId) AfterTheFirstFreeSpin()
    {
        var paid = Recorded[0];
        var bet = SacXuanChoTetGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = SacXuanChoTetGame.Opened(bet, SacXuanChoTetGame.Board(Grid(paid), carried: null), OutcomeSource.Drawn);
        var step = SacXuanChoTetGame.FreeSpun(
            SacXuanChoTetGame.Read(opened.State), SacXuanChoTetGame.Board(Grid(Recorded[1]), SacXuanChoTetGame.Read(opened.State)));
        return (step, bet, publicId);
    }

    /// <summary>The pools a frame's <c>trialJpl</c> names for THIS line, the "USD" keys of another currency left out.</summary>
    private static Dictionary<string, long> Pools(JsonObject frame)
    {
        var pools = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var entry in frame["trialJpl"]!.AsArray())
        {
            var parts = entry!.GetValue<string>().Split(';');
            if (!parts[0].Contains("USD", StringComparison.Ordinal))
            {
                pools[parts[0]] = long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return pools.OrderBy(pool => pool.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            SacXuanChoTetGame.Gid,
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
            // 🔴 Two keys hold money written as text, and the vendor's server is a Java one: Double.toString writes
            // "9600000.0" below ten million and "2.304E7" above, and the client reads both with Number() (T249/utils.js:543-564
            // convertPayLineAllways, Jackpot.ts:117-120). One decimal is sent here at every size, so the NUMBER is what must
            // match, not the spelling.
            var same = key is "jp" ? Pop(want) == Pop(got)
                : key is "pl" or "rpl" ? Lines(want) == Lines(got)
                : JsonNode.DeepEquals(want, got);
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static (string Key, double Amount) Pop(JsonNode list)
    {
        var entry = Assert.Single(list.AsArray())!.GetValue<string>().Split(';');
        return (entry[0], double.Parse(entry[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>A frame's runs with their money read as a number: the symbol, the money, and the four fields after it.</summary>
    private static string Lines(JsonNode list) => string.Join(
        '|',
        list.AsArray().Select(entry =>
        {
            var parts = entry!.GetValue<string>().Split(';');
            var amount = double.Parse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{parts[0]};{amount};{string.Join(';', parts[2..])}");
        }));

    /// <summary>A frame's grid as the rules hold it: the eighteen names of the wire unpacked into the rectangle of six by four.</summary>
    private static short[] Grid(JsonObject frame) =>
        Unpack([.. frame["mx"]!.AsArray().Select(cell => SacXuanChoTetSymbols.Of(cell!.GetValue<string>()))]);
}
