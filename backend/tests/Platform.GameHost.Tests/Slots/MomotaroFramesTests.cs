using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;
using Platform.GameHost.Games.Slots.Momotaro;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.3 step E): the one session the old server played for Momotaro's tutorial
/// (TutorialData9812VND.json, copied byte for byte), played again through <see cref="MomotaroGame"/> from its recorded grids and the draws its
/// frames show, and framed by <see cref="MomotaroFrames"/> — which must write every key the old server wrote, with the same value, and no other,
/// save the trial's and the tutorial's own keys and <c>uId</c>, which every frame of the family carries. Values are compared by what the client
/// reads of them: the lines in any order (it sorts them, MODS:154-158), a pool's amount as a number ("4.00005E8" is 400,005,000), the blows on
/// the King as a set (CharacterControl9812.ts:110-137 reads each by its symbol), and a monkey's or a pheasant's deed by its side, its rows and
/// the cells it names — the recording orders those its own way.
/// </summary>
public sealed class MomotaroFramesTests
{
    private const string Sha256 = "675f57011ae38435fc23583350164b1378c06eb96edc953bc2a8bc2ddbb40852";
    private const string UserId = "momotaro_tutorial";

    private static readonly MomotaroFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9812VND.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9812"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = MomotaroGame.Ladder.Of("90")!.Value;

