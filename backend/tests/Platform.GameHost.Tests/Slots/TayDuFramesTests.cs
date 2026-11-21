using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.TayDu;
using Platform.GameHost.Games.Slots.TayDu;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/THIET-KE-SLOT-CC30-WAYS.md §7.3 step TE): the three sessions the old server played for Tây Du's tutorial
/// (TutorialData9947.json, copied byte for byte), played again through <see cref="TayDuGame"/> from their recorded cells, held Wilds and
/// peaches, and framed by <see cref="TayDuFrames"/> — which must write every key the old server wrote, with the same value, and no other,
/// save the trial's and the tutorial's own keys. Values compared by what the client reads of them: the lines in any order, a pool's amount
/// as a number ("2.50005E8" is 250,005,000: the client floors Number() of it, TDNW:36-46).
/// </summary>
public sealed class TayDuFramesTests
{
    private const string Sha256 = "438cd720af90cce9ebebeca4b6a8bd83db55d2ca374f02ca3a611752ae872816";

    // The recording's player: every frame carries it.
    private const string UserId = "bo_user1";

    private static readonly TayDuFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9947.json"));

    private static readonly JsonObject[][] Recorded =
        [.. JsonNode.Parse(Bytes)!.AsArray().Select(session => session!.AsArray().Select(frame => frame!["9956"]!["data"]!.AsObject()).ToArray())];

