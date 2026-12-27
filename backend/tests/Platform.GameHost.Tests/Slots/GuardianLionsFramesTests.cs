using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.GuardianLions;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-SU-TU-HO-VE.md §5): the session the vendor's server played for Sư Tử Hộ Vệ's tutorial
/// (ktek_slotv3_9775/_frompack/TutorialData9775_VND.json, copied byte for byte — a paid spin of five Scatters and the twenty-five
/// free spins it opened, the twentieth Scatter pouring out the GRAND), played again through <see cref="GuardianLionsGame"/> from
/// its recorded boards and framed by <see cref="GuardianLionsFrames"/> — which must write every key that server wrote, with the
/// same value, and no other, save the keys trial play adds afterwards (<c>bt</c>, <c>rt</c>, <c>trialJpl</c>, <c>trialJplWin</c>,
/// <c>isTrialMode</c>: <see cref="Cc30SlotTrial"/>). The pool keys are read on their own below, in the one key the comparison
/// leaves out.
/// </summary>
public sealed class GuardianLionsFramesTests
{
    private const string Sha256 = "8ca0b1abdac9485336598e414ae0e4222eb999156ba165cfe4db3acb4eac1867";
    private const string UserId = "user775";

    private static readonly GuardianLionsFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9775_VND.json"));

