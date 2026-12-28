using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using Platform.GameHost.Games.Slots.KhungLong;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Khủng Long's frames against the one recording of them there is (ktek_slotv3_9809/_frompack/9809_Tutorial_VND.json, copied byte
/// for byte: twenty steps of one trial session at bet level 7; docs/cong/go88/HOP-DONG-KHUNG-LONG.md).
/// <para>
/// 🔴 This is NOT a golden replay, and the file cannot give one: a step of this version is four dinosaurs walking, and which one
/// walks first, which way each turns at a fork and which cell a meal grows into are all the SERVER's draws. Reading the recorded
/// boards back would only replay the vendor's own randomness, which ours is under no duty to match. What the recording does prove
/// is the SHAPE - which keys a step carries, which states it rides in, how rta counts, how an scr entry and a pl entry are spelled
/// - and that is what is read out of it here, key by key, against frames our own rules made.
/// </para>
/// </summary>
public sealed class KhungLongFramesTests
{
    private const string Sha256 = "124f26178d4ee79373b0f014909e8537f1ff3ec9a4ab59709002ab190b3316f6";
    private const string UserId = "user167";
    private const short Gid = KhungLongGame.Gid;

    /// <summary>slotlib's RESPIN_GAME, the state every cascade step of either game rides in.</summary>
    private const int RespinState = 8;