    // Keys no server step sends: the trial's (bt, rt, isTrialMode, wallet, trialJpl) and the tutorial's.
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal) { "bt", "rt", "isTrialMode", "wallet", "trialJpl", "trialJplWin", "isFinishedTutorial" };

    private static readonly System.Text.Json.JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 7, 9], Recorded.Select(session => session.Length));
    }

    [Fact]
    public void The_three_recorded_sessions_are_framed_key_for_key_as_the_old_server_framed_them()
    {
        var random = new CryptoRandomSource();
        for (var at = 0; at < Recorded.Length; at++)
        {
            var frames = Recorded[at];
            var bet = TayDuGame.Ladder.Of(frames[0]["bId"]!.GetValue<string>())!.Value;
            var publicId = Guid.Parse(frames[0]["id"]!.GetValue<string>());
            var spin = TayDuSpin.Read(Grid(frames[0]["mx0"]!));
            var step = TayDuGame.Opened(bet, spin, spin.OpensPeaches ? Reveals(frames)[^1] : null, OutcomeSource.Drawn, random);
            var session = TayDuGame.Read(step.State);
            if (session.Peaches is not null)
            {
                // The recorded board in place of the one drawn.
                session = session with { Peaches = PeachBanquet.Open(new PeachBoard(Reveals(frames)[^1], Reveals(frames))) };
                step = step with { State = System.Text.Json.JsonSerializer.Serialize(session, Json), Shown = Rewritten(step.Shown, session) };
            }

            long sessionWon = step.Won;
            AssertFramed(frames[0], Frames.Step(Played(publicId, frames[0], bet, PlayCommand.NormalSpin, step, sessionWon, 0), UserId), $"session {at} v 1");
            for (var next = 1; next < frames.Length; next++)
            {
                var frame = frames[next];
                long jackpot = 0;
                PlayCommand command;
                if (frame["s"]!.GetValue<int>() == 4)
                {
                    command = PlayCommand.MiniGame;
                    var cell = OpenedCell(frames[next - 1], frame);
                    step = TayDuGame.Picked(session, PeachBanquet.Pick(session.Peaches!, cell)!);
                    jackpot = step.Pop is null ? 0 : TayDuGame.Pools.Seed(step.Pop.Tier, bet) + TayDuGame.Pools.Contribution(step.Pop.Tier, bet);
                }
                else
                {
                    command = PlayCommand.FreeSpin;
                    var grid = Grid(frame["mx"]!);
                    var held = session.Free!.Wilds;
                    var added = Enumerable.Range(0, grid.Length).Where(cell => grid[cell] == TayDuSymbols.Wild).Except(held).Cast<int?>().SingleOrDefault();
                    step = TayDuGame.Played(session, TayDuFreeSpin.Read(grid, held, added));
                }

                session = TayDuGame.Read(step.State);
                sessionWon += step.Won + jackpot;
                AssertFramed(frame, Frames.Step(Played(publicId, frame, bet, command, step, sessionWon, jackpot), UserId), $"session {at} v {next + 1}");
            }
        }
    }

    [Fact]
    public void The_join_tells_the_six_bets_by_their_totals_and_nothing_else()
    {
        var extend = Frames.Extend(Cc30SlotCarries.None);
        Assert.Equal("1;2000,2;5000,3;10000,4;50000,5;100000,6;500000", extend["mb"]!.GetValue<string>());
        Assert.Equal(["mb"], extend.Select(entry => entry.Key));
    }

    [Fact]
    public void A_session_waiting_in_tiec_ban_dao_or_the_free_game_is_resumed_with_what_the_client_reads()
    {
        var random = new CryptoRandomSource();
        var bet = TayDuGame.Ladder.Of("30")!.Value;
        var publicId = Guid.NewGuid();
        var stopped = Grid(Recorded[2][0]["mx0"]!);
        foreach (var reel in TayDuSpin.BonusReels)
        {
            stopped[(reel * 6) + (reel == 2 ? 3 : 5)] = TayDuSymbols.Bonus;
        }

        // Both features: Tiệc Bàn Đào first, the free game waiting behind it.
        var spin = TayDuSpin.Read(stopped);
        Assert.True(spin.OpensPeaches && spin.OpensFreeGame);
        var step = TayDuGame.Opened(bet, spin, JackpotTier.Minor, OutcomeSource.Forced, random);
        var session = TayDuGame.Read(step.State);
        step = TayDuGame.Picked(session, PeachBanquet.Pick(session.Peaches!, 4)!);
        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, 3, 0, 2, PlayCommand.MiniGame, step.State, step.Won), UserId);
        Assert.Equal((4, 1, 8), (resumed["s"]!.GetValue<int>(), resumed["bg"]!.GetValue<int>(), resumed["bpRe"]!.GetValue<int>()));
        Assert.Equal(TayDuFrames.CodeOf(session.Peaches!.Board.Reveals[0]), resumed["bMx"]!.AsArray()[4]!.GetValue<int>());
        Assert.Equal((30, 30), (resumed["nMx"]!.AsArray().Count, resumed["mx0"]!.AsArray().Count));
        Assert.Equal((8, 8, 1), (resumed["fRe"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>(), resumed["mul"]!.GetValue<int>()));
        Assert.Null(resumed["fMx"]);                                         // no free spin yet: the client sets the middle Wild itself
        Assert.NotNull(resumed["nLn"]);

        // In the free game, after two spins: its last grid with every Wild, its raw sum, the multiplier.
        session = TayDuGame.Read(step.State);
        while (session.Phase == TayDuPhase.Peaches)
        {
            var cell = Enumerable.Range(0, 9).First(cell => !session.Peaches!.Opened.Contains(cell));
            session = TayDuGame.Read(TayDuGame.Picked(session, PeachBanquet.Pick(session.Peaches!, cell)!).State);
        }

        for (var played = 0; played < 2; played++)
        {
            session = TayDuGame.Read(TayDuGame.Played(session, TayDuFreeSpin.Draw(session.Free!.Wilds, random)).State);
        }

        var state = System.Text.Json.JsonSerializer.Serialize(session, Json);
        resumed = Frames.Resume(new Cc30OpenSession(1, publicId, 3, 0, 12, PlayCommand.FreeSpin, state, 0), UserId);
        Assert.Equal((2, 6, 8), (resumed["s"]!.GetValue<int>(), resumed["fRe"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>()));
        Assert.Equal(session.Free!.Multiplier, resumed["mul"]!.GetValue<int>());
        Assert.Equal(bet.Pay(session.Free.RawCoins), resumed["fa"]!.GetValue<long>());
        Assert.Equal(session.Free.Wilds, resumed["fMx"]!.AsArray().Select((cell, at) => (cell, at)).Where(entry => entry.cell!.GetValue<string>() == "K").Select(entry => entry.at));
        Assert.Null(resumed["bg"]);
    }

    [Fact]
    public void The_history_tells_every_step_with_its_lines_as_one_string_and_the_last_peach_its_pool()
    {
        var random = new CryptoRandomSource();
        var bet = TayDuGame.Ladder.Of("60")!.Value;
        var publicId = Guid.NewGuid();
        var frames = Recorded[1];
        var spin = TayDuSpin.Read(Grid(frames[0]["mx0"]!));
        var step = TayDuGame.Opened(bet, spin, JackpotTier.Grand, OutcomeSource.Drawn, random);
        var session = TayDuGame.Read(step.State) with { Peaches = PeachBanquet.Open(new PeachBoard(JackpotTier.Grand, Reveals(frames))) };
        var steps = new List<Cc30SlotPlayed> { Played(publicId, frames[0], bet, PlayCommand.NormalSpin, step, 0, 0) };
        for (var cell = 0; cell < 6; cell++)
        {
            step = TayDuGame.Picked(session, PeachBanquet.Pick(session.Peaches!, cell)!);
            session = TayDuGame.Read(step.State);
            var jackpot = step.Pop is null ? 0 : 250_005_000;
            steps.Add(Played(publicId, frames[cell + 1], bet, PlayCommand.MiniGame, step, jackpot, jackpot));
        }

        var record = new Cc30SessionRecord(publicId, TayDuGame.Gid, bet.TotalBet, 250_005_000, true, steps);
        var summary = Frames.HistorySummary(record);
        Assert.Equal(
            (500_000L, 250_005_000L, 0L, 0L, 250_005_000L, 0),
            (summary["totalBetAmount"]!.GetValue<long>(), summary["totalWinAmount"]!.GetValue<long>(), summary["totalNormalWinAmount"]!.GetValue<long>(),
                summary["totalFreeWinAmount"]!.GetValue<long>(), summary["totalJpWinAmount"]!.GetValue<long>(), summary["freeGameTotal"]!.GetValue<int>()));
        // The client's "Chọn hũ" line needs the picks counted, or it shows 0 beside a popped pool (SummaryDetail9947.ts:44, 57; prod QA 2026-11-21).
        Assert.Equal(6, summary["bonusGameTotal"]!.GetValue<int>());

        var paid = Frames.HistoryStep(record, 0, UserId)!;
        Assert.Equal(("normal", "[]", 15), (paid["mode"]!.GetValue<string>(), paid["paylines"]!.GetValue<string>(), paid["matrixResult"]!.AsArray().Count));
        var last = Frames.HistoryStep(record, 6, UserId)!;
        Assert.Equal(("bonus", 9), (last["mode"]!.GetValue<string>(), last["matrixResult"]!.AsArray().Count));
        Assert.Equal([1, 2, 2, 3, 1, 1, 0, 0, 0], last["matrixResult"]!.AsArray().Select(cell => cell!.GetValue<int>()));
        Assert.Equal([3, 3, 3], last["matrixFormat"]!.AsArray().Select(rows => rows!.GetValue<int>()));
        Assert.Equal("9956_6_GRAND", last["latestWinJackpotInfo"]![0]!["jackpotId"]!.GetValue<string>());
        Assert.Null(Frames.HistoryStep(record, 7, UserId));

        // A free spin's lines, split as the client splits them (SlotTableHistory9947.ts:121-123), and its multiplier.
        var free = Recorded[2];
        var opened = TayDuGame.Opened(bet, TayDuSpin.Read(Grid(free[0]["mx0"]!)), null, OutcomeSource.Drawn, random);
        var freeSession = TayDuGame.Read(opened.State);
        var freeStep = TayDuGame.Played(freeSession, TayDuFreeSpin.Read(Grid(free[1]["mx"]!), freeSession.Free!.Wilds, null));
        var freeRecord = new Cc30SessionRecord(
            publicId, TayDuGame.Gid, bet.TotalBet, opened.Won, false,
            [Played(publicId, free[0], bet, PlayCommand.NormalSpin, opened, opened.Won, 0), Played(publicId, free[1], bet, PlayCommand.FreeSpin, freeStep, opened.Won, 0)]);
        var item = Frames.HistoryStep(freeRecord, 1, UserId)!;
        Assert.Equal(("free", 1, 530_000L), (item["mode"]!.GetValue<string>(), item["multiplier"]!.GetValue<int>(), item["winAmount"]!.GetValue<long>()));
        var lines = item["paylines"]!.GetValue<string>().Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Split(',');
        Assert.Equal(["3;500000.00;3;2;50", "J;30000.00;3;1;6"], lines.Order(StringComparer.Ordinal));
        Assert.Equal(5, Frames.HistoryStep(freeRecord, 0, UserId)!["paylines"]!.GetValue<string>().Split(',').Length);
    }

    private static short[] Grid(JsonNode names) => [.. names.AsArray().Select(name => TayDuSymbols.Parse(name!.GetValue<string>()))];

    // The recorded board: each pick's symV (1 GRAND, 2 MAJOR, 3 MINOR).
    private static List<JackpotTier> Reveals(JsonObject[] frames) =>
        [.. frames.Where(frame => frame["s"]!.GetValue<int>() == 4).Select(frame => frame["symV"]!.GetValue<string>() switch
        {
            "1" => JackpotTier.Grand,
            "2" => JackpotTier.Major,
            _ => JackpotTier.Minor,
        })];

    // The peach a pick opened: the cell its bMx shows that the frame before did not.
    private static int OpenedCell(JsonObject before, JsonObject frame)
    {
        var was = before["bMx"]?.AsArray().Select(cell => cell!.GetValue<int>()).ToArray() ?? new int[9];
        var now = frame["bMx"]!.AsArray().Select(cell => cell!.GetValue<int>()).ToArray();
        return Enumerable.Range(0, 9).Single(cell => was[cell] == 0 && now[cell] != 0);
    }

    private static string Rewritten(string shown, TayDuSession after) =>
        System.Text.Json.JsonSerializer.Serialize(TayDuGame.ReadShown(shown) with { After = after }, Json);

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            TayDuGame.Gid,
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

    private static IEnumerable<string> Strings(JsonNode list) => list.AsArray().Select(item => item!.GetValue<string>());

    private static (string Key, decimal Amount) Pool(string entry) =>
        (entry.Split(';')[0], decimal.Parse(entry.Split(';')[1], NumberStyles.Float, CultureInfo.InvariantCulture));
}