    /// <summary>The recording: one session, its twenty-six steps, each under the service and a <c>data</c> as the tutorial FILE wraps them.</summary>
    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(step => step!["9775"]!["data"]!.AsObject())];

    /// <summary>Keys no live step sends: the ones trial play adds after the frame.</summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "bt", "rt", "wallet", "trialJpl", "tJ", "trialJplWin", "tJW", "isTrialMode",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(26, Recorded.Length);
        Assert.Equal("40", Recorded[0]["bId"]!.GetValue<string>());
    }

    /// <summary>
    /// The whole recorded session, step by step: the paid spin that opened the round, then its twenty-five free spins, each read
    /// from the two boards the recording shows — <c>mx0</c> as the reels stopped and <c>mx</c> after the lion threw its Wilds — with
    /// the blocks its <c>gGbI</c> names and the badges its <c>muliF</c> does, and framed from what the rules made of it.
    /// </summary>
    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_vendors_server_framed_it()
    {
        var paid = Recorded[0];
        var bet = GuardianLionsGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());

        var step = GuardianLionsGame.Opened(bet, Spin(paid, ShortBoard, free: false), forced: false, OutcomeSource.Drawn);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, bet, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        var session = GuardianLionsGame.Read(step.State);
        for (var version = 1; version < Recorded.Length; version++)
        {
            var recorded = Recorded[version];
            step = GuardianLionsGame.FreeSpun(session, Spin(recorded, TallBoard, free: true));
            session = GuardianLionsGame.Read(step.State);
            var jackpot = recorded["jpAmt"]?.GetValue<long>() ?? 0;
            Assert.Equal(jackpot > 0, step.Pop is not null);
            sessionWon = checked(sessionWon + step.Won + jackpot);
            AssertFramed(recorded, Frames.Step(Played(publicId, recorded, bet, PlayCommand.FreeSpin, step, sessionWon, jackpot), UserId), $"v {version + 1}");
        }

        // The round ended where the recording ends it, four spins after the GRAND poured out.
        Assert.Equal(GuardianLionsPhase.Finished, session.Phase);
        Assert.Equal((25, 0, true), (session.FreeTotal, session.FreeLeft, session.Popped));
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, in the key the comparison above leaves out: every <c>trialJpl</c> of the
    /// recording carries THIRTEEN keys of this currency, <c>9775_1_GRAND</c> to <c>9775_d_GRAND</c> — one GRAND a bet level, the
    /// family's own shape (<see cref="Cc30SlotFrame.PoolKey"/>), and no other tier. That is where the thirteen levels are read from,
    /// the client's own config naming only eleven. Their amounts are a thousand spins of each level to the coin, which is the seed
    /// (<see cref="GuardianLionsGame.Pools"/>); the fourth stands fifty over it, because the session's own spin has fed it one per
    /// cent of its five thousand.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_a_thousand_spins()
    {
        var keys = Levels.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            [
                "9775_1_GRAND", "9775_2_GRAND", "9775_3_GRAND", "9775_4_GRAND", "9775_5_GRAND", "9775_6_GRAND", "9775_7_GRAND",
                "9775_8_GRAND", "9775_9_GRAND", "9775_a_GRAND", "9775_b_GRAND", "9775_c_GRAND", "9775_d_GRAND",
            ],
            keys);
        Assert.All(Recorded, step => Assert.Equal(keys, Pools(step).Keys.Order(StringComparer.Ordinal).ToList()));

        // The seed itself, which every frame of the recording shows: the session's own level has the one spin's contribution on it.
        var seeds = Pools(Recorded[0]);
        var bet = GuardianLionsGame.Ladder.Of("40")!.Value;
        Assert.Equal(
            [.. Levels.Select(level => GuardianLionsGame.Pools.Seed(JackpotTier.Grand, level))],
            [.. keys.Select((key, at) => at == bet.BetLevel - 1 ? seeds[key] - GuardianLionsGame.Pools.Contribution(JackpotTier.Grand, bet) : seeds[key])]);
    }

    /// <summary>
    /// The join: the thirteen bets keyed 1 to d, the two extra levels - the ordinary spin "0" and the bought one "1", nine
    /// times it - and the big win's three rates in total bets; nothing else, this version carrying nothing between sessions.
    /// The client prices the Buy Feature button itself as <c>eb["1"] × mb[betKey]</c> (L:2496-2498), which is 45,000 at the
    /// fourth level: the 360 coins of 125 the server charges for the same spin.
    /// </summary>
    [Fact]
    public void The_join_tells_the_thirteen_bets_the_two_extra_levels_and_the_big_wins_rates()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mb", "eb", "ed"], extend.Select(entry => entry.Key));
        Assert.Equal(
            "1;1000,2;2000,3;3000,4;5000,5;10000,6;20000,7;30000,8;50000,9;100000,a;200000,b;300000,c;500000,d;1000000",
            extend["mb"]!.GetValue<string>());
        Assert.Equal("0;1,1;9", extend["eb"]!.GetValue<string>());
        Assert.Equal("bw:10;50;100", extend["ed"]!.GetValue<string>());

        var bought = GuardianLionsGame.Ladder.Of("41")!.Value;
        var ordinary = GuardianLionsGame.Ladder.Of("40")!.Value;
        Assert.Equal(9 * ordinary.TotalBet, bought.TotalBet);
        Assert.Equal(45_000, bought.TotalBet);
    }

    /// <summary>The thirteen bet levels, each at the ordinary extra level: one pool apiece, whichever level a spin is bought at.</summary>
    private static IEnumerable<CoinBet> Levels =>
        GuardianLionsGame.Ladder.All.Where(bet => bet.ExtraLevel == GuardianLionsGame.Ladder.FirstExtraKey);

    /// <summary>
    /// The big win the server names, read against the eleven steps of the recording that paid: 9.25 total bets no banner at all,
    /// 92.95 MEGA, 453.125 and 5,000 SUPER. <c>bwa</c> is what the step paid, the pool of its pop left out.
    /// </summary>
    [Fact]
    public void The_banner_is_the_one_the_vendors_server_named_on_every_step_that_paid()
    {
        var bet = GuardianLionsGame.Ladder.Of("40")!.Value;
        foreach (var step in Recorded)
        {
            var won = step["wa"]?.GetValue<long>() ?? 0;
            var named = step["wt"]?.GetValue<string>();
            Assert.Equal(named is null ? null : (long?)won, (long?)step["bwa"]?.GetValue<long>());
            Assert.Equal(
                named,
                won >= bet.TotalBet * GuardianLionsFrames.SuperWin ? "SUPER"
                : won >= bet.TotalBet * GuardianLionsFrames.MegaWin ? "MEGA"
                : won >= bet.TotalBet * GuardianLionsFrames.BigWin ? "BIG"
                : null);
        }

        Assert.Equal(["MEGA", "SUPER", "SUPER"], Recorded.Where(step => step.ContainsKey("wt")).Select(step => step["wt"]!.GetValue<string>()));
    }

    /// <summary>An open session resumed inside its free round: the free spin played last, the round's standings and the spins left, as the client reads a step.</summary>
    [Fact]
    public void A_round_is_resumed_from_the_free_spin_played_last()
    {
        var (session, step, bet, publicId) = AfterTheFirstFreeSpin();
        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(Recorded[1]["mx0"]!.ToJsonString(), resumed["mx0"]!.ToJsonString());
        Assert.Equal(Recorded[1]["rCgRl"]!.GetValue<string>(), resumed["rCgRl"]!.GetValue<string>());
        Assert.Equal(Gigas(Recorded[1]), Gigas(resumed));
        Assert.Equal(Badges(Recorded[1]), Badges(resumed));
        Assert.Equal(Recorded[1]["mul"]!.GetValue<int>(), resumed["mul"]!.GetValue<int>());
        Assert.Equal((2, 2, 2), (resumed["s"]!.GetValue<int>(), resumed["ss"]!.GetValue<int>(), resumed["nm"]!.GetValue<int>()));
        Assert.Equal("1:2", resumed["fm"]!.GetValue<string>());
        Assert.Equal((5, 4), (resumed["fta"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>()));

        // The free board is whole and the paid chain's is the four rows it never grew past, which the normal writer's resume script
        // reads as normalBaseRowSizeCurrent (C/T484/NormalGameWriterModule9775.ts:12-24).
        Assert.Equal(TallBoard, resumed["rScr"]!.GetValue<int>());
        Assert.Equal(ShortBoard, resumed["nmBrSC"]!.GetValue<int>());
        Assert.Null(resumed["rRe"]);
        Assert.Null(resumed["cId"]);
        Assert.Equal("F", resumed["isF"]!.GetValue<string>());
        Assert.Equal(session.Collected, resumed["tScC"] is null ? 0 : resumed["tScC"]!.GetValue<int>());
    }

    /// <summary>
    /// A session left owing a respin: the board it stopped on, how many rows it shows and how many respins grew it — the three the
    /// client's own resume script reads when the substate is 81 (C/T484/NormalGameWriterModule9775.ts:19-22 takes rowSizeCurrent).
    /// </summary>
    [Fact]
    public void A_paid_chain_is_resumed_from_the_board_it_grew_to()
    {
        var bet = GuardianLionsGame.Ladder.Of("40")!.Value;
        var game = new GuardianLionsGame();
        var random = new CryptoRandomSource();
        Cc30SlotStep step;
        GuardianLionsSession session;
        do
        {
            step = game.Spin(bet, Cc30SlotCarries.None, new Cc30SlotLevers(null, 0), random);
            session = GuardianLionsGame.Read(step.State);
        }
        while (session.Phase != GuardianLionsPhase.Respin);

        var resumed = Frames.Resume(
            new Cc30OpenSession(1, Guid.NewGuid(), bet.BetLevel, bet.ExtraLevel, 1, PlayCommand.NormalSpin, step.State, step.Won),
            UserId);

        Assert.Equal((8, 81, 8), (resumed["s"]!.GetValue<int>(), resumed["ss"]!.GetValue<int>(), resumed["nm"]!.GetValue<int>()));
        Assert.Equal("1", resumed["fm"]!.GetValue<string>());
        Assert.Equal(1, resumed["rRe"]!.GetValue<int>());
        Assert.Equal(session.RowSize, resumed["rScr"]!.GetValue<int>());
        Assert.Equal(session.RowSize - ShortBoard, resumed["rta"]!.GetValue<int>());
        Assert.Equal(48, resumed["mx"]!.AsArray().Count);
        Assert.Null(resumed["mul"]);
        Assert.Null(resumed["nmBrSC"]);
    }

    /// <summary>
    /// A step of the history's detail: the board the lines were read from, their text again, and this version's own
    /// <c>result.metaDataDetail</c> — the rows the board showed, how its reels merged, the panel and where it lay, and the lion's
    /// Scatters, which the detail's own mascots are drawn with (C/T488/BetHistoryGameMode9775.ts:49-85, :143-152).
    /// </summary>
    [Fact]
    public void A_step_of_the_history_carries_the_board_the_lines_and_the_mascots()
    {
        var (session, step, bet, publicId) = AfterTheFirstFreeSpin();
        var record = new Cc30SessionRecord(
            publicId,
            GuardianLionsGame.Gid,
            bet.TotalBet,
            step.Won,
            false,
            [Played(publicId, Recorded[1], bet, PlayCommand.FreeSpin, step, step.Won, 0)]);

        var item = Frames.HistoryStep(record, 0, UserId)!;
        var detail = item["result"]!["metaDataDetail"]!;

        Assert.Equal("free", item["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[1]["mx"]!.ToJsonString(), item["matrixResult"]!.ToJsonString());
        Assert.Equal("[8,8,8,8,8,8]", item["matrixFormat"]!.ToJsonString());
        Assert.Equal(bet.Coin, item["betDenom"]!.GetValue<long>());
        Assert.Equal(bet.TotalBet, item["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(100, item["bettingLines"]!.GetValue<int>());
        Assert.Equal(0, item["winAmount"]!.GetValue<long>());
        Assert.Equal(FreeMode, detail["ss"]!.GetValue<int>());
        Assert.Equal(TallBoard, detail["rScr"]!.GetValue<int>());
        Assert.Equal(Recorded[1]["rCgRl"]!.GetValue<string>(), detail["rCgRl"]!.GetValue<string>());
        Assert.Equal(Gigas(Recorded[1]), Gigas(detail.AsObject()));
        Assert.Equal(Badges(Recorded[1]), Badges(detail.AsObject()));
        Assert.Equal(Recorded[1]["mul"]!.GetValue<int>(), detail["mul"]!.GetValue<int>());
        Assert.Equal(session.Collected, detail["tScC"] is null ? 0 : detail["tScC"]!.GetValue<int>());
        Assert.Null(Frames.HistoryStep(record, 1, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>The session's own row of the detail, and the list of its steps: "index:mode:option", the paid spin first.</summary>
    [Fact]
    public void A_session_of_the_history_tells_its_totals_and_lists_its_steps()
    {
        var paid = Recorded[0];
        var bet = GuardianLionsGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = GuardianLionsGame.Opened(bet, Spin(paid, ShortBoard, free: false), forced: false, OutcomeSource.Drawn);
        var first = GuardianLionsGame.FreeSpun(GuardianLionsGame.Read(opened.State), Spin(Recorded[1], TallBoard, free: true));
        var second = GuardianLionsGame.FreeSpun(GuardianLionsGame.Read(first.State), Spin(Recorded[2], TallBoard, free: true));
        var record = new Cc30SessionRecord(
            publicId,
            GuardianLionsGame.Gid,
            bet.TotalBet,
            first.Won + second.Won,
            false,
            [
                Played(publicId, paid, bet, PlayCommand.NormalSpin, opened, opened.Won, 0),
                Played(publicId, Recorded[1], bet, PlayCommand.FreeSpin, first, first.Won, 0),
                Played(publicId, Recorded[2], bet, PlayCommand.FreeSpin, second, first.Won + second.Won, 0),
            ]);

        var summary = Frames.HistorySummary(record);

        Assert.Equal(publicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal(bet.TotalBet, summary["totalBetAmount"]!.GetValue<long>());
        Assert.Equal(bet.Coin, summary["betDenom"]!.GetValue<long>());
        Assert.Equal(0, summary["totalNormalWinAmount"]!.GetValue<long>());
        Assert.Equal(first.Won + second.Won, summary["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(0, summary["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(7, summary["freeGameTotal"]!.GetValue<int>());
        Assert.Empty(summary["jpInfo"]!.AsArray());
        Assert.Equal("""["0:normal:0","1:free:0","2:free:0"]""", Frames.HistoryScroll(record).ToJsonString());
    }

    /// <summary>The free round's substate, as the client's own reader names it (C/T481/GameDataStore9775.ts:13-14).</summary>
    private const int FreeMode = 2;

    /// <summary>The paid spin of the recording and the free spin after it, which several of the tests above start from.</summary>
    private static (GuardianLionsSession Session, Cc30SlotStep Step, CoinBet Bet, Guid PublicId) AfterTheFirstFreeSpin()
    {
        var paid = Recorded[0];
        var bet = GuardianLionsGame.Ladder.Of(paid["bId"]!.GetValue<string>())!.Value;
        var publicId = Guid.Parse(paid["id"]!.GetValue<string>());
        var opened = GuardianLionsGame.Opened(bet, Spin(paid, ShortBoard, free: false), forced: false, OutcomeSource.Drawn);
        var step = GuardianLionsGame.FreeSpun(GuardianLionsGame.Read(opened.State), Spin(Recorded[1], TallBoard, free: true));
        return (GuardianLionsGame.Read(step.State), step, bet, publicId);
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            GuardianLionsGame.Gid,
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

    /// <summary>
    /// A recorded step read back into a spin: its two boards, the blocks its <c>gGbI</c> names — only those of the merged reels are
    /// named, which is all a frame carries back — and the cells its <c>muliF</c> badges.
    /// </summary>
    private static GuardianLionsSpin Spin(JsonObject frame, int rowSize, bool free) => GuardianLionsSpin.Read(
        Cells(frame, "mx"),
        Blocks(frame),
        [.. Badges(frame).Keys],
        rowSize,
        free ? frame["mul"]!.GetValue<int>() : 1,
        free,
        Cells(frame, "mx0"));

    private static short[] Cells(JsonObject frame, string key) =>
        [.. frame[key]!.AsArray().Select(cell => Of(cell!.GetValue<string>()) ?? throw new InvalidOperationException($"No symbol named {cell}."))];

    /// <summary>The blocks of the merged reels, read off the cells <c>gGbI</c> names them by, in the order a frame writes them.</summary>
    private static GuardianLionsBlock[] Blocks(JsonObject frame)
    {
        var blocks = new List<GuardianLionsBlock>();
        foreach (var entry in frame["gGbI"]!.GetValue<string>().Split(','))
        {
            var cells = entry.Split(':')[1].Split(';').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture)).ToList();
            var reels = cells.Select(cell => cell / Rows).ToList();
            var rows = cells.Select(cell => cell % Rows).ToList();
            blocks.Add(new GuardianLionsBlock(reels.Min(), reels.Max() - reels.Min() + 1, rows.Min(), rows.Max() - rows.Min() + 1));
        }

        return [.. blocks.OrderBy(block => block.Reel).ThenBy(block => block.Row)];
    }

    /// <summary>
    /// The blocks of <c>gGbI</c> and the symbol each carries, as the client reads them and as a set: of a block it keeps only the
    /// reels and the rows its cells span (C/T481/GameDataStore9775.ts:463-505 parseGigaBloxInfo, findMinMaxRowGiga), and the vendor's
    /// server writes the blocks, and a block's own cells, in no order of its own. Step 24 of the recording writes one block as
    /// 36;37;45;46 - no rectangle, its corner 44 lost and 46 taken from the block under it - which the client and this reader both
    /// read as reels 4 to 5, rows 4 to 6, the block we write whole.
    /// </summary>
    private static Dictionary<string, string> Gigas(JsonObject frame) =>
        frame["gGbI"]!.GetValue<string>().Split(',').ToDictionary(
            entry => Rect(entry.Split(':')[1]),
            entry => entry.Split(':')[0],
            StringComparer.Ordinal);

    /// <summary>The reels and the rows a block's cells span, which is all the client keeps of them (findMinMaxRowGiga).</summary>
    private static string Rect(string cells)
    {
        var all = cells.Split(';').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture)).ToList();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{all.Min(cell => cell / Rows)}-{all.Max(cell => cell / Rows)}:{all.Min(cell => cell % Rows)}-{all.Max(cell => cell % Rows)}");
    }

    /// <summary>The cells of <c>muliF</c> and what each carries, as a set: the recording writes them in no order either.</summary>
    private static Dictionary<int, int> Badges(JsonObject frame) =>
        frame["muliF"] is not { } badges || badges.GetValue<string>().Length == 0
            ? []
            : badges.GetValue<string>().Split(',').ToDictionary(
                entry => int.Parse(entry.Split(':')[0], CultureInfo.InvariantCulture),
                entry => int.Parse(entry.Split(':')[1], CultureInfo.InvariantCulture));

    /// <summary>The pools a trial frame carries, by key: the recording's VND keys alone, its USD ones left out. The order is no one's - the
    /// vendor's own first step lists 2, d, 9, 3, 8, c, b, a, 1, 5, 4, 7, 6 - so a reader of this compares the keys as a set.</summary>
    private static Dictionary<string, long> Pools(JsonObject frame) =>
        frame["tJ"]!.AsArray()
            .Select(entry => entry!.GetValue<string>().Split(';'))
            .Where(entry => !entry[0].Contains("_USD_", StringComparison.Ordinal))
            .ToDictionary(entry => entry[0], entry => (long)double.Parse(entry[1], NumberStyles.Float, CultureInfo.InvariantCulture), StringComparer.Ordinal);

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
            // Four keys are not compared as texts. The vendor's server writes the blocks of gGbI, a block's own cells and the cells
            // of muliF in no order of its own - the client reads each with forEach, and a block through findMinMaxRowGiga
            // (C/T481/GameDataStore9775.ts:463-479) - and writes a pool's amount in Java's "5000050.0", which the client reads
            // with Number() either way; and
            // isT says the recorded session is the TUTORIAL ("T") while the frame we are reading is a live one, so it is read on
            // its own above.
            var same = key switch
            {
                "isT" => true,
                "gGbI" => Gigas(recorded).Count == Gigas(ours).Count && !Gigas(recorded).Except(Gigas(ours)).Any(),
                "muliF" => Badges(recorded).Count == Badges(ours).Count && !Badges(recorded).Except(Badges(ours)).Any(),
                "jp" => Pop(want) == Pop(got),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    private static (string Key, double Amount) Pop(JsonNode list)
    {
        var entry = Assert.Single(list.AsArray())!.GetValue<string>().Split(';');
        return (entry[0], double.Parse(entry[1], NumberStyles.Float, CultureInfo.InvariantCulture));
    }
}