    private static readonly CoinBet Least = MomotaroGame.Ladder.Of("10")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl) and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(9, Recorded.Length);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var paid = Recorded[0];
        var step = MomotaroGame.PaidGame(Bet, PlayCommand.NormalSpin, MomotaroGame.NewSession(Bet, 9, false), Deeds(paid), OutcomeSource.Drawn, false);
        long sessionWon = step.Won;
        AssertFramed(paid, Frames.Step(Played(publicId, paid, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), "v 1");

        for (var at = 1; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var session = MomotaroGame.Read(step.State);
            var command = step.Next ?? throw new InvalidOperationException($"v {at + 1} follows the session's end.");
            step = MomotaroGame.FreeStep(Bet, command, session, Deeds(frame), command == PlayCommand.FreeSpin ? session.Free!.King : null);
            var jackpot = step.Pop is null ? 0 : frame["jpAmt"]!.GetValue<long>();
            sessionWon += step.Won + jackpot;
            AssertFramed(frame, Frames.Step(Played(publicId, frame, command, step, sessionWon, jackpot), UserId), $"v {at + 1}");
        }

        Assert.Equal(1_010_805_000, sessionWon);
    }

    /// <summary>
    /// MODIR:35-56 finds each part of eData by <c>includes</c> and reads past its key unchecked: the bar of every level keyed 1 to 9 and "a" (a
    /// key ONI_STEPS lacks is dropped, BET9:95-99), the King's full hearts, and the bar's top — the client's ceiling (OP9:47-55).
    /// </summary>
    [Fact]
    public void The_join_tells_the_ten_totals_and_every_levels_bar_the_kings_hearts_and_the_bars_top()
    {
        var extend = Frames.Extend(new Cc30SlotCarries(new Dictionary<int, string>
        {
            [4] = MomotaroGame.Write(new MomotaroCarry(9)),
            [10] = MomotaroGame.Write(new MomotaroCarry(3)),
        }));
        Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", extend["mb"]!.GetValue<string>());
        Assert.Equal(["ed", "mb"], extend.Select(entry => entry.Key).Order(StringComparer.Ordinal));
        var eData = extend["ed"]!.GetValue<string>();
        Assert.Equal("bw:20;50;80#gp:1:0;2:0;3:0;4:9;5:0;6:0;7:0;8:0;9:0;a:3#okh:10#op:10", eData);

        // As the client reads it.
        var parts = eData.Split('#');
        string Part(string key) => parts.First(part => part.Contains(key, StringComparison.Ordinal)).Replace(key + ":", string.Empty, StringComparison.Ordinal);
        Assert.Equal(("1:0;2:0;3:0;4:9;5:0;6:0;7:0;8:0;9:0;a:3", "10", "10"), (Part("gp"), Part("okh"), Part("op")));
    }

    /// <summary>
    /// A dog on a paid spin asks for its respin (<c>rRe</c> 1) and holds the big win back; the respin (8, 81) tells it on the paid spin with its
    /// respin (<c>bwa</c> = <c>cna</c>), and the level's bar as a string. A join while it waits resumes the paid grid and the respin.
    /// </summary>
    [Fact]
    public void A_dogs_respin_of_the_paid_game_tells_the_big_win_of_both_and_resumes_at_the_respin()
    {
        var publicId = Guid.NewGuid();
        var dog = Fill("2", (MomotaroSymbols.CellOf(2, 1), "R1"));
        var paid = MomotaroGame.PaidGame(Least, PlayCommand.NormalSpin, MomotaroGame.NewSession(Least, 3, false), MomotaroSkills.Apply(dog, new Never()), OutcomeSource.Drawn, false);
        Assert.True(paid.Won >= 20 * Least.TotalBet);
        var frame = Frames.Step(Played(publicId, null, PlayCommand.NormalSpin, paid, paid.Won, 0, version: 1), UserId);
        Assert.Equal((1, 1, 1, 1, "3", "F"), (Int(frame, "s"), Int(frame, "ss"), Int(frame, "rRe"), Int(frame, "rta"), Text(frame, "oP"), Text(frame, "isF")));
        Assert.Equal((paid.Won, paid.Won, paid.Won), (Long(frame, "wa"), Long(frame, "na"), Long(frame, "cna")));
        Assert.Null(frame["wt"]);
        Assert.Null(frame["bwa"]);
        Assert.Null(frame["mx0"]);
        Assert.Null(frame["iOP"]);

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, Least.BetLevel, Least.ExtraLevel, 1, PlayCommand.Respin, paid.State, paid.Won), UserId);
        Assert.Equal((8, 1, 1, "3", paid.Won), (Int(resumed, "s"), Int(resumed, "rRe"), Int(resumed, "rta"), Text(resumed, "oP"), Long(resumed, "wat")));
        Assert.Equal(Codes(dog), Strings(resumed, "nMx"));
        Assert.Null(resumed["mx"]);
        Assert.Null(resumed["fta"]);
        Assert.Null(resumed["fMx"]);

        var again = Fill("2", (MomotaroSymbols.CellOf(2, 1), "3"));
        var respin = MomotaroGame.PaidGame(Least, PlayCommand.Respin, MomotaroGame.Read(paid.State), MomotaroSkills.Apply(again, new Never()), OutcomeSource.Drawn, false);
        var told = Frames.Step(Played(publicId, null, PlayCommand.Respin, respin, paid.Won + respin.Won, 0, version: 2), UserId);
        Assert.Equal((8, 81, 1, "T"), (Int(told, "s"), Int(told, "ss"), Int(told, "rta"), Text(told, "isF")));
        Assert.Equal((respin.Won, respin.Won, paid.Won + respin.Won), (Long(told, "wa"), Long(told, "ra"), Long(told, "cna")));
        Assert.Equal(("SUPER", paid.Won + respin.Won), (Text(told, "wt"), Long(told, "bwa")));
        Assert.Null(told["rRe"]);
        Assert.Null(told["na"]);
        Assert.Equal("3", Text(told, "oP"));
    }

    /// <summary>
    /// The free game a slain Oni opens resumes on the paid grid before its first spin (the client's intro, MGW:79-82); once a free spin's dog
    /// holds the grid, on that grid (<c>fMx</c>, the King on it) with the blows the spin struck (<c>dOKH</c>) and the respin asked, never
    /// <c>mx</c>. The free respin (8, 82) moves no King, tells <c>ra</c> and no <c>fa</c>, and the history tells its steps apart.
    /// </summary>
    [Fact]
    public void The_free_game_resumes_before_its_first_spin_and_at_a_free_spins_respin_and_its_history_tells_each_step()
    {
        var publicId = Guid.NewGuid();
        var opening = Grid("2 9 8 7", "3 8 7 6", "4 9 6 5", "K 4 5 6", "R4 5 6 7", "5 6 7 8");
        var paid = MomotaroGame.PaidGame(Least, PlayCommand.NormalSpin, MomotaroGame.NewSession(Least, 9, false), MomotaroSkills.Apply(opening, new Never()), OutcomeSource.Drawn, false);
        var paidFrame = Frames.Step(Played(publicId, null, PlayCommand.NormalSpin, paid, paid.Won, 0, version: 1), UserId);
        Assert.Equal((5, 5, 5, 1, "10", "K4:16"), (Int(paidFrame, "fg"), Int(paidFrame, "fRe"), Int(paidFrame, "fta"), Int(paidFrame, "iOP"), Text(paidFrame, "oP"), Text(paidFrame, "aWMD")));
        Assert.Null(paidFrame["oKH"]);

        var waiting = Frames.Resume(new Cc30OpenSession(1, publicId, Least.BetLevel, Least.ExtraLevel, 1, PlayCommand.FreeSpin, paid.State, paid.Won), UserId);
        Assert.Equal((2, 5, 5, "10", "10"), (Int(waiting, "s"), Int(waiting, "fRe"), Int(waiting, "fta"), Text(waiting, "oKH"), Text(waiting, "oP")));
        Assert.Equal(Codes(MomotaroSkills.Apply(opening, new Never()).Grid), Strings(waiting, "nMx"));
        Assert.Null(waiting["fMx"]);
        Assert.Null(waiting["rRe"]);

        // Momotaro beside the King strikes it once; the dog by him is his Wild, and holds the grid.
        var spun = Grid("2 9 8 7", "3 K 7 6", "4 JP JP 5", "5 JP JP 4", "6 R1 4 3", "7 6 5 2");
        var session = MomotaroGame.Read(paid.State);
        var free = MomotaroGame.FreeStep(Least, PlayCommand.FreeSpin, session, MomotaroSkills.Apply(spun, new Never()), session.Free!.King);
        var freeFrame = Frames.Step(Played(publicId, null, PlayCommand.FreeSpin, free, paid.Won + free.Won, 0, version: 2), UserId);
        Assert.Equal((2, 2, "0;0", "9", 1, 2, "K:1"), (Int(freeFrame, "s"), Int(freeFrame, "ss"), Text(freeFrame, "oKMD"), Text(freeFrame, "oKH"), Int(freeFrame, "dOKH"), Int(freeFrame, "oKM"), Text(freeFrame, "aOK")));
        Assert.Equal((1, 1, 4, 5), (Int(freeFrame, "rRe"), Int(freeFrame, "rta"), Int(freeFrame, "fRe"), Int(freeFrame, "fta")));
        Assert.Null(freeFrame["oP"]);
        Assert.Null(freeFrame["iOP"]);
        Assert.Null(freeFrame["na"]);
        Assert.Null(freeFrame["bwa"]);

        var atTheRespin = Frames.Resume(new Cc30OpenSession(1, publicId, Least.BetLevel, Least.ExtraLevel, 2, PlayCommand.Respin, free.State, paid.Won + free.Won), UserId);
        Assert.Equal((8, 1, 1, 4, 5, "9", 1), (Int(atTheRespin, "s"), Int(atTheRespin, "rRe"), Int(atTheRespin, "rta"), Int(atTheRespin, "fRe"), Int(atTheRespin, "fta"), Text(atTheRespin, "oKH"), Int(atTheRespin, "dOKH")));
        Assert.Equal(Strings(freeFrame, "mx"), Strings(atTheRespin, "fMx"));
        Assert.Equal(Strings(waiting, "nMx"), Strings(atTheRespin, "nMx"));
        Assert.Null(atTheRespin["mx"]);

        var redrawn = Grid("2 9 8 7", "3 K 7 6", "4 JP JP 5", "5 JP JP 4", "6 2 4 3", "7 6 5 2");
        var respin = MomotaroGame.FreeStep(Least, PlayCommand.Respin, MomotaroGame.Read(free.State), MomotaroSkills.Apply(redrawn, new Never()), null);
        var respinFrame = Frames.Step(Played(publicId, null, PlayCommand.Respin, respin, paid.Won + free.Won + respin.Won, 0, version: 3), UserId);
        Assert.Equal((8, 82, "8", 1, 4), (Int(respinFrame, "s"), Int(respinFrame, "ss"), Text(respinFrame, "oKH"), Int(respinFrame, "dOKH"), Int(respinFrame, "fRe")));
        Assert.Equal((respin.Won, free.Won + respin.Won), (Long(respinFrame, "ra"), Long(respinFrame, "cfa")));
        Assert.Null(respinFrame["oKMD"]);
        Assert.Null(respinFrame["fa"]);
        Assert.Null(respinFrame["rRe"]);

        var steps = new[]
        {
            Played(publicId, null, PlayCommand.NormalSpin, paid, paid.Won, 0, version: 1),
            Played(publicId, null, PlayCommand.FreeSpin, free, paid.Won + free.Won, 0, version: 2),
            Played(publicId, null, PlayCommand.Respin, respin, paid.Won + free.Won + respin.Won, 0, version: 3, finished: false),
        };
        var record = new Cc30SessionRecord(publicId, MomotaroGame.Gid, Least.TotalBet, paid.Won + free.Won + respin.Won, false, steps);
        Assert.Equal(["0:normal:0:0:0:0", "1:free:0:0:0:0", "2:respin:0:0:0:0"], Frames.HistoryScroll(record).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(record);
        Assert.Equal((paid.Won, free.Won + respin.Won), (summary["metaData"]!["cna"]!.GetValue<long>(), summary["metaData"]!["tfa"]!.GetValue<long>()));
        var normal = Frames.HistoryStep(record, 0, UserId)!["result"]!["metaDataDetail"]!;
        Assert.Equal((1, "10"), (normal["ss"]!.GetValue<int>(), normal["oP"]!.GetValue<string>()));
        var item = Frames.HistoryStep(record, 2, UserId)!;
        var detail = item["result"]!["metaDataDetail"]!;
        Assert.Equal(("respin", 82, "8", 2), (item["mode"]!.GetValue<string>(), detail["ss"]!.GetValue<int>(), detail["oKH"]!.GetValue<string>(), detail["oKM"]!.GetValue<int>()));
        Assert.Null(detail["oP"]);
        Assert.Equal([4, 4, 4, 4, 4, 4], item["matrixFormat"]!.AsArray().Select(rows => rows!.GetValue<int>()));
        Assert.Equal((24, Least.Coin, respin.Won), (item["matrixResult"]!.AsArray().Count, item["betDenom"]!.GetValue<long>(), item["winAmount"]!.GetValue<long>()));
        Assert.Null(Frames.HistoryStep(record, 3, UserId));
    }

    private static Cc30SlotPlayed Played(
        Guid publicId, JsonObject? frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon, int? version = null, bool? finished = null)
    {
        var bet = frame is null ? Least : Bet;
        return new(
            1,
            publicId,
            MomotaroGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            version ?? frame!["v"]!.GetValue<int>(),
            frame?["cId"]!.GetValue<string>() ?? "9812---" + Guid.NewGuid().ToString("D"),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            finished ?? step.Next is null);
    }

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Append("uId").Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        Assert.Equal(UserId, ours["uId"]!.GetValue<string>());
        foreach (var key in expected.Where(key => key != "uId"))
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "pl" => Strings(want).Order(StringComparer.Ordinal).SequenceEqual(Strings(got).Order(StringComparer.Ordinal)),
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                "aOK" => want.GetValue<string>().Split(';').Order(StringComparer.Ordinal).SequenceEqual(got.GetValue<string>().Split(';').Order(StringComparer.Ordinal)),
                "aMD" or "aPD" => Deed(want.GetValue<string>()) == Deed(got.GetValue<string>()),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    // A deed as the client reads it: its side and its rows (or the monkey's cells done, a set), and the cells it reached as a set.
    private static string Deed(string told)
    {
        var dash = told.IndexOf('-', StringComparison.Ordinal);
        var (head, tail) = (told[..dash], told[(dash + 1)..]);
        var side = head[..head.IndexOf(':', StringComparison.Ordinal)];
        var first = head[(head.IndexOf(':', StringComparison.Ordinal) + 1)..];
        return string.Join('|', side, side == "F" ? string.Join(';', first.Split(';').Order(StringComparer.Ordinal)) : first, string.Join(';', tail.Split(';').Order(StringComparer.Ordinal)));
    }

    private static MomotaroDeeds Deeds(JsonObject frame) => MomotaroSkills.Apply([.. Strings(frame, frame["mx0"] is null ? "mx" : "mx0").Select(MomotaroSymbols.Of)], new Shown(frame));

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static string[] Strings(JsonObject frame, string key) => frame[key] is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static int Int(JsonObject frame, string key) => frame[key]!.GetValue<int>();

    private static long Long(JsonObject frame, string key) => frame[key]!.GetValue<long>();

    private static string? Text(JsonObject frame, string key) => frame[key]?.GetValue<string>();

    private static string[] Codes(IEnumerable<MomotaroSymbol> grid) => [.. grid.Select(MomotaroSymbols.Code)];

    // A grid by its reels, each top to bottom.
    private static MomotaroSymbol[] Grid(params string[] reels) => [.. reels.SelectMany(reel => reel.Split(' ')).Select(MomotaroSymbols.Of)];

    // A grid of one symbol, but the cells named.
    private static MomotaroSymbol[] Fill(string code, params (int Cell, string Code)[] cells)
    {
        var grid = Enumerable.Repeat(MomotaroSymbols.Of(code), MomotaroSymbols.Cells).ToArray();
        foreach (var (cell, other) in cells)
        {
            grid[cell] = MomotaroSymbols.Of(other);
        }

        return grid;
    }

    /// <summary>The draws a recorded frame shows: the monkey's side, kind and cells, the pheasant's side and second row.</summary>
    private sealed class Shown(JsonObject frame) : IMomotaroChoices
    {
        private readonly string? _monkey = frame["aMD"]?.GetValue<string>();
        private readonly string? _pheasant = frame["aPD"]?.GetValue<string>();
        private readonly string[] _grid = Strings(frame, "mx");

        public MomotaroSide MonkeySide(int cell) => SideOf(_monkey!);

        public MomotaroSymbol MonkeyKind(int cell) =>
            Turned().Select(target => MomotaroSymbols.Of(_grid[target])).FirstOrDefault(MomotaroSymbols.IsPlain, MomotaroSymbol.Peach);

        public bool MonkeyTurns(int cell, int target) => Turned().Contains(target);

        public MomotaroSide PheasantSide(int cell) => SideOf(_pheasant!);

        public int PheasantSecondRow(int cell, IReadOnlyList<int> rows)
        {
            var pheasant = _pheasant!;
            return int.Parse(pheasant[2..pheasant.IndexOf('-', StringComparison.Ordinal)].Split(';')[1], CultureInfo.InvariantCulture);
        }

        private int[] Turned() => _monkey is null
            ? []
            : [.. _monkey[2.._monkey.IndexOf('-', StringComparison.Ordinal)].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(text => int.Parse(text, CultureInfo.InvariantCulture))];

        private static MomotaroSide SideOf(string told) => told[0] switch { 'L' => MomotaroSide.Left, 'R' => MomotaroSide.Right, _ => MomotaroSide.Full };
    }

    /// <summary>A grid with no monkey and no pheasant asks nothing.</summary>
    private sealed class Never : IMomotaroChoices
    {
        public MomotaroSide MonkeySide(int cell) => throw new InvalidOperationException("No monkey.");

        public MomotaroSymbol MonkeyKind(int cell) => throw new InvalidOperationException("No monkey.");

        public bool MonkeyTurns(int cell, int target) => throw new InvalidOperationException("No monkey.");

        public MomotaroSide PheasantSide(int cell) => throw new InvalidOperationException("No pheasant.");

        public int PheasantSecondRow(int cell, IReadOnlyList<int> rows) => throw new InvalidOperationException("No pheasant.");
    }
}