    private static readonly KhungLongFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "9809_Tutorial_VND.json"));

    /// <summary>The recording: one session, its twenty steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9809"]!["data"]!.AsObject())];

    /// <summary>
    /// Keys the recording carries that a live step of ours never sends: the ones trial play adds after the frame
    /// (<see cref="Platform.GameHost.Games.Slots.Cc30.Cc30SlotTrial"/>), the tutorial file's own, and the three the contract's §11
    /// reads as dead - nothing in the bundle or in scripts/ ever looks at <c>preId</c> or <c>cwa</c>, and this version has no pool
    /// for <c>trialJpl</c> to hold.
    /// </summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "bt", "rt", "wallet", "trialJpl", "trialJplWin", "isTrialMode", "isFinishedTutorial", "preId", "cwa",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(20, Recorded.Length);
        Assert.Equal("70", Recorded[0]["bId"]!.GetValue<string>());
        Assert.Equal("9809", KhungLongFrames.ServiceId);
    }

    /// <summary>
    /// Every key our steps write is a key the vendor's server wrote, and every key it wrote that a live step can carry is one ours
    /// writes somewhere. Two hundred sessions played through the rules themselves, so between them they open free rounds, run
    /// cascades, fill the flower bar and blow volcanoes.
    /// </summary>
    [Fact]
    public void The_keys_of_a_step_are_the_keys_the_vendors_server_wrote_and_no_others()
    {
        var ours = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, frame) in Session(2_000))
        {
            foreach (var entry in frame)
            {
                ours.Add(entry.Key);
            }
        }

        var theirs = new HashSet<string>(
            Recorded.SelectMany(step => step.Select(entry => entry.Key)).Where(key => !NotSent.Contains(key)),
            StringComparer.Ordinal);

        Assert.Empty(ours.Except(theirs).Order(StringComparer.Ordinal));
        Assert.Empty(theirs.Except(ours).Order(StringComparer.Ordinal));

        // FAKE_NEXT_MODE is on (GameConfig9809.ts:16): the client works the next mode out of rRe and fRe itself, and the recording
        // has neither key on any of its twenty steps.
        Assert.DoesNotContain("nm", ours);
        Assert.DoesNotContain("fm", ours);
    }

    /// <summary>
    /// The four states the recording rides in, and ours in the same four: the paid spin, a free spin, and a cascade step of either
    /// (slotlib's NORMAL_GAME 1, FREE_GAME 2, RESPIN_GAME 8, RESPIN_NORMAL_GAME 81, RESPIN_FREE_GAME 82).
    /// </summary>
    [Fact]
    public void A_step_rides_in_one_of_the_four_states_the_recording_uses()
    {
        var recorded = Recorded
            .Select(step => (step["s"]!.GetValue<int>(), step["ss"]!.GetValue<int>()))
            .ToHashSet();
        Assert.Equal([(1, 1), (2, 2), (8, 81), (8, 82)], recorded.Order().ToHashSet());

        var ours = Session(200).Select(played => (played.Frame["s"]!.GetValue<int>(), played.Frame["ss"]!.GetValue<int>())).ToHashSet();
        Assert.Equal([(1, 1), (2, 2), (8, 81), (8, 82)], ours.Order().ToHashSet());
    }

    /// <summary>
    /// 🔴 <c>rta</c> is the cascade steps this session has taken, THIS ONE COUNTED, plus the one it is promising. The recording
    /// settles it: its last step has taken fourteen and carries no <c>rRe</c>, and its <c>rta</c> is fourteen; its very first
    /// step has taken none and promises one, and its <c>rta</c> is one. No client code reads the field - only <c>rRe</c> drives
    /// the next mode - so what it is worth is what the vendor's server wrote, nothing more.
    /// </summary>
    [Fact]
    public void Rta_counts_the_cascade_steps_taken_and_the_one_promised()
    {
        var taken = 0;
        foreach (var step in Recorded)
        {
            if (step["s"]!.GetValue<int>() == RespinState)
            {
                taken++;
            }

            Assert.Equal(taken + (step["rRe"] is null ? 0 : 1), step["rta"]?.GetValue<int>() ?? 0);
        }

        // Fourteen cascade steps in the recording, and its last rta is the fourteen: the count is of the whole session, free
        // spins and paid spin together, and nothing resets it.
        Assert.Equal(14, taken);

        taken = 0;
        var session = Guid.Empty;
        foreach (var (played, frame) in Session(200))
        {
            if (played.PublicId != session)
            {
                session = played.PublicId;
                taken = 0;
            }

            if (played.Command == PlayCommand.Respin)
            {
                taken++;
            }

            Assert.Equal(taken + (frame["rRe"] is null ? 0 : 1), frame["rta"]?.GetValue<int>() ?? 0);
        }
    }

    /// <summary>
    /// An <c>scr</c> entry is spelled the way the client splits it (C/T461/GameDataStore9809.ts:286-365 formatDataMoving): the key,
    /// its target, and a third field that is a walk for a "D" and a whole board for an "F" or an "X" - and a fourth, the tally, on
    /// every "D", empty or not. The recorded entries are read by the same reader here, so the grammar is the recording's.
    /// </summary>
    [Fact]
    public void An_scr_entry_is_spelled_as_the_client_splits_it()
    {
        var recorded = Recorded.Where(step => step["scr"] is not null)
            .SelectMany(step => step["scr"]!.AsArray().Select(entry => entry!.GetValue<string>()))
            .ToList();
        Assert.NotEmpty(recorded);
        foreach (var entry in recorded)
        {
            Grammar(entry, side: null);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, frame) in Session(200))
        {
            if (frame["scr"] is not { } script)
            {
                continue;
            }

            var side = (int)Math.Sqrt(frame["mx"]!.AsArray().Count);
            foreach (var entry in script.AsArray())
            {
                seen.Add(Grammar(entry!.GetValue<string>(), side));
            }
        }

        // All three keys come out of real play, not just the walk.
        Assert.Equal(["D", "F", "X"], seen.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A <c>pl</c> entry is "&lt;symbol&gt;;&lt;money&gt;;&lt;cells&gt;;&lt;combinations&gt;;&lt;coins a cell&gt;", the money being
    /// the cells times the coins times the bet's own coin (C/T461/GameDataStore9809.ts:227-245, and the rule page's "Tổng tiền
    /// thắng = Tổng xu thắng x Mức Cược"). 🔴 A multiplier is NOT in there: the client reads what an "M-&lt;n&gt;" pays out of its
    /// own name, so a step whose whole win is a multiplier carries a <c>wa</c> and no <c>pl</c> at all.
    /// </summary>
    [Fact]
    public void A_pl_entry_is_the_cells_times_the_pay_table_times_the_coin()
    {
        var bet = Bet();
        var multipliersOnly = 0;
        foreach (var (played, frame) in Session(200))
        {
            long lines = 0;
            foreach (var entry in frame["pl"]?.AsArray() ?? [])
            {
                var fields = entry!.GetValue<string>().Split(';');
                Assert.Equal(5, fields.Length);
                var money = double.Parse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture);
                var cells = int.Parse(fields[2], CultureInfo.InvariantCulture);
                Assert.Equal("1", fields[3]);
                var each = int.Parse(fields[4], CultureInfo.InvariantCulture);
                Assert.Equal((double)cells * each * bet.Coin, money);
                lines += (long)cells * each * bet.Coin;
            }

            Assert.True(lines <= played.Won, $"pl adds to {lines} and the step paid {played.Won}.");
            if (played.Won > lines)
            {
                multipliersOnly++;
            }
        }

        // The recording's own step 5 is the proof that the difference is the multipliers: pl adds to 305,000 and wa is 2,305,000,
        // which is its one M-20 at twenty total bets of 100,000.
        Assert.True(multipliersOnly > 0, "No step of two hundred sessions paid a multiplier.");
    }

    /// <summary>
    /// <c>mx</c> is the board as it was filled and <c>mx1</c> the board the step left: they are the same square, and they differ
    /// exactly where the step cleared a cell - which is also what the client reads a finished cascade off
    /// (<c>!mx1.includes("E")</c>).
    /// </summary>
    [Fact]
    public void Mx_and_mx1_are_the_same_square_and_differ_where_the_step_cleared()
    {
        foreach (var (_, frame) in Session(200))
        {
            var spun = frame["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
            var left = frame["mx1"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
            Assert.Equal(spun.Count, left.Count);
            var side = (int)Math.Sqrt(spun.Count);
            Assert.Equal(spun.Count, side * side);
            Assert.InRange(side, FirstSize, LastSize);
            Assert.DoesNotContain("E", spun);
            var cleared = Enumerable.Range(0, spun.Count).Count(at => spun[at] != left[at]);
            Assert.Equal(cleared > 0, left.Contains("E") || Enumerable.Range(0, spun.Count).Any(at => spun[at] != left[at]));
        }
    }

    /// <summary>
    /// The join's <c>exD</c>: the ten bet levels keyed by the first character of each entry, the two extra levels, and the big
    /// win's three rates. 🔴 <c>mb</c> is one entry a BET level, not one an entry of the ladder: with two extra levels that
    /// would be twenty, past the thirteen keys a bet level has. 🔴 <c>eb</c> holds MULTIPLIERS of the main bet, keyed from 0
    /// (slotlib.js:2204-2211 totalBet = betValue * extraBetValue; §10 of the contract) - so the plain spin is "0;1" and the
    /// bought round "1;<see cref="KhungLongGame.BuyPrice"/>", which is what the buy popup prices and the client's wallet takes.
    /// </summary>
    [Fact]
    public void The_join_tells_the_ten_bet_levels_the_two_extra_levels_and_the_big_wins_rates()
    {
        var extend = ((Platform.GameHost.Games.Slots.Cc30.ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);

        Assert.Equal(["eb", "ed", "mb"], extend.Select(entry => entry.Key).Order(StringComparer.Ordinal));
        Assert.Equal(
            "1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal($"0;1,1;{KhungLongGame.BuyPrice}", extend["eb"]!.GetValue<string>());
        Assert.Equal("bw:10;25;40", extend["ed"]!.GetValue<string>());

        // What the client works out of the two, read back the way it reads them (parseBetConfig then calculateTotalBet): the
        // bought round of a bet level costs exactly what the books take for it.
        var mainBets = Read(extend["mb"]!.GetValue<string>());
        var extraBets = Read(extend["eb"]!.GetValue<string>());
        foreach (var bet in KhungLongGame.Ladder.All)
        {
            var key = BetLadder.KeyOf(bet.BetLevel);
            Assert.Equal(bet.TotalBet, mainBets[key] * extraBets[bet.ExtraLevel.ToString(CultureInfo.InvariantCulture)]);
        }
    }

    /// <summary>A ladder as the client parses one: the FIRST character of each entry's key, and the number after the ";".</summary>
    private static Dictionary<string, long> Read(string ladder) => ladder
        .Split(',')
        .ToDictionary(entry => entry.Split(';')[0][..1], entry => long.Parse(entry.Split(';')[1], CultureInfo.InvariantCulture));

    /// <summary>
    /// A session resumed in the middle of a cascade, and one waiting on a free spin, each carrying what <c>_getResumeInfo</c> reads
    /// for its own <c>ss</c> (C/T461/GameDataStore9809.ts:246-285). <c>isResume</c> is the client's own flag and is never sent.
    /// </summary>
    [Fact]
    public void A_resumed_session_carries_the_boards_its_substate_reads()
    {
        var cascade = Open(session => session.Phase == KhungLongPhase.Respin && !session.InFree);
        Assert.Equal(8, cascade["s"]!.GetValue<int>());
        Assert.Equal(81, cascade["ss"]!.GetValue<int>());
        Assert.NotNull(cascade["nMx1"]);
        Assert.NotNull(cascade["rMx"]);
        Assert.Equal(1, cascade["rRe"]!.GetValue<int>());
        Assert.Null(cascade["cId"]);
        Assert.Null(cascade["isResume"]);
        Assert.Equal("F", cascade["isF"]!.GetValue<string>());

        var waiting = Open(session => session.Phase == KhungLongPhase.FreeGame);
        Assert.Equal(2, waiting["s"]!.GetValue<int>());
        Assert.Equal(2, waiting["ss"]!.GetValue<int>());
        Assert.NotNull(waiting["fMx"]);
        Assert.True(waiting["fRe"]!.GetValue<int>() > 0);
        Assert.Null(waiting["isResume"]);
    }

    /// <summary>
    /// A session left standing on a volcano that has not blown yet resumes through the client's OWN eruption guard. The client
    /// runs the eruption itself, off the board it traces the walk over, and that board is keyed by MODE, not by substate: fMx1
    /// inside the free round, nMx1 outside it (C/T461/GameDataStore9809.ts:56-58, C/T468/SlotTableData9809.ts:98
    /// getRawResumeMatrix). Carry neither and the client builds no cascadeInfo and no explodeInfo at all
    /// (C/T461/GameDataStore9809.ts:57-67), does not erupt, and the step after it - a board one size larger - freezes the table
    /// exactly the way <c>KhungLongSession.Showed</c> used to let it freeze. Measured on the shipped client: a reload in the
    /// middle of a free round's cascade threw at T465/MovingSymbolData9809.ts:12 on every frame from then on. So the guard has
    /// to pass across a reload as well, in both substates, and the board the walk is traced over has to be the board the
    /// cascade carries on from.
    /// </summary>
    [Fact]
    public void A_session_waiting_on_an_eruption_resumes_through_the_clients_own_guard()
    {
        var plain = Waiting(free: false);
        Erupts(plain, "nMx1", 81);

        var free = Waiting(free: true);
        Erupts(free, "fMx1", 82);
        Assert.True(
            free["fta"] is not null && free["fta"]!.GetValue<int>() > 0,
            "The free round's resume carries no fta, and under no fta the client never reads fMx1 (GameDataStore9809.ts:56).");
        Assert.Equal(Cells(free["rMx"]), Cells(free["fMx1"]));
        Assert.Null(free["nMx1"]);
    }

    /// <summary>
    /// The history's detail of a step: the board the walk is replayed over, the side the table is scaled by, and the two bars -
    /// each where C/T466/BetHistoryGameMode9809.ts reads it (:43-52 and :213-246).
    /// </summary>
    [Fact]
    public void The_historys_detail_carries_the_walk_the_side_and_both_bars()
    {
        var steps = Session(1).ToList();
        var record = new Cc30SessionRecord(
            steps[0].Played.PublicId,
            Gid,
            Bet().TotalBet,
            steps[^1].Played.SessionWon,
            Finished: true,
            [.. steps.Select(step => step.Played)]);

        Assert.Equal(steps.Count, Frames.HistoryScroll(record).Count);
        var summary = Frames.HistorySummary(record);
        Assert.Equal(0, summary["totalJpWinAmount"]!.GetValue<int>());
        Assert.Empty(summary["jpInfo"]!.AsArray());

        for (var at = 0; at < steps.Count; at++)
        {
            var detail = Frames.HistoryStep(record, at, UserId)!;
            var board = detail["matrixResult"]!.AsArray();
            var side = (int)Math.Sqrt(board.Count);
            Assert.Equal(side, detail["matrixFormat"]![0]!.GetValue<int>());
            Assert.Equal(side, detail["matrixFormat"]!.AsArray().Count);
            var meta = detail["result"]!["metaDataDetail"]!;
            Assert.NotNull(meta["bcnt"]);
            Assert.NotNull(meta["scnt"]);
            Assert.Equal(steps[at].Frame["scr"] is null, meta["scr"] is null);
        }

        Assert.Null(Frames.HistoryStep(record, steps.Count, UserId));
    }

    /// <summary>Reads one scr entry the way the client does, and says which key it was.</summary>
    private static string Grammar(string entry, int? side)
    {
        var fields = entry.Split(':');
        Assert.True(fields.Length >= 3, entry);
        var key = fields[0];
        Assert.Contains(key, (string[])["D", "F", "X"]);
        if (key == "D")
        {
            Assert.Equal(4, fields.Length);
            var path = fields[2].Split(';');
            Assert.All(path, cell => Assert.True(int.TryParse(cell, CultureInfo.InvariantCulture, out _), entry));
            foreach (var tally in fields[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var counted = tally.Split('|');
                Assert.Equal(2, counted.Length);
                Assert.True(int.Parse(counted[1], CultureInfo.InvariantCulture) > 0, entry);
            }
        }
        else
        {
            Assert.Equal(3, fields.Length);
            var board = fields[2].Split(';');
            var board_side = (int)Math.Sqrt(board.Length);
            Assert.Equal(board.Length, board_side * board_side);
            if (side is { } ours && key == "X")
            {
                Assert.Equal(ours, board_side);
            }
        }

        return key;
    }

    /// <summary>
    /// 🔴 <see cref="KhungLongSession.Starved"/> is the operator's mark on a bought round the auto-lose caught, and the
    /// player is never told. It lives in the session's state, which the client never sees; what the client sees is a round
    /// of five spins that paid nothing, exactly as an unlucky one would look.
    ///
    /// Every frame of a starved session - each step and the resume a reconnect would get - is checked twice: no key of it
    /// is named for the flag, and no key of it is one that ordinary play never sends. The second half is what catches a
    /// leak under a name that says nothing, <c>q9</c> and its kind.
    ///
    /// 🔴 What it does NOT catch, so that nobody reads more into a green than it holds: a key ordinary play ALSO sends,
    /// carrying the flag as its value (<c>frame["q9"] = session.Starved</c> on every frame). Both halves pass that, because
    /// the key is then in the ordinary set too - the mutation was run and it stayed green. Catching it would mean comparing
    /// the VALUES of a starved frame against an ordinary one, and no two sessions of this version have comparable frames:
    /// the boards differ. The flag's only reader is <c>KhungLongGame.Advance</c>, which is where to look if that ever changes.
    /// </summary>
    [Fact]
    public void The_starved_flag_never_reaches_the_client()
    {
        // What ordinary play sends, step frames and resume frames alike: the starved session is compared against both, so a
        // key only a reconnect carries (fMx and its kin) is not read as a leak.
        var ordinary = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (played, frame) in Session(200))
        {
            Keyed(frame, ordinary);
            var session = KhungLongGame.ReadShown(played.Shown).After;
            if (session.Phase == KhungLongPhase.Finished)
            {
                continue;
            }

            var next = session.Phase == KhungLongPhase.Respin ? PlayCommand.Respin : PlayCommand.FreeSpin;
            Keyed(
                Frames.Resume(
                    new Cc30OpenSession(
                        1, played.PublicId, played.BetLevel, played.ExtraLevel, played.Version, next, Json(session), played.SessionWon),
                    UserId),
                ordinary);
        }

        var game = new KhungLongGame();
        var bet = KhungLongGame.Ladder.At(7, KhungLongGame.BuyExtraLevel)!.Value;
        var random = new Seeded(98_09_860);
        var publicId = Guid.NewGuid();
        var step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, PayRates.Scale), random);
        Assert.True(KhungLongGame.Read(step.State).Starved, "The bought spin under a full auto-lose was not starved.");
        var command = PlayCommand.NormalSpin;
        var version = 1;
        var frames = new List<JsonObject>();
        while (true)
        {
            frames.Add(Frame(publicId, bet, version, command, step, 0));
            if (step.Next is not { } next)
            {
                break;
            }

            var session = KhungLongGame.Read(step.State);
            frames.Add(Frames.Resume(
                new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, version, next, Json(session), 0), UserId));
            command = next;
            step = game.Advance(step.State, next, 0, random)!;
            version++;
        }

        var ended = KhungLongGame.Read(step.State);
        Assert.Equal(KhungLongOdds.FreeSpins, ended.FreeTotal);
        Assert.Equal(0, ended.WonCoins);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            Keyed(frame, seen);
        }

        Assert.DoesNotContain(seen, key => key.Contains("starv", StringComparison.OrdinalIgnoreCase));
        var leaked = seen.Except(ordinary).Order().ToArray();
        Assert.True(leaked.Length == 0, $"A starved session's frames carry keys ordinary play never sends: {string.Join(", ", leaked)}.");

        static void Keyed(JsonNode? node, HashSet<string> into)
        {
            switch (node)
            {
                case JsonObject fields:
                    foreach (var (key, value) in fields)
                    {
                        into.Add(key);
                        Keyed(value, into);
                    }

                    break;
                case JsonArray items:
                    foreach (var item in items)
                    {
                        Keyed(item, into);
                    }

                    break;
            }
        }
    }

    /// <summary>A session opened at the first point the test asks for, as the join would carry it.</summary>
    private static JsonObject Open(Func<KhungLongSession, bool> wanted)
    {
        var bet = Bet();
        foreach (var (played, _) in Session(200))
        {
            var session = KhungLongGame.ReadShown(played.Shown).After;
            if (!wanted(session))
            {
                continue;
            }

            var next = session.Phase == KhungLongPhase.Respin ? PlayCommand.Respin : PlayCommand.FreeSpin;
            var open = new Cc30OpenSession(
                1, played.PublicId, bet.BetLevel, bet.ExtraLevel, played.Version, next, Json(session), played.SessionWon);
            return Frames.Resume(open, UserId);
        }

        throw new InvalidOperationException("No session of two hundred reached the point the test wanted.");
    }

    /// <summary>
    /// The resume frame of the first session found standing on an erupting volcano: a cascade step whose frame the client's own
    /// guard erupted on, so the step after it is the one that grows the board. The free-round case is hunted in BOUGHT rounds -
    /// a plain spin reaches a free round far too seldom to find one inside a test.
    /// </summary>
    private static JsonObject Waiting(bool free)
    {
        var game = new KhungLongGame();
        var bet = free
            ? KhungLongGame.Ladder.At(7, KhungLongGame.BuyExtraLevel) ?? throw new InvalidOperationException("No bought bet at level 7.")
            : Bet();
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Seeded((ulong)(98_09_400 + seed));
            var publicId = Guid.NewGuid();
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var version = 1;
            while (step.Next is { } next)
            {
                var session = KhungLongGame.Read(step.State);
                if (session.Phase == KhungLongPhase.Respin && session.Showed && session.InFree == free)
                {
                    return Frames.Resume(
                        new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, version, next, Json(session), 0), UserId);
                }

                step = game.Advance(step.State, next, 0, random)!;
                version++;
            }
        }

        throw new InvalidOperationException(
            $"No session of four hundred stood on an erupting volcano {(free ? "inside a free round" : "on a paid spin")}.");
    }

    /// <summary>
    /// The four things the client asks of a frame before it plays the eruption itself (C/T461/GameDataStore9809.ts:62-67,
    /// guarding <c>_getExplodeInfo</c>): an "F33-&lt;n&gt;" on the board it traces, no "E" on it, no pay line of any kind, and
    /// <c>bcnt</c> under thirty. A frame that fails any of them leaves the volcano standing while the server grows the board.
    /// </summary>
    private static void Erupts(JsonObject frame, string traced, int substate)
    {
        Assert.Equal(substate, frame["ss"]!.GetValue<int>());
        Assert.True(
            frame[traced] is JsonArray,
            $"The resume at ss {substate} carries no {traced}, so the client traces no board and builds no explodeInfo.");
        var cells = Cells(frame[traced]);
        Assert.Contains(cells, cell => cell.StartsWith("F33-", StringComparison.Ordinal));
        Assert.DoesNotContain("E", cells);
        Assert.Null(frame["pl"]);
        Assert.Null(frame["rLn"]);
        var bar = frame["bcnt"] is { } count ? count.GetValue<int>() : 0;
        Assert.True(bar < KhungLongOdds.BarFull, $"The resume at ss {substate} carries a full bar ({bar}), which puts the eruption out.");
    }

    private static string[] Cells(JsonNode? board) => [.. board!.AsArray().Select(cell => cell!.GetValue<string>())];

    private static string Json(KhungLongSession session) => System.Text.Json.JsonSerializer.Serialize(session);

    private static CoinBet Bet() =>
        KhungLongGame.Ladder.At(7, KhungLongGame.Ladder.FirstExtraKey) ?? throw new InvalidOperationException("No bet level 7.");

    /// <summary>Plays whole sessions through the rules themselves and frames every step of them.</summary>
    private static IEnumerable<(Cc30SlotPlayed Played, JsonObject Frame)> Session(int sessions)
    {
        var game = new KhungLongGame();
        var bet = Bet();
        for (var seed = 0; seed < sessions; seed++)
        {
            var random = new Seeded((ulong)(98_090 + seed));
            var publicId = Guid.NewGuid();
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var command = PlayCommand.NormalSpin;
            var version = 1;
            long sessionWon = step.Won;
            while (true)
            {
                yield return (Played(publicId, bet, version, command, step, sessionWon), Frame(publicId, bet, version, command, step, sessionWon));
                if (step.Next is not { } next)
                {
                    break;
                }

                command = next;
                step = game.Advance(step.State, next, 0, random)!;
                version++;
                sessionWon = checked(sessionWon + step.Won);
            }
        }
    }

    private static JsonObject Frame(Guid publicId, CoinBet bet, int version, PlayCommand command, Cc30SlotStep step, long sessionWon) =>
        Frames.Step(Played(publicId, bet, version, command, step, sessionWon), UserId);

    /// <summary>
    /// A draw of fixed seed, so a frame that comes out wrong comes out wrong again on the next run. xoshiro256**, the same
    /// generator Games.Slots.Tests measures with; nothing here decides money, the ledger never sees it.
    /// </summary>
    private sealed class Seeded(ulong seed) : IRandomSource
    {
        private ulong _a = seed | 1, _b = seed ^ 0x9E3779B97F4A7C15, _c = seed + 0x6A09E667F3BCC909, _d = seed * 0xBF58476D1CE4E5B9;

        public int NextBelow(int exclusiveMax)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
            return (int)(Next() % (ulong)exclusiveMax);
        }

        private ulong Next()
        {
            var result = System.Numerics.BitOperations.RotateLeft(_b * 5, 7) * 9;
            var t = _b << 17;
            _c ^= _a;
            _d ^= _b;
            _b ^= _c;
            _a ^= _d;
            _c ^= t;
            _d = System.Numerics.BitOperations.RotateLeft(_d, 45);
            return result;
        }
    }

    private static Cc30SlotPlayed Played(Guid publicId, CoinBet bet, int version, PlayCommand command, Cc30SlotStep step, long sessionWon) =>
        new(
            1,
            publicId,
            Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            version,
            "c" + version.ToString(CultureInfo.InvariantCulture),
            command,
            step.Shown,
            step.Won,
            null,
            0,
            0,
            sessionWon,
            step.Next is null);
}
