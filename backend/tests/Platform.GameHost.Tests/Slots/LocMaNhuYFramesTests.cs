using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using Platform.GameHost.Games.Slots.LocMaNhuY;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.LocMaNhuY.LocMaNhuYSymbol;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-LOC-MA-NHU-Y.md §4 step E): the one session the old server played for Lộc Mã Như Ý's tutorial
/// (TutorialData9756VND.json, copied byte for byte), played again through <see cref="LocMaNhuYGame"/> from its recorded grids, bonus cells and
/// drops, and framed by <see cref="LocMaNhuYFrames"/> — which must write every key the old server wrote, with the same value, and no other,
/// save the trial's and the tutorial's own keys and the operator's promotion (<c>pro</c>, which the family never gives). Two values are
/// compared by what the client reads of them: the lines in any order, a pool's amount as a number ("5.0001E7" is 50,001,000).
/// </summary>
public sealed class LocMaNhuYFramesTests
{
    private const string Sha256 = "f30a9c9ae0d1657a6cb4d0c55ea6935fa755ae27ecf4d05e967330d23710926b";
    private const string UserId = "locmanhuy_tutorial";

    private static readonly LocMaNhuYFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9756VND.json"));

    private static readonly JsonObject[] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray()[0]!.AsArray().Select(frame => frame!["9756"]!["data"]!.AsObject())];

    private static readonly CoinBet Bet = LocMaNhuYGame.Ladder.Of("70")!.Value;

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl), the tutorial's, and the promotion.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial", "pro" };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal(16, Recorded.Length);
    }

    [Fact]
    public void The_recorded_session_is_framed_key_for_key_as_the_old_server_framed_it()
    {
        var publicId = Guid.Parse(Recorded[0]["id"]!.GetValue<string>());
        var steps = Replay();
        long sessionWon = 0;
        for (var at = 0; at < Recorded.Length; at++)
        {
            var frame = Recorded[at];
            var step = steps[at];
            var jackpot = step.Pop is null ? 0 : frame["jpAmt"]!.GetValue<long>();
            sessionWon += step.Won + jackpot;
            var command = at == 0 ? PlayCommand.NormalSpin : PlayCommand.FreeSpin;
            AssertFramed(frame, Frames.Step(Played(publicId, frame, command, step, sessionWon, jackpot), UserId), $"v {at + 1}");
        }

        Assert.Equal(75_771_000, sessionWon);
    }

    [Fact]
    public void The_join_tells_the_ten_totals_and_the_boards_the_levels_carry_as_the_client_reads_them()
    {
        // A player who never played: the big wins and an empty board list, no "nmx" — the client plays its welcome.
        var fresh = Frames.Extend(Cc30SlotCarries.None);
        Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", fresh["mb"]!.GetValue<string>());
        Assert.Equal("bw:20;50;80#", fresh["ed"]!.GetValue<string>());
        Assert.Equal(["ed", "mb"], fresh.Select(entry => entry.Key).Order(StringComparer.Ordinal));

        // Three levels played: level 1 a Jade Horse on reel 3 after a Drum, level 7 the two Scatters of a free game's paid spin, level "a"
        // nothing left — told: levels 1 and 7, read back as the client reads them (NormalGameDirectorModule9756.ts:153-165).
        var jade = new LocMaNhuYBoard(Columns(Plain, Plain, [JadeHorse, JadeHorse, JadeHorse], Plain, Plain), LocMaNhuYBonus.Drum, LocMaNhuYBonus.Empty);
        var scatters = new LocMaNhuYBoard(Columns(Plain, Plain, Plain, Plain, Plain), LocMaNhuYBonus.Scatter, LocMaNhuYBonus.Scatter);
        var nothing = new LocMaNhuYBoard(Columns(Plain, Plain, Plain, Plain, Plain), LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty);
        var carries = new Cc30SlotCarries(new Dictionary<int, string>
        {
            [1] = LocMaNhuYGame.Write(jade),
            [7] = LocMaNhuYGame.Write(scatters),
            [10] = LocMaNhuYGame.Write(nothing),
        });
        var told = Read(Frames.Extend(carries)["ed"]!.GetValue<string>());
        Assert.Equal(["10", "70"], told.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Codes(jade.Matrix), told["10"].Matrix);
        Assert.Equal("0,0,4,0,0|R1,E", string.Join(',', told["10"].Multipliers) + "|" + string.Join(',', told["10"].Bonus));
        Assert.Equal("A,A", string.Join(',', told["70"].Bonus));
        Assert.StartsWith("bw:20;50;80#nmx10@", Frames.Extend(carries)["ed"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_session_resumes_at_its_free_game_on_the_paid_spins_grid_then_on_the_free_board_with_its_bar()
    {
        var publicId = Guid.NewGuid();
        var steps = Replay();

        // Before its first free spin: mode 1, next 2, the paid spin's grid and its two Scatters, the eight spins.
        var waiting = Frames.Resume(new Cc30OpenSession(1, publicId, 7, 0, 1, PlayCommand.FreeSpin, steps[0].State, 0), UserId);
        Assert.Equal((1, 2, "1", 8, 8, 8, "70"), (waiting["s"]!.GetValue<int>(), waiting["nm"]!.GetValue<int>(), waiting["fm"]!.GetValue<string>(),
            waiting["fg"]!.GetValue<int>(), waiting["fRe"]!.GetValue<int>(), waiting["fta"]!.GetValue<int>(), waiting["bId"]!.GetValue<string>()));
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), waiting["nMx"]!.ToJsonString());
        Assert.Equal("[\"A\",\"A\"]", waiting["sSm"]!.ToJsonString());
        Assert.Null(waiting["fMx"]);
        Assert.Null(waiting["jPr"]);

        // After ten free spins (TD[10]): mode 2, the free board as it stands — its grid, multipliers and bonus cells — the bar at 5.
        var tenth = Frames.Resume(new Cc30OpenSession(1, publicId, 7, 0, 11, PlayCommand.FreeSpin, steps[10].State, 10_415_000), UserId);
        Assert.Equal((2, 2, 4, 14, 5, 10_415_000L), (tenth["s"]!.GetValue<int>(), tenth["nm"]!.GetValue<int>(), tenth["fRe"]!.GetValue<int>(),
            tenth["fta"]!.GetValue<int>(), tenth["jPr"]!.GetValue<int>(), tenth["wat"]!.GetValue<long>()));
        Assert.Equal(Recorded[10]["mx"]!.ToJsonString(), tenth["fMx"]!.ToJsonString());
        Assert.Equal(Recorded[10]["mWr"]!.ToJsonString(), tenth["mWr"]!.ToJsonString());
        Assert.Equal(Recorded[10]["sSm"]!.ToJsonString(), tenth["sSm"]!.ToJsonString());
        Assert.Equal(Recorded[0]["mx"]!.ToJsonString(), tenth["nMx"]!.ToJsonString());
        Assert.Null(tenth["fg"]);
    }

    [Fact]
    public void The_history_lists_the_steps_by_mode_and_every_detail_carries_the_board_the_client_draws()
    {
        var publicId = Guid.NewGuid();
        var steps = Replay();
        var played = new List<Cc30SlotPlayed>();
        long won = 0;
        for (var at = 0; at <= 4; at++)
        {
            won += steps[at].Won;
            played.Add(Played(publicId, Recorded[at], at == 0 ? PlayCommand.NormalSpin : PlayCommand.FreeSpin, steps[at], won, 0));
        }

        var session = new Cc30SessionRecord(publicId, LocMaNhuYGame.Gid, Bet.TotalBet, won, false, played);
        Assert.Equal(["0:normal", "1:free", "2:free", "3:free", "4:free"], Frames.HistoryScroll(session).Select(entry => entry!.GetValue<string>()));
        var summary = Frames.HistorySummary(session);
        Assert.Equal((0L, 2_000_000L, 100_000L, 5_000L), (summary["totalNormalWinAmount"]!.GetValue<long>(), summary["totalFreeWinAmount"]!.GetValue<long>(),
            summary["totalBetAmount"]!.GetValue<long>(), summary["betDenom"]!.GetValue<long>()));

        // TD[2]: the Firework's hot prize, no line.
        var prize = Frames.HistoryStep(session, 2, UserId)!;
        Assert.Equal(("free", "2;4,1;500000.0000", 500_000L), (prize["mode"]!.GetValue<string>(), prize["result"]!["metaDataDetail"]!["iCa"]!.GetValue<string>(), prize["winAmount"]!.GetValue<long>()));
        Assert.Equal("[0,0,4,0,1]", prize["result"]!["metaDataDetail"]!["mWr"]!.ToJsonString());
        Assert.Equal("[\"R2\",\"R3\"]", prize["result"]!["metaDataDetail"]!["sSm"]!.ToJsonString());
        Assert.Empty(prize["paylines"]!.AsArray());
        Assert.Equal([3, 3, 3, 3, 3], prize["matrixFormat"]!.AsArray().Select(entry => entry!.GetValue<int>()));
        Assert.Equal(15, prize["matrixResult"]!.AsArray().Count);
        Assert.Equal(2, Frames.HistoryStep(session, 4, UserId)!["paylines"]!.AsArray().Count);
        Assert.Null(Frames.HistoryStep(session, 5, UserId));
        Assert.Equal(20, Frames.BettingLines);
    }

    private static readonly LocMaNhuYSymbol[] Plain = [Ace, King, Queen];

    // The session as the rules settle each frame's recorded grid (mx0 when a Horse came, else mx), drop and bonus cells.
    private static List<Cc30SlotStep> Replay()
    {
        var steps = new List<Cc30SlotStep>();
        var first = Recorded[0];
        var paid = LocMaNhuYGame.Settle(LocMaNhuYBoard.Starting, Grid(first), Drop(first), Bonus(first, 0), Bonus(first, 1), null);
        steps.Add(LocMaNhuYGame.PaidSpin(Bet, LocMaNhuYBoard.Starting, paid, OutcomeSource.Drawn, false));
        foreach (var frame in Recorded.Skip(1))
        {
            var session = LocMaNhuYGame.Read(steps[^1].State);
            var free = session.Free!;
            steps.Add(LocMaNhuYGame.FreeSpun(Bet, session, LocMaNhuYGame.Settle(free.Board, Grid(frame), Drop(frame), Bonus(frame, 0), Bonus(frame, 1), free.Points)));
        }

        return steps;
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            LocMaNhuYGame.Gid,
            Bet.BetLevel,
            Bet.ExtraLevel,
            frame["v"]!.GetValue<int>(),
            frame["cId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            step.Next is null);

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
        foreach (var key in expected)
        {
            var want = recorded[key]!;
            var got = ours[key]!;
            var same = key switch
            {
                "pl" => Strings(want).Order(StringComparer.Ordinal).SequenceEqual(Strings(got).Order(StringComparer.Ordinal)),
                "jp" => Strings(want).Select(Pool).SequenceEqual(Strings(got).Select(Pool)),
                _ => JsonNode.DeepEquals(want, got),
            };
            Assert.True(same, $"{where}: {key} is {got.ToJsonString()}, recorded {want.ToJsonString()}");
        }
    }

    // The client's reading of the boards after "#" (NormalGameDirectorModule9756.ts:153-165): the segment less its first three characters,
    // entries by ";", parts by "@", the first part whole, every other after its ":".
    private static Dictionary<string, (string[] Matrix, string[] Multipliers, string[] Bonus)> Read(string eData)
    {
        var boards = eData.Split('#')[1];
        var told = new Dictionary<string, (string[], string[], string[])>(StringComparer.Ordinal);
        var list = boards[3..];
        if (list.Length == 0)
        {
            return told;
        }

        foreach (var entry in list.Split(';'))
        {
            var parts = entry.Split('@').Select((part, at) => part.Split(':')[at == 0 ? 0 : 1]).ToArray();
            told[parts[0]] = (parts[1].Split(','), parts[2].Split(','), parts[3].Split(','));
        }

        return told;
    }

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));

    private static LocMaNhuYSymbol[] Grid(JsonObject frame) => [.. Strings((frame["mx0"] ?? frame["mx"])!).Select(LocMaNhuYSymbols.Of)];

    private static LocMaNhuYBonus Bonus(JsonObject frame, int at) => LocMaNhuYSymbols.BonusOf(Strings(frame["sSm"]!).ElementAt(at));

    private static LocMaNhuYDrop? Drop(JsonObject frame)
    {
        if (frame["hpT"]?.GetValue<string>() is not { } drop)
        {
            return null;
        }

        var parts = drop.Split(':');
        return new LocMaNhuYDrop(LocMaNhuYSymbols.Of(parts[0]), [.. parts[1].Split(',').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))]);
    }

    private static string[] Codes(IReadOnlyList<LocMaNhuYSymbol> matrix) => [.. matrix.Select(LocMaNhuYSymbols.Code)];

    private static LocMaNhuYSymbol[] Columns(params LocMaNhuYSymbol[][] reels) => [.. reels.SelectMany(reel => reel)];
}
